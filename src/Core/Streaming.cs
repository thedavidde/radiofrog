using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;

namespace Radiofrog.Core
{
    /// <summary>Kodiert Stereo-Float (Engine-Rate) zu MP3/AAC – unter Windows über Media Foundation.</summary>
    public interface IEncoder : IDisposable
    {
        string ContentType { get; }
        /// <summary>Gibt die bis jetzt fertigen Bytes zurück (kann leer sein).</summary>
        byte[] Encode(float[] interleaved, int count);
    }

    public interface IEncoderFactory
    {
        /// <param name="format">"mp3" oder "aac"</param>
        IEncoder Create(string format, int sampleRate, int bitrateKbps);
    }

    /// <summary>Unkomprimiert (für Aufnahmen als WAV und für Tests).</summary>
    public sealed class PcmEncoder : IEncoder
    {
        byte[] _b = new byte[0];
        public string ContentType => "audio/L16";
        public byte[] Encode(float[] s, int count)
        {
            if (_b.Length != count * 2) _b = new byte[count * 2];
            for (int i = 0; i < count; i++)
            {
                var v = (int)Math.Round(Math.Max(-1f, Math.Min(1f, s[i])) * 32767);
                _b[i * 2] = (byte)v; _b[i * 2 + 1] = (byte)(v >> 8);
            }
            return _b;
        }
        public void Dispose() { }
    }

    public sealed class StreamConfig
    {
        public string Id = Guid.NewGuid().ToString("N").Substring(0, 8);
        public string Name = "Stream";
        public string Provider = "auto"; // auto | lautfm | generic
        public bool Enabled = true;
        public string Server = "icecast";     // icecast | shoutcast
        public string Host = "";
        public int Port = 8000;
        public string Mount = "/live";
        public string User = "source";
        public string Password = "";
        public string Format = "mp3";         // mp3 | aac
        public int Bitrate = 192;
        /// <summary>Abtastrate des Streams: 0 = wie das Audiogerät, 44100 = fest 44,1 kHz (wird umgerechnet).</summary>
        public int SampleRate;
        public string StationName = "Radiofrog";
        public string Genre = "";
        public string Url = "";
        public string Description = "";
        public bool Public;
        public bool SendMetadata = true;
        /// <summary>%a = Interpret, %t = Titel, %d = Anzeige („Interpret – Titel“).</summary>
        public string MetaTemplate = "%a - %t";
        /// <summary>Diese Arten werden NICHT als Titel gesendet (music | jingle | ad | news | voice | other).</summary>
        public List<string> MetaSkipTypes = new List<string> { "jingle", "ad" };
        /// <summary>Was bei übersprungenen Arten angezeigt wird: keep = letzter Titel bleibt stehen, station = Sendername, text = eigener Text.</summary>
        public string MetaOnSkip = "keep";
        public string MetaSkipText = "";
        public bool AutoReconnect = true;
        /// <summary>laut.fm (lautcast): Live-Puffer in Sekunden, 15 bis 90; 0 = Server-Standard (15 s). Geht als ?live_buffer= an den Mountpoint.</summary>
        public int LiveBuffer;
        /// <summary>laut.fm (lautcast): laufenden AutoDJ-Titel nicht abschneiden, erst danach auf Sendung (?wait_for_song_end=true).</summary>
        public bool WaitForSongEnd;
    }

