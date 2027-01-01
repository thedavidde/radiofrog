using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Radiofrog.Core;

namespace Radiofrog.Win
{
    /// <summary>Brücke Oberfläche ↔ Engine: Befehle rein, Zustand raus.</summary>
    public sealed class Bridge
    {
        readonly IBridgeHost _w;
        readonly IUpdaterHost _upd;
        readonly Engine _e;
        readonly IAudioHostInfo _audio;
        readonly IMidiHostInfo _midi;
        readonly Library _lib;
        int _sentRev = -1;
        static readonly JsonSerializerSettings Js = new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore, Formatting = Formatting.None };
        static readonly string[] AudioFilter = { "Audiodateien|*.mp3;*.wav;*.m4a;*.aac;*.mp4;*.wma;*.flac;*.aif;*.aiff;*.ogg;*.opus", global::Radiofrog.Core.L.T("Alle Dateien|*.*") };

        public Bridge(IBridgeHost w, Engine e, IAudioHostInfo audio, IMidiHostInfo midi, Library lib, IUpdaterHost updater)
        { _upd = updater;
            _w = w; _e = e; _audio = audio; _midi = midi; _lib = lib; _normDb = l => _e.A.Loudness.CorrectionDb(l);
            // Musikdatenbank: jeder gesendete Titel zählt (Spielzähler, „zuletzt gespielt“)
            _e.NowPlaying += t => { if (t != null && !string.IsNullOrEmpty(t.Path)) _lib.RecordPlay(t.Path); };
        }


        /// <summary>Themen für die Sendung (Tage des Tages, Nachrichten) in die Notizen holen. Automatisch höchstens einmal pro Tag und nur bei sichtbaren Notizen.</summary>
        static Func<double?, double> _normDb = _ => 0;

        /// <summary>Native Oberfläche (ab 2.0): bekommt die Nachrichten direkt als JSON-Objekt. null = Web-Oberfläche.</summary>
        public Action<JObject> Native;
        static readonly JsonSerializer JsSer = JsonSerializer.Create(Js);
        static readonly System.Threading.SemaphoreSlim CueWaveGate = new System.Threading.SemaphoreSlim(1, 1);

        void CueWave(string path, string req, double from, double seconds, int bins)
        {
            CueWaveGate.Wait();
            try
            {
                var clip = new ProductionClip { Track = new TrackInfo { Path = path, CueIn = 0, CueOut = from + seconds, Duration = from + seconds }, Start = 0 };
                var peaks = ProductionWaveform.Read(_w.Decoders, clip, from, seconds, bins, System.Threading.CancellationToken.None);
                Post(new { type = "cue.wave", req, path, from, seconds, peaks = peaks.Select(v => Math.Round(v, 3)).ToArray() });
            }
            catch (Exception ex) { Post(new { type = "cue.wave", req, path, error = ex.Message }); }
            finally { CueWaveGate.Release(); }
        }

        StudioSession _studio; string _studioPreview;
        /// <summary>Das Sendungs-Studio (eine Arbeitskopie je Programmstart).</summary>
        public StudioSession Studio => _studio ?? (_studio = new StudioSession(_e, _w.Decoders, Post,
            path => { _studioPreview = path; Handle(JObject.FromObject(new { type = "preview.production", path }), null); },
            () => { var p = _studioPreview; _studioPreview = null; if (p != null) Handle(JObject.FromObject(new { type = "preview.production.stop", path = p }), null); }));

        bool _listenersHooked;
        /// <summary>Aktueller Stand der Hörerstatistik an die Oberfläche (Fenster „Hörerstatistik“).</summary>
        public void PostListeners()
        {
            if (!_listenersHooked) { _listenersHooked = true; _e.Listeners.Updated += PostListeners; }
            var snap = _e.Listeners.Snapshot(); ListenerConfig c; lock (_e.Sync) c = _e.Settings.Listeners;
            Post(new
            {
                type = "listeners", source = c.Source, configured = c.Configured || (c.Source == "lautfm" && !string.IsNullOrWhiteSpace(_e.Settings.LautfmStation)), watching = c.Watch, mount = c.Mount, intervalSec = c.IntervalSec,
                at = snap?.At.ToString("HH:mm:ss"), listeners = snap?.Listeners ?? 0, peak = snap?.Peak ?? 0, total = snap?.TotalAll ?? 0, mountFound = snap?.MountFound ?? true, error = snap?.Error,
                summary = snap == null ? global::Radiofrog.Core.L.T("Noch nicht abgefragt.") : snap.Error != null ? snap.Error : ListenerMonitor.Describe(snap),
                mounts = (snap?.Mounts ?? new List<MountStat>()).Select(x => new { mount = x.Mount, listeners = x.Listeners, peak = x.Peak, title = x.Title }),
                history = _e.Listeners.HistoryCopy().Take(30).Select(x => new { at = x.At.ToString("HH:mm:ss"), text = x.Text }),
            });
        }

        /// <summary>Jede an die Oberfläche gehende Nachricht (für die Tablet-Fernbedienung).</summary>
        public event Action<object> Outgoing;

        public static JObject ToJObject(object msg) => msg as JObject ?? JObject.FromObject(msg, JsSer);

        public RemoteServer Remote;

        /// <summary>Tablet-Fernbedienung bereitstellen; <paramref name="asset"/> liefert die Dateien der Weboberfläche.</summary>
        public void StartRemote(Func<string, byte[]> asset)
        {
            Remote = new RemoteServer(this, _e, () => _w.SaveSettings(), asset);
            Remote.Apply();
        }

        public object FullMessage() { lock (_e.Sync) return BuildFull(); }
        public object SettingsMessage() => SettingsPayload();

        object RemoteState()
        {
            var s = _e.Settings; var r = Remote;
            return new
            {
                type = "remote", enabled = s.RemoteEnabled, running = r != null && r.Running, port = s.RemotePort, pin = s.RemotePin ?? "",
                urls = RemoteServer.LocalAddresses().Select(a => "http://" + a + ":" + s.RemotePort + "/").ToList(),
                clients = r?.ClientCount ?? 0, paired = s.RemoteTokens?.Count ?? 0, error = r?.Error,
            };
        }

        public void Post(object msg)
        {
            try { Outgoing?.Invoke(msg); } catch { }
            var n = Native;
            if (n != null) n(msg as JObject ?? JObject.FromObject(msg, JsSer));
            else _w.PostJson(JsonConvert.SerializeObject(msg, Js));
        }

        // ══════════════ Zustand → Oberfläche ══════════════

        public void Tick()
        {
            object fast, full = null;
            lock (_e.Sync)
            {
                fast = BuildTick();
                if (_e.Revision != _sentRev) { _sentRev = _e.Revision; full = BuildFull(); }
            }
            if (full != null) Post(full);
            Post(fast);
        }

        static double R(double v) => Math.Round(v, 3);
        static double[] M((float L, float R) v) => new[] { Math.Round(Gain.ToDb(v.L), 1), Math.Round(Gain.ToDb(v.R), 1) };

        object BuildTick()
        {
            var e = _e;
            var players = e.Players.Select(p => new
            {
                name = p.Name,
                state = p.State.ToString().ToLowerInvariant(),
                pos = R(p.Position),
                item = p.Item?.Id,
                pfl = p.Pfl,
                fader = R(p.Fader),
                error = p.Error,
                next = e.NextPlayer() == p,
            }).ToList();
            var delays = e.Mixer.DelaySeconds();
            var playing = new List<object>();
            for (int i = 0; i < 64; i++)
                if (e.Carts.TryGetPlaying(e.Carts.CurrentPage, i, out var pos, out var len)) playing.Add(new { i, pos = R(pos), len = R(len) });
            var sched = e.Schedule().ToDictionary(k => k.Key, v => v.Value.ToString("HH:mm:ss"));
            return new
            {
                type = "tick",
                now = DateTime.Now.ToString("HH:mm:ss"),
                rotationStatus = e.Rotation.Status,
                lautfmActive = LautfmIntegration.Active(e.Settings),
                rotationConflicts = e.Playlist.Count(i=>!string.IsNullOrEmpty(i.RotationWarning)),
                editorPreview = new { pos = R(e.EditorPreview.Position), active = e.EditorPreview.Pfl, paused = e.EditorPreview.PreviewPaused, path = e.EditorPreview.Track?.Path },
                players,
                carts = new { page = e.Carts.CurrentPage, playing, mode = e.CartMode, fader = R(e.Carts.Fader), vols = e.Carts.Pages[Math.Min(e.Carts.CurrentPage, e.Carts.Pages.Count - 1)].Slots.Select(s => R(s.Volume)) },
                inputs = e.Inputs.Select(i => new { on = i.On, connected = i.Connected, status = i.Status, fader = R(i.Fader), name = i.Name, ducks = i.Ducks, denoise = i.Denoise.Level, openSecs = i.OpenWithMusicSeconds }),
                meters = new
                {
                    A = M(e.A.Meter.Take()), B = M(e.B.Meter.Take()), C = e.C != null ? M(e.C.Meter.Take()) : new double[] { -90, -90 }, carts = M(e.Carts.Meter.Take()),
                    inputs = e.Inputs.Select(i => M(i.Meter.Take())),
                    master = M(e.Mixer.MasterMeter.Take()), pfl = M(e.Mixer.PflMeter.Take()),
                    limiter = Math.Round(Gain.ToDb(e.Mixer.Limiter.Reduction), 1),
                },
                agc = new { on = e.Mixer.Agc.On, lufs = Math.Round(e.Mixer.Agc.Loudness, 1), gain = Math.Round(e.Mixer.Agc.GainDb, 1) },
                master = R(e.Mixer.Master), pflLevel = R(e.Mixer.PflLevel),
                duck = Math.Round(Gain.ToDb(e.Mixer.DuckLevel), 1), duckBy = e.Mixer.DuckBy, micWarn = e.Settings.MicOpenWarnSeconds,
                talkover = e.Mixer.ManualTalkover, autoTalkover = e.Mixer.AutoTalkover, monitorMute = e.Mixer.MonitorMute, autoNext = e.AutoNext, silence = e.SilenceAlarmSeconds,
                automation = e.Automation,
                onAir = e.Inputs.Any(i => i.On),
                streams = e.Streams.Select(s => new
                {
                    id = s.Config.Id, name = s.Config.Name, delay = Math.Round(delays.TryGetValue(s.Config.Id, out var dl) ? dl : 0, 1), status = s.Status, error = s.Error, running = s.Running,
                    since = s.ConnectedSince?.ToString("HH:mm"), online = s.ConnectedSince.HasValue ? (int)(DateTime.Now - s.ConnectedSince.Value).TotalSeconds : 0,
                    kb = s.BytesSent / 1024, bytes = s.BytesSent, kbps = s.Config.Bitrate, format = s.Config.Format,
                    server = s.Config.Server, host = s.Config.Host, port = s.Config.Port, mount = StreamClient.MountPath(s.Config.Mount),
                    meta = s.LastMeta, buffer = Math.Round(s.BufferSeconds, 2), dropped = s.DroppedSamples > 0,
                    meter = M(s.Meter.Take()),
                }),
                voice = new { on = e.VoiceRecording, secs = (int)e.VoiceSeconds },
                rec = new { on = e.Recorder.Running, since = e.Recorder.Since?.ToString("HH:mm:ss"), secs = e.Recorder.Since.HasValue ? (int)(DateTime.Now - e.Recorder.Since.Value).TotalSeconds : 0, file = e.Recorder.File, error = e.Recorder.Error },
                schedule = sched,
                analyzing = e.Analyzer.Pending,
                ad = AdDto(e),
                news = new { status = e.NewsStatus, loading = e.NewsLoading, configured = LautfmIntegration.Active(e.Settings) && !string.IsNullOrWhiteSpace(e.Settings.LautfmStation) && !string.IsNullOrWhiteSpace(e.Settings.LautfmKey), kind = e.Settings.NewsKind },
                audio = new { output = _audio.OutputStatus, cue = _audio.CueStatus, monitor = _audio.MonitorStatus, clock = _audio.UsingClock, rate = e.Rate },
                midi = new { connected = _midi.Connected, status = _midi.Status, colorMode = _e.ApcColor.Active ? ApcColorMode.BrushName(_e.ApcColor.Brush) : null, colorScreen = _e.ApcColor.PaletteScreen },
                library = new { count = _lib.Count, scanning = _lib.Scanning, status = _lib.Status },
            };
        }

