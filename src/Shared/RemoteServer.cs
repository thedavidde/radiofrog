using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Radiofrog.Core;

namespace Radiofrog.Win
{
    /// <summary>
    /// Fernbedienung für Tablets im selben Netzwerk: ein kleiner Webserver (ohne Administratorrechte, nur TcpListener) liefert die
    /// Bedienoberfläche und tauscht über WebSocket dieselben Nachrichten wie die eingebaute Oberfläche aus. Der Ton bleibt auf dem Sende-PC.
    /// Zugang nur nach Einschalten in den Einstellungen und Kopplung mit einer PIN; Einstellungen, Dateidialoge und Updates sind gesperrt.
    /// </summary>
    public sealed class RemoteServer : IDisposable
    {
        readonly Bridge _bridge;
        readonly Engine _engine;
        readonly Action _saveSettings;
        readonly Func<string, byte[]> _asset;
        TcpListener _listener;
        Thread _acceptThread;
        int _port;
        readonly object _lock = new object();
        readonly List<Client> _clients = new List<Client>();
        int _nextClient;
        volatile bool _hasClients;
        volatile bool _stop;
        Timer _tickTimer;

        // Fehlversuche bei der Kopplung: je Adresse höchstens 5 pro Minute
        readonly Dictionary<string, List<DateTime>> _failures = new Dictionary<string, List<DateTime>>();

        public RemoteServer(Bridge bridge, Engine engine, Action saveSettings, Func<string, byte[]> asset)
        {
            _bridge = bridge; _engine = engine; _saveSettings = saveSettings; _asset = asset;
            _bridge.Outgoing += OnOutgoing;
        }

        public bool Running => _listener != null;
        public int Port => _port;
        public string Error { get; private set; }
        public int ClientCount { get { lock (_lock) return _clients.Count; } }

        /// <summary>Einstellungen übernehmen: starten, stoppen oder auf anderem Port neu starten.</summary>
        public void Apply()
        {
            var s = _engine.Settings;
            if (!s.RemoteEnabled) { StopListening(); return; }
            if (string.IsNullOrEmpty(s.RemotePin)) { lock (_engine.Sync) _engine.Settings.RemotePin = NewPin(); _saveSettings(); }
            int port = s.RemotePort >= 1024 && s.RemotePort <= 65535 ? s.RemotePort : 8787;
            if (_listener != null && _port == port) return;
            StopListening();
            try
            {
                _listener = new TcpListener(IPAddress.Any, port);
                _listener.Start();
                _port = port; Error = null; _stop = false;
                _acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "Radiofrog-Fernbedienung" };
                _acceptThread.Start();
                _tickTimer = new Timer(_ => FlushTicks(), null, 100, 100);
            }
            catch (Exception ex)
            {
                _listener = null;
                Error = L.F("Die Fernbedienung konnte nicht starten (Port {0}): {1}", port, ex.Message);
                _engine.Say("warn", Error);
            }
        }

        void StopListening()
        {
            _stop = true;
            try { _tickTimer?.Dispose(); } catch { }
            _tickTimer = null;
            try { _listener?.Stop(); } catch { }
            _listener = null;
            List<Client> list; lock (_lock) { list = _clients.ToList(); }
            foreach (var c in list) c.Close();
        }

        public void Dispose() { _bridge.Outgoing -= OnOutgoing; StopListening(); }

        public static string NewPin()
        {
            var b = new byte[4]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
            return (BitConverter.ToUInt32(b, 0) % 1000000).ToString("000000");
        }

        static string NewToken()
        {
            var b = new byte[24]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
            return BitConverter.ToString(b).Replace("-", "").ToLowerInvariant();
        }