    /// <summary>
    /// Sendet das Summensignal an einen Icecast- oder Shoutcast-Server (z. B. laut.fm-Live-Zugang).
    /// Eigener Thread mit Ringpuffer: ein langsamer Server bremst nie den Sendeausgang.
    /// </summary>
    public sealed class StreamClient : ISenderTap, IDisposable
    {
        public string SenderId => Config?.Id;
        /// <summary>Austauschbar, solange sich an der Verbindung nichts ändert (z. B. nur Titelanzeige-Einstellungen).</summary>
        public volatile StreamConfig Config;
        public string Status { get; private set; } = global::Radiofrog.Core.L.T("aus");
        public string Error { get; private set; }
        public long BytesSent { get; private set; }
        public DateTime? ConnectedSince { get; private set; }
        public bool Running => _ctl != null;
        /// <summary>Verbindungsfehler oder Abbruch (für Diagnosedaten): Fehlerart und Bericht nur aus festen Codes und Zahlen.</summary>
        public event Action<string, string> Failed;
        public string LastMeta { get; private set; }
        /// <summary>Pegel des Signals, das tatsächlich in den Encoder geht (für die Encoder-Anzeige).</summary>
        public readonly Meter Meter = new Meter();
        /// <summary>Puffer-Füllstand in Sekunden (wächst, wenn der Server nicht schnell genug abnimmt).</summary>
        public double BufferSeconds => _ring.Count / 2.0 / _rate;
        public long DroppedSamples => _ring.Dropped;

        readonly IEncoderFactory _encoders;
        readonly int _rate;
        /// <summary>Rate, mit der tatsächlich gesendet wird.</summary>
        public int StreamRate => Config.SampleRate == 44100 ? 44100 : _rate;
        readonly FloatRing _ring;
        /// <summary>
        /// Je Start ein eigenes Steuerobjekt: ein alter Sende-Thread, der nach Stop() noch in einem
        /// blockierenden Write hängt, kann so nie den neuen Lauf beeinflussen (vorher: zwei Verbindungen gleichzeitig).
        /// </summary>
        sealed class RunCtl { public volatile bool Stop; public volatile TcpClient Tcp; public Thread Thread; }
        volatile RunCtl _ctl;
        static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };

        public StreamClient(StreamConfig cfg, IEncoderFactory enc, int rate)
        {
            Config = cfg; _encoders = enc; _rate = rate;
            _ring = new FloatRing(rate * 2 * 10);
        }

        public void Write(float[] buf, int count) { if (_ctl != null) _ring.Write(buf, 0, count); }

        public void Start()
        {
            if (_ctl != null) return;
            Error = null;
            var c = new RunCtl();
            c.Thread = new Thread(() => Run(c)) { IsBackground = true, Name = "Radiofrog-Stream " + Config.Name };
            try { c.Thread.SetApartmentState(ApartmentState.MTA); } catch { } // Media-Foundation-Encoder
            _ctl = c;
            c.Thread.Start();
        }

        public void Stop()
        {
            var c = _ctl;
            if (c == null) return;
            c.Stop = true;
            try { c.Tcp?.Close(); } catch { } // löst ein hängendes Write sofort
            c.Thread.Join(3000);
            _ctl = null;
            Status = global::Radiofrog.Core.L.T("aus"); ConnectedSince = null;
        }

        void SetStatus(RunCtl c, string s) { if (_ctl == c) Status = s; }

        public void Dispose() => Stop();