        object BuildFull()
        {
            var e = _e;
            return new
            {
                type = "full",
                rev = e.Revision,
                playlist = e.Playlist.Select(i => new
                {
                    id = i.Id, state = i.State.ToString().ToLowerInvariant(), player = i.Player, error = i.Error, stopAfter = i.StopAfter, endStream = i.EndStream, endRecording = i.EndRecording,
                    playedAt = i.PlayedAt?.ToString("HH:mm:ss"),
                    rotationWarning = i.RotationWarning, rotationNote = i.RotationNote,
                    t = TrackDto(i.Track),
                }).ToList(),
                players = e.Players.Select(p => new { name = p.Name, t = p.Track == null ? null : TrackDto(p.Track), item = p.Item?.Id }),
                cartPages = e.Carts.Pages.Select(pg => new
                {
                    name = pg.Name,
                    slots = pg.Slots.Select(s => s.IsEmpty ? null : new { title = s.Title ?? Path.GetFileNameWithoutExtension(s.Path), path = s.Path, color = s.Color, loop = s.Loop, dur = R(s.Duration), gain = s.GainDb, vol = R(s.Volume), retrigger = s.Retrigger, stopFade = s.StopFade, cueIn = R(s.CueIn), cueOut = R(s.CueOut) }),
                }),
                settings = new
                {
                    station = e.Settings.StationName, showMixer = e.Settings.ShowMixer, showRamp = e.Settings.ShowRamp, showNotes = e.Settings.ShowNotes, notesText = e.Settings.NotesText, compact = e.Settings.Compact, simpleView = e.Settings.SimpleView, uiLayout = e.Settings.UiLayout ?? "", showMixLevel = e.Settings.ShowMixLevel, showMixStatus = e.Settings.ShowMixStatus, showMixDuck = e.Settings.ShowMixDuck, showMixHide = e.Settings.ShowMixHide, playlistColumns = e.Settings.PlaylistColumns ?? "", playlistMulti = e.Settings.PlaylistMulti, keys = e.Settings.Keys,
                    theme = e.Settings.Theme, folders = e.Settings.LibraryFolders, autoFill = e.Settings.AutoFill,
                    tourDone = e.Settings.TourDone, trashEnabled = e.Settings.TrashEnabled,
                    announce = new { on = e.Settings.Announce, remain1 = e.Settings.AnnounceRemain1, remain2 = e.Settings.AnnounceRemain2 },
                },
                log = e.Log.Recent(60).Select(l => new { time = l.Time.ToString("HH:mm:ss"), kind = l.Kind, title = l.Title, artist = l.Artist }),
            };
        }

        static object AdDto(Engine e)
        {
            var a = e.AdState();
            return new { state = a.State, remain = a.Remain, allowedIn = a.AllowedIn, last = a.Last?.ToString("HH:mm"), missed = a.MissedToday, enabled = LautfmIntegration.Active(e.Settings) && e.Settings.AdEnabled, auto = e.Settings.AdAuto };
        }

        static object TrackDto(TrackInfo t) => new
        {
            path = t.Path, title = t.Title ?? t.FileName, artist = t.Artist, album = t.Album, dur = R(t.Duration), type = t.Type,
            cueIn = R(t.CueIn), intro = R(t.Intro), fadeOut = R(t.FadeOut), startNext = R(t.EffectiveStartNext), cueOut = R(t.EffectiveCueOut),
            len = R(t.PlayLength), air = R(t.AirLength), gain = t.GainDb, analyzed = t.Analyzed,
            lufs = t.Lufs, norm = Math.Round(_normDb(t.Lufs), 1),
        };

        // ══════════════ Oberfläche → Engine ══════════════

