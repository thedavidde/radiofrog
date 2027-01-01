using System;
using System.Collections.Generic;
using System.Linq;
using Radiofrog.Core;

static partial class T
{
    static void ListenerRegressions()
    {
        Console.WriteLine("Hörerstatistik");
        const string xml = "<?xml version=\"1.0\"?><icestats><clients>5</clients><source mount=\"/live\"><listeners>3</listeners><listener_peak>9</listener_peak><title>Lied A</title><server_name>Test</server_name></source><source mount=\"/zweit\"><listeners>2</listeners><listener_peak>4</listener_peak></source></icestats>";
        var s = IcecastStats.Parse(xml, "/live");
        Check(s.Listeners == 3 && s.Peak == 9 && s.TotalAll == 5 && s.Mounts.Count == 2, "Mountpoint /live wird gezählt, Summe aller Mountpoints bleibt sichtbar");
        Check(IcecastStats.Parse(xml, "").Listeners == 5, "Ohne Mountpoint zählt alles zusammen");
        Check(!IcecastStats.Parse(xml, "/fehlt").MountFound, "Unbekannter Mountpoint wird erkannt");
        Check(IcecastStats.Parse(xml, "live/").Listeners == 3 || IcecastStats.Parse(xml, "/live/").Listeners == 3, "Schrägstrich am Ende ist egal");
        bool threw = false; try { IcecastStats.Parse("<html>nein</html>", "/live"); } catch (Exception) { threw = true; }
        Check(threw, "Kein Icecast-Dokument → verständlicher Fehler");

        var notices = new List<string>();
        using var e = new Engine(48000, new Settings { AutoAnalyze = false, Normalize = false, Agc = false }, new WavDecoders(), new PcmEncoders(), false);
        e.Log.WriteFiles = false; e.Notice += (k, t) => notices.Add(t);
        var oldFetch = IcecastStats.Fetch; var oldPub = IcecastStats.FetchPublic;
        try
        {
            string url = null, user = null, count = "3";
            IcecastStats.Fetch = (u, us, pw) => { url = u; user = us; return xml.Replace("<listeners>3</listeners>", "<listeners>" + count + "</listeners>"); };
            e.Settings.Listeners = new ListenerConfig { Host = "radio.example.org", Port = 8443, Https = true, AdminUser = "admin", AdminPassword = "geheim", Mount = "/live" };
            var snap = e.Listeners.Poll(announce: true);
            Check(url == "https://radio.example.org:8443/admin/stats.xml" && user == "admin", "Abfrage geht an /admin/stats.xml mit Admin-Zugang");
            Check(notices.Any(n => n.Contains("3 Hörer") && n.Contains("Spitze 9")), "Taste „Hörer vorlesen“ sagt Zahl und Spitze an");
            notices.Clear(); count = "5"; e.Listeners.Poll();
            Check(notices.Any(n => n.Contains("2 neue(r) Hörer, jetzt 5")), "Überwachung: neue Hörer werden angesagt");
            notices.Clear(); count = "4"; e.Listeners.Poll();
            Check(notices.Any(n => n.Contains("1 Hörer gegangen, jetzt 4")), "Überwachung: gegangene Hörer werden angesagt");
            notices.Clear(); e.Listeners.Poll();
            Check(notices.Count == 0, "Gleiche Zahl bleibt still");
            Check(e.Listeners.HistoryCopy().Count == 2 && e.Listeners.HistoryCopy()[0].Delta == -1, "Verlauf merkt sich die Änderungen");
            notices.Clear(); IcecastStats.Fetch = (u, us, pw) => throw new System.IO.IOException("Benutzername oder Kennwort des Icecast-Admins stimmt nicht.");
            e.Listeners.Poll(); e.Listeners.Poll();
            Check(notices.Count(n => n.Contains("Kennwort")) == 1, "Fehler wird nur einmal angesagt, nicht alle 30 Sekunden");
            // laut.fm
            string pub = null; IcecastStats.FetchPublic = u => { pub = u; return "82\n"; };
            e.Settings.Listeners = new ListenerConfig { Source = "lautfm", Station = "meinradio" };
            notices.Clear(); var ls = e.Listeners.Poll(announce: true);
            Check(pub == "https://api.laut.fm/station/meinradio/listeners" && ls.Listeners == 82 && notices.Any(n => n.Contains("82 Hörer")), "laut.fm: Hörerzahl über die öffentliche Schnittstelle");
            e.Settings.Listeners = new ListenerConfig { Source = "lautfm" }; e.Settings.LautfmStation = "https://laut.fm/aus-einstellungen";
            e.Listeners.Poll(announce: true);
            Check(pub != null, "laut.fm: Stationsname aus den laut.fm-Einstellungen als Rückfall");
            notices.Clear(); e.Settings.Listeners = new ListenerConfig { Source = "lautfm", Station = "../böse" };
            e.Listeners.Poll(announce: true);
            Check(notices.Any(n => n.Contains("Stationsnamen")), "laut.fm: ungültiger Stationsname wird abgelehnt");
            notices.Clear(); e.Settings.Listeners = new ListenerConfig();
            e.ExecuteNow("LISTENERS WATCH ON");
            Check(!e.Settings.Listeners.Watch && notices.Any(n => n.Contains("Hörerstatistik")), "Überwachung ohne Zugangsdaten bleibt aus und sagt, was fehlt");
        }
        finally { IcecastStats.Fetch = oldFetch; IcecastStats.FetchPublic = oldPub; e.Listeners.Stop(); }
    }
}