        void Run(RunCtl c)
        {
            int attempt = 0;
            while (!c.Stop)
            {
                TcpClient tcp = null;
                IEncoder enc = null;
                try
                {
                    SetStatus(c, "verbinde");
                    int outRate = StreamRate;
                    enc = _encoders.Create(Config.Format, outRate, Config.Bitrate);
                    var conv = outRate != _rate ? new StreamConverter(_rate, 2, outRate) : null;
                    tcp = new TcpClient { NoDelay = true, SendTimeout = 15000, ReceiveTimeout = 15000 };
                    c.Tcp = tcp;
                    var conn = tcp.ConnectAsync(Config.Host.Trim(), Config.Server == "shoutcast" ? Config.Port + 1 : Config.Port);
                    if (!conn.Wait(10000)) throw new IOException(global::Radiofrog.Core.L.T("Server antwortet nicht (Zeitüberschreitung)"));
                    if (conn.IsFaulted) throw conn.Exception.GetBaseException();
                    var net = tcp.GetStream();
                    if (Config.Server == "shoutcast") HandshakeShoutcast(net, enc.ContentType);
                    else HandshakeIcecast(net, enc.ContentType);

                    if (c.Stop) break;
                    SetStatus(c, "online"); Error = null; ConnectedSince = DateTime.Now; attempt = 0;
                    _ring.Clear();
                    if (LastMeta != null) _ = SendMetaAsync(LastMeta);
                    var buf = new float[_rate / 5 * 2];
                    while (!c.Stop)
                    {
                        int n = _ring.Read(buf, 0, buf.Length, _rate / 20 * 2, 500);
                        if (n == 0) continue;
                        Meter.Feed(buf, 0, n);
                        byte[] bytes;
                        if (conv == null) bytes = enc.Encode(buf, n);
                        else { var o = conv.Convert(buf, n / 2, out int m); bytes = enc.Encode(o, m); }
                        if (bytes.Length > 0) { net.Write(bytes, 0, bytes.Length); BytesSent += bytes.Length; }
                    }
                }
                catch (Exception ex)
                {
                    if (!c.Stop)
                    {
                        Error = Explain(ex);
                        try { Failed?.Invoke(Category(ex), Report(ex, attempt)); } catch { }
                    }
                }
                finally
                {
                    try { tcp?.Close(); } catch { }
                    try { enc?.Dispose(); } catch { }
                    if (_ctl == c) ConnectedSince = null;
                }
                if (c.Stop || !Config.AutoReconnect) break;
                // Neuer Versuch: 3 s, 6 s, 12 s … max. 30 s; sperrt der Server wegen zu vieler Versuche (429): 2 Minuten
                int wait = Error != null && Error.Contains("429") ? 120 : Math.Min(30, 3 << Math.Min(attempt++, 4));
                for (int i = wait; i > 0 && !c.Stop; i--) { SetStatus(c, "neuer Versuch in " + i + " s"); Thread.Sleep(1000); }
            }
            SetStatus(c, global::Radiofrog.Core.L.T("aus"));
            // ohne automatisches Neuverbinden endet der Lauf von selbst – dann gilt der Stream als aus
            if (!c.Stop && _ctl == c) _ctl = null;
        }

        /// <summary>Fehlerart als fester Code – bewusst ohne freien Text (Serverantwort/Systemmeldung könnten Namen oder Adressen enthalten).</summary>
        public static string Category(Exception ex)
        {
            var root = ex.GetBaseException();
            if (root is SocketException se) return "socket=" + se.SocketErrorCode;
            var m = System.Text.RegularExpressions.Regex.Match(ex.Message ?? "", @"lehnt ab: (?:HTTP/\d\.\d|ICY) (\d{3})\b");
            if (m.Success) return "server-status=" + m.Groups[1].Value;
            if ((ex.Message ?? "").StartsWith("Shoutcast lehnt ab", StringComparison.Ordinal)) return "shoutcast-abgelehnt";
            return "art=" + root.GetType().Name;
        }

        string Report(Exception ex, int attempt)
        {
            var root = ex.GetBaseException();
            var since = ConnectedSince;
            return "Stream-Fehler: " + Category(ex)
                + "; art=" + ex.GetType().Name + "/" + root.GetType().Name
                + "; verbunden=" + (since == null ? "nein" : (int)(DateTime.Now - since.Value).TotalSeconds + " s")
                + "; versuch=" + attempt
                + "; server=" + Config.Server + (Config.Host.Trim().EndsWith(".laut.fm", StringComparison.OrdinalIgnoreCase) ? " (laut.fm)" : "")
                + "; format=" + Config.Format + " " + Config.Bitrate + " kbit/s " + StreamRate + " Hz (Audiogerät " + _rate + " Hz)"
                + "; livepuffer=" + Config.LiveBuffer
                + "; sendepuffer=" + BufferSeconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " s"
                + "; verworfen=" + DroppedSamples;
        }

