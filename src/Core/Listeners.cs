using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Xml.Linq;

namespace Radiofrog.Core
{
    /// <summary>Zugang zum Icecast-Server für die Hörerstatistik (Admin-Schnittstelle /admin/stats.xml).</summary>
    public sealed class ListenerConfig
    {
        /// <summary>Quelle der Zahlen: „icecast“ (eigener Icecast-Server mit Admin-Zugang) oder „lautfm“ (öffentliche laut.fm-Schnittstelle, ohne Kennwort).</summary>
        public string Source = "icecast";
        /// <summary>laut.fm-Stationsname (leer = der Name aus den laut.fm-Einstellungen).</summary>
        public string Station = "";
        /// <summary>Hörerzahl alle <see cref="IntervalSec"/> Sekunden abfragen und Änderungen ansagen.</summary>
        public bool Watch;
        public string Host = "";
        public int Port = 8000;
        public bool Https;
        public string AdminUser = "admin";
        public string AdminPassword = "";
        /// <summary>Mountpoint, dessen Hörer gezählt werden („/live“). Leer = alle Mountpoints zusammen.</summary>
        public string Mount = "/live";
        public int IntervalSec = 30;
        /// <summary>Beim Überwachen sagen: neue Hörer, gegangene Hörer.</summary>
        public bool AnnounceChanges = true;
        [Newtonsoft.Json.JsonIgnore] public bool Configured => Source == "lautfm" ? !string.IsNullOrWhiteSpace(Station) : !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrEmpty(AdminPassword);
    }

    public sealed class MountStat { public string Mount = "", Title = "", Name = ""; public int Listeners, Peak; }

    public sealed class ListenerSnapshot
    {
        public DateTime At = DateTime.Now;
        /// <summary>Hörer des gewählten Mountpoints (oder alle, wenn keiner gewählt ist).</summary>
        public int Listeners;
        public int Peak;
        public int TotalAll;
        public List<MountStat> Mounts = new List<MountStat>();
        public string Error;
        public bool MountFound = true;
    }

    public sealed class ListenerEvent { public DateTime At; public int Listeners, Delta; public string Text = ""; }

    public static class IcecastStats
    {
        /// <summary>Abfrage ersetzbar (Tests): URL, Benutzer, Kennwort → XML-Text.</summary>
        public static Func<string, string, string, string> Fetch = HttpFetch;

        static string HttpFetch(string url, string user, string pass)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Timeout = 8000; req.ReadWriteTimeout = 8000; req.UserAgent = "Radiofrog";
            req.Headers["Authorization"] = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(user + ":" + pass));
            try
            {
                using (var res = (HttpWebResponse)req.GetResponse())
                using (var s = res.GetResponseStream())
                using (var r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd();
            }
            catch (WebException ex) when (ex.Response is HttpWebResponse hr)
            {
                if (hr.StatusCode == HttpStatusCode.Unauthorized) throw new IOException(global::Radiofrog.Core.L.T("Benutzername oder Kennwort des Icecast-Admins stimmt nicht."));
                throw new IOException(global::Radiofrog.Core.L.F("Der Server antwortet mit Fehler {0}.", (int)hr.StatusCode));
            }
            catch (WebException ex)
            {
                throw new IOException(global::Radiofrog.Core.L.T("Der Icecast-Server ist nicht erreichbar: ") + ex.Message);
            }
        }

        static int Int(XElement e, string name) { var v = e?.Element(name)?.Value; return int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0; }

        public static ListenerSnapshot Parse(string xml, string mount)
        {
            var snap = new ListenerSnapshot();
            XDocument doc;
            try { doc = XDocument.Parse(xml); } catch { throw new IOException(global::Radiofrog.Core.L.T("Die Antwort des Servers ist kein Icecast-Statistikdokument.")); }
            var root = doc.Root;
            if (root == null || root.Name.LocalName != "icestats") throw new IOException(global::Radiofrog.Core.L.T("Die Antwort des Servers ist kein Icecast-Statistikdokument."));
            foreach (var s in root.Elements("source"))
                snap.Mounts.Add(new MountStat { Mount = (string)s.Attribute("mount") ?? "", Listeners = Int(s, "listeners"), Peak = Int(s, "listener_peak"), Title = (string)s.Element("title") ?? "", Name = (string)s.Element("server_name") ?? "" });
            snap.TotalAll = snap.Mounts.Count > 0 ? snap.Mounts.Sum(m => m.Listeners) : Int(root, "clients");
            if (string.IsNullOrWhiteSpace(mount)) { snap.Listeners = snap.TotalAll; snap.Peak = snap.Mounts.Sum(m => m.Peak); }
            else
            {
                var m = snap.Mounts.FirstOrDefault(x => string.Equals(x.Mount.TrimEnd('/'), mount.Trim().TrimEnd('/'), StringComparison.OrdinalIgnoreCase));
                if (m == null) { snap.MountFound = false; snap.Listeners = 0; }
                else { snap.Listeners = m.Listeners; snap.Peak = m.Peak; }
            }
            return snap;
        }