        public void Handle(JObject m, List<string> files)
        {
            string S(string k) => m.Value<string>(k);
            int I(string k, int def = 0) => m[k] != null && m[k].Type != JTokenType.Null ? m.Value<int>(k) : def;
            switch (S("type"))
            {
                case "ready": _sentRev = -1; Post(SettingsPayload()); break;
                case "cmd": _e.Execute(S("command")); break;

                // ── Playlist ──
                case "playlist.add":
                {
                    var paths = files?.Count > 0 ? _w.ExpandFiles(files) : m["paths"]?.ToObject<List<string>>() ?? new List<string>();
                    AddToPlaylist(paths, I("index", -1));
                    break;
                }
                case "playlist.addFiles":
                {
                    var picked = PickOpen(m, global::Radiofrog.Core.L.T("Titel hinzufügen"), AudioFilter, true);
                    if (picked != null) AddToPlaylist(picked.ToList(), I("index", -1));
                    break;
                }
                case "package.new":
                {
                    // Soundpaket: je Sender eine eigene Datei (Linux schickt „map“ fertig, Windows fragt der Reihe nach –
                    // die Dateidialoge gehören auf diesen (Oberflächen-)Thread, nicht in einen Hintergrund-Task)
                    var index = I("index", -1);
                    var given = m["map"] as JObject;
                    var senders = _e.Settings.Streams.ToList();
                    var pkgFiles = new Dictionary<string, string>();
                    if (given != null) foreach (var pr in given.Properties()) pkgFiles[pr.Name] = (string)pr.Value;
                    else
                    {
                        if (senders.Count < 2) { Post(new { type = "notice", kind = "error", text = global::Radiofrog.Core.L.T("Für ein Soundpaket müssen mindestens zwei Sender (Streams) eingerichtet sein.") }); break; }
                        foreach (var c in senders)
                        {
                            var f = _w.OpenFiles(global::Radiofrog.Core.L.F("Soundpaket: Datei für {0}", c.Name), AudioFilter, false)?.FirstOrDefault();
                            if (f == null) goto packageDone; // abgebrochen
                            pkgFiles[c.Id] = f;
                        }
                    }
                    _e.Post(() =>
                    {
                        var item = _e.CreatePackage(null, pkgFiles, out var err);
                        if (item == null) { Post(new { type = "notice", kind = "error", text = err }); return; }
                        _e.Insert(index, new[] { item });
                        Post(new { type = "notice", kind = "info", text = global::Radiofrog.Core.L.F("Soundpaket mit {0} Dateien angelegt: {1}", pkgFiles.Count, item.Track.Display) });
                    });
                    packageDone:
                    break;
                }
                case "package.catchup": _e.Post(_e.CatchUpSenders); break;
                case "playlist.move": { var id = S("id"); var idx = I("index"); _e.Post(() => _e.Move(id, idx)); break; }
                case "playlist.remove": { var ids = m["ids"].ToObject<List<string>>(); _e.Post(() => { foreach (var id in ids) _e.Remove(id); }); break; }
                case "studio":
                {
                    // Sendungs-Studio: gemeinsame Logik in Core (StudioSession); Dateiauswahl je Plattform
                    string op = S("op") ?? "";
                    var cmd = (JObject)m.DeepClone();
                    var tl = global::Radiofrog.Core.L.T("Sendung");
                    try
                    {
                        if (op == "add" && cmd["paths"] == null) { var picked = _w.OpenFiles(global::Radiofrog.Core.L.T("Dateien für die Sendung wählen"), AudioFilter, true); if (picked == null) break; cmd["paths"] = new JArray(picked); }
                        else if (op == "export" && string.IsNullOrEmpty(S("path"))) { var f = _w.SaveFile(global::Radiofrog.Core.L.T("Sendung als MP3 speichern"), "MP3-Datei (*.mp3)|*.mp3", "Meine Sendung.mp3"); if (f == null) break; cmd["path"] = f; }
                        else if (op == "tracklist" && string.IsNullOrEmpty(S("path"))) { var f = _w.SaveFile(global::Radiofrog.Core.L.T("Musikfolge speichern"), "Textdatei (*.txt)|*.txt", "Musikfolge.txt"); if (f == null) break; cmd["path"] = f; }
                        else if (op == "save" && string.IsNullOrEmpty(S("path")) && !Studio.HasFile) { var f = _w.SaveFile(global::Radiofrog.Core.L.T("Sendung speichern"), "Radiofrog-Sendung (*.rfstudio)|*.rfstudio", "Meine Sendung.rfstudio"); if (f == null) break; cmd["path"] = f; }
                        else if (op == "saveAs") { var f = _w.SaveFile(global::Radiofrog.Core.L.T("Sendung speichern unter"), "Radiofrog-Sendung (*.rfstudio)|*.rfstudio", "Meine Sendung.rfstudio"); if (f == null) break; cmd["path"] = f; cmd["op"] = "save"; }
                        else if (op == "load" && string.IsNullOrEmpty(S("path"))) { var f = _w.OpenFiles(global::Radiofrog.Core.L.T("Sendung öffnen"), new[] { "Radiofrog-Sendung|*.rfstudio;*.json" }, false); if (f == null || f.Length == 0) break; cmd["path"] = f[0]; }
                    }
                    catch (Exception ex) { _e.Say("warn", tl + ": " + ex.Message); break; }
                    Studio.Handle(cmd);
                    break;
                }
                case "listeners.refresh":
                {
                    // Hörerstatistik jetzt abfragen (Fenster „Jetzt abfragen“ und Einstellungen); Ergebnis kommt als „listeners“-Nachricht
                    bool say = m.Value<bool?>("say") ?? false;
                    System.Threading.Tasks.Task.Run(() => { try { _e.Listeners.Poll(announce: say); } catch (Exception ex) { _e.Say("warn", ex.Message); } PostListeners(); });
                    break;
                }
                case "listeners.state": PostListeners(); break;
                case "remote.state": Remote?.Apply(); Post(RemoteState()); break;
                case "remote.newPin": lock (_e.Sync) _e.Settings.RemotePin = RemoteServer.NewPin(); _w.SaveSettings(); Post(RemoteState()); break;
                case "remote.revoke": Remote?.RevokeAll(); Post(RemoteState()); break;
                case "notes.save":
                {
                    // Notizen werden beim Tippen gespeichert (höchstens 200 000 Zeichen)
                    var text = S("text") ?? "";
                    if (text.Length > 200000) text = text.Substring(0, 200000);
                    lock (_e.Sync) _e.Settings.NotesText = text;
                    _w.SaveSettings();
                    break;
                }
                case "production.apply":
                {
                    var project=m["project"].ToObject<ProductionProject>();
                    _e.Post(()=>{try{int count=_e.ApplyProductionMetadata(project);_e.Say("info",count+global::Radiofrog.Core.L.T(" Playlist-Einträge aus der Vorproduktion aktualisiert."));}catch(Exception ex){_e.Say("warn",global::Radiofrog.Core.L.T("Titeldaten nicht übernommen: ")+ex.Message);}});break;
                }
                case "preview.production":
                case "preview.production.stop":
                case "preview.production.pause":
                {
                    var path=S("path");
                    var root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Radiolist","vorproduktion-preview")+Path.DirectorySeparatorChar;
                    try {path=Path.GetFullPath(path);if(!path.StartsWith(root,StringComparison.OrdinalIgnoreCase)||!Path.GetExtension(path).Equals(".wav",StringComparison.OrdinalIgnoreCase))break;}catch{break;}
                    bool stop=S("type")=="preview.production.stop",pause=S("type")=="preview.production.pause",paused=m.Value<bool?>("paused")??false;
                    _e.Post(()=>{
                        try {
                            if(pause){if(string.Equals(_e.EditorPreview.Track?.Path,path,StringComparison.OrdinalIgnoreCase))_e.EditorPreview.SetPreviewPaused(paused);return;}
                            if(stop){if(string.Equals(_e.EditorPreview.Track?.Path,path,StringComparison.OrdinalIgnoreCase))_e.EditorPreview.Unload()?.Dispose();if(File.Exists(path))File.Delete(path);return;}
                            if(!_e.Mixer.HasCueOutput){_e.Say("warn",global::Radiofrog.Core.L.T("Bitte unter Audio-Ausgänge ein Vorhörgerät einrichten. Die Vorproduktion wird niemals auf die Sendung gelegt."));return;}
                            var source=new Source(_w.Decoders.Open(path),_e.Rate);
                            var track=new TrackInfo{Path=path,Title=global::Radiofrog.Core.L.T("Vorproduktion – Übergang"),Duration=source.Duration};
                            _e.EditorPreview.Load(new PlaylistItem{Track=track},source)?.Dispose();_e.EditorPreview.SetPfl(true);
                            _e.Say("info",global::Radiofrog.Core.L.T("Vorproduktion auf dem Vorhörgerät gestartet."));
                        }catch(Exception ex){_e.Say("error",global::Radiofrog.Core.L.T("Vorproduktion vorhören: ")+ex.Message);}
                    });break;
                }
                case "preview.pause": { var paused = m.Value<bool?>("paused") ?? true; _e.Post(() => _e.EditorPreview.SetPreviewPaused(paused)); break; }
                case "cue.wave":
                {
                    // genauer Wellenform-Ausschnitt für den gezoomten Cue-Editor (höchstens 120 s)
                    var path = S("path"); var req = S("req");
                    double from = Math.Max(0, m.Value<double?>("from") ?? 0), seconds = Math.Max(1, Math.Min(120, m.Value<double?>("seconds") ?? 30));
                    int bins = Math.Max(50, Math.Min(1600, m.Value<int?>("bins") ?? 800));
                    if (string.IsNullOrEmpty(path) || double.IsNaN(from) || double.IsInfinity(from)) break;
                    // nur Dateien aus der Playlist – die Schnittstelle öffnet keine beliebigen Dateien
                    _e.Post(() =>
                    {
                        if (_e.Playlist.Any(i => string.Equals(i.Track.Path, path, StringComparison.OrdinalIgnoreCase)) && File.Exists(path))
                            Task.Run(() => CueWave(path, req, from, seconds, bins));
                    });
                    break;
                }
                case "otone.detect":
                {
                    // O-Töne in einem Playlist-Eintrag finden (Pegelverlauf wird je Datei zwischengespeichert)
                    var id = S("id");
                    double th = Math.Max(-90, Math.Min(0, m.Value<double?>("threshold") ?? -45)), gap = Math.Max(0.1, Math.Min(10, m.Value<double?>("minGap") ?? 0.8));
                    if (double.IsNaN(th) || double.IsNaN(gap)) break;
                    _e.Post(() =>
                    {
                        var path = _e.FindItem(id)?.Track.Path;
                        if (path == null) return;
                        Task.Run(() =>
                        {
                            try
                            {
                                var db = SoundBites.Envelope(_w.Decoders, path);
                                var segs = SoundBites.Detect(db, th, gap);
                                Post(new { type = "otone.result", id, threshold = th, minGap = gap, dur = db.Length * SoundBites.Window, segments = segs.Select(x => new[] { x.In, x.Out }) });
                            }
                            catch (Exception ex) { Post(new { type = "otone.result", id, error = ex.Message }); }
                        });
                    });
                    break;
                }
                case "otone.apply":
                {
                    var id = S("id"); bool stop = m.Value<bool?>("stopAfter") ?? true;
                    // Abschnitte prüfen: endliche Zahlen, Anfang vor Ende, sortiert, höchstens 200
                    var segs = (m["segments"] as JArray)?.OfType<JArray>().Where(x => x.Count >= 2)
                        .Select(x => (In: x[0].Type == JTokenType.Float || x[0].Type == JTokenType.Integer ? (double)x[0] : double.NaN, Out: x[1].Type == JTokenType.Float || x[1].Type == JTokenType.Integer ? (double)x[1] : double.NaN))
                        .Where(x => !double.IsNaN(x.In) && !double.IsInfinity(x.In) && !double.IsNaN(x.Out) && !double.IsInfinity(x.Out) && x.In >= 0 && x.Out > x.In + 0.05)
                        .OrderBy(x => x.In).Take(200).Select(x => (x.In, x.Out)).ToList();
                    if (segs == null || segs.Count == 0) break;
                    _e.Post(() => _e.SplitIntoSoundBites(id, segs, stop));
                    break;
                }
                case "preview.stop": _e.Post(() => { _e.EditorPreview.Unload()?.Dispose();_e.Say("info",global::Radiofrog.Core.L.T("Vorhören gestoppt.")); }); break;
                case "preview.start":
                {
                    var id = S("id"); var seconds = m.Value<double?>("seconds") ?? 0; var end = m.Value<double?>("end");
                    _e.Post(() => {
                        var it = _e.FindItem(id); if (it == null) return;
                        if (!_e.Mixer.HasCueOutput) { _e.Say("warn", global::Radiofrog.Core.L.T("Bitte unter Audio-Ausgänge ein Vorhörgerät einrichten. Vorhören wird niemals auf die Sendung gelegt.")); return; }
                        try {
                            var t = it.Track.Clone(); t.CueIn = 0; t.CueOut = end.HasValue && !double.IsNaN(end.Value) && !double.IsInfinity(end.Value) && end.Value > seconds ? end.Value : -1; t.StartNext = -1; t.FadeOut = -1;
                            var src = new Source(_w.Decoders.Open(t.Path), _e.Rate);
                            _e.EditorPreview.Load(new PlaylistItem { Track = t }, src)?.Dispose();
                            _e.EditorPreview.SetPfl(true); _e.EditorPreview.Seek(double.IsNaN(seconds) || double.IsInfinity(seconds) ? 0 : seconds);
                            _e.Say("info",global::Radiofrog.Core.L.T("Vorhören: ")+t.Display+" ab "+TimeSpan.FromSeconds(_e.EditorPreview.Position).ToString(@"mm\:ss")+global::Radiofrog.Core.L.T(" auf dem Vorhörgerät."));
                        } catch (Exception ex) { _e.Say("error", global::Radiofrog.Core.L.T("Vorhören fehlgeschlagen: ") + ex.Message); }
                    }); break;
                }
                case "playlist.cue": { var id = S("id"); _e.Post(() => _e.Cue(id)); break; }
                case "playlist.clear": {bool keep=m.Value<bool?>("keepPlaying")??true;_e.Post(() => _e.Clear(keep));break;}
                case "playlist.replan": _e.Post(() => _e.ReplanAll()); break;
                case "playlist.removePlayed": _e.Post(_e.RemovePlayed); break;
                case "playlist.itemAction": { var id = S("id"); var act = S("action"); _e.Post(() => { var it = _e.FindItem(id); if (it == null) return; if (act == "stream") it.EndStream = !it.EndStream; else if (act == "record") it.EndRecording = !it.EndRecording; _e.Changed(); }); break; }
                case "playlist.stopAfter": { var id = S("id"); _e.Post(() => { var it = _e.FindItem(id); if (it != null) { it.StopAfter = !it.StopAfter; _e.Changed(); } }); break; }
                case "playlist.reset": { var id = S("id"); _e.Post(() => { var it = _e.FindItem(id); if (it != null && it.Player == null) { it.State = ItemState.Pending; _e.Changed(); _e.Fill(); } }); break; }
                case "playlist.edit":
                {
                    var id = S("id"); var t = (JObject)m["t"];
                    _e.Post(() =>
                    {
                        var it = _e.FindItem(id);
                        if (it == null) return;
                        ApplyTrack(it.Track, t);
                        if (it.Track.Segment > 0) { _e.Changed(); return; } // O-Ton: Ausschnitt gilt nur für diesen Eintrag
                        _e.Analyzer.SaveCues(it.Track); // für diese Datei merken – nächstes Mal gleich richtig
                        // gleiche Datei weiter unten in der Playlist ebenfalls aktualisieren
                        foreach (var o in _e.Playlist) if (o != it && o.Track.Segment == 0 && o.State != ItemState.Played && string.Equals(o.Track.Path, it.Track.Path, StringComparison.OrdinalIgnoreCase)) _e.Analyzer.ApplySavedCues(o.Track);
                        _e.Changed();
                    });
                    break;
                }
                case "playlist.reanalyze":
                {
                    var id = S("id");
                    _e.Post(() =>
                    {
                        var it = _e.FindItem(id);
                        if (it == null) return;
                        var path = it.Track.Path;
                        Task.Run(() =>
                        {
                            try
                            {
                                var r = _e.Analyzer.Analyze(path);
                                _e.Post(() => { it.Track.Analyzed = false; _e.Analyzer.ApplyCues(it.Track, r); _e.Changed(); });
                            }
                            catch (Exception ex) { Post(new { type = "notice", kind = "error", text = "Analyse: " + Library.FriendlyError(ex) }); }
                        });
                    });
                    break;
                }
                case "playlist.open":
                {
                    var f = PickOpen(m, global::Radiofrog.Core.L.T("Playlist öffnen"), new[] { "Playlisten|*.m3u;*.m3u8", global::Radiofrog.Core.L.T("Alle Dateien|*.*") }, false)?.FirstOrDefault();
                    if (f != null) LoadM3u(f, S("mode") == "append");
                    break;
                }
                case "playlist.save":
                {
                    var f = PickSave(m, global::Radiofrog.Core.L.T("Playlist speichern"), "Playlist (*.m3u8)|*.m3u8", "Playlist " + DateTime.Now.ToString("yyyy-MM-dd") + ".m3u8");
                    if (f != null) _e.Post(() => { _e.WriteM3u(f); _e.Say("info", "Gespeichert: " + Path.GetFileName(f)); });
                    break;
                }
                case "player.seek": { var p = PlayerByName(S("player")); var pos = m.Value<double>("pos"); _e.Post(() => p?.Seek(pos)); break; }

                // ── Cartwall ──
                case "cart.toggle": { int pg = I("page"), ix = I("index"); _e.Post(() => { _e.Carts.Toggle(pg, ix); if (_e.Carts.LastError != null) { _e.Say("error", _e.Carts.LastError); _e.Carts.LastError = null; } _e.Changed(); }); break; }
                case "cart.assign":
                {
                    int pg = I("page"), ix = I("index");
                    var list = files?.Count > 0 ? _w.ExpandFiles(files) : m["paths"]?.ToObject<List<string>>() ?? new List<string>();
                    // Schnittpunkte (Start/Ende) aus der Playlist mitnehmen: je Datei [cueIn, cueOut]
                    var cues = files?.Count > 0 ? null : m["cues"]?.ToObject<List<double[]>>();
                    AssignCarts(pg, ix, list, cues);
                    break;
                }
                case "cart.pick":
                {
                    int pg = I("page"), ix = I("index");
                    var picked = PickOpen(m, global::Radiofrog.Core.L.T("Datei für Cart ") + (ix + 1), AudioFilter, true);
                    if (picked != null) AssignCarts(pg, ix, picked.ToList());
                    break;
                }
                case "cart.edit":
                {
                    int pg = I("page"), ix = I("index"); var s = (JObject)m["slot"];
                    _e.Post(() =>
                    {
                        var slot = _e.Carts.Slot(pg, ix); if (slot == null || s == null) return;
                        if (s["title"] != null) slot.Title = s.Value<string>("title");
                        if (s["color"] != null) slot.Color = CartSlot.SafeColor(s.Value<string>("color"));
                        if (s["loop"] != null) slot.Loop = s.Value<bool>("loop");
                        if (s["gain"] != null) slot.GainDb = s.Value<double>("gain");
                        if (s["retrigger"] != null) slot.Retrigger = s.Value<string>("retrigger");
                        if (s["stopFade"] != null) slot.StopFade = s.Value<double>("stopFade");
                        slot.Sanitize();
                        _e.Changed();
                    });
                    break;
                }
                case "cart.clear": { int pg = I("page"), ix = I("index"); _e.Post(() => { if (!ValidCart(pg, ix)) return; _e.Carts.Stop(pg, ix, true); _e.Carts.Pages[pg].Slots[ix] = new CartSlot(); _e.Changed(); }); break; }
                case "cart.move":
                {
                    int pg = I("page"), a = I("from"), b = I("to");
                    _e.Post(() =>
                    {
                        if (!ValidCart(pg, a) || !ValidCart(pg, b) || a == b) return;
                        // laufende Carts vorher stoppen, sonst zeigt die Anzeige die falsche Taste als „läuft“
                        _e.Carts.Stop(pg, a, true); _e.Carts.Stop(pg, b, true);
                        var sl = _e.Carts.Pages[pg].Slots; var t = sl[a]; sl[a] = sl[b]; sl[b] = t; _e.Changed();
                    });
                    break;
                }
                case "cart.volume":
                {
                    int pg = I("page"), ix = I("index"); var v = m.Value<double>("v");
                    _e.Post(() => { var sl = _e.Carts.Slot(pg, ix); if (sl == null) return; sl.Volume = Math.Max(0, Math.Min(1, v)); if (m.Value<bool>("final")) _e.Changed(); });
                    break;
                }
                case "cart.page": { int pg = I("page"); _e.Execute("CARTWALL PAGE " + (pg + 1)); break; }
                case "cart.pageName": { int pg = I("page"); var n = S("name"); _e.Post(() => { if (pg < _e.Carts.Pages.Count) { _e.Carts.Pages[pg].Name = n; _e.Changed(); } }); break; }
                case "cartset.save":
                {
                    var f = PickSave(m, global::Radiofrog.Core.L.T("Cartwall speichern"), "Radiofrog-Cartwall (*.rlcarts)|*.rlcarts", "Cartwall.rlcarts");
                    if (f != null) _e.Post(() => { JsonFile.Save(f, _e.Carts.Pages); _e.Say("info", "Cartwall gespeichert."); });
                    break;
                }
                case "cartset.open":
                {
                    var f = PickOpen(m, global::Radiofrog.Core.L.T("Cartwall laden"), new[] { "Radiofrog-Cartwall (*.rlcarts)|*.rlcarts" }, false)?.FirstOrDefault();
                    if (f != null) _e.Post(() =>
                    {
                        var pages = CartPage.Normalize(JsonFile.Load<List<CartPage>>(f));
                        if (pages == null || pages.Count == 0) { _e.Say("error", global::Radiofrog.Core.L.T("Datei ist keine Radiofrog-Cartwall.")); return; }
                        _e.Carts.StopAll(true);
                        _e.Carts.Pages = pages; _e.Carts.CurrentPage = 0;
                        _e.Settings.CartPages = pages.Count;
                        _e.Changed();
                    });
                    break;
                }

                // ── Bibliothek ──
                case "library.search":
                {
                    var q = S("q"); var id = S("id");
                    Task.Run(() => Post(new { type = "library.result", id, items = _lib.Search(q, 400).Select(x => new { path = x.Path, title = x.Title, artist = x.Artist, dur = R(x.Duration), type = x.Type }) }));
                    break;
                }
                case "library.rescan": _lib.Rescan(_e.Settings.LibraryFolders); break;
                case "music.query":
                {
                    var id = S("id");
                    var q = new LibraryQuery
                    {
                        Text = S("q") ?? "", Type = S("kind") ?? "", Genre = S("genre") ?? "", Mood = S("mood") ?? "",
                        YearFrom = I("yearFrom"), YearTo = I("yearTo"), NotPlayedDays = I("restDays"), NeverPlayed = m.Value<bool?>("never") ?? false,
                        MinRating = I("minRating"), Sort = S("sort") ?? "artist", Desc = m.Value<bool?>("desc") ?? false
                    };
                    Task.Run(() => Post(MusicResult(id, q)));
                    break;
                }
                case "music.edit":
                {
                    var id = S("id");
                    var paths = m["paths"]?.ToObject<List<string>>() ?? new List<string>();
                    var set = m["set"]?.ToObject<Dictionary<string, string>>() ?? new Dictionary<string, string>();
                    bool write = m.Value<bool?>("writeTags") ?? true;
                    Task.Run(() =>
                    {
                        var r = _lib.Edit(paths, set, write);
                        Post(new { type = "music.edited", id, changed = r.Changed, errors = r.Errors });
                    });
                    break;
                }
                case "rotation.check":
                {
                    var requestId = S("id");
                    System.Threading.Tasks.Task.Run(() => {
                        string text = _e.Invoke(() => {
                            var ledger = _e.Rotation; var rows = ledger.Snapshot();
                            var lines = new List<string> { ledger.Status, "", global::Radiofrog.Core.L.T("Grenzen: höchstens 4 Künstler-/3 Albumtitel in 3 Stunden; höchstens 3 Künstler-/2 Albumtitel in Folge."), "" };
                            var at = DateTimeOffset.UtcNow; int count=0;
                            foreach (var current in _e.Players.Where(p=>p.IsOnAir && p.Track!=null)) at=at.AddSeconds(Math.Max(0,current.Track.EffectiveStartNext-current.Position));
                            foreach(var it in _e.Playlist.Where(i=>i.State==ItemState.Pending || i.State==ItemState.Loaded).Take(500)) {
                                var warnings=RotationRules.Check(it.Track,rows,at);
                                lines.Add(at.ToLocalTime().ToString("HH:mm:ss")+" · "+it.Track.Display);
                                lines.Add(warnings.Count>0 ? string.Join("\n",warnings.Select(x=>global::Radiofrog.Core.L.T("WARNUNG: ")+x)) : global::Radiofrog.Core.L.T("Keine Konflikte im bekannten Verlauf. Keine vollständige Freigabe."));
                                count+=warnings.Count;
                                if(it.Track.Type=="music") rows.Add(new RotationPlay{Artist=it.Track.Artist,Title=it.Track.Title,Album=it.Track.Album,At=at});
                                at=at.AddSeconds(it.Track.AirLength);lines.Add("");
                            }
                            lines.Add(count+global::Radiofrog.Core.L.T(" Hinweise. Bei fehlender Historie/Metadaten kann es weitere Konflikte geben."));return string.Join("\n",lines);
                        });
                        Post(new{type="rotation.result",id=requestId,text,summary=global::Radiofrog.Core.L.T("Ergebnis und mögliche Warnungen stehen im Prüfergebnis.")});
                    });
                    break;
                }
                case "playlist.fillInfo":
                {
                    // Für den Dialog „Sendung füllen“: passende Titel in der Bibliothek + schon geplante Sendezeit
                    var id = S("id"); var folder = S("folder");
                    bool fy = m["thisYear"] != null && m["thisYear"].Type == JTokenType.Boolean && m.Value<bool>("thisYear");
                    bool fx = m["noXmas"] != null && m["noXmas"].Type == JTokenType.Boolean && m.Value<bool>("noXmas");
                    Task.Run(() => { PostFillInfo(id, folder, fy, fx); });
                    break;
                }
                case "playlist.fillShow":
                {
                    double total = m.Value<double>("seconds"); int mods = I("mods"); double modLen = m.Value<double>("modSeconds"); bool stops = m.Value<bool>("stops");
                    var folder = S("folder"); var mixMode = S("mixMode");
                    bool fy = m["thisYear"] != null && m["thisYear"].Type == JTokenType.Boolean && m.Value<bool>("thisYear");
                    bool fx = m["noXmas"] != null && m["noXmas"].Type == JTokenType.Boolean && m.Value<bool>("noXmas");
                    Dictionary<string, double> mix = null;
                    if (m["mix"] is JObject mo) { mix = new Dictionary<string, double>(); foreach (var p in mo.Properties()) mix[p.Name] = (double?)p.Value ?? 0; }
                    Task.Run(() => FillShow(total, mods, modLen, stops, folder, mixMode, mix, fy, fx));
                    break;
                }
                case "library.addFolder":
                {
                    var f = PickDir(m, global::Radiofrog.Core.L.T("Musikordner hinzufügen"));
                    if (f != null)
                    {
                        lock (_e.Sync) { if (!_e.Settings.LibraryFolders.Contains(f)) _e.Settings.LibraryFolders.Add(f); _e.Changed(); }
                        _w.SaveSettings();
                        _lib.Rescan(_e.Settings.LibraryFolders);
                        Post(SettingsPayload());
                    }
                    break;
                }
                case "library.removeFolder":
                {
                    var f = S("folder");
                    lock (_e.Sync) { _e.Settings.LibraryFolders.Remove(f); _e.Changed(); }
                    _w.SaveSettings();
                    _lib.Rescan(_e.Settings.LibraryFolders);
                    Post(SettingsPayload());
                    break;
                }
                case "folder.list":
                {
                    var dir = S("path"); var id = S("id");
                    Task.Run(() => Post(ListFolder(dir, id)));
                    break;
                }
                case "pickFile":
                {
                    var f = PickOpen(m, S("title") ?? global::Radiofrog.Core.L.T("Datei wählen"), AudioFilter, false)?.FirstOrDefault();
                    Post(new { type = "pickFile", id = S("id"), path = f });
                    break;
                }
                case "pickFolder":
                {
                    var f = PickDir(m, S("title") ?? global::Radiofrog.Core.L.T("Ordner wählen"));
                    Post(new { type = "pickFolder", id = S("id"), path = f });
                    break;
                }
                case "wave":
                {
                    var path = S("path");
                    Task.Run(() =>
                    {
                        var r = _e.Analyzer.Cached(path);
                        if (r == null) { _e.Analyzer.Enqueue(path); return; }
                        Post(new { type = "wave", path, peaks = r.Peaks, dur = r.Duration, auto = new { cueIn = r.CueIn, cueOut = r.CueOut, startNext = r.StartNext } });
                    });
                    break;
                }

                // ── Einstellungen ──
                case "a11y.status":
                    _w.SayStatus(S("text"),m.Value<bool?>("urgent")??false);
                    break;
                case "settings.get": Post(SettingsPayload()); break;
                case "settings.save":
                {
                    var incoming = m["settings"].ToObject<Settings>(JsonSerializer.Create(JsonFile.Settings));
                    bool audioChanged, midiChanged, srChanged;
                    lock (_e.Sync)
                    {
                        var old = _e.Settings;
                        audioChanged = old.OutputDevice != incoming.OutputDevice || old.CueDevice != incoming.CueDevice || old.MonitorDevice != incoming.MonitorDevice
                                       || old.LatencyMs != incoming.LatencyMs || JsonConvert.SerializeObject(old.Inputs) != JsonConvert.SerializeObject(incoming.Inputs) || old.InputLatencyMs != incoming.InputLatencyMs;
                        srChanged = old.ScreenReader != incoming.ScreenReader;
                        midiChanged = old.Midi.InputDevice != incoming.Midi.InputDevice || old.Midi.OutputDevice != incoming.Midi.OutputDevice || old.Midi.Profile != incoming.Midi.Profile || old.Midi.Leds != incoming.Midi.Leds;
                        // Laufzeitwerte, die die Oberfläche nicht kennt, übernehmen
                        incoming.Repair(); // nie mehr als 5 Kanäle, keine doppelten Einträge
                        incoming.LastPlaylist = old.LastPlaylist;
                        incoming.RemoteTokens = old.RemoteTokens; incoming.RemotePin = string.IsNullOrEmpty(incoming.RemotePin) ? old.RemotePin : incoming.RemotePin;
                        incoming.NotesText = old.NotesText; // Notizen ändern sich außerhalb der Einstellungen
                        incoming.TourDone = old.TourDone || incoming.TourDone;
                        _e.Settings = incoming;
                    }
                    _e.Post(() => { _e.ApplySettings(); _e.MeasureMissing(); _e.Changed(); });
                    _w.SaveSettings();
                    Remote?.Apply();
                    if (audioChanged) _audio.Start();
                    if (midiChanged) _midi.Connect();
                    _w.ApplyThemePref(incoming.Theme);
                    if (incoming.LibraryFolders.Count > 0 && _lib.Count == 0) _lib.Rescan(incoming.LibraryFolders);
                    Post(new { type = "notice", kind = "info", text = "Einstellungen gespeichert." + (audioChanged ? global::Radiofrog.Core.L.T(" Audiogeräte neu verbunden.") : "") + (srChanged ? global::Radiofrog.Core.L.T(" Der Screenreader-Modus wirkt nach einem Neustart von Radiofrog.") : "") });
                    Post(SettingsPayload());
                    break;
                }
                case "devices.refresh": _audio.Start(); _midi.Connect(); Post(SettingsPayload()); break;
                case "midi.learn":
                    _midi.Learn = (st, d1, d2) => Post(new { type = "midi.learned", status = st, data1 = d1, data2 = d2, desc = MidiRouter.Describe(st, d1, d2) });
                    break;
                case "midi.learnCancel": _midi.Learn = null; break;
                case "midi.default":
                    Post(new { type = "midi.map", map = ApcMini.DefaultMap(m.Value<bool>("mk2")) });
                    break;
                case "midi.import":
                {
                    var f = PickOpen(m, "MIDI-Belegung-Fernsteuerung importieren", new[] { "MIDI-Belegung-Export (*.ini)|*.ini", global::Radiofrog.Core.L.T("Alle Dateien|*.*") }, false)?.FirstOrDefault();
                    if (f == null) break;
                    var map = MidiRouter.ImportMappings(File.ReadAllText(f));
                    if (map.Count == 0) Post(new { type = "notice", kind = "error", text = global::Radiofrog.Core.L.T("Keine MIDI-Befehle in der Datei gefunden (Systemsteuerung → Fernsteuerung → Exportieren).") });
                    else Post(new { type = "midi.map", map, imported = map.Count });
                    break;
                }
                case "midi.export":
                {
                    var f = PickSave(m, "Belegung exportieren (MIDI-Belegung-Format)", global::Radiofrog.Core.L.T("INI-Datei (*.ini)|*.ini"), "Radiofrog-MIDI.ini");
                    if (f != null) { lock (_e.Sync) File.WriteAllText(f, MidiRouter.ExportMappings(_e.Settings.Midi.Map)); }
                    break;
                }
                case "midi.reconnect": _midi.Connect(); break;

                // ── Stream / Aufnahme / Protokoll ──
                case "stream.toggle":
                {
                    var id = S("id");
                    _e.Post(() => { var s = _e.Streams.FirstOrDefault(x => x.Config.Id == id); if (s == null) return; if (s.Running) s.Stop(); else s.Start(); _e.Changed(); });
                    break;
                }
                case "record.open": OpenFolder(_e.Recorder.Config.Folder, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "Radiofrog Aufnahmen")); break;
                case "log.open": OpenFolder(AirLog.Dir, AirLog.Dir); break;

                // ── App ──
                case "app.theme": lock (_e.Sync) _e.Settings.Theme = S("mode"); _w.ApplyThemePref(S("mode")); _w.SaveSettings(); break;
                case "tour.done": lock (_e.Sync) _e.Settings.TourDone = true; _w.SaveSettings(); break;
                case "app.toggleMixer": lock (_e.Sync) { _e.Settings.ShowMixer = !_e.Settings.ShowMixer; _e.Changed(); } _w.SaveSettings(); break;
                case "ui.prefs":
                    // kleine Ansichts-Einstellungen der nativen Oberfläche (Zoom, Cart-Regler, Intro-Countdown) sofort merken
                    lock (_e.Sync)
                    {
                        if (m["uiScale"] != null) _e.Settings.UiScale = Math.Max(0.7, Math.Min(2, m.Value<double>("uiScale")));
                        if (m["cartFaders"] != null) _e.Settings.CartFaders = m.Value<bool>("cartFaders");
                        if (m["showRamp"] != null) _e.Settings.ShowRamp = m.Value<bool>("showRamp");
                        if (m["showNotes"] != null) _e.Settings.ShowNotes = m.Value<bool>("showNotes");
                        if (m["simpleView"] != null) _e.Settings.SimpleView = m.Value<bool>("simpleView");
                        if (m["showMixLevel"] != null) _e.Settings.ShowMixLevel = m.Value<bool>("showMixLevel");
                        if (m["showMixStatus"] != null) _e.Settings.ShowMixStatus = m.Value<bool>("showMixStatus");
                        if (m["showMixDuck"] != null) _e.Settings.ShowMixDuck = m.Value<bool>("showMixDuck");
                        if (m["showMixHide"] != null) _e.Settings.ShowMixHide = m.Value<bool>("showMixHide");
                        if (m["playlistMulti"] != null) _e.Settings.PlaylistMulti = m.Value<bool>("playlistMulti");
                        if (m["playlistColumns"] != null) _e.Settings.PlaylistColumns = PlaylistColumnIds.Clean(m.Value<string>("playlistColumns"));
                        if (m["thirdPlayer"] != null) _e.SetThirdPlayer(m.Value<bool>("thirdPlayer"));
                        if (m["uiLayout"] != null) { var ul = m.Value<string>("uiLayout") ?? ""; _e.Settings.UiLayout = ul.Length == 0 || PaneLayout.Parse(ul, true) != null || PaneLayout.Parse(ul, false) != null ? ul : _e.Settings.UiLayout; }
                        if (m["fillLength"] != null) _e.Settings.FillLength = m.Value<double>("fillLength");
                        if (m["fillMods"] != null) _e.Settings.FillMods = m.Value<int>("fillMods");
                        if (m["fillModSeconds"] != null) _e.Settings.FillModSeconds = m.Value<double>("fillModSeconds");
                        if (m["fillStops"] != null) _e.Settings.FillStops = m.Value<bool>("fillStops");
                        _e.Changed();
                    }
                    _w.SaveSettings();
                    break;
                case "app.exit": _w.Close(); break;
                case "openUrl": _w.OpenUrl(S("url")); break;
                case "update.check": _ = Task.Run(async () => Post(await _upd.CheckAsync())); break;
                case "update.install":
                    _ = Task.Run(async () =>
                    {
                        string err;
                        try { err = await _upd.InstallAsync((d, t) => Post(new { type = "update.progress", loaded = d, total = t })); }
                        catch (Exception ex) { err = ex.Message; }
                        Post(err == null ? (object)new { type = "update.result", ok = true, message = global::Radiofrog.Core.L.T("Update bereit – Radiofrog schließt sich jetzt.") } : new { type = "update.result", ok = false, error = err });
                        if (err == null) _w.ForceClose();
                    });
                    break;
            }
        }

        object MusicResult(string id, LibraryQuery q)
        {
            var all = _lib.Count;
            var items = _lib.Query(q, 1000);
            string Last(long t) => t <= 0 ? "" : new DateTime(t, DateTimeKind.Utc).ToLocalTime().ToString("dd.MM.yyyy HH:mm");
            return new
            {
                type = "music.result", id, total = all, scanning = _lib.Scanning, status = _lib.Status,
                genres = _lib.Values(x => x.Genre), moods = _lib.Values(x => x.Mood),
                fields = (_e.Settings.MusicFields ?? "").Split(',', ';').Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList(),
                items = items.Select(x => new
                {
                    path = x.Path, title = x.Title, artist = x.Artist, album = x.Album, genre = x.Genre, year = x.Year, bpm = x.Bpm, dur = R(x.Duration), type = x.Type,
                    mood = x.Mood, rating = x.Rating, comment = x.Comment, plays = x.Plays, last = Last(x.LastPlayed), custom = x.Custom
                })
            };
        }

        /// <summary>„Sendung füllen“: zufällige Musik bis die Sendezeit (abzüglich Moderationen und Geplantem) voll ist.</summary>
        void FillShow(double total, int mods, double modLen, bool stops, string folder = null, string mixMode = null, Dictionary<string, double> mix = null, bool thisYear = false, bool noXmas = false)
        {
            try
            {
                mods = Math.Max(0, Math.Min(60, mods)); modLen = Math.Max(0, modLen);
                HashSet<string> inList; List<string> recent; double open;
                lock (_e.Sync)
                {
                    inList = new HashSet<string>(_e.Playlist.Select(i => i.Track.Path), StringComparer.OrdinalIgnoreCase);
                    var openItems = _e.Playlist.Where(i => i.State == ItemState.Pending || i.State == ItemState.Loaded).ToList();
                    open = openItems.Sum(i => i.Track.AirLength);
                    recent = openItems.Select(i => i.Track.Artist).Where(a => !string.IsNullOrEmpty(a)).Reverse().Take(3).Reverse().ToList();
                }
                double target = total - mods * modLen - open;
                if (target < ShowFiller.MinSong) { Post(new { type = "notice", kind = "warn", text = global::Radiofrog.Core.L.F("Kein Platz für Musik: Sendung {0}, Moderationen {1}, schon geplant {2}.",Fmt(total),Fmt(mods * modLen),Fmt(open)) }); return; }
                // Sendezeit aus der Analyse (Cue-In bis Start Next), sonst die Dauer
                double Air(LibraryEntry e)
                {
                    var a = _e.Analyzer.Cached(e.Path);
                    if (a == null || a.Duration <= 0) return e.Duration;
                    var end = a.StartNext > a.CueIn ? a.StartNext : a.CueOut > a.CueIn ? a.CueOut : a.Duration;
                    return Math.Max(1, end - a.CueIn);
                }
                var pool = Restrict(InFolder(_lib.All(), folder), thisYear, noXmas);
                var rng = new Random();
                string fg, fm; int rest; bool rested;
                lock (_e.Sync) { fg = _e.Settings.FillGenres; fm = _e.Settings.FillMoods; rest = _e.Settings.FillRestHours; rested = _e.Settings.FillPreferRested; }
                var filter = ShowFiller.MakeFilter(fg, fm, rest, DateTime.UtcNow);
                // Die Länge im Bibliotheksindex kann ungenau sein → jeden gewählten Song mit seiner echten Länge prüfen
                // und in bis zu vier Runden nachwählen, bis die Zeit voll ist
                var items = new List<PlaylistItem>();
                double used = 0;
                ShowFiller.Result res = null;
                int eligibleAll = 0;
                // sammelt Songs aus einem Teil der Bibliothek, bis tgt Sekunden voll sind
                double Collect(List<LibraryEntry> sub, double tgt, List<PlaylistItem> into)
                {
                    double u = 0;
                    for (int round = 0; round < 4 && tgt - u >= ShowFiller.MinSong; round++)
                    {
                        var r = ShowFiller.Pick(sub, tgt - u, inList, recent, rng, Air, filter, rested);
                        if (res == null) res = r;
                        if (round == 0) eligibleAll += r.Eligible;
                        if (r.Songs.Count == 0) break;
                        foreach (var e in r.Songs)
                        {
                            inList.Add(e.Path);
                            var it = _e.MakeItem(e.Path);
                            // ohne Analyse: Dauer vom Decoder statt aus den Tags (die können daneben liegen)
                            if (!it.Track.Analyzed && _e.Analyzer.Cached(e.Path) == null) { var d = _e.ProbeDuration(e.Path); if (d > 0) it.Track.Duration = d; }
                            double a = it.Track.Duration > 0 ? it.Track.AirLength : Air(e);
                            if (it.State == ItemState.Error || a <= 0 || u + a > tgt) continue;
                            into.Add(it); u += a; recent.Add(e.Artist);
                        }
                    }
                    return u;
                }
                var shortfall = new List<string>();
                var shares = new List<KeyValuePair<string, double>>();
                if (mix != null) foreach (var kv in mix) if (kv.Value > 0) shares.Add(kv);
                if (shares.Count > 0)
                {
                    var cats = new MixCategories(pool, mixMode);
                    var byCat = pool.Where(ShowFiller.Eligible).GroupBy(cats.Of).ToDictionary(g => g.Key, g => g.ToList());
                    double sum = shares.Sum(kv => kv.Value);
                    // Regler sind Prozentwerte: was unter 100 % bleibt, wird zufällig aus der ganzen Auswahl aufgefüllt
                    const string RestKey = "\u0001rest";
                    if (sum < 99.5) { shares.Add(new KeyValuePair<string, double>(RestKey, 100 - sum)); sum = 100; }
                    var parts = new List<List<PlaylistItem>>();
                    foreach (var kv in shares)
                    {
                        var part = new List<PlaylistItem>();
                        double want = target * kv.Value / sum;
                        List<LibraryEntry> sub;
                        if (kv.Key == RestKey) sub = pool.Where(ShowFiller.Eligible).ToList(); else byCat.TryGetValue(kv.Key, out sub);
                        double got = sub == null ? 0 : Collect(sub, want, part);
                        used += got;
                        if (want - got >= ShowFiller.MinSong)
                            shortfall.Add((kv.Key == RestKey ? global::Radiofrog.Core.L.T("Rest") : cats.List.FirstOrDefault(c => c.Key == kv.Key)?.Label) + " (" + Fmt(got) + " von " + Fmt(want) + ")");
                        parts.Add(part);
                    }
                    // Kategorien gleichmäßig durchmischen: jeder Teil bekommt Zufallspositionen, Interpreten möglichst nicht direkt hintereinander
                    var all = parts.SelectMany(x => x).OrderBy(_ => rng.Next()).ToList();
                    for (int i = 1; i < all.Count; i++)
                    {
                        if (!string.Equals(all[i].Track.Artist, all[i - 1].Track.Artist, StringComparison.OrdinalIgnoreCase)) continue;
                        for (int j = i + 1; j < all.Count; j++)
                            if (!string.Equals(all[j].Track.Artist, all[i - 1].Track.Artist, StringComparison.OrdinalIgnoreCase) && (i + 1 >= all.Count || !string.Equals(all[j].Track.Artist, all[i + 1].Track.Artist, StringComparison.OrdinalIgnoreCase) || j == i + 1))
                            { var t = all[i]; all[i] = all[j]; all[j] = t; break; }
                    }
                    items.AddRange(all);
                }
                else used = Collect(pool, target, items);
                res = res ?? new ShowFiller.Result();
                res.Eligible = eligibleAll;
                res.Songs = items.Select(i => new LibraryEntry { Path = i.Track.Path }).ToList();
                res.Music = used; res.Target = target;
                if (items.Count == 0)
                {
                    Post(new { type = "notice", kind = "warn", text = (thisYear || noXmas) && pool.Count == 0 ? global::Radiofrog.Core.L.T("Mit der gewählten Einschränkung (aktuelles Jahr / ohne Weihnachtslieder) liegt kein Titel in der Bibliothek. Bei „aktuelles Jahr“ helfen Jahr-Tags in den Dateien.") : WhyNoSongs(pool, res.Eligible, folder) });
                    return;
                }
                var slots = stops ? ShowFiller.ModerationSlots(items.Count, mods) : new List<int>();
                foreach (var i in slots) items[i].StopAfter = true;
                _e.Post(() => _e.Insert(-1, items));
                var text = global::Radiofrog.Core.L.F("{0} Songs eingefügt, zusammen {1}. Mit Moderationen ({2} × {3}) und schon Geplantem sind es {4} von {5}",items.Count,Fmt(res.Music),mods,Fmt(modLen),Fmt(open + res.Music + mods * modLen),Fmt(total))
                           + (res.Left >= 1 ? $" – {Fmt(res.Left)} bleiben frei." : ".")
                           + (slots.Count > 0 ? global::Radiofrog.Core.L.F(" Die Automation hält an {0} Stellen für die Moderation an.",slots.Count) : "")
                           + (shortfall.Count > 0 ? global::Radiofrog.Core.L.T(" Nicht voll geworden: ") + string.Join(", ", shortfall) + "." : "");
                Post(new { type = "notice", kind = "info", text });
            }
            catch (Exception ex) { Post(new { type = "notice", kind = "error", text = global::Radiofrog.Core.L.T("Sendung füllen: ") + ex.Message }); }
        }

        /// <summary>Auswahl einschränken: nur aktuelles Jahr und/oder ohne Weihnachtslieder.</summary>
        static List<LibraryEntry> Restrict(List<LibraryEntry> all, bool thisYear, bool noXmas = false)
        {
            if (noXmas) all = all.Where(e => !ChristmasFilter.Is(e)).ToList();
            if (thisYear) { var y = DateTime.Now.Year; all = all.Where(e => e.EffYear() == y).ToList(); }
            return all;
        }

        void PostFillInfo(string id, string folder, bool thisYear, bool noXmas)
        {
            var all0 = InFolder(_lib.All(), folder);
            int yearCount = all0.Count(e => ShowFiller.Eligible(e) && e.EffYear() == DateTime.Now.Year);
            int xmasCount = all0.Count(e => ShowFiller.Eligible(e) && ChristmasFilter.Is(e));
            var all = Restrict(all0, thisYear, noXmas);
            var catsD = new MixCategories(all, "decade"); var catsG = new MixCategories(all, "genre");
            object CatList(MixCategories c) => c.List.Select(x => new { key = x.Key, label = x.Label, count = x.Count }).ToList();
            double open;
            lock (_e.Sync) open = _e.Playlist.Where(i => i.State == ItemState.Pending || i.State == ItemState.Loaded).Sum(i => i.Track.AirLength);
            Post(new
            {
                type = "playlist.fillInfo", id, open = R(open),
                eligible = all.Count(ShowFiller.Eligible),
                untagged = all.Count(e => (e.Type ?? "music") == "music" && e.Tagged != true),
                scanning = _lib.Scanning, library = all.Count,
                year = DateTime.Now.Year, yearCount, xmasCount,
                decades = CatList(catsD), genres = CatList(catsG),
            });
        }

        /// <summary>Nur Titel in diesem Ordner (samt Unterordnern); leer = ganze Bibliothek.</summary>
        static List<LibraryEntry> InFolder(List<LibraryEntry> all, string folder)
        {
            if (string.IsNullOrWhiteSpace(folder)) return all;
            var f = folder.Trim().TrimEnd('\\', '/');
            var cmp = System.IO.Path.DirectorySeparatorChar == (char)92 ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            return all.Where(e => e.Path != null && e.Path.Length > f.Length + 1 && e.Path.StartsWith(f, cmp) && (e.Path[f.Length] == '\\' || e.Path[f.Length] == '/')).ToList();
        }

        /// <summary>Genauer Grund, warum „Sendung füllen“ keine Songs findet.</summary>
        string WhyNoSongs(List<LibraryEntry> pool, int eligibleNow, string folder = null)
        {
            if (!string.IsNullOrWhiteSpace(folder) && pool.Count == 0 && _e.Settings.LibraryFolders.Count > 0 && !_lib.Scanning)
                return global::Radiofrog.Core.L.F("Im Ordner „{0}“ liegen keine Titel der Bibliothek. „Sendung füllen“ nimmt nur Ordner, die zur Bibliothek gehören (Systemsteuerung › Bibliothek).", System.IO.Path.GetFileName(folder.TrimEnd('\\', '/')) is var n && n.Length > 0 ? n : folder);
            if (_e.Settings.LibraryFolders.Count == 0) return global::Radiofrog.Core.L.T("Die Bibliothek hat noch keinen Ordner. Unter Systemsteuerung › Bibliothek den Musikordner hinzufügen – „Sendung füllen“ nimmt die Songs aus der Bibliothek, nicht aus dem Reiter „Ordner“.");
            if (_lib.Scanning) return global::Radiofrog.Core.L.F("Die Bibliothek wird gerade eingelesen ({0}). Bitte gleich noch einmal „Füllen“.",_lib.Status);
            if (pool.Count == 0) return global::Radiofrog.Core.L.T("In den Bibliotheksordnern wurden keine Audiodateien gefunden. Ordner unter Systemsteuerung › Bibliothek prüfen.");
            if (pool.Any(e => e.Tagged == null)) { _lib.Rescan(_e.Settings.LibraryFolders); return global::Radiofrog.Core.L.T("Die Bibliothek wird einmal neu eingelesen (für die Metadaten-Prüfung). Bitte in ein paar Minuten noch einmal „Füllen“."); }
            var music = pool.Where(e => (e.Type ?? "music") == "music").ToList();
            if (music.Count == 0) return global::Radiofrog.Core.L.F("Alle {0} Titel gelten als Jingle, Werbung oder Nachrichten – Radiofrog erkennt das an Ordnernamen wie „Jingles“ oder „Werbung“. Musik bitte in einen eigenen Ordner.",pool.Count);
            var tagged = music.Count(e => e.Tagged == true && !string.IsNullOrWhiteSpace(e.Artist) && !string.IsNullOrWhiteSpace(e.Title));
            if (tagged == 0) return global::Radiofrog.Core.L.F("Bei keinem der {0} Musiktitel stehen Interpret und Titel in den Metadaten (Tags). Mit einem Tag-Editor (z. B. Mp3tag) ergänzen.",music.Count);
            var len = music.Count(e => e.Tagged == true && e.Duration >= ShowFiller.MinSong && e.Duration <= ShowFiller.MaxSong);
            if (len == 0) return global::Radiofrog.Core.L.T("Die getaggten Musiktitel sind alle kürzer als 1 Minute oder länger als 15 Minuten.");
            if (eligibleNow == 0 && (!string.IsNullOrWhiteSpace(_e.Settings.FillGenres) || !string.IsNullOrWhiteSpace(_e.Settings.FillMoods) || _e.Settings.FillRestHours > 0))
                return global::Radiofrog.Core.L.T("Kein Song erfüllt die Auswahl für „Sendung füllen“ (Genre, Stimmung, Ruhezeit). Die Auswahl steht unter Einstellungen › Bibliothek.");
            if (eligibleNow == 0) return global::Radiofrog.Core.L.T("Alle passenden Songs der Bibliothek stehen schon in der Playlist.");
            return global::Radiofrog.Core.L.T("Kein Song passt in die verbleibende Zeit.");
        }

        static string Fmt(double sec)
        {
            var t = TimeSpan.FromSeconds(Math.Max(0, Math.Round(sec)));
            return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
        }

        // Datei-Auswahl: Hat die Oberfläche den Pfad schon mitgeschickt (Linux/GTK wählt selbst), wird er genommen,
        // sonst zeigt der Host seinen Dialog (Windows).
        static string[] Given(JObject m)
        {
            var list = m["paths"]?.Type == JTokenType.Array ? m["paths"].ToObject<string[]>() : null;
            if (list != null && list.Length > 0) return list;
            var one = m.Value<string>("path");
            return string.IsNullOrEmpty(one) ? null : new[] { one };
        }
        /// <summary>Name des Senders, der gerade verbunden ist: das Feld „Name“ des Streams. Läuft keiner, der erste eingeschaltete Stream, sonst der Sendername.</summary>
        string BroadcastName()
        {
            var live = _e.Streams.FirstOrDefault(s => s.Status == "online") ?? _e.Streams.FirstOrDefault(s => s.Running) ?? _e.Streams.FirstOrDefault(s => s.Config.Enabled);
            var name = live?.Config.Name;
            return string.IsNullOrWhiteSpace(name) ? _e.Settings.StationName : name.Trim();
        }

        string[] PickOpen(JObject m, string title, string[] filters, bool multi) => Given(m) ?? _w.OpenFiles(title, filters, multi);
        string PickSave(JObject m, string title, string filter, string name) => Given(m)?[0] ?? _w.SaveFile(title, filter, name);
        string PickDir(JObject m, string title) => Given(m)?[0] ?? _w.PickFolder(title);

        Player PlayerByName(string n) => _e.Players.FirstOrDefault(p => p.Name == n);

        /// <summary>Seite/Taste aus der Oberfläche prüfen (nie blind indizieren).</summary>
        bool ValidCart(int page, int index) => page >= 0 && page < _e.Carts.Pages.Count && index >= 0 && index < 64;

        void AddToPlaylist(List<string> paths, int index)
        {
            if (paths.Count == 0) return;
            var lists = paths.Where(p => p.EndsWith(".m3u", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase)).ToList();
            var audio = paths.Except(lists).ToList();
            // Tags lesen kann bei vielen Dateien dauern → im Hintergrund
            Task.Run(() =>
            {
                var items = new List<PlaylistItem>();
                foreach (var l in lists) { try { items.AddRange(_e.ReadM3u(l)); } catch (Exception ex) { Post(new { type = "notice", kind = "error", text = Path.GetFileName(l) + ": " + ex.Message }); } }
                items.AddRange(audio.Select(p => _e.MakeItem(p)));
                _e.Post(() => _e.Insert(index, items));
            });
        }

        void LoadM3u(string file, bool append)
        {
            Task.Run(() =>
            {
                try
                {
                    var items = _e.ReadM3u(file);
                    _e.Post(() =>
                    {
                        if (!append) _e.Clear();
                        _e.Insert(-1, items);
                        _e.Settings.LastPlaylist = file;
                        int missing = items.Count(i => i.State == ItemState.Error);
                        _e.Say(missing > 0 ? "warn" : "info", items.Count + global::Radiofrog.Core.L.T(" Titel geladen") + (missing > 0 ? ", " + missing + global::Radiofrog.Core.L.T(" Dateien fehlen") : "") + ".");
                    });
                }
                catch (Exception ex) { Post(new { type = "notice", kind = "error", text = ex.Message }); }
            });
        }

        void AssignCarts(int page, int index, List<string> paths, List<double[]> cues = null)
        {
            // cues laufen parallel zu paths: erst nach dem Filtern der Dateien zuordnen
            var cueByPath = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase);
            if (cues != null) for (int k = 0; k < paths.Count && k < cues.Count; k++) if (cues[k] != null && cues[k].Length >= 2) cueByPath[paths[k]] = cues[k];
            paths = paths.Where(TrackInfo.IsAudioFile).ToList();
            if (paths.Count == 0 || !ValidCart(page, index)) return;
            Task.Run(() =>
            {
                var tags = paths.Select(Library.ReadTags).ToList();
                _e.Post(() =>
                {
                    // mehrere Dateien: nacheinander auf die folgenden freien/aktuellen Tasten
                    int ix = index;
                    foreach (var t in tags)
                    {
                        if (ix >= 64) break;
                        var slot = _e.Carts.Slot(page, ix);
                        if (slot == null) break;
                        slot.Path = t.Path;
                        slot.Lufs = _e.Analyzer.Cached(t.Path)?.Lufs;
                        if (!slot.Lufs.HasValue) _e.Analyzer.Enqueue(t.Path);
                        slot.Title = string.IsNullOrEmpty(t.Artist) || t.Type != "music" ? t.Title : t.Artist + " – " + t.Title;
                        slot.Duration = t.Duration;
                        // Schnitt übernehmen: erst der aus der Playlist mitgegebene, sonst der für die Datei gemerkte
                        // (Cue-Editor), sonst volle Länge. Vorher blieb die Taste immer auf der ganzen Datei.
                        slot.CueIn = 0; slot.CueOut = -1;
                        if (cueByPath.TryGetValue(t.Path, out var cc))
                        {
                            double dur = t.Duration > 0 ? t.Duration : double.MaxValue;
                            if (!double.IsNaN(cc[0]) && cc[0] > 0 && cc[0] < dur) slot.CueIn = cc[0];
                            if (!double.IsNaN(cc[1]) && cc[1] > slot.CueIn + 0.5 && cc[1] <= dur + 0.01) slot.CueOut = cc[1];
                        }
                        else
                        {
                            var saved = new TrackInfo { Path = t.Path, Duration = t.Duration, Type = t.Type };
                            if (_e.Analyzer.ApplySavedCues(saved))
                            {
                                if (saved.CueIn > 0 && saved.CueIn < t.Duration) slot.CueIn = saved.CueIn;
                                if (saved.CueOut > slot.CueIn + 0.5 && saved.CueOut <= t.Duration + 0.01) slot.CueOut = saved.CueOut;
                            }
                        }
                        if (slot.CueOut > 0 || slot.CueIn > 0) slot.Duration = (slot.CueOut > 0 ? slot.CueOut : t.Duration) - slot.CueIn;
                        if (string.IsNullOrEmpty(slot.Color)) slot.Color = t.Type == "jingle" ? "#0078d4" : t.Type == "ad" ? "#ca5010" : t.Type == "news" ? "#8764b8" : "";
                        ix++;
                    }
                    _e.Changed();
                });
            });
        }

        static void ApplyTrack(TrackInfo t, JObject j)
        {
            if (j == null) return;
            if (j["title"] != null) t.Title = j.Value<string>("title");
            if (j["artist"] != null) t.Artist = j.Value<string>("artist");
            if (j["album"] != null) t.Album = j.Value<string>("album");
            if (j["type"] != null) t.Type = j.Value<string>("type");
            if (j["cueIn"] != null) t.CueIn = Math.Max(0, j.Value<double>("cueIn"));
            if (j["intro"] != null) t.Intro = j.Value<double>("intro");
            if (j["fadeOut"] != null) t.FadeOut = j.Value<double>("fadeOut");
            if (j["startNext"] != null) t.StartNext = j.Value<double>("startNext");
            if (j["cueOut"] != null) t.CueOut = j.Value<double>("cueOut");
            if (j["gain"] != null) t.GainDb = j.Value<double>("gain");
            // Unsinnige Werte (Ende vor Anfang, NaN) abfangen – sonst wäre der Titel sofort „zu Ende“
            double dur = t.Duration > 0 ? t.Duration : double.MaxValue;
            if (double.IsNaN(t.CueIn) || t.CueIn < 0) t.CueIn = 0;
            if (double.IsNaN(t.CueOut) || t.CueOut <= t.CueIn + 0.5 || t.CueOut > dur) t.CueOut = -1;
            if (t.CueIn >= t.EffectiveCueOut - 0.5) t.CueIn = 0;
            if (double.IsNaN(t.StartNext) || t.StartNext <= t.CueIn) t.StartNext = -1;
            if (double.IsNaN(t.FadeOut) || t.FadeOut <= t.CueIn || t.FadeOut >= t.EffectiveCueOut) t.FadeOut = -1;
            if (double.IsNaN(t.Intro) || t.Intro <= t.CueIn || t.Intro >= t.EffectiveCueOut) t.Intro = -1;
            if (double.IsNaN(t.GainDb)) t.GainDb = 0;
            t.GainDb = Math.Max(-30, Math.Min(12, t.GainDb));
            if (Array.IndexOf(new[] { "music", "jingle", "ad", "news", "voice", "other" }, t.Type) < 0) t.Type = "music";
            t.Analyzed = true; // manuell bearbeitet → Analyse überschreibt nicht mehr
        }

        object ListFolder(string dir, string id)
        {
            try
            {
                if (string.IsNullOrEmpty(dir))
                {
                    var roots = new List<object>();
                    foreach (var f in _e.Settings.LibraryFolders) roots.Add(new { name = f, path = f, dir = true });
                    roots.Add(new { name = global::Radiofrog.Core.L.T("Musik"), path = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), dir = true });
                    if (Path.DirectorySeparatorChar == '/')
                    {
                        // Linux: Persönlicher Ordner und eingehängte Datenträger statt aller Systemmounts (/proc, /sys …)
                        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                        roots.Add(new { name = global::Radiofrog.Core.L.T("Persönlicher Ordner"), path = home, dir = true });
                        foreach (var media in new[] { "/media/" + Environment.UserName, "/run/media/" + Environment.UserName, "/mnt" })
                            try { if (Directory.Exists(media)) foreach (var d in Directory.GetDirectories(media)) roots.Add(new { name = Path.GetFileName(d), path = d, dir = true }); } catch { }
                        roots.Add(new { name = global::Radiofrog.Core.L.T("Dateisystem"), path = "/", dir = true });
                    }
                    else foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady)) roots.Add(new { name = d.Name + (string.IsNullOrEmpty(d.VolumeLabel) ? "" : " (" + d.VolumeLabel + ")"), path = d.RootDirectory.FullName, dir = true });
                    return new { type = "folder.list", id, path = "", items = roots };
                }
                var di = new DirectoryInfo(dir);
                var items = di.GetDirectories().Where(d => (d.Attributes & FileAttributes.Hidden) == 0 && !d.Name.StartsWith(".")).OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).Select(d => (object)new { name = d.Name, path = d.FullName, dir = true })
                    .Concat(di.GetFiles().Where(f => TrackInfo.IsAudioFile(f.Name)).OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).Select(f => (object)new { name = f.Name, path = f.FullName, dir = false }))
                    .ToList();
                return new { type = "folder.list", id, path = dir, parent = di.Parent?.FullName, items };
            }
            catch (Exception ex) { return new { type = "folder.list", id, path = dir, error = ex.Message, items = new object[0] }; }
        }

        void OpenFolder(string folder, string fallback)
        {
            var dir = string.IsNullOrWhiteSpace(folder) ? fallback : folder;
            try { Directory.CreateDirectory(dir); _w.OpenFolder(dir); } catch { }
        }

        object SettingsPayload()
        {
            Settings copy;
            lock (_e.Sync) copy = JsonConvert.DeserializeObject<Settings>(JsonConvert.SerializeObject(_e.Settings, JsonFile.Settings), JsonFile.Settings);
            return new
            {
                type = "settings",
                settings = copy,
                outputs = _audio.Outputs(),
                captures = _audio.Captures(),
                midiIn = _midi.InputDevices(),
                midiOut = _midi.OutputDevices(),
                commands = Engine.KnownCommands,
                version = typeof(Bridge).Assembly.GetName().Version.ToString(3),
                arch = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? "arm64" : "x64",
                paths = new { data = Settings.Dir, log = AirLog.Dir },
            };
        }
    }
}