        void HandshakeIcecast(NetworkStream net, string contentType)
        {
            var mount = MountPath(Config.Mount);
            var auth = Convert.ToBase64String(Encoding.UTF8.GetBytes((string.IsNullOrEmpty(Config.User) ? "source" : Config.User) + ":" + Config.Password));
            var sb = new StringBuilder()
                .Append("SOURCE ").Append(mount).Append(SourceQuery(Config)).Append(" HTTP/1.0\r\n")
                .Append("Authorization: Basic ").Append(auth).Append("\r\n")
                .Append("User-Agent: Radiofrog/1.9\r\n")
                .Append("Content-Type: ").Append(contentType).Append("\r\n")
                .Append("ice-name: ").Append(Ascii(Config.StationName)).Append("\r\n")
                .Append("ice-public: ").Append(Config.Public ? "1" : "0").Append("\r\n")
                .Append("ice-audio-info: ice-bitrate=").Append(Config.Bitrate).Append(";ice-channels=2;ice-samplerate=").Append(StreamRate).Append("\r\n");
            if (!string.IsNullOrEmpty(Config.Genre)) sb.Append("ice-genre: ").Append(Ascii(Config.Genre)).Append("\r\n");
            if (!string.IsNullOrEmpty(Config.Url)) sb.Append("ice-url: ").Append(Ascii(Config.Url)).Append("\r\n");
            if (!string.IsNullOrEmpty(Config.Description)) sb.Append("ice-description: ").Append(Ascii(Config.Description)).Append("\r\n");
            sb.Append("\r\n");
            var hb = Encoding.ASCII.GetBytes(sb.ToString());
            net.Write(hb, 0, hb.Length);
            var first = ReadLine(net);
            var parts = first.Split(' ');
            if (parts.Length < 2 || parts[1] != "200")
                throw new IOException("Server lehnt ab: " + (first.Length > 0 ? first : global::Radiofrog.Core.L.T("keine Antwort"))
                    + (first.Contains("401") || first.Contains("403") ? global::Radiofrog.Core.L.T(" – Benutzer/Passwort falsch oder Mountpoint gesperrt") : "")
                    + (first.Contains("409") ? global::Radiofrog.Core.L.T(" – Mountpoint ist schon belegt (jemand anderes sendet gerade)") : "")
                    + (first.Contains("429") ? global::Radiofrog.Core.L.T(" – zu viele Verbindungsversuche, der Server sperrt kurz. Ein paar Minuten warten") : "")
                    + ((first.Contains("500") || first.Contains("404")) ? MountHint() : ""));
            // restliche Kopfzeilen überspringen
            while (ReadLine(net).Length > 0) { }
        }

        void HandshakeShoutcast(NetworkStream net, string contentType)
        {
            var pw = Encoding.UTF8.GetBytes((Config.Password ?? "").Replace("\r", "").Replace("\n", "") + "\r\n");
            net.Write(pw, 0, pw.Length);
            var resp = ReadLine(net);
            if (!resp.StartsWith("OK")) throw new IOException("Shoutcast lehnt ab: " + (resp.Length > 0 ? resp : global::Radiofrog.Core.L.T("keine Antwort")) + global::Radiofrog.Core.L.T(" – Passwort prüfen"));
            var sb = new StringBuilder()
                .Append("content-type:").Append(contentType).Append("\r\n")
                .Append("icy-name:").Append(Ascii(Config.StationName)).Append("\r\n")
                .Append("icy-genre:").Append(Ascii(Config.Genre)).Append("\r\n")
                .Append("icy-url:").Append(Ascii(Config.Url)).Append("\r\n")
                .Append("icy-pub:").Append(Config.Public ? "1" : "0").Append("\r\n")
                .Append("icy-br:").Append(Config.Bitrate).Append("\r\n\r\n");
            var hb = Encoding.ASCII.GetBytes(sb.ToString());
            net.Write(hb, 0, hb.Length);
        }