        /// <summary>Abfrage ohne Anmeldung (laut.fm), ersetzbar für Tests.</summary>
        public static Func<string, string> FetchPublic = url =>
        {
            var req = (HttpWebRequest)WebRequest.Create(url); req.Timeout = 8000; req.ReadWriteTimeout = 8000; req.UserAgent = "Radiofrog";
            try
            {
                using (var res = (HttpWebResponse)req.GetResponse()) using (var st = res.GetResponseStream()) using (var r = new StreamReader(st, Encoding.UTF8)) return r.ReadToEnd();
            }
            catch (WebException ex) when (ex.Response is HttpWebResponse hr) { throw new IOException(global::Radiofrog.Core.L.F("laut.fm antwortet mit Fehler {0}. Stimmt der Stationsname?", (int)hr.StatusCode)); }
            catch (WebException ex) { throw new IOException(global::Radiofrog.Core.L.T("laut.fm ist nicht erreichbar: ") + ex.Message); }
        };

        public static ListenerSnapshot QueryLautfm(string station)
        {
            station = (station ?? "").Trim().ToLowerInvariant();
            if (!System.Text.RegularExpressions.Regex.IsMatch(station, "^[a-z0-9._-]{1,60}$")) throw new IOException(global::Radiofrog.Core.L.T("Bitte unter Einstellungen → Hörerstatistik den laut.fm-Stationsnamen eintragen (z. B. meinradio)."));
            var body = FetchPublic("https://api.laut.fm/station/" + station + "/listeners").Trim();
            if (!int.TryParse(body, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) || n < 0) throw new IOException(global::Radiofrog.Core.L.T("laut.fm hat keine Hörerzahl geliefert."));
            var snap = new ListenerSnapshot { Listeners = n, TotalAll = n };
            snap.Mounts.Add(new MountStat { Mount = station, Listeners = n, Name = "laut.fm" });
            return snap;
        }

