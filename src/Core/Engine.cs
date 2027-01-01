using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Radiofrog.Core
{
    /// <summary>
    /// Zentrale Steuerung: Playlist + Automation, Player, Cartwall, Eingänge, Streams, Aufnahme.
    /// Alles Verändernde läuft auf einem eigenen Steuer-Thread (MTA, wichtig für Media Foundation);
    /// die Oberfläche liest Zustände unter <see cref="Sync"/>.
    /// </summary>
    public sealed partial class Engine : IDisposable
    {
        public readonly int Rate;
        public readonly Player A, B;
        /// <summary>Dritter Player; null, solange er ausgeschaltet ist.</summary>
        public Player C { get; private set; }
        public readonly Player EditorPreview;
        public readonly PlayerList Players;
        public readonly Cartwall Carts;
        public readonly List<InputChannel> Inputs;
        public readonly Mixer Mixer;
        public readonly List<StreamClient> Streams = new List<StreamClient>();
        public readonly Recorder Recorder;
        public readonly AirLog Log;
        public readonly Analyzer Analyzer;
        public Settings Settings;
        public readonly RotationLedger Rotation = new RotationLedger();
        public readonly List<PlaylistItem> Playlist = new List<PlaylistItem>();
        public bool Automation;
        /// <summary>Auto-Weiter (Assist): nach dem laufenden Titel startet genau einmal der nächste, ohne Automation.</summary>
        public bool AutoNext;
        /// <summary>Sekunden Stille auf Sendung, solange der Stille-Alarm läuft (0 = kein Alarm).</summary>
        public int SilenceAlarmSeconds { get; private set; }
        long _silenceNextWarn, _rescueNext;
        /// <summary>Nur für Tests: verbundenen Encoder vortäuschen (Stille-Retter).</summary>
        public Func<bool> TestEncoderOnline;
        readonly Dictionary<string, string> _streamState = new Dictionary<string, string>();
        /// <summary>onair = Carts auf Sendung, pfl = Carts nur im Vorhören.</summary>
        public string CartMode { get => Carts.Pfl ? "pfl" : "onair"; set => Carts.Pfl = value == "pfl"; }
        public readonly object Sync = new object();
        /// <summary>Wird bei jeder Änderung an Playlist/Cartwall/Einstellungen hochgezählt (Oberfläche lädt dann neu).</summary>
        public int Revision { get; private set; }
        public event Action<string, string> Notice;      // (art, text) – info | warn | error
        public event Action<TrackInfo> NowPlaying;

        readonly IDecoderFactory _dec;
        readonly IEncoderFactory _enc;
        public IEncoderFactory Encoders => _enc;
        /// <summary>Lautheitsausgleich wie auf Sendung (für Studio-Export).</summary>
        public Loudness Loudness => A.Loudness;
        readonly BlockingCollection<Action> _queue = new BlockingCollection<Action>();
        readonly Thread _thread;
        volatile bool _running = true;
        readonly Random _rnd = new Random();
        List<string> _fillPool; DateTime _fillPoolAt;
        readonly Queue<string> _recentFill = new Queue<string>();

        public Engine(int rate, Settings settings, IDecoderFactory dec, IEncoderFactory enc, bool startThread = true)
        {
            Rate = rate; Settings = settings; _dec = dec; _enc = enc;
            A = new Player("A", rate); B = new Player("B", rate);
            Players = new PlayerList(A, B);
            if (settings.ThirdPlayer) { C = new Player("C", rate); Players.Add(C); }
            Carts = new Cartwall(rate, dec);
            Inputs = Enumerable.Range(1, 5).Select(i => new InputChannel(i, rate)).ToList();
            EditorPreview = new Player("Cue-Editor", rate);
            Mixer = new Mixer(rate, Players, Carts, Inputs) { EditorPreview = EditorPreview };
            Recorder = new Recorder(enc, rate);
            Mixer.AddTap(Recorder);
            Log = new AirLog();
            Analyzer = new Analyzer(dec, this);
            Carts.Started += s => Log.Add("Cart", s.Title ?? Path.GetFileNameWithoutExtension(s.Path), "", s.Path);
            ApplySettings();
            if (startThread)
            {
                _thread = new Thread(Loop) { IsBackground = true, Name = "Radiofrog-Steuerung" };
                try { _thread.SetApartmentState(ApartmentState.MTA); } catch { }
                _thread.Start();
            }
        }

        public void Changed() => Revision++;
        public void Say(string kind, string text) => Notice?.Invoke(kind, text);

        /// <summary>Aktion auf dem Steuer-Thread ausführen.</summary>
        public void Post(Action a) { if (_thread == null) { lock (Sync) Safe(a); } else _queue.Add(a); }

        /// <summary>Wie Post, wartet aber auf das Ergebnis.</summary>
        public T Invoke<T>(Func<T> f)
        {
            if (_thread == null || Thread.CurrentThread == _thread) { lock (Sync) return f(); }
            T result = default; Exception err = null;
            using (var done = new ManualResetEventSlim())
            {
                _queue.Add(() => { try { result = f(); } catch (Exception ex) { err = ex; } finally { done.Set(); } });
                if (!done.Wait(15000)) throw new TimeoutException(global::Radiofrog.Core.L.T("Steuerung antwortet nicht"));
            }
            if (err != null) throw err;
            return result;
        }

        void Loop()
        {
            var last = Environment.TickCount;
            while (_running)
            {
                if (_queue.TryTake(out var a, 20)) lock (Sync) Safe(a);
                if (Environment.TickCount - last >= 20 || _queue.Count == 0)
                {
                    last = Environment.TickCount;
                    lock (Sync) Safe(Tick);
                }
            }
        }

        void Safe(Action a)
        {
            try { a(); }
            catch (Exception ex) { Say("error", ex.Message); }
        }

        /// <summary>Einstellungen auf Mischpult/Kanäle übertragen (Geräte richtet die Windows-Schicht ein).</summary>
        public void ApplySettings()
        {
            var s = Settings;
            try { ApplyListenerSettings(); } catch { }
            Mixer.Master = s.Master;
            Mixer.LimiterOn = s.Limiter;
            Mixer.MonitorMics = s.MonitorMics;
            Mixer.MonitorMusicDuck = s.MonitorMusicDuck; Mixer.MonitorMusicDb = Math.Max(-40, Math.Min(0, s.MonitorMusicDb));
            Mixer.GuestFeedByKey = s.GuestFeedByKey;
            Mixer.Agc.On = s.Agc; Mixer.Agc.TargetLufs = s.AgcTargetLufs;
            { double rg = Math.Max(1, Math.Min(12, s.AgcMaxDb)); Mixer.Agc.MaxGainDb = rg; Mixer.Agc.MinGainDb = -rg; Mixer.Agc.UpDbPerSec = 0.6; Mixer.Agc.DownDbPerSec = 1.8; }
            foreach (var inp in Inputs) { inp.Agc.On = s.MicAgc; inp.Agc.TargetLufs = s.MicAgcTargetLufs; }
            Mixer.AutoTalkover = s.AutoTalkover;
            Mixer.TalkoverDb = s.TalkoverDb;
            Mixer.TalkoverAttack = Math.Max(0.01, s.TalkoverAttack);
            Mixer.TalkoverRelease = Math.Max(0.01, s.TalkoverRelease);
            Mixer.PflLevel = s.PflLevel;
            if (s.ThirdPlayer != (C != null)) SetThirdPlayer(s.ThirdPlayer);
            A.Fader = s.FaderA; B.Fader = s.FaderB; if (C != null) C.Fader = s.FaderC; Carts.Fader = s.FaderCarts;
            Carts.Exclusive = s.CartExclusive;
            var norm = new Loudness { On = s.Normalize, TargetLufs = s.TargetLufs, MaxBoost = s.MaxBoostDb };
            A.Loudness = norm; B.Loudness = norm; if (C != null) C.Loudness = norm;
            Carts.Loudness = new Loudness { On = s.Normalize && s.NormalizeCarts, TargetLufs = s.TargetLufs, MaxBoost = s.MaxBoostDb };
            while (Carts.Pages.Count < s.CartPages) Carts.Pages.Add(new CartPage { Name = global::Radiofrog.Core.L.T("Seite ") + (Carts.Pages.Count + 1) });
            if (Carts.CurrentPage >= s.CartPages) Carts.CurrentPage = 0;
            for (int i = 0; i < Inputs.Count && i < s.Inputs.Count; i++)
            {
                var c = s.Inputs[i]; var inp = Inputs[i];
                inp.Name = string.IsNullOrWhiteSpace(c.Name) ? inp.Name : c.Name;
                inp.GainDb = c.GainDb; inp.Fader = c.Fader; inp.Ducks = c.Ducks;
                inp.IsLoopback = c.Loopback; inp.Denoise.Level = Math.Max(0, Math.Min(3, c.Denoise));
                inp.TargetLatency = Math.Max(0.01, s.InputLatencyMs / 1000.0);
            }
            Recorder.Config = s.Recorder;
            Analyzer.Configure(s);
            SyncStreams();
        }

        StreamClient NewStream(StreamConfig c)
        {
            var st = new StreamClient(c, _enc, Rate);
            return st;
        }

        void SyncStreams()
        {
            // Streams, deren Konfiguration verschwunden ist, beenden; neue anlegen
            foreach (var st in Streams.ToList())
                if (!Settings.Streams.Any(c => c.Id == st.Config.Id)) { st.Stop(); Mixer.RemoveTap(st); Streams.Remove(st); }
            foreach (var c in Settings.Streams)
            {
                var st = Streams.FirstOrDefault(x => x.Config.Id == c.Id);
                if (st != null && !ReferenceEquals(st.Config, c) && StreamClient.ConnectionKey(st.Config) == StreamClient.ConnectionKey(c))
                {
                    // nur Titelanzeige/Name o. Ä. geändert – laufende Sendung NICHT unterbrechen
                    st.Config = c;
                }
                else if (st != null && !ReferenceEquals(st.Config, c))
                {
                    bool was = st.Running;
                    st.Stop(); Mixer.RemoveTap(st); Streams.Remove(st);
                    st = NewStream(c); Streams.Add(st); Mixer.AddTap(st);
                    if (was && c.Enabled) st.Start();
                }
                else if (st == null) { st = NewStream(c); Streams.Add(st); Mixer.AddTap(st); }
            }
        }

        // ══════════════════════ Playlist ══════════════════════

        public PlaylistItem FindItem(string id) => Playlist.FirstOrDefault(i => i.Id == id);

        public PlaylistItem MakeItem(string path, TrackInfo meta = null)
        {
            var t = meta?.Clone() ?? Library.ReadTags(path);
            t.Path = path;
            var cached = Analyzer.Cached(path);
            // von Hand gesetzte Cue-Punkte (Intro usw.) dieser Datei haben Vorrang
            if (Analyzer.ApplySavedCues(t)) { if (t.Duration <= 0 && cached != null) t.Duration = cached.Duration; }
            else if (cached != null && !t.Analyzed) Analyzer.ApplyCues(t, cached);
            if (cached != null) t.Lufs = cached.Lufs;
            var item = new PlaylistItem { Track = t };
            if (cached == null && (Settings.AutoAnalyze || Settings.Normalize)) Analyzer.Enqueue(path);
            return item;
        }

        /// <summary>Echte Dauer vom Decoder (öffnet die Datei, dekodiert nicht). 0 = unbekannt.</summary>
        public double ProbeDuration(string path)
        {
            try { using (var s = _dec.Open(path)) return s.TotalTime.TotalSeconds; }
            catch { return 0; }
        }

        public IDecoderFactory Decoders => _dec;

        string SenderName(string id) => Settings.Streams.FirstOrDefault(c => c.Id == id)?.Name ?? id;

        /// <summary>Längenunterschied (Sekunden), bis zu dem Dateien als gleich lang gelten (ein MP3-Frame ≈ 26 ms).</summary>
        public const double PackageTolerance = 0.03;

        /// <summary>
        /// Soundpaket anlegen: ein Eintrag, hinter dem für jeden Sender eine eigene Datei liegt. Die Dateien dürfen verschieden lang sein. Liefert null und die Fehlermeldung in <paramref name="error"/>, wenn es nicht passt.
        /// </summary>
        public PlaylistItem CreatePackage(string title, Dictionary<string, string> files, out string error)
        {
            error = null;
            files = (files ?? new Dictionary<string, string>()).Where(kv => !string.IsNullOrWhiteSpace(kv.Value)).ToDictionary(kv => kv.Key, kv => kv.Value);
            if (files.Count < 2) { error = global::Radiofrog.Core.L.T("Ein Soundpaket braucht für mindestens zwei Sender eine Datei."); return null; }
            var lens = new Dictionary<string, double>();
            foreach (var kv in files)
            {
                double d = ProbeDuration(kv.Value);
                if (d <= 0) { error = global::Radiofrog.Core.L.F("Datei für {0} lässt sich nicht lesen: {1}", SenderName(kv.Key), Path.GetFileName(kv.Value)); return null; }
                lens[kv.Key] = d;
            }
            // Das Programm geht weiter, sobald die kürzeste Datei zu Ende ist; die Sender mit längerer Datei laufen danach zeitversetzt.
            var first = lens.OrderBy(kv => kv.Value).First().Key;
            var item = MakeItem(files[first]);
            if (item == null) { error = global::Radiofrog.Core.L.T("Datei lässt sich nicht lesen."); return null; }
            item.Track.Package = files;
            if (!string.IsNullOrWhiteSpace(title)) { item.Track.Title = title.Trim(); item.Track.Artist = ""; }
            item.Track.Type = "jingle";
            return item;
        }

        public void Insert(int index, IEnumerable<PlaylistItem> items)
        {
            var list = items.ToList();
            if (index < 0 || index > Playlist.Count) index = Playlist.Count;
            Playlist.InsertRange(index, list);
            if (Rotation.Station.Length > 0)
            {
                var rows = Rotation.Snapshot(); var at=DateTimeOffset.UtcNow; int shown=0;
                foreach(var planned in Playlist.Where(i=>i.State==ItemState.Pending || i.State==ItemState.Loaded).Take(500))
                {
                    if (list.Contains(planned) && shown < 3)
                    {
                        var warnings=RotationRules.Check(planned.Track,rows,at);
                        if(warnings.Count>0) { Say("warn", "laut.fm – "+planned.Track.Display+": "+string.Join(" ",warnings)); shown++; }
                    }
                    if(planned.Track.Type=="music") rows.Add(new RotationPlay{Artist=planned.Track.Artist,Title=planned.Track.Title,Album=planned.Track.Album,At=at});
                    at=at.AddSeconds(planned.Track.AirLength);
                }
            }
            Changed();
            ReconcileLoaded();
        }

        public void Move(string id, int newIndex)
        {
            var it = FindItem(id);
            if (it == null) return;
            Playlist.Remove(it);
            newIndex = Math.Max(0, Math.Min(newIndex, Playlist.Count));
            Playlist.Insert(newIndex, it);
            // ein geladener, aber noch nicht gestarteter Titel, der jetzt nicht mehr „als Nächstes“ dran ist, wird neu geladen
            ReconcileLoaded();
            Changed();
        }

        /// <summary>
        /// Einen Eintrag in einzelne O-Töne aufteilen: je Abschnitt ein eigener Eintrag mit Cue-In/Cue-Out, Datei bleibt unverändert.
        /// Gibt die Zahl der neuen Einträge zurück (0 = nicht möglich, z. B. weil der Titel läuft).
        /// </summary>
        public int SplitIntoSoundBites(string id, IList<(double In, double Out)> segments, bool stopAfter)
        {
            var it = FindItem(id);
            if (it == null || segments == null || segments.Count == 0) return 0;
            var p = PlayerOf(it);
            if (p != null)
            {
                if (p.IsOnAir) { Say("warn", global::Radiofrog.Core.L.T("Läuft gerade – erst stoppen.")); return 0; }
                p.Unload()?.Dispose();
            }
            int index = Playlist.IndexOf(it);
            var name = string.IsNullOrWhiteSpace(it.Track.Title) ? it.Track.FileName : it.Track.Title;
            var parts = segments.Select((s, i) =>
            {
                var t = it.Track.Clone();
                t.CueIn = Math.Max(0, s.In); t.CueOut = Math.Min(t.Duration > 0 ? t.Duration : s.Out, s.Out); t.StartNext = t.CueOut; t.Intro = -1; t.FadeOut = -1;
                t.Segment = i + 1; t.Analyzed = true;
                t.Title = global::Radiofrog.Core.L.F("{0} – O-Ton {1}", name, i + 1);
                if (t.Type == "music") t.Type = "voice";
                return new PlaylistItem { Track = t, StopAfter = stopAfter };
            }).ToList();
            Playlist.Remove(it);
            Insert(index, parts);
            Say("info", global::Radiofrog.Core.L.F("In {0} O-Töne aufgeteilt.", parts.Count));
            Fill();
            return parts.Count;
        }

        public void Remove(string id)
        {
            var it = FindItem(id);
            if (it == null) return;
            var p = PlayerOf(it);
            if (p != null)
            {
                if (p.IsOnAir) { Say("warn", global::Radiofrog.Core.L.T("Läuft gerade – erst stoppen.")); return; }
                p.Unload()?.Dispose();
            }
            Playlist.Remove(it);
            Changed();
            Fill();
        }

        public void Clear(bool keepPlaying = true)
        {
            if(!keepPlaying)Automation=false;
            foreach (var it in Playlist.ToList())
            {
                var p = PlayerOf(it);
                if (p != null && p.IsOnAir && keepPlaying) continue;
                if (p != null) { if (p.IsOnAir) p.Stop(); p.Unload()?.Dispose(); }
                Playlist.Remove(it);
            }
            Changed();
            if(!keepPlaying)Say("info",L.T("Playlist geleert. Automation ist aus."));
        }

        public void RemovePlayed()
        {
            Playlist.RemoveAll(i => i.State == ItemState.Played || i.State == ItemState.Skipped || i.State == ItemState.Error);
            Changed();
        }

        public double? CapturePreviewPosition(string path)
        {
            var p=EditorPreview;
            return p.Pfl&&string.Equals(p.Track?.Path,path,StringComparison.OrdinalIgnoreCase)?(double?)p.Position:null;
        }

        public int ReplanAll()
        {
            int count=0;
            foreach(var it in Playlist) {
                if(it.State!=ItemState.Played&&it.State!=ItemState.Skipped&&it.State!=ItemState.Error)continue;
                var player=PlayerOf(it);if(player!=null&&player.IsOnAir)continue;
                if(player!=null)player.Unload()?.Dispose();
                it.State=ItemState.Pending;it.PlayedAt=null;it.Error=null;it.Player=null;count++;
            }
            Changed();Fill();Say("info",L.F("{0} Titel wieder eingeplant.",count));return count;
        }

        Player PlayerOf(PlaylistItem it) => Players.FirstOrDefault(p => p.Item == it);

        /// <summary>Freie Player mit den nächsten offenen Titeln laden.</summary>
        public void Fill()
        {
            foreach (var p in Players)
            {
                if (p.State != PlayerState.Empty) continue;
                var next = Playlist.FirstOrDefault(i => i.State == ItemState.Pending && PlayerOf(i) == null);
                if (next == null) break;
                LoadInto(p, next);
            }
        }

        void LoadInto(Player p, PlaylistItem item)
        {
            try
            {
                var src = new Source(_dec.Open(item.Track.Path), Rate);
                Dictionary<string, Source> alts = null, inserts = null;
                if (item.Track.IsPackage)
                {
                    alts = new Dictionary<string, Source>(); inserts = new Dictionary<string, Source>();
                    foreach (var kv in item.Track.Package)
                    {
                        if (string.Equals(kv.Value, item.Track.Path, StringComparison.OrdinalIgnoreCase)) continue;
                        try
                        {
                            var other = new Source(_dec.Open(kv.Value), Rate);
                            if (Math.Abs(other.Duration - src.Duration) <= PackageTolerance) alts[kv.Key] = other;
                            else
                            {
                                // andere Länge: der Sender spielt seine Datei ganz, sein Programm wird gepuffert und kommt zeitversetzt
                                other.Seek(item.Track.CueIn);
                                inserts[kv.Key] = other;
                                var diff = other.Duration - src.Duration;
                                Say("info", global::Radiofrog.Core.L.F("Soundpaket „{0}“: {1} hat eine {2} Datei und läuft danach um {3} zeitversetzt.", item.Track.Display, SenderName(kv.Key), diff > 0 ? global::Radiofrog.Core.L.T("längere") : global::Radiofrog.Core.L.T("kürzere"), Math.Abs(diff).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " s"));
                            }
                        }
                        catch (Exception ex) { Say("error", global::Radiofrog.Core.L.F("Soundpaket „{0}“: Datei für {1} nicht lesbar – dieser Sender hört die Hauptdatei. {2}", item.Track.Display, SenderName(kv.Key), Library.FriendlyError(ex))); }
                    }
                }
                p.Load(item, src, alts, inserts)?.Dispose();
                item.State = ItemState.Loaded; item.Player = p.Name; item.Error = null;
            }
            catch (Exception ex)
            {
                item.State = ItemState.Error; item.Error = Library.FriendlyError(ex);
                Say("error", global::Radiofrog.Core.L.T("Kann nicht laden: ") + item.Track.Display + " – " + item.Error);
            }
            Changed();
        }

        /// <summary>Nach Verschieben: geladene, nicht laufende Titel prüfen, ob sie noch die nächsten sind.</summary>
        void ReconcileLoaded()
        {
            var pending = Playlist.Where(i => (i.State == ItemState.Pending || i.State == ItemState.Loaded) && (PlayerOf(i) == null || !PlayerOf(i).IsOnAir) && PlayerOf(i)?.State != PlayerState.Paused).ToList();
            var idle = Players.Where(p => !p.IsOnAir && p.State != PlayerState.Paused && !p.Pfl).ToList();
            var shouldLoad = pending.Take(idle.Count).ToList();
            foreach (var p in idle)
                if (p.Item != null && !shouldLoad.Contains(p.Item))
                {
                    p.Item.State = ItemState.Pending; p.Item.Player = null;
                    p.Unload()?.Dispose();
                }
            Fill();
        }

        /// <summary>Der Player, der als Nächstes starten würde (geladen, nicht auf Sendung, früheste Position in der Liste).</summary>
        public Player NextPlayer()
        {
            Player best = null; int bestIdx = int.MaxValue;
            foreach (var p in Players)
            {
                if (p.State != PlayerState.Loaded || p.Item == null) continue;
                int idx = Playlist.IndexOf(p.Item);
                if (idx >= 0 && idx < bestIdx) { bestIdx = idx; best = p; }
            }
            return best;
        }

        public void StartPlayer(Player p, bool fadeOthers = false, bool announce = false)
        {
            if (p.State == PlayerState.Empty || p.State == PlayerState.Error) return;
            if (fadeOthers)
                foreach (var o in Players) if (o != p && o.State == PlayerState.Playing) o.Stop(Settings.NextFade);
            bool resume = p.State == PlayerState.Paused;
            if (!resume && p.Track != null && Rotation.Station.Length > 0)
            {
                var warnings = Rotation.Check(p.Track, DateTimeOffset.UtcNow);
                if (warnings.Count > 0) Say("warn", global::Radiofrog.Core.L.T("laut.fm-Prüfung – ") + p.Track.Display + ": " + string.Join(" ", warnings));
            }
            p.Play();
            if (!resume) { p.CueMarks = p.Track != null ? CueFile.Read(p.Track.Path) : null; p.CueIndex = -1; }
            if (p.Item != null)
            {
                p.Item.State = ItemState.Playing; p.Item.PlayedAt ??= DateTime.Now;
                if (!resume) { OnAir(p.Track); RunItemActions(p.Item); }
            }
            if(p.State==PlayerState.Playing && p.Track!=null && ((!resume && Settings.Announce) || announce))
            {
                var title=string.IsNullOrWhiteSpace(p.Track.Title)?p.Track.FileName:p.Track.Title;
                Say("info",global::Radiofrog.Core.L.T("Jetzt läuft auf Player ")+p.Name+": "+title+(string.IsNullOrWhiteSpace(p.Track.Artist)?"":global::Radiofrog.Core.L.T(" von ")+p.Track.Artist)+".");
            }
            Changed();
        }

        /// <summary>Aktionen, die an einem Titel hängen: beim Start Stream trennen und/oder Aufnahme beenden.</summary>
        void RunItemActions(PlaylistItem item)
        {
            if (item == null || !(item.EndStream || item.EndRecording)) return;
            var name = item.Track?.Display ?? "";
            if (item.EndStream)
            {
                var running = Streams.Where(s => s.Running).ToList();
                foreach (var s in running) s.Stop();
                Say("info", running.Count > 0 ? global::Radiofrog.Core.L.F("Stream getrennt, weil „{0}“ gestartet ist.", name) : global::Radiofrog.Core.L.F("„{0}“ sollte den Stream trennen, aber es war keiner verbunden.", name));
            }
            if (item.EndRecording)
            {
                if (Recorder.Running) { Recorder.Stop(); Say("info", global::Radiofrog.Core.L.F("Aufnahme beendet, weil „{0}“ gestartet ist.", name)); }
                else Say("info", global::Radiofrog.Core.L.F("„{0}“ sollte die Aufnahme beenden, aber es lief keine.", name));
            }
            Changed();
        }

        /// <summary>Vorproduzierte Sendung mit Cue-Datei: beim Erreichen der nächsten Titelmarke die Titelanzeige im Stream aktualisieren.</summary>
        void CueTick()
        {
            foreach (var p in Players)
            {
                if (p.CueMarks == null || p.State != PlayerState.Playing) continue;
                int idx = CueFile.IndexAt(p.CueMarks, p.Position);
                if (idx < 0 || idx == p.CueIndex) continue;
                p.CueIndex = idx;
                var c = p.CueMarks[idx];
                var ti = new TrackInfo { Path = p.Track?.Path, Title = c.Title, Artist = c.Artist, Type = "music" };
                foreach (var s in Streams) s.UpdateMeta(ti);
                Log.Add(global::Radiofrog.Core.L.T("Musik"), c.Title, c.Artist, p.Track?.Path, 0);
                if (Settings.Announce) Say("info", global::Radiofrog.Core.L.T("Jetzt läuft: ") + c.Title + (string.IsNullOrWhiteSpace(c.Artist) ? "" : global::Radiofrog.Core.L.T(" von ") + c.Artist));
            }
        }

        void OnAir(TrackInfo t)
        {
            Recorder.Mark(t);
            Log.Add(t.Type == "music" ? global::Radiofrog.Core.L.T("Musik") : TypeName(t.Type), t.Title ?? t.FileName, t.Artist, t.Path, t.PlayLength);
            // Titel mit AD_BREAK & Co. im Namen ist selbst ein laut.fm-Werbe-Trigger
            var token = AdTriggerIn(t);
            if (token != null) { AdFromTrack(t, token); NowPlaying?.Invoke(t); return; }
            // Titelwechsel ist der beste Moment für fällige laut.fm-Werbung; der Titel folgt nach dem Trigger
            if (AdAtTrackChange(t)) { NowPlaying?.Invoke(t); return; }
            bool changed = false;
            foreach (var s in Streams) changed |= s.UpdateMeta(t);
            AdArmedConsumed(changed);
            NowPlaying?.Invoke(t);
        }

        public static string TypeName(string t)
        {
            switch (t)
            {
                case "jingle": return "Jingle";
                case "ad": return global::Radiofrog.Core.L.T("Werbung");
                case "voice": return global::Radiofrog.Core.L.T("Wort");
                case "news": return global::Radiofrog.Core.L.T("Nachrichten");
                case "other": return global::Radiofrog.Core.L.T("Sonstiges");
                default: return global::Radiofrog.Core.L.T("Musik");
            }
        }

        /// <summary>„Weiter“: nächsten Titel starten, laufenden ausblenden.</summary>
        public void Next()
        {
            var n = NextPlayer();
            if (n == null) { Fill(); n = NextPlayer(); }
            if (n == null) { Say("warn", global::Radiofrog.Core.L.T("Kein weiterer Titel in der Playlist.")); return; }
            StartPlayer(n, fadeOthers: true, announce: true);
        }

        public void StopPlayer(Player p)
        {
            if (p.IsOnAir || p.State == PlayerState.Paused) p.Stop(Settings.StopFade);
            Changed();
        }

        /// <summary>„Ausblenden“: laufenden Titel weich herunterfahren (Dauer in den Einstellungen).</summary>
        public void FadeOut(Player p)
        {
            if (p.State == PlayerState.Playing) p.Stop(Math.Max(0.1, Settings.FadeOutSeconds));
            else if (p.State == PlayerState.Paused) p.Stop();
            Changed();
        }

        /// <summary>Dritten Player ein- oder ausschalten, auch im laufenden Betrieb. Ausschalten geht nur, wenn er nicht läuft.</summary>
        public bool SetThirdPlayer(bool on)
        {
            if (on)
            {
                if (C != null) return true;
                var c = new Player("C", Rate) { Fader = Settings.FaderC };
                c.Loudness = A.Loudness;
                C = c; Players.Add(c);
                Settings.ThirdPlayer = true;
                Changed();
                return true;
            }
            if (C == null) { Settings.ThirdPlayer = false; return true; }
            if (C.IsOnAir || C.State == PlayerState.Playing || C.State == PlayerState.Paused || C.State == PlayerState.Stopping)
            {
                Settings.ThirdPlayer = true;
                Say("warn", global::Radiofrog.Core.L.T("Player C läuft noch. Erst stoppen, dann entfernen."));
                return false;
            }
            C.SetPfl(false);
            Eject(C);
            Players.Remove(C);
            C = null;
            Settings.ThirdPlayer = false;
            Changed();
            return true;
        }

        public void Eject(Player p)
        {
            if (p.IsOnAir) { Say("warn", "Player " + p.Name + global::Radiofrog.Core.L.T(" läuft – erst stoppen.")); return; }
            if (p.Item != null)
            {
                p.Item.State = p.Item.State == ItemState.Playing ? ItemState.Played : ItemState.Skipped;
                p.Item.Player = null;
            }
            p.Unload()?.Dispose();
            TrimPlayed();
            Changed();
            Fill();
        }

        /// <summary>Bestimmten Playlist-Eintrag sofort in einen freien Player laden (Doppelklick).</summary>
        public void Cue(string id)
        {
            var it = FindItem(id);
            if (it == null || PlayerOf(it) != null) return;
            if (it.State != ItemState.Pending) it.State = ItemState.Pending;
            // Ziel-Item vor alle anderen offenen Einträge ziehen und den nächsten freien Player damit laden
            var idle = Players.FirstOrDefault(p => p.State == PlayerState.Empty)
                    ?? Players.Where(p => p.State == PlayerState.Loaded && !p.Pfl).OrderByDescending(p => Playlist.IndexOf(p.Item)).FirstOrDefault();
            if (idle == null) { Say("warn", global::Radiofrog.Core.L.T("Beide Player sind belegt.")); return; }
            if (idle.Item != null) { idle.Item.State = ItemState.Pending; idle.Item.Player = null; idle.Unload()?.Dispose(); }
            LoadInto(idle, it);
        }

        // ══════════════════════ Takt ══════════════════════

        /// <summary>Für Tests: einen Steuertakt ausführen.</summary>
        public void Pump() { lock (Sync) Tick(); }

        readonly Dictionary<string, bool> _delayShown = new Dictionary<string, bool>();

        /// <summary>Zeitversatz je Sender ansagen, wenn er entsteht oder wieder weg ist.</summary>
        void AnnounceDelays()
        {
            foreach (var kv in Mixer.DelaySeconds())
            {
                bool now = kv.Value > 0.5;
                _delayShown.TryGetValue(kv.Key, out var was);
                if (now == was) continue;
                _delayShown[kv.Key] = now;
                var t = TimeSpan.FromSeconds(Math.Round(kv.Value));
                Say(now ? "warn" : "info", now
                    ? global::Radiofrog.Core.L.F("{0} läuft jetzt zeitversetzt: {1} Minuten {2} Sekunden hinter der Playlist.", SenderName(kv.Key), (int)t.TotalMinutes, t.Seconds)
                    : global::Radiofrog.Core.L.F("{0} läuft wieder ohne Zeitversatz.", SenderName(kv.Key)));
            }
        }

        /// <summary>Alle zeitversetzten Sender springen zurück zum laufenden Programm.</summary>
        public void CatchUpSenders() { Mixer.CatchUpSenders(); Changed(); }

        void Tick()
        {
            AnnounceDelays();
            foreach (var p in Players)
            {
                bool startNext = p.TakeStartNext();
                bool ended = p.TakeEnded();
                if (startNext && Automation && p.Item != null && !p.Item.StopAfter)
                {
                    // nur starten, wenn nicht schon ein anderer Titel nach diesem läuft
                    var n = NextPlayer();
                    if (n != null && !Players.Any(o => o != p && o.State == PlayerState.Playing && o.StartedAt > p.StartedAt)) StartPlayer(n);
                }
                else if (startNext && AutoNext && !Automation && p.Item != null && !Players.Any(o => o != p && o.State == PlayerState.Playing && o.StartedAt > p.StartedAt))
                {
                    // Auto-Weiter: genau einmal den nächsten Titel starten, dann wieder Assist
                    AutoNext = false;
                    var n = NextPlayer();
                    if (n != null) { StartPlayer(n); Say("info", global::Radiofrog.Core.L.F("Auto-Weiter: {0}", n.Item?.Track.Display)); }
                    else Say("warn", global::Radiofrog.Core.L.T("Auto-Weiter: kein weiterer Titel in der Playlist."));
                    Changed();
                }
                if (ended)
                {
                    var item = p.Item;
                    if (item != null) { item.State = ItemState.Played; item.Player = null; if (item.StopAfter && Automation) { Automation = false; Say("info", global::Radiofrog.Core.L.T("Automation angehalten (Stopp-Markierung).")); } }
                    p.Unload()?.Dispose();
                    Changed();
                    TrimPlayed();
                }
            }
            if (Automation) AutoFillIfNeeded();
            Fill();
            if (Automation && !Players.Any(p => p.IsOnAir || p.State == PlayerState.Paused))
            {
                var n = NextPlayer();
                if (n != null) StartPlayer(n);
            }
            Carts.Collect();
            Analyzer.Deliver();
            AdTick();
            CueTick();
            SilenceTick();
            MicOpenTick();
        }

        /// <summary>
        /// Stille-Alarm und Stream-Abbrüche: Läuft Stream oder Aufnahme und ist zu lange nichts zu hören, wird alle 30 s
        /// gewarnt (als Fehler – Screenreader liest sofort vor). Ein abgerissener Stream wird gemeldet, ebenso die Rückkehr.
        /// </summary>
        void SilenceTick()
        {
            foreach (var s in Streams)
            {
                var now = s.Running ? s.Status : "aus";
                _streamState.TryGetValue(s.Config.Id, out var before);
                if (before == "online" && now != "online" && s.Running) Say("error", global::Radiofrog.Core.L.F("Stream „{0}“ ist abgerissen – Radiofrog versucht es erneut.", s.Config.Name));
                else if (before != null && before != "online" && before != "aus" && now == "online") Say("info", global::Radiofrog.Core.L.F("Stream „{0}“ ist wieder verbunden.", s.Config.Name));
                _streamState[s.Config.Id] = now;
            }
            Mixer.SilenceThreshold = Gain.FromDb(Math.Max(-90, Math.Min(-10, Settings.SilenceDb)));
            bool sending = Streams.Any(s => s.Running) || Recorder.Running;
            long silent = (Mixer.FramesRendered - Mixer.LastSoundFrame) / Math.Max(1, Rate);
            // Stille-Retter: nur mit verbundenem Encoder und ohne offenes Mikrofon (sonst ist die Pause vielleicht gewollt)
            bool encoder = TestEncoderOnline?.Invoke() ?? Streams.Any(s => s.Running && s.Status == "online");
            if (Settings.SilenceRescue && encoder && silent >= Math.Max(5, Settings.SilenceRescueSeconds) && silent >= _rescueNext && !Inputs.Any(i => i.On))
            {
                _rescueNext = silent + 20; // klappt es nicht, in 20 s erneut versuchen
                RescueSilence();
            }
            if (silent < 2) _rescueNext = 0;
            if (!Settings.SilenceAlarm || !sending || silent < Math.Max(3, Settings.SilenceSeconds))
            {
                if (SilenceAlarmSeconds > 0) { SilenceAlarmSeconds = 0; Say("info", global::Radiofrog.Core.L.T("Ton auf Sendung ist wieder da.")); Changed(); }
                _silenceNextWarn = 0;
                return;
            }
            if (SilenceAlarmSeconds != (int)silent) SilenceAlarmSeconds = (int)silent;
            if (silent >= _silenceNextWarn)
            {
                Say("error", global::Radiofrog.Core.L.F("Stille auf Sendung seit {0} Sekunden!", silent));
                _silenceNextWarn = silent + 30;
                Changed();
            }
        }

        long _micTickMs; string _duckNotified = "";
        readonly System.Collections.Generic.Dictionary<int, long> _micWarnNext = new System.Collections.Generic.Dictionary<int, long>();

        /// <summary>
        /// Vergessenes Mikrofon: Ist ein Mikrofon (Kanal 1–4) an, während Musik läuft, zählt je Kanal eine Uhr mit.
        /// Nach <see cref="Settings.MicOpenWarnSeconds"/> Sekunden gibt es eine Warnung (Screenreader liest sie sofort vor),
        /// danach alle 60 s erneut, bis das Mikrofon aus ist oder die Musik endet. Gäste-Leitungen (Aux) zählen nicht.
        /// Außerdem: Wird die Musik von einer Gäste-Leitung abgesenkt, wird das einmal gesagt – sonst wirkt es wie Zufall.
        /// </summary>
        public void MicOpenTick()
        {
            long nowMs = System.Diagnostics.Stopwatch.GetTimestamp() * 1000L / System.Diagnostics.Stopwatch.Frequency;
            double dt = _micTickMs == 0 ? 0 : Math.Min(2000, nowMs - _micTickMs) / 1000.0;
            _micTickMs = nowMs;
            bool music = Players.Any(p => p.IsOnAir) || Carts.AnyPlaying;
            int limit = Settings.MicOpenWarnSeconds;
            foreach (var inp in Inputs)
            {
                if (inp.Number > 4) continue;
                bool open = inp.On && inp.Connected && music;
                if (!open) { _micOpenAcc[inp.Number] = 0; if (inp.OpenWithMusicSeconds != 0) { if (_micWarnNext.ContainsKey(inp.Number) && limit > 0) Say("info", global::Radiofrog.Core.L.F("Mikrofon „{0}“ ist jetzt aus oder die Musik ist zu Ende.", inp.Name)); inp.OpenWithMusicSeconds = 0; _micWarnNext.Remove(inp.Number); Changed(); } continue; }
                int before = inp.OpenWithMusicSeconds;
                _micOpenAcc[inp.Number] = (_micOpenAcc.TryGetValue(inp.Number, out var acc) ? acc : 0) + dt;
                int secs = (int)_micOpenAcc[inp.Number];
                if (secs != before) inp.OpenWithMusicSeconds = secs;
                if (limit > 0 && secs >= limit && (!_micWarnNext.TryGetValue(inp.Number, out var next) || secs >= next))
                {
                    _micWarnNext[inp.Number] = secs + 60;
                    Say("warn", global::Radiofrog.Core.L.F("Mikrofon „{0}“ ist seit {1} Sekunden an, während Musik läuft.", inp.Name, secs));
                    Changed();
                }
            }
            // Talkover durch eine Gäste-Leitung (z. B. Discord) einmal ansagen
            string by = "";
            foreach (var i in Inputs) if (i.On && i.Ducks && i.IsLoopback && Mixer.AutoTalkover && Mixer.DuckLevel < 0.9f) { by = i.Name; break; }
            if (by != _duckNotified)
            {
                _duckNotified = by;
                if (by != "") Say("info", global::Radiofrog.Core.L.F("Die Musik wird abgesenkt, weil der Kanal „{0}“ an ist (Talkover). Ausschalten unter Einstellungen → Eingänge.", by));
            }
        }
        readonly System.Collections.Generic.Dictionary<int, double> _micOpenAcc = new System.Collections.Generic.Dictionary<int, double>();

        /// <summary>Stille-Retter: nächsten Titel starten; ist keiner da, einen aus Musikautomatik-Ordner oder Bibliothek dazulegen.</summary>
        void RescueSilence()
        {
            var n = NextPlayer();
            if (n == null) { Fill(); n = NextPlayer(); }
            if (n == null)
            {
                var pick = RescuePick();
                if (pick != null) { Playlist.Add(MakeItem(pick)); Changed(); Fill(); n = NextPlayer(); }
            }
            if (n == null) { Say("error", global::Radiofrog.Core.L.T("Stille-Retter: kein Titel verfügbar – bitte Musik in die Playlist legen oder unter Playlist und Automation einen Musikordner wählen.")); return; }
            var title = n.Item?.Track.Display;
            StartPlayer(n, fadeOthers: true);
            Say("warn", global::Radiofrog.Core.L.F("Stille-Retter: {0} gestartet.", title));
        }

        /// <summary>Zufälliger Titel für den Stille-Retter: Musikautomatik-Ordner, sonst die Bibliotheksordner (höchstens 20 000 Dateien durchsucht).</summary>
        string RescuePick()
        {
            var folders = !string.IsNullOrWhiteSpace(Settings.AutoFillFolder) ? new List<string> { Settings.AutoFillFolder } : (Settings.LibraryFolders ?? new List<string>());
            var pool = new List<string>();
            foreach (var f in folders)
            {
                try { pool.AddRange(Directory.EnumerateFiles(f, "*.*", SearchOption.AllDirectories).Where(TrackInfo.IsAudioFile).Take(20000 - pool.Count)); }
                catch { }
                if (pool.Count >= 20000) break;
            }
            if (pool.Count == 0) return null;
            for (int tries = 0; tries < 20; tries++)
            {
                var p = pool[_rnd.Next(pool.Count)];
                if (!_recentFill.Contains(p)) { _recentFill.Enqueue(p); while (_recentFill.Count > 50) _recentFill.Dequeue(); return p; }
            }
            return pool[_rnd.Next(pool.Count)];
        }

        void TrimPlayed()
        {
            if (!Settings.KeepPlayedRows)
            {
                Playlist.RemoveAll(i => i.State == ItemState.Played);
                return;
            }
            var played = Playlist.Where(i => i.State == ItemState.Played).ToList();
            int extra = played.Count - Math.Max(0, Settings.KeepPlayed);
            for (int i = 0; i < extra; i++) Playlist.Remove(played[i]);
        }

        /// <summary>Musikautomatik: fehlen Titel, zufällig aus dem gewählten Ordner nachlegen.</summary>
        void AutoFillIfNeeded()
        {
            if (!Settings.AutoFill || string.IsNullOrWhiteSpace(Settings.AutoFillFolder)) return;
            int open = Playlist.Count(i => i.State == ItemState.Pending || i.State == ItemState.Loaded);
            if (open >= 2) return;
            if (_fillPool == null || (DateTime.Now - _fillPoolAt).TotalMinutes > 10)
            {
                try
                {
                    _fillPool = Directory.EnumerateFiles(Settings.AutoFillFolder, "*.*", SearchOption.AllDirectories).Where(TrackInfo.IsAudioFile).ToList();
                }
                catch (Exception ex) { _fillPool = new List<string>(); Say("error", "Musikautomatik: " + ex.Message); }
                _fillPoolAt = DateTime.Now;
            }
            if (_fillPool.Count == 0) return;
            string pick = null;
            for (int tries = 0; tries < 20; tries++)
            {
                pick = _fillPool[_rnd.Next(_fillPool.Count)];
                if (!_recentFill.Contains(pick)) break;
            }
            _recentFill.Enqueue(pick);
            while (_recentFill.Count > Math.Min(50, _fillPool.Count / 2)) _recentFill.Dequeue();
            Playlist.Add(MakeItem(pick));
            Changed();
        }

        /// <summary>Geplante Startzeiten der kommenden Titel (für die Anzeige).</summary>
        public Dictionary<string, DateTime> Schedule()
        {
            var res = new Dictionary<string, DateTime>();
            var now = DateTime.Now;
            DateTime t = now;
            // Ende des aktuell laufenden Titels (Start-Next-Punkt) ist der Startpunkt für die folgenden
            var cur = Players.Where(p => p.IsOnAir || p.State == PlayerState.Paused).OrderByDescending(p => p.StartedAt).FirstOrDefault();
            if (cur?.Track != null) t = now.AddSeconds(Math.Max(0, cur.Track.EffectiveStartNext - cur.Position));
            bool afterCurrent = cur == null;
            int curIdx = cur?.Item != null ? Playlist.IndexOf(cur.Item) : -1;
            for (int i = 0; i < Playlist.Count; i++)
            {
                var it = Playlist[i];
                if (it.State == ItemState.Playing && it.PlayedAt.HasValue) { res[it.Id] = it.PlayedAt.Value; continue; }
                if (it.State != ItemState.Pending && it.State != ItemState.Loaded) continue;
                if (i < curIdx) continue;
                res[it.Id] = t;
                t = t.AddSeconds(it.Track.AirLength);
            }
            return res;
        }

        // ══════════════════════ Dateien ══════════════════════

        public static string PlaylistFile => Path.Combine(Settings.Dir, "playlist.json");
        public static string TrashFile => Path.Combine(Settings.Dir, "papierkorb.json");
        public static string CartsFile => Path.Combine(Settings.Dir, "cartwall.json");

        public void SaveState()
        {
            try
            {
                // Playlist bleibt über Neustart/Update erhalten (laufende/geladene Titel gelten wieder als „offen“).
                JsonFile.Save(PlaylistFile, Playlist.Select(i =>
                {
                    var c = (PlaylistItem)MemberwiseCloneItem(i);
                    if (c.State == ItemState.Loaded || c.State == ItemState.Playing) c.State = ItemState.Pending;
                    c.Player = null;
                    return c;
                }).ToList());
                JsonFile.Save(CartsFile, Carts.Pages);
                if (Settings.TrashClearOnExit || !Settings.TrashEnabled) { try { File.Delete(TrashFile); } catch { } }
            }
            catch (Exception ex) { Say("error", global::Radiofrog.Core.L.T("Speichern fehlgeschlagen: ") + ex.Message); }
        }

        static PlaylistItem MemberwiseCloneItem(PlaylistItem i) => new PlaylistItem
        {
            Id = i.Id, Track = i.Track, State = i.State, Player = i.Player, PlayedAt = i.PlayedAt, Error = i.Error,
            StopAfter = i.StopAfter, EndStream = i.EndStream, EndRecording = i.EndRecording, FixedTime = i.FixedTime,
        };

        public void LoadState()
        {
            Playlist.Clear();
            try
            {
                if (!Settings.StartEmptyPlaylist) foreach (var it in JsonFile.Load<List<PlaylistItem>>(PlaylistFile) ?? new List<PlaylistItem>())
                {
                    if (it?.Track == null || string.IsNullOrEmpty(it.Track.Path)) continue;
                    if (it.State == ItemState.Loaded || it.State == ItemState.Playing) it.State = ItemState.Pending;
                    it.Player = null;
                    if (!File.Exists(it.Track.Path)) { it.State = ItemState.Error; it.Error = global::Radiofrog.Core.L.T("Datei fehlt"); }
                    Playlist.Add(it);
                }
            }
            catch (Exception ex) { Say("error", global::Radiofrog.Core.L.T("Playlist konnte nicht geladen werden: ") + ex.Message); }
            var pages = CartPage.Normalize(JsonFile.Load<List<CartPage>>(CartsFile));
            if (pages != null && pages.Count > 0) Carts.Pages = pages;
            ApplySettings();
            MeasureMissing();
            Changed();
            Fill();
        }

        /// <summary>Titel und Carts ohne Lautheitsmessung (z. B. aus älteren Versionen) im Hintergrund messen.</summary>
        public void MeasureMissing()
        {
            if (!Settings.Normalize) return;
            foreach (var it in Playlist) if (!it.Track.Lufs.HasValue && it.State != ItemState.Played) Analyzer.Enqueue(it.Track.Path);
            foreach (var p in Carts.Pages) foreach (var s in p.Slots) if (!s.IsEmpty && !s.Lufs.HasValue) Analyzer.Enqueue(s.Path);
        }

        /// <summary>M3U/M3U8 lesen (EXTINF „Dauer,Interpret - Titel“).</summary>
        public List<PlaylistItem> ReadM3u(string file)
        {
            var dir = Path.GetDirectoryName(file);
            var items = new List<PlaylistItem>();
            string extinf = null;
            var enc = file.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase) ? System.Text.Encoding.UTF8 : System.Text.Encoding.Default;
            foreach (var raw in File.ReadAllLines(file, enc))
            {
                var line = raw.Trim().TrimStart('﻿');
                if (line.Length == 0) continue;
                if (line.StartsWith("#EXTINF", StringComparison.OrdinalIgnoreCase)) { extinf = line; continue; }
                if (line.StartsWith("#")) continue;
                var path = line;
                if (path.StartsWith("file:///", StringComparison.OrdinalIgnoreCase)) path = Uri.UnescapeDataString(path.Substring(8)).Replace('/', Path.DirectorySeparatorChar);
                if (!Path.IsPathRooted(path)) path = Path.GetFullPath(Path.Combine(dir, path));
                var it = MakeItem(path);
                if (!File.Exists(path)) { it.State = ItemState.Error; it.Error = global::Radiofrog.Core.L.T("Datei fehlt"); }
                items.Add(it);
                extinf = null;
            }
            return items;
        }

        public void WriteM3u(string file)
        {
            var lines = new List<string> { "#EXTM3U" };
            foreach (var i in Playlist.Where(i => i.State != ItemState.Played && i.State != ItemState.Skipped))
            {
                lines.Add($"#EXTINF:{(int)Math.Round(i.Track.Duration)},{i.Track.Display.Replace(" – ", " - ")}");
                lines.Add(i.Track.Path);
            }
            File.WriteAllLines(file, lines, new System.Text.UTF8Encoding(false));
        }

        public void Dispose()
        {
            _running = false;
            foreach (var s in Streams) s.Stop();
            StopVoiceRecording();
            Recorder.Stop();
            Analyzer.Dispose();
            _thread?.Join(1000);
            EditorPreview.Unload()?.Dispose();
            foreach (var p in Players) p.Unload()?.Dispose();
            Carts.StopAll(true);
            Carts.Collect();
            Mixer.DisposeDelays();
        }
    }
}