        /// <summary>Bei laut.fm ist der Mountpoint der Stationsname (Subdomain der Server-Adresse).</summary>
        public static string LautfmMount(string host)
        {
            var m = System.Text.RegularExpressions.Regex.Match((host ?? "").Trim(), @"^([a-z0-9_-]+)\.stream\.laut\.fm$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return m.Success ? "/" + m.Groups[1].Value.ToLowerInvariant() : null;
        }

        string MountHint()
        {
            var want = LautfmMount(Config.Host);
            return want != null && !string.Equals(MountPath(Config.Mount), want, StringComparison.OrdinalIgnoreCase)
                ? global::Radiofrog.Core.L.F(" – Mountpoint falsch: bei laut.fm muss dort „{0}“ stehen (Stationsname)",want)
                : global::Radiofrog.Core.L.T(" – Mountpoint prüfen");
        }

        /// <summary>Query-String für den Encoder-Mountpoint bei laut.fm (live_buffer 15–90 s, wait_for_song_end); leer, wenn nichts eingestellt ist.</summary>
        public static string SourceQuery(StreamConfig c)
        {
            if (c == null || !string.Equals(c.Server, "icecast", StringComparison.OrdinalIgnoreCase)) return "";
            var parts = new List<string>();
            if (c.WaitForSongEnd) parts.Add("wait_for_song_end=true");
            if (c.LiveBuffer > 0) parts.Add("live_buffer=" + Math.Max(15, Math.Min(90, c.LiveBuffer)));
            return parts.Count == 0 ? "" : "?" + string.Join("&", parts);
        }

        /// <summary>Mountpoint ohne Leer-/Steuerzeichen (sonst ließe sich die Anfragezeile manipulieren).</summary>
        public static string MountPath(string m)
        {
            var sb = new StringBuilder("/");
            foreach (var ch in (m ?? "").Trim().TrimStart('/')) if (ch > 32 && ch < 127) sb.Append(ch);
            return sb.ToString();
        }

        static string ReadLine(Stream s)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < 4096; i++)
            {
                int b = s.ReadByte();
                if (b < 0) break;
                if (b == '\n') break;
                if (b != '\r') sb.Append((char)b);
            }
            return sb.ToString();
        }

        /// <summary>HTTP-Kopfzeilen nur ASCII (Umlaute würden manche Server abbrechen lassen).</summary>
        public static string Ascii(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("ä", "ae").Replace("ö", "oe").Replace("ü", "ue").Replace("Ä", "Ae").Replace("Ö", "Oe").Replace("Ü", "Ue").Replace("ß", "ss").Replace("–", "-");
            var sb = new StringBuilder();
            foreach (var c in s) sb.Append(c >= 32 && c < 127 ? c : '?');
            return sb.ToString();
        }

        static string Explain(Exception ex)
        {
            ex = ex is AggregateException a ? a.GetBaseException() : ex;
            if (ex is SocketException se)
            {
                switch (se.SocketErrorCode)
                {
                    case SocketError.HostNotFound: return global::Radiofrog.Core.L.T("Server-Adresse nicht gefunden – Schreibweise prüfen");
                    case SocketError.ConnectionRefused: return global::Radiofrog.Core.L.T("Verbindung abgelehnt – Port prüfen");
                    case SocketError.TimedOut: return global::Radiofrog.Core.L.T("Server antwortet nicht");
                }
            }
            if (ex is IOException && ex.InnerException is SocketException) return "Verbindung abgebrochen";
            return ex.Message;
        }

        /// <summary>Alles, was eine neue Verbindung erfordert.</summary>
        public static string ConnectionKey(StreamConfig c) => string.Join("\u0001", c.Server, c.Host, c.Port, c.Mount, c.User, c.Password, c.Format, c.Bitrate, c.SampleRate, c.StationName, c.Genre, c.Url, c.Description, c.Public, c.LiveBuffer, c.WaitForSongEnd);

        public string FormatMeta(TrackInfo t)
        {
            if (t == null) return Config.StationName;
            return (Config.MetaTemplate ?? "%a - %t")
                .Replace("%a", t.Artist ?? "").Replace("%t", t.Title ?? t.FileName).Replace("%d", t.Display)
                .Trim(' ', '-', '–');
        }

        /// <summary>Titelanzeige im Stream aktualisieren (Icecast /admin/metadata bzw. Shoutcast admin.cgi).</summary>
        /// <summary>Gibt true zurück, wenn sich die Titelanzeige tatsächlich geändert hat (wichtig für vorgemerkte Werbung).</summary>
        public bool UpdateMeta(TrackInfo t)
        {
            var text = MetaFor(t);
            if (text == null || text == LastMeta) return false;
            LastMeta = text; _lastReal = text;
            if (Status == "online") _ = SendMetaAsync(LastMeta);
            return true;
        }

        /// <summary>
        /// laut.fm-Werbeschnittstelle (lautcast): POST /admin/adbreak/&lt;station&gt; – sofort, oder mit
        /// on_metadata_change=true vorgemerkt für den nächsten Titelwechsel (gilt bis 30 Minuten).
        /// Anmeldung mit den Live-Zugangsdaten des Streams. Rückgabe: null = ok, sonst Fehlertext.
        /// </summary>
        public async Task<string> AdBreakAsync(bool onMetadataChange)
        {
            var station = MountPath(Config.Mount).TrimStart('/');
            var host = (Config.Host ?? "").Trim();
            if (station.Length == 0 || host.Length == 0) return "Stream ohne Server/Mountpoint";
            // laut.fm: Schnittstelle auf Port 80 der Stations-Subdomain, sonst gleicher Port wie der Stream
            var authority = host.EndsWith(".laut.fm", StringComparison.OrdinalIgnoreCase) ? host : host + ":" + Config.Port;
            var url = $"http://{authority}/admin/adbreak/{Uri.EscapeDataString(station)}" + (onMetadataChange ? "?on_metadata_change=true" : "");
            try
            {
                var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new ByteArrayContent(new byte[0]) };
                req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Basic",
                    Convert.ToBase64String(Encoding.UTF8.GetBytes((string.IsNullOrEmpty(Config.User) ? "source" : Config.User) + ":" + Config.Password)));
                req.Headers.UserAgent.ParseAdd("Radiofrog/1.9");
                using (var r = await Http.SendAsync(req).ConfigureAwait(false))
                    return r.IsSuccessStatusCode ? null : "HTTP " + (int)r.StatusCode + ((int)r.StatusCode == 401 || (int)r.StatusCode == 403 ? " (Zugangsdaten)" : "");
            }
            catch (Exception ex) { return Explain(ex); }
        }

        string _lastReal;

        /// <summary>Text unverändert senden (z. B. „START_AD_BREAK“) – ohne Filter, auch wenn Titelanzeige aus ist.</summary>
        public void SendRawMeta(string text)
        {
            LastMeta = text;
            if (Status == "online") _ = SendMetaAsync(text);
        }

        /// <summary>Nach einem Werbe-Trigger wieder den aktuellen Titel (bzw. den zuletzt echten) zeigen.</summary>
        public void RestoreMeta(TrackInfo current)
        {
            var text = (current != null ? MetaFor(current) : null) ?? _lastReal ?? (Config.SendMetadata ? Config.StationName : null);
            if (string.IsNullOrEmpty(text)) return;
            LastMeta = text; _lastReal = text;
            if (Status == "online") _ = SendMetaAsync(text);
        }

        /// <summary>Text für die Titelanzeige – oder null, wenn nichts gesendet werden soll (Art ausgeschlossen, „stehen lassen“).</summary>
        public string MetaFor(TrackInfo t)
        {
            if (!Config.SendMetadata) return null;
            if (t != null && Config.MetaSkipTypes != null && Config.MetaSkipTypes.Contains(t.Type ?? "music"))
            {
                switch (Config.MetaOnSkip)
                {
                    case "station": return string.IsNullOrWhiteSpace(Config.StationName) ? null : Config.StationName;
                    case "text": return string.IsNullOrWhiteSpace(Config.MetaSkipText) ? null : Config.MetaSkipText;
                    default: return null;
                }
            }
            var s = FormatMeta(t);
            return string.IsNullOrWhiteSpace(s) ? null : s;
        }

        async Task SendMetaAsync(string text)
        {
            try
            {
                string url;
                var req = new HttpRequestMessage();
                var host = Config.Host.Trim();
                if (Config.Server == "shoutcast")
                {
                    url = $"http://{host}:{Config.Port}/admin.cgi?pass={Uri.EscapeDataString(Config.Password)}&mode=updinfo&song={Uri.EscapeDataString(text)}";
                    req.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Radiofrog)");
                }
                else
                {
                    var mount = MountPath(Config.Mount);
                    url = $"http://{host}:{Config.Port}/admin/metadata?mount={Uri.EscapeDataString(mount)}&mode=updinfo&charset=UTF-8&song={Uri.EscapeDataString(text)}";
                    req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Basic",
                        Convert.ToBase64String(Encoding.UTF8.GetBytes((string.IsNullOrEmpty(Config.User) ? "source" : Config.User) + ":" + Config.Password)));
                    req.Headers.UserAgent.ParseAdd("Radiofrog/1.9");
                }
                req.RequestUri = new Uri(url);
                using (var r = await Http.SendAsync(req).ConfigureAwait(false))
                    if (!r.IsSuccessStatusCode) Error = "Titelanzeige abgelehnt: HTTP " + (int)r.StatusCode;
            }
            catch (Exception ex) { Error = "Titelanzeige: " + ex.Message; }
        }
    }

    public sealed class RecorderConfig
    {
        public string Folder = "";
        public string Format = "mp3";     // mp3 | wav
        public int Bitrate = 256;
        /// <summary>Neue Datei zur vollen Stunde (praktisch für Mitschnitte/Archiv).</summary>
        public bool SplitHourly;
        /// <summary>Neben der Aufnahme eine Cue-Datei (.cue) mit den genauen Startzeiten der Titel anlegen.</summary>
        public bool Cue;
    }

    /// <summary>Mitschnitt des Sendesignals in eine Datei.</summary>
    public sealed class Recorder : IAudioTap
    {
        readonly IEncoderFactory _encoders;
        readonly int _rate;
        readonly FloatRing _ring;
        sealed class RunCtl { public volatile bool Stop; public Thread Thread; }
        volatile RunCtl _ctl;
        public RecorderConfig Config = new RecorderConfig();
        public string File { get; private set; }
        public DateTime? Since { get; private set; }
        public string Error { get; private set; }
        public bool Running => _ctl != null;

        public Recorder(IEncoderFactory enc, int rate) { _encoders = enc; _rate = rate; _ring = new FloatRing(rate * 2 * 10); }

        long _received, _base;
        readonly List<Tuple<double, TrackInfo>> _cue = new List<Tuple<double, TrackInfo>>();
        TrackInfo _last;
        readonly object _cueLock = new object();

        public void Write(float[] buf, int count) { if (_ctl != null) { _ring.Write(buf, 0, count); System.Threading.Interlocked.Add(ref _received, count); } }

        /// <summary>Ein Titel geht auf Sendung: Startzeit in die Cue-Datei der laufenden Aufnahme eintragen.</summary>
        public void Mark(TrackInfo t)
        {
            if (t == null) return;
            lock (_cueLock)
            {
                _last = t;
                if (!Config.Cue || _ctl == null || File == null) return;
                _cue.Add(Tuple.Create(Math.Max(0, (System.Threading.Interlocked.Read(ref _received) - _base) / (2.0 * _rate)), t));
                WriteCue();
            }
        }

        void WriteCue()
        {
            try { System.IO.File.WriteAllText(Path.ChangeExtension(File, ".cue"), CueSheet(File, Config.Format, _cue.Select(x => Tuple.Create(x.Item1, x.Item2.Artist, x.Item2.Title ?? x.Item2.FileName)).ToList()), new System.Text.UTF8Encoding(true)); }
            catch (Exception ex) { Error = "Cue-Datei: " + ex.Message; }
        }

        /// <summary>Standard-Cue-Sheet (FILE/TRACK/INDEX 01 mm:ss:ff, 75 Bilder pro Sekunde), von Winamp, foobar2000, VLC & Co. lesbar.</summary>
        public static string CueSheet(string audioFile, string format, List<Tuple<double, string, string>> tracks)
        {
            Func<string, string> q = x => "\"" + (x ?? "").Replace("\"", "'").Replace("\r", " ").Replace("\n", " ").Trim() + "\"";
            var sb = new System.Text.StringBuilder();
            sb.Append("REM GENERATOR Radiofrog\r\n");
            sb.Append("TITLE " + q(Path.GetFileNameWithoutExtension(audioFile)) + "\r\n");
            sb.Append("FILE " + q(Path.GetFileName(audioFile)) + " " + (format == "wav" ? "WAVE" : format == "mp3" ? "MP3" : "BINARY") + "\r\n");
            for (int i = 0; i < tracks.Count; i++)
            {
                var sec = tracks[i].Item1; int total = (int)Math.Floor(sec); int frames = (int)Math.Round((sec - total) * 75); if (frames > 74) frames = 74;
                sb.Append("  TRACK " + (i + 1).ToString("00") + " AUDIO\r\n");
                sb.Append("    TITLE " + q(tracks[i].Item3) + "\r\n");
                if (!string.IsNullOrWhiteSpace(tracks[i].Item2)) sb.Append("    PERFORMER " + q(tracks[i].Item2) + "\r\n");
                sb.Append("    INDEX 01 " + (total / 60).ToString("00") + ":" + (total % 60).ToString("00") + ":" + frames.ToString("00") + "\r\n");
            }
            return sb.ToString();
        }

        public void Start()
        {
            if (_ctl != null) return;
            Error = null; _ring.Clear();
            var c = new RunCtl();
            c.Thread = new Thread(() => Run(c)) { IsBackground = true, Name = global::Radiofrog.Core.L.T("Radiofrog-Aufnahme") };
            try { c.Thread.SetApartmentState(ApartmentState.MTA); } catch { }
            _ctl = c;
            c.Thread.Start();
        }

        public void Stop()
        {
            var c = _ctl;
            if (c == null) return;
            c.Stop = true;
            c.Thread.Join(5000);
            _ctl = null; Since = null;
        }

        string NewPath(DateTime now)
        {
            var dir = string.IsNullOrWhiteSpace(Config.Folder)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "Radiofrog Aufnahmen")
                : Config.Folder;
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "Radiofrog " + now.ToString("yyyy-MM-dd HH-mm-ss") + (Config.Format == "wav" ? ".wav" : "." + (Config.Format == "aac" ? "aac" : "mp3")));
        }

        void Run(RunCtl c)
        {
            Stream fs = null; IEncoder enc = null; WaveFileWriter wav = null;
            try
            {
                var buf = new float[_rate / 5 * 2];
                int hour = -1;
                while (!c.Stop)
                {
                    var now = DateTime.Now;
                    if (fs == null && wav == null || (Config.SplitHourly && now.Hour != hour && now.Minute == 0))
                    {
                        wav?.Dispose(); fs?.Dispose(); enc?.Dispose(); wav = null; fs = null; enc = null;
                        File = NewPath(now); hour = now.Hour; Since ??= now;
                        lock (_cueLock)
                        {
                            _cue.Clear(); _base = System.Threading.Interlocked.Read(ref _received);
                            // der gerade laufende Titel gehört an den Anfang der Datei
                            if (Config.Cue && _last != null) { _cue.Add(Tuple.Create(0.0, _last)); WriteCue(); }
                        }
                        if (Config.Format == "wav") wav = new WaveFileWriter(File, new WaveFormat(_rate, 16, 2));
                        else { enc = _encoders.Create(Config.Format, _rate, Config.Bitrate); fs = new FileStream(File, FileMode.Create, FileAccess.Write, FileShare.Read); }
                    }
                    int n = _ring.Read(buf, 0, buf.Length, _rate / 10 * 2, 500);
                    if (n == 0) continue;
                    if (wav != null) wav.WriteSamples(buf, 0, n);
                    else { var b = enc.Encode(buf, n); fs.Write(b, 0, b.Length); }
                }
            }
            catch (Exception ex) { Error = ex.Message; }
            finally
            {
                try { wav?.Dispose(); } catch { }
                try { fs?.Dispose(); } catch { }
                try { enc?.Dispose(); } catch { }
                // nach einem Fehler gilt die Aufnahme als beendet (nur der eigene Lauf)
                if (_ctl == c && !c.Stop) { _ctl = null; Since = null; }
            }
        }
    }
}