        public static ListenerSnapshot Query(ListenerConfig c)
        {
            if (c.Source == "lautfm") return QueryLautfm(c.Station);
            if (!c.Configured) throw new IOException(global::Radiofrog.Core.L.T("Bitte unter Einstellungen → Hörerstatistik Server, Port und Admin-Kennwort eintragen."));
            if (c.Port < 1 || c.Port > 65535) throw new IOException(global::Radiofrog.Core.L.T("Ungültiger Port."));
            var host = c.Host.Trim().Replace("http://", "").Replace("https://", "").TrimEnd('/');
            var url = (c.Https ? "https://" : "http://") + host + ":" + c.Port.ToString(CultureInfo.InvariantCulture) + "/admin/stats.xml";
            return Parse(Fetch(url, c.AdminUser, c.AdminPassword), c.Mount);
        }
    }

    /// <summary>Fragt die Hörerzahl regelmäßig ab und sagt Änderungen an (neue Hörer, gegangene Hörer).</summary>
    public sealed class ListenerMonitor : IDisposable
    {
        readonly Engine _e; Thread _t; volatile bool _stop; readonly AutoResetEvent _wake = new AutoResetEvent(false);
        readonly object _lock = new object();
        public ListenerSnapshot Last { get; private set; }
        public readonly List<ListenerEvent> History = new List<ListenerEvent>();
        public event Action Updated;
        int? _prev; string _lastError;

        public ListenerMonitor(Engine e) { _e = e; }

        public bool Running => _t != null;

        public void Start()
        {
            if (_t != null) return;
            _stop = false;
            _t = new Thread(Run) { IsBackground = true, Name = "Radiofrog-Hoerer" };
            _t.Start();
        }

        public void Stop() { var t = _t; if (t == null) return; _stop = true; _wake.Set(); t.Join(3000); _t = null; }

        public void Dispose() => Stop();

        void Run()
        {
            while (!_stop)
            {
                Poll(announceFirst: _prev == null, quietUnlessChanged: true);
                int sec; lock (_e.Sync) sec = Math.Max(10, Math.Min(600, _e.Settings.Listeners.IntervalSec));
                _wake.WaitOne(sec * 1000);
            }
        }

        /// <summary>Eine Abfrage. Mit <paramref name="announce"/> wird die Zahl immer angesagt (Taste „Hörer vorlesen“).</summary>
        public ListenerSnapshot Poll(bool announceFirst = false, bool quietUnlessChanged = false, bool announce = false)
        {
            ListenerConfig c; lock (_e.Sync) { c = Clone(_e.Settings.Listeners); if (c.Source == "lautfm" && string.IsNullOrWhiteSpace(c.Station)) c.Station = _e.Settings.LautfmStation ?? ""; }
            ListenerSnapshot s;
            try { s = IcecastStats.Query(c); }
            catch (Exception ex)
            {
                s = new ListenerSnapshot { Error = ex.Message };
                lock (_lock) Last = s;
                if (announce || _lastError != ex.Message) _e.Say("warn", global::Radiofrog.Core.L.T("Hörerstatistik: ") + ex.Message);
                _lastError = ex.Message; Updated?.Invoke(); return s;
            }
            if (_lastError != null && !announce) _e.Say("info", global::Radiofrog.Core.L.T("Hörerstatistik: Der Server ist wieder erreichbar."));
            _lastError = null;
            int n = s.Listeners; string text = null;
            if (!s.MountFound) text = global::Radiofrog.Core.L.F("Der Mountpoint {0} ist nicht aktiv – es sendet gerade niemand dorthin.", c.Mount);
            else if (announce || (announceFirst && _prev == null)) text = Describe(s);
            else if (_prev.HasValue && n != _prev.Value && c.AnnounceChanges)
            {
                int d = n - _prev.Value;
                text = d > 0 ? global::Radiofrog.Core.L.F("{0} neue(r) Hörer, jetzt {1}.", d, n) : global::Radiofrog.Core.L.F("{0} Hörer gegangen, jetzt {1}.", -d, n);
            }
            if (_prev.HasValue && n != _prev.Value)
                lock (_lock) { History.Insert(0, new ListenerEvent { At = DateTime.Now, Listeners = n, Delta = n - _prev.Value, Text = n > _prev.Value ? global::Radiofrog.Core.L.F("+{0} → {1} Hörer", n - _prev.Value, n) : global::Radiofrog.Core.L.F("{0} → {1} Hörer", n - _prev.Value, n) }); if (History.Count > 100) History.RemoveAt(History.Count - 1); }
            _prev = n;
            lock (_lock) Last = s;
            if (text != null) _e.Say("info", text);
            Updated?.Invoke();
            return s;
        }

        public static string Describe(ListenerSnapshot s)
        {
            if (!s.MountFound) return global::Radiofrog.Core.L.T("Der gewählte Mountpoint ist nicht aktiv.");
            var t = s.Listeners == 0 ? global::Radiofrog.Core.L.T("Keine Hörer.") : s.Listeners == 1 ? global::Radiofrog.Core.L.T("Ein Hörer.") : global::Radiofrog.Core.L.F("{0} Hörer.", s.Listeners);
            if (s.Peak > 0) t += " " + global::Radiofrog.Core.L.F("Spitze {0}.", s.Peak);
            return t;
        }

        public void WakeNow() => _wake.Set();

        public ListenerSnapshot Snapshot() { lock (_lock) return Last; }
        public List<ListenerEvent> HistoryCopy() { lock (_lock) return History.ToList(); }

        static ListenerConfig Clone(ListenerConfig c) => (ListenerConfig)new ListenerConfig { Source = c.Source, Station = c.Station, Watch = c.Watch, Host = c.Host, Port = c.Port, Https = c.Https, AdminUser = c.AdminUser, AdminPassword = c.AdminPassword, Mount = c.Mount, IntervalSec = c.IntervalSec, AnnounceChanges = c.AnnounceChanges };
    }

    public sealed partial class Engine
    {
        ListenerMonitor _listeners;
        public ListenerMonitor Listeners => _listeners ?? (_listeners = new ListenerMonitor(this));

        /// <summary>Überwachung je nach Einstellung starten oder beenden (nach jedem Übernehmen der Einstellungen).</summary>
        public void ApplyListenerSettings()
        {
            bool on; lock (Sync) { var l = Settings.Listeners; on = l.Watch && (l.Configured || (l.Source == "lautfm" && !string.IsNullOrWhiteSpace(Settings.LautfmStation))); }
            if (on) { Listeners.Start(); Listeners.WakeNow(); } else if (_listeners != null) _listeners.Stop();
        }

        /// <summary>Taste „Hörer vorlesen“: sofort abfragen und ansagen (im Hintergrund, blockiert nie die Oberfläche).</summary>
        public void ListenersAnnounce()
        {
            System.Threading.Tasks.Task.Run(() => Listeners.Poll(announce: true));
        }
    }
}