        public static string Hash(string token)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(token))).Replace("-", "").ToLowerInvariant();
        }

        /// <summary>Alle gekoppelten Tablets abmelden.</summary>
        public void RevokeAll()
        {
            lock (_engine.Sync) _engine.Settings.RemoteTokens = new List<string>();
            _saveSettings();
            List<Client> list; lock (_lock) { list = _clients.ToList(); }
            foreach (var c in list) c.Close();
        }

        /// <summary>Adressen, unter denen das Tablet den PC erreicht (IPv4 der Netzwerkkarten).</summary>
        public static List<string> LocalAddresses()
        {
            var res = new List<string>();
            try
            {
                foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up || ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue;
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                        if (ua.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ua.Address) && !ua.Address.ToString().StartsWith("169.254.")) res.Add(ua.Address.ToString());
                }
            }
            catch { }
            return res.Distinct().ToList();
        }

        // ══════════════ Annehmen und HTTP ══════════════

        void AcceptLoop()
        {
            var l = _listener;
            while (!_stop && l != null)
            {
                TcpClient tc;
                try { tc = l.AcceptTcpClient(); } catch { break; }
                var t = new Thread(() => Serve(tc)) { IsBackground = true, Name = "Radiofrog-Fernbedienung-Verbindung" };
                t.Start();
            }
        }

        void Serve(TcpClient tc)
        {
            try
            {
                tc.NoDelay = true; tc.ReceiveTimeout = 15000; tc.SendTimeout = 15000;
                var ns = tc.GetStream();
                var head = ReadHead(ns);
                if (head == null) { tc.Close(); return; }
                var lines = head.Split(new[] { "\r\n" }, StringSplitOptions.None);
                var rl = lines[0].Split(' ');
                if (rl.Length < 2) { tc.Close(); return; }
                string method = rl[0], target = rl[1];
                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 1; i < lines.Length; i++) { int c = lines[i].IndexOf(':'); if (c > 0) headers[lines[i].Substring(0, c).Trim()] = lines[i].Substring(c + 1).Trim(); }
                string path = target, query = "";
                int q = target.IndexOf('?'); if (q >= 0) { path = target.Substring(0, q); query = target.Substring(q + 1); }
                var ip = (tc.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "?";

                if (path == "/ws" && headers.TryGetValue("Upgrade", out var up) && up.Equals("websocket", StringComparison.OrdinalIgnoreCase)) { WebSocket(tc, ns, headers, query, ip); return; }
                if (method == "POST" && path == "/api/pair") { Pair(tc, ns, headers, ip); return; }
                if (method == "GET" && path == "/api/hello") { Reply(ns, 200, "application/json", Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new { app = "Radiofrog", remote = 1, station = _engine.Settings.StationName ?? "", version = typeof(Bridge).Assembly.GetName().Version.ToString(3) }))); tc.Close(); return; }
                if (method == "GET" || method == "HEAD") { Static(ns, path); tc.Close(); return; }
                Reply(ns, 405, "text/plain", Encoding.UTF8.GetBytes("Nicht erlaubt")); tc.Close();
            }
            catch { try { tc.Close(); } catch { } }
        }

        static string ReadHead(NetworkStream ns)
        {
            var buf = new List<byte>(512); var one = new byte[1];
            while (buf.Count < 16384)
            {
                int n = ns.Read(one, 0, 1); if (n <= 0) return null;
                buf.Add(one[0]);
                int c = buf.Count;
                if (c >= 4 && buf[c - 1] == '\n' && buf[c - 2] == '\r' && buf[c - 3] == '\n' && buf[c - 4] == '\r') return Encoding.ASCII.GetString(buf.ToArray(), 0, c - 4);
            }
            return null;
        }

        static void Reply(NetworkStream ns, int code, string type, byte[] body, string extra = "")
        {
            var text = code == 200 ? "OK" : code == 101 ? "Switching Protocols" : code == 401 ? "Unauthorized" : code == 404 ? "Not Found" : code == 429 ? "Too Many Requests" : code == 405 ? "Method Not Allowed" : "Error";
            var h = "HTTP/1.1 " + code + " " + text + "\r\nContent-Type: " + type + "; charset=utf-8\r\nContent-Length: " + body.Length + "\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\n" + extra + "\r\n";
            var hb = Encoding.ASCII.GetBytes(h);
            ns.Write(hb, 0, hb.Length); ns.Write(body, 0, body.Length); ns.Flush();
        }

        static string Mime(string p)
        {
            switch (Path.GetExtension(p).ToLowerInvariant())
            {
                case ".html": return "text/html"; case ".js": return "text/javascript"; case ".css": return "text/css"; case ".png": return "image/png";
                case ".svg": return "image/svg+xml"; case ".json": case ".webmanifest": return "application/json"; case ".ico": return "image/x-icon";
                default: return "application/octet-stream";
            }
        }

        void Static(NetworkStream ns, string path)
        {
            if (path == "/" || path == "") path = "/index.html";
            path = path.TrimStart('/');
            if (path.Contains("..") || path.Contains("\\")) { Reply(ns, 404, "text/plain", Encoding.UTF8.GetBytes("Nicht gefunden")); return; }
            byte[] data = null;
            try { data = _asset?.Invoke(path); } catch { }
            if (data == null) { Reply(ns, 404, "text/plain", Encoding.UTF8.GetBytes("Nicht gefunden")); return; }
            Reply(ns, 200, Mime(path), data);
        }

        // ══════════════ Kopplung ══════════════

        bool Locked(string ip)
        {
            lock (_failures)
            {
                if (!_failures.TryGetValue(ip, out var l)) return false;
                l.RemoveAll(t => (DateTime.UtcNow - t).TotalSeconds > 60);
                return l.Count >= 5;
            }
        }

        void Fail(string ip)
        {
            lock (_failures) { if (!_failures.TryGetValue(ip, out var l)) _failures[ip] = l = new List<DateTime>(); l.Add(DateTime.UtcNow); }
        }

        void Pair(TcpClient tc, NetworkStream ns, Dictionary<string, string> headers, string ip)
        {
            int len = headers.TryGetValue("Content-Length", out var cl) && int.TryParse(cl, out var n) ? n : 0;
            if (len <= 0 || len > 2048) { Reply(ns, 404, "application/json", Encoding.UTF8.GetBytes("{}")); tc.Close(); return; }
            var body = new byte[len]; int got = 0;
            while (got < len) { int r = ns.Read(body, got, len - got); if (r <= 0) break; got += r; }
            if (Locked(ip)) { Reply(ns, 429, "application/json", Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new { error = L.T("Zu viele Versuche. Bitte eine Minute warten.") }))); tc.Close(); return; }
            string pin = "";
            try { pin = (string)JObject.Parse(Encoding.UTF8.GetString(body, 0, got))["pin"] ?? ""; } catch { }
            var s = _engine.Settings;
            if (!s.RemoteEnabled || string.IsNullOrEmpty(s.RemotePin) || !SameText(pin.Trim(), s.RemotePin))
            {
                Fail(ip); Thread.Sleep(600);
                Reply(ns, 401, "application/json", Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new { error = L.T("Die PIN stimmt nicht.") }))); tc.Close(); return;
            }
            var token = NewToken();
            lock (_engine.Sync) { var list = _engine.Settings.RemoteTokens ?? (_engine.Settings.RemoteTokens = new List<string>()); list.Add(Hash(token)); while (list.Count > 20) list.RemoveAt(0); }
            _saveSettings();
            _engine.Say("info", L.T("Ein Tablet wurde gekoppelt."));
            Reply(ns, 200, "application/json", Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new { token })));
            tc.Close();
        }

        static bool SameText(string a, string b)
        {
            if (a.Length != b.Length) return false;
            int d = 0; for (int i = 0; i < a.Length; i++) d |= a[i] ^ b[i];
            return d == 0;
        }

        // ══════════════ WebSocket ══════════════

        sealed class Client
        {
            public int Id; public string Ip; public NetworkStream Stream; public TcpClient Tcp;
            public readonly Queue<string> Queue = new Queue<string>();
            public string LatestTick; public DateTime LastTickSent = DateTime.MinValue;
            public readonly AutoResetEvent Wake = new AutoResetEvent(false);
            public volatile bool Dead;
            public void Close() { Dead = true; try { Tcp.Close(); } catch { } try { Wake.Set(); } catch { } }
            public void Enqueue(string json) { lock (Queue) { if (Queue.Count > 400) return; Queue.Enqueue(json); } Wake.Set(); }
        }

        void WebSocket(TcpClient tc, NetworkStream ns, Dictionary<string, string> headers, string query, string ip)
        {
            string token = null;
            foreach (var kv in query.Split('&')) { var p = kv.Split('='); if (p.Length == 2 && p[0] == "t") token = Uri.UnescapeDataString(p[1]); }
            var s = _engine.Settings; bool ok;
            lock (_engine.Sync) ok = s.RemoteEnabled && !string.IsNullOrEmpty(token) && (s.RemoteTokens ?? new List<string>()).Contains(Hash(token));
            if (!ok || !headers.TryGetValue("Sec-WebSocket-Key", out var key)) { Reply(ns, 401, "text/plain", Encoding.UTF8.GetBytes("Nicht gekoppelt")); tc.Close(); return; }
            string accept; using (var sha = SHA1.Create()) accept = Convert.ToBase64String(sha.ComputeHash(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
            var resp = "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: " + accept + "\r\n\r\n";
            var rb = Encoding.ASCII.GetBytes(resp); ns.Write(rb, 0, rb.Length); ns.Flush();
            tc.ReceiveTimeout = 0; tc.SendTimeout = 10000;
            var c = new Client { Id = Interlocked.Increment(ref _nextClient), Ip = ip, Stream = ns, Tcp = tc };
            lock (_lock) { _clients.Add(c); _hasClients = true; }
            _engine.Say("info", L.F("Tablet verbunden ({0}).", ip));
            var writer = new Thread(() => WriteLoop(c)) { IsBackground = true, Name = "Radiofrog-Fernbedienung-Senden" };
            writer.Start();
            try { ReadLoop(c); }
            catch { }
            finally
            {
                c.Close();
                lock (_lock) { _clients.Remove(c); _hasClients = _clients.Count > 0; }
                _engine.Say("info", L.F("Tablet getrennt ({0}).", ip));
            }
        }

        void WriteLoop(Client c)
        {
            try
            {
                while (!c.Dead)
                {
                    c.Wake.WaitOne(500);
                    if (c.Dead) break;
                    while (true)
                    {
                        string m; lock (c.Queue) { m = c.Queue.Count > 0 ? c.Queue.Dequeue() : null; }
                        if (m == null) break;
                        SendFrame(c, 1, Encoding.UTF8.GetBytes(m));
                    }
                    string tick = null; lock (c.Queue) { if (c.LatestTick != null && (DateTime.UtcNow - c.LastTickSent).TotalMilliseconds >= 90) { tick = c.LatestTick; c.LatestTick = null; c.LastTickSent = DateTime.UtcNow; } }
                    if (tick != null) SendFrame(c, 1, Encoding.UTF8.GetBytes(tick));
                }
            }
            catch { c.Close(); }
        }

        static void SendFrame(Client c, int opcode, byte[] payload)
        {
            var hdr = new List<byte> { (byte)(0x80 | opcode) };
            if (payload.Length < 126) hdr.Add((byte)payload.Length);
            else if (payload.Length <= 65535) { hdr.Add(126); hdr.Add((byte)(payload.Length >> 8)); hdr.Add((byte)payload.Length); }
            else { hdr.Add(127); for (int i = 7; i >= 0; i--) hdr.Add((byte)((long)payload.Length >> (8 * i))); }
            lock (c.Stream) { c.Stream.Write(hdr.ToArray(), 0, hdr.Count); c.Stream.Write(payload, 0, payload.Length); c.Stream.Flush(); }
        }

        static bool ReadExact(NetworkStream ns, byte[] buf, int count)
        {
            int got = 0; while (got < count) { int r = ns.Read(buf, got, count - got); if (r <= 0) return false; got += r; }
            return true;
        }

        void ReadLoop(Client c)
        {
            var ns = c.Stream; var msg = new MemoryStream(); int msgOp = 0; var two = new byte[2];
            while (!c.Dead)
            {
                if (!ReadExact(ns, two, 2)) return;
                bool fin = (two[0] & 0x80) != 0; int op = two[0] & 0x0F; bool masked = (two[1] & 0x80) != 0; long len = two[1] & 0x7F;
                if (len == 126) { var b = new byte[2]; if (!ReadExact(ns, b, 2)) return; len = (b[0] << 8) | b[1]; }
                else if (len == 127) { var b = new byte[8]; if (!ReadExact(ns, b, 8)) return; len = 0; for (int i = 0; i < 8; i++) len = (len << 8) | b[i]; }
                if (len > 1024 * 1024 || !masked) return; // Browser maskieren immer
                var mask = new byte[4]; if (!ReadExact(ns, mask, 4)) return;
                var data = new byte[len]; if (len > 0 && !ReadExact(ns, data, (int)len)) return;
                for (int i = 0; i < data.Length; i++) data[i] ^= mask[i & 3];
                if (op == 8) return;
                if (op == 9) { SendFrame(c, 10, data); continue; }
                if (op == 10) continue;
                if (op == 1 || op == 2) { msg.SetLength(0); msgOp = op; }
                msg.Write(data, 0, data.Length);
                if (msg.Length > 1024 * 1024) return;
                if (fin && msgOp == 1) { try { Inbound(c, Encoding.UTF8.GetString(msg.ToArray())); } catch (Exception ex) { c.Enqueue(JsonConvert.SerializeObject(new { type = "notice", kind = "warn", text = ex.Message })); } msg.SetLength(0); }
            }
        }

        // ══════════════ Nachrichten ══════════════

        static readonly HashSet<string> Allowed = new HashSet<string>
        {
            "ready", "cmd", "playlist.add", "playlist.move", "playlist.remove", "playlist.cue", "playlist.clear", "playlist.replan", "playlist.removePlayed", "playlist.stopAfter",
            "playlist.reset", "playlist.edit", "playlist.reanalyze", "playlist.fillInfo", "playlist.fillShow", "player.seek", "cart.toggle", "cart.volume", "cart.page", "cart.clear",
            "cart.move", "library.search", "music.query", "rotation.check", "listeners.state", "listeners.refresh", "notes.save", "preview.start", "preview.stop",
            "preview.pause", "stream.toggle", "wave", "cue.wave",
        };

        void Inbound(Client c, string json)
        {
            var m = JObject.Parse(json);
            var type = (string)m["type"] ?? "";
            if (!Allowed.Contains(type)) { c.Enqueue(JsonConvert.SerializeObject(new { type = "notice", kind = "warn", text = L.T("Das geht auf dem Tablet nicht. Bitte am Sende-PC einstellen.") })); return; }
            if (type == "ready")
            {
                c.Enqueue(Redact(Bridge.ToJObject(_bridge.FullMessage())).ToString(Formatting.None));
                c.Enqueue(Redact(Bridge.ToJObject(_bridge.SettingsMessage())).ToString(Formatting.None));
                return;
            }
            if (m["id"] != null && m["id"].Type == JTokenType.String) m["id"] = "t" + c.Id + ":" + (string)m["id"];
            // Notizen vom Tablet nicht ins Nichts schicken: Bridge speichert sie wie vom PC
            _bridge.Handle(m, null);
        }

        static readonly Regex Secret = new Regex("password|token|secret|lautfmkey|remotepin|apikey", RegexOptions.IgnoreCase);

        /// <summary>Geheimnisse (Kennwörter, Schlüssel, PIN, Kopplungen) nie an ein Tablet schicken.</summary>
        public static JObject Redact(JObject o)
        {
            foreach (var p in o.Descendants().OfType<JProperty>().Where(p => Secret.IsMatch(p.Name)).ToList()) p.Remove();
            return o;
        }

        void OnOutgoing(object msg)
        {
            if (!_hasClients) return;
            JObject j;
            try { j = Bridge.ToJObject(msg); } catch { return; }
            var type = (string)j["type"] ?? "";
            if (type == "fatal" || type == "activation" || type.StartsWith("update.") || type == "started") return;
            var id = j["id"]?.Type == JTokenType.String ? (string)j["id"] : null;
            List<Client> list; lock (_lock) list = _clients.ToList();
            if (id != null)
            {
                var m = Regex.Match(id, @"^t(\d+):(.*)$", RegexOptions.Singleline);
                if (!m.Success) return; // Antwort für die Oberfläche am PC
                var target = list.FirstOrDefault(x => x.Id == int.Parse(m.Groups[1].Value));
                if (target == null) return;
                j["id"] = m.Groups[2].Value;
                target.Enqueue(Redact(j).ToString(Formatting.None));
                return;
            }
            var text = Redact(j).ToString(Formatting.None);
            if (type == "tick") { foreach (var c in list) lock (c.Queue) c.LatestTick = text; return; }
            foreach (var c in list) c.Enqueue(text);
        }

        void FlushTicks()
        {
            List<Client> list; lock (_lock) list = _clients.ToList();
            foreach (var c in list) c.Wake.Set();
        }
    }
}
