using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Radiofrog.Core
{
    /// <summary>
    /// Sendungs-Studio: Arbeitskopie, Rückgängig/Wiederholen, Aufnahme von Moderationen, Vorhören und MP3-Export.
    /// Beide Oberflächen (WPF, GTK) schicken dieselben kleinen Befehle (<see cref="Handle"/>) und bekommen nach jedem Schritt
    /// den vollständigen Stand per <c>emit</c> – alles Wichtige steht auch als Text im Stand, damit Screenreader es ansagen.
    /// </summary>
    public sealed class StudioSession : IDisposable
    {
        readonly Engine _e; readonly IDecoderFactory _dec; readonly Action<object> _emit;
        readonly Action<string> _previewPlay; readonly Action _previewStop;
        StudioProject _p = new StudioProject();
        readonly Stack<string> _undo = new Stack<string>(), _redo = new Stack<string>();
        bool _dirty;
        string _file;
        readonly VoiceRecorder _rec;
        int _recChannel = -1;
        int _selected;
        CancellationTokenSource _cancel; Task _work;
        readonly HashSet<string> _waveSent = new HashSet<string>(StringComparer.OrdinalIgnoreCase), _waveQueued = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public static string PreviewDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Radiolist", "vorproduktion-preview");

        public StudioSession(Engine e, IDecoderFactory dec, Action<object> emit, Action<string> previewPlay = null, Action previewStop = null)
        {
            _e = e; _dec = dec; _emit = emit; _previewPlay = previewPlay; _previewStop = previewStop; _rec = new VoiceRecorder(e.Rate);
        }

        public StudioProject Project => _p;
        public bool Busy => _work != null && !_work.IsCompleted;
        public bool Recording => _rec.Running;
        public bool HasFile => !string.IsNullOrEmpty(_file);
        double Corr(double? lufs) => _e.Loudness.CorrectionDb(lufs);

        void Status(string text, bool error = false) { _emit(new { type = "studio.status", text, error }); if (!error) _e.Say("info", text); else _e.Say("warn", text); }

        void Push() { _undo.Push(JsonConvert.SerializeObject(_p)); if (_undo.Count > 60) { var a = _undo.Reverse().Skip(1).Reverse().ToArray(); _undo.Clear(); foreach (var s in Enumerable.Reverse(a)) _undo.Push(s); } _redo.Clear(); _dirty = true; }

        public void State(string message = null)
        {
            _selected = Math.Max(0, Math.Min(_p.Items.Count - 1, _selected));
            var warnings = new List<string>(); double total = 0; ProductionProject laid = null;
            try { if (_p.Items.Count > 0) { laid = _p.Compile(Corr, warnings); total = laid.Duration; } } catch (Exception ex) { warnings.Add(ex.Message); }
            _emit(new
            {
                type = "studio", message, selected = _selected, title = _p.Title, total, totalText = Fmt(total), dirty = _dirty, file = _file,
                defaultTransition = _p.DefaultTransition, normalize = _p.Normalize, masterDb = _p.MasterDb,
                undo = _undo.Count, redo = _redo.Count, recording = _rec.Running, recSeconds = _rec.Seconds, busy = Busy,
                presets = StudioProject.Presets.Select(x => new { key = x.Key, name = global::Radiofrog.Core.L.T(x.Name), seconds = x.Seconds }),
                warnings,
                items = _p.Items.Select((it, i) => new
                {
                    id = it.Id, path = it.Track.Path, kind = it.Kind, type = it.Track.Type, title = it.Track.Display, length = it.Track.PlayLength, lengthText = Fmt(it.Track.PlayLength),
                    transition = it.Transition, transitionText = i + 1 < _p.Items.Count ? _p.TransitionName(i) : "", overMusic = it.OverMusic, gain = it.Track.GainDb,
                    manual = it.Manual, start = laid != null ? laid.Clips[i].Start : 0, end = laid != null ? laid.Clips[i].End : it.Track.PlayLength,
                    fadeIn = laid != null ? laid.Clips[i].FadeIn : 0, fadeOut = laid != null ? laid.Clips[i].FadeOut : 0,
                    cueIn = it.Track.CueIn, cueOut = it.Track.EffectiveCueOut, duration = it.Track.Duration,
                    describe = Describe(i),
                }),
            });
            EnsureWaves();
        }

        /// <summary>Wellenformen (1000 Spitzenwerte je Datei aus dem Analyse-Zwischenspeicher) an die Oberfläche schicken; fehlende werden im Hintergrund berechnet.</summary>
        void EnsureWaves()
        {
            foreach (var path in _p.Items.Select(i => i.Track.Path).Where(x => !string.IsNullOrEmpty(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
            {
                if (_waveSent.Contains(path)) continue;
                var r = _e.Analyzer.Cached(path);
                if (r != null && !string.IsNullOrEmpty(r.Peaks)) { _waveSent.Add(path); _emit(new { type = "studio.wave", path, duration = r.Duration, peaks = r.Peaks }); continue; }
                lock (_waveQueued) { if (!_waveQueued.Add(path)) continue; }
                Task.Run(() =>
                {
                    try
                    {
                        var res = _e.Analyzer.Analyze(path);
                        if (res != null && !string.IsNullOrEmpty(res.Peaks)) { lock (_waveSent) _waveSent.Add(path); _emit(new { type = "studio.wave", path, duration = res.Duration, peaks = res.Peaks }); }
                    }
                    catch { }
                    finally { lock (_waveQueued) _waveQueued.Remove(path); }
                });
            }
        }

        static string Fmt1(double s) { var t = TimeSpan.FromSeconds(Math.Max(0, s)); return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss\.f") : t.ToString(@"m\:ss\.f"); }

        string Overlap(int i)
        {
            if (i <= 0) return "";
            try
            {
                var p = _p.Compile(Corr); double ov = p.Clips[i - 1].End - p.Clips[i].Start;
                return ov > 0.05 ? global::Radiofrog.Core.L.F("Überlappt den Baustein davor um {0:0.0} Sekunden.", ov) : ov < -0.05 ? global::Radiofrog.Core.L.F("{0:0.0} Sekunden Pause zum Baustein davor.", -ov) : global::Radiofrog.Core.L.T("Beginnt direkt nach dem Baustein davor.");
            }
            catch { return ""; }
        }

        static string Fmt(double s) => TimeSpan.FromSeconds(Math.Max(0, s)).ToString(s >= 3600 ? @"h\:mm\:ss" : @"m\:ss");

        public string Describe(int i)
        {
            if (i < 0 || i >= _p.Items.Count) return global::Radiofrog.Core.L.T("Noch nichts in der Sendung. Titel hinzufügen oder eine Moderation aufnehmen.");
            var it = _p.Items[i];
            var s = global::Radiofrog.Core.L.F("Position {0} von {1}: {2}, {3}, {4}.", i + 1, _p.Items.Count, it.Kind, it.Track.Display, Fmt(it.Track.PlayLength));
            if (it.Track.Type == "voice" && i > 0) s += it.OverMusic ? global::Radiofrog.Core.L.T(" Spricht über das Intro der Musik davor.") : global::Radiofrog.Core.L.T(" Beginnt nach der Musik davor.");
            if (i + 1 < _p.Items.Count) s += global::Radiofrog.Core.L.F(" Übergang zum nächsten: {0}.", _p.TransitionName(i)); else s += global::Radiofrog.Core.L.T(" Letzter Baustein.");
            return s;
        }

        StudioItem MakeItem(string path, string kind)
        {
            var pl = _e.MakeItem(path);
            var t = pl.Track;
            if (t.Duration <= 0) t.Duration = _e.ProbeDuration(path);
            if (t.Duration <= 0) throw new IOException(global::Radiofrog.Core.L.F("Die Datei lässt sich nicht lesen: {0}", Path.GetFileName(path)));
            if (!string.IsNullOrEmpty(kind)) t.Type = kind;
            if (t.Type == "voice") { t.CueIn = 0; t.CueOut = -1; t.Intro = -1; }
            return new StudioItem { Track = t };
        }

        void Insert(IEnumerable<StudioItem> items, int at)
        {
            var list = items.ToList(); if (list.Count == 0) return;
            Push();
            at = at < 0 || at > _p.Items.Count ? _p.Items.Count : at;
            _p.Items.InsertRange(at, list); _selected = at + list.Count - 1;
        }

        /// <summary>Ein Befehl der Oberfläche. Alle Zugriffe laufen auf einem Thread (der Oberfläche), nur Aufnahme/Export hängen im Hintergrund.</summary>
        public void Handle(JObject m)
        {
            string op = (string)m["op"] ?? "";
            string id = (string)m["id"];
            int idx = id == null ? _selected : _p.Items.FindIndex(x => x.Id == id);
            try
            {
                switch (op)
                {
                    case "state": State(); return;
                    case "select": _selected = (int?)m["index"] ?? idx; State(Describe(_selected)); return;
                    case "new":
                        if (Busy) throw new InvalidOperationException(global::Radiofrog.Core.L.T("Bitte warten, bis der Export fertig ist."));
                        _p = new StudioProject(); _undo.Clear(); _redo.Clear(); _dirty = false; _file = null; _selected = 0; State(global::Radiofrog.Core.L.T("Neue Sendung.")); return;
                    case "title": Push(); _p.Title = ((string)m["title"] ?? "").Trim(); if (_p.Title == "") _p.Title = "Meine Sendung"; State(global::Radiofrog.Core.L.F("Name der Sendung: {0}.", _p.Title)); return;
                    case "add":
                    {
                        var paths = (m["paths"] as JArray)?.Select(x => (string)x).Where(x => !string.IsNullOrEmpty(x) && TrackInfo.IsAudioFile(x)).ToList() ?? new List<string>();
                        if (paths.Count == 0) throw new ArgumentException(global::Radiofrog.Core.L.T("Keine Audiodatei gewählt."));
                        string kind = (string)m["kind"];
                        int at = (int?)m["at"] ?? (_p.Items.Count == 0 ? 0 : _selected + 1);
                        Insert(paths.Select(p => MakeItem(p, kind)), at);
                        State(global::Radiofrog.Core.L.F("{0} hinzugefügt. {1}", paths.Count == 1 ? Path.GetFileNameWithoutExtension(paths[0]) : paths.Count + " Dateien", Describe(_selected))); return;
                    }
                    case "addPlaylist":
                    {
                        var ids = (m["ids"] as JArray)?.Select(x => (string)x).ToList();
                        List<PlaylistItem> src;
                        lock (_e.Sync) src = (ids != null && ids.Count > 0 ? _e.Playlist.Where(x => ids.Contains(x.Id)) : _e.Playlist.Where(x => x.State == ItemState.Pending || x.State == ItemState.Loaded)).ToList();
                        if (src.Count == 0) throw new InvalidOperationException(global::Radiofrog.Core.L.T("In der Playlist ist nichts zum Übernehmen."));
                        Insert(src.Select(x => new StudioItem { Track = x.Track.Clone() }), _p.Items.Count);
                        State(global::Radiofrog.Core.L.F("{0} Titel aus der Playlist übernommen.", src.Count)); return;
                    }
                    case "remove":
                    {
                        if (idx < 0) return; Push(); var t = _p.Items[idx].Track.Display; _p.Items.RemoveAt(idx); _selected = Math.Min(idx, _p.Items.Count - 1);
                        State(global::Radiofrog.Core.L.F("{0} entfernt.", t)); return;
                    }
                    case "move":
                    {
                        if (idx < 0) return; int to = Math.Max(0, Math.Min(_p.Items.Count - 1, (int?)m["to"] ?? (idx + ((int?)m["by"] ?? 0))));
                        if (to == idx) { State(global::Radiofrog.Core.L.T("Weiter geht es nicht.")); return; }
                        Push(); var it = _p.Items[idx]; it.Manual = false; _p.Items.RemoveAt(idx); _p.Items.Insert(to, it); _selected = to;
                        State(global::Radiofrog.Core.L.F("Verschoben auf Position {0}.", to + 1)); return;
                    }
                    case "kind":
                    {
                        if (idx < 0) return; var k = (string)m["kind"]; if (Array.IndexOf(new[] { "music", "voice", "jingle", "ad", "other" }, k) < 0) return;
                        Push(); _p.Items[idx].Track.Type = k; if (k != "voice") _p.Items[idx].OverMusic = false; State(Describe(idx)); return;
                    }
                    case "transition":
                    {
                        double secs = (double?)m["seconds"] ?? -1;
                        if (double.IsNaN(secs) || secs > 30) throw new ArgumentException(global::Radiofrog.Core.L.T("Übergang zwischen 0 und 30 Sekunden wählen."));
                        if (idx < 0) return; Push(); _p.Items[idx].Transition = secs < 0 ? -1 : secs; if (idx + 1 < _p.Items.Count) { _p.Items[idx + 1].Manual = false; _p.Items[idx + 1].FadeIn = -1; _p.Items[idx].FadeOut = -1; } State(Describe(idx)); return;
                    }
                    case "defaultTransition":
                    {
                        double secs = (double?)m["seconds"] ?? 3; if (double.IsNaN(secs) || secs < 0 || secs > 30) throw new ArgumentException(global::Radiofrog.Core.L.T("Übergang zwischen 0 und 30 Sekunden wählen."));
                        Push(); _p.DefaultTransition = secs; State(global::Radiofrog.Core.L.F("Voreingestellter Übergang: {0}.", secs == 0 ? global::Radiofrog.Core.L.T("harter Schnitt") : global::Radiofrog.Core.L.F("{0:0.#} Sekunden", secs))); return;
                    }
                    case "overMusic":
                    {
                        if (idx < 0) return;
                        if (_p.Items[idx].Track.Type != "voice") throw new InvalidOperationException(global::Radiofrog.Core.L.T("Das geht nur bei einer Moderation."));
                        if (idx == 0 || _p.Items[idx - 1].Track.Type != "music") throw new InvalidOperationException(global::Radiofrog.Core.L.T("Davor muss ein Musiktitel stehen."));
                        Push(); _p.Items[idx].OverMusic = (bool?)m["on"] ?? !_p.Items[idx].OverMusic;
                        State(_p.Items[idx].OverMusic ? global::Radiofrog.Core.L.T("Die Moderation spricht jetzt über das Intro der Musik davor.") : global::Radiofrog.Core.L.T("Die Moderation beginnt jetzt nach der Musik davor.")); return;
                    }
                    case "gain":
                    {
                        if (idx < 0) return; double db = (double?)m["db"] ?? 0; if (double.IsNaN(db) || db < -30 || db > 12) throw new ArgumentException(global::Radiofrog.Core.L.T("Pegel zwischen -30 und +12 dB wählen."));
                        Push(); _p.Items[idx].Track.GainDb = db; State(global::Radiofrog.Core.L.F("Pegel {0:0.#} dB.", db)); return;
                    }
                    case "normalize": Push(); _p.Normalize = (bool?)m["on"] ?? !_p.Normalize; State(_p.Normalize ? global::Radiofrog.Core.L.T("Alle Titel werden auf gleiche Lautstärke gebracht.") : global::Radiofrog.Core.L.T("Lautstärkeausgleich aus.")); return;
                    case "setStart":
                    {
                        if (idx < 0) return; double st = (double?)m["start"] ?? 0;
                        if (double.IsNaN(st) || double.IsInfinity(st) || st < 0 || st > 6 * 3600) throw new ArgumentException(global::Radiofrog.Core.L.T("Ungültige Startzeit."));
                        Push(); var it = _p.Items[idx]; it.Manual = true; it.Start = st; _selected = idx;
                        State(global::Radiofrog.Core.L.F("{0} startet bei {1}.", it.Track.Display, Fmt1(st))); return;
                    }
                    case "nudge":
                    {
                        if (idx < 0) return; double by = (double?)m["by"] ?? 0; if (double.IsNaN(by) || Math.Abs(by) > 600) return;
                        var proj = _p.Compile(Corr); Push(); var it = _p.Items[idx];
                        it.Start = Math.Max(0, proj.Clips[idx].Start + by); it.Manual = true; _selected = idx;
                        State(global::Radiofrog.Core.L.F("{0} startet bei {1}. {2}", it.Track.Display, Fmt1(it.Start), Overlap(idx))); return;
                    }
                    case "overlap":
                    {
                        // Baustein so setzen, dass er den davor um x Sekunden überlappt (0 = direkt dahinter, negativ = Pause)
                        if (idx <= 0) throw new InvalidOperationException(global::Radiofrog.Core.L.T("Der erste Baustein hat keinen Vorgänger."));
                        double ov = (double?)m["seconds"] ?? 0; if (double.IsNaN(ov) || ov > 30 || ov < -60) throw new ArgumentException(global::Radiofrog.Core.L.T("Übergang zwischen 0 und 30 Sekunden wählen."));
                        var proj = _p.Compile(Corr); Push(); var it = _p.Items[idx];
                        it.Start = Math.Max(0, proj.Clips[idx - 1].End - ov); it.Manual = true; it.FadeIn = -1; _p.Items[idx - 1].FadeOut = -1; _selected = idx;
                        State(Describe(idx) + " " + Overlap(idx)); return;
                    }
                    case "trim":
                    {
                        if (idx < 0) return; var t = _p.Items[idx].Track;
                        double ci = (double?)m["cueIn"] ?? t.CueIn, co = (double?)m["cueOut"] ?? t.EffectiveCueOut;
                        if (double.IsNaN(ci) || double.IsNaN(co) || ci < 0 || co > t.Duration + 0.01 || co - ci < 0.2) throw new ArgumentException(global::Radiofrog.Core.L.T("Ungültige Cue-Punkte."));
                        Push();
                        if ((bool?)m["keep"] == true && Math.Abs(ci - t.CueIn) > 0.0005) { var proj = _p.Compile(Corr); _p.Items[idx].Start = Math.Max(0, proj.Clips[idx].Start + (ci - t.CueIn)); _p.Items[idx].Manual = true; }
                        t.CueIn = Math.Round(ci, 3); t.CueOut = Math.Round(co, 3); if (t.Intro >= 0 && (t.Intro < t.CueIn || t.Intro > co)) t.Intro = -1; if (t.StartNext >= 0 && (t.StartNext <= t.CueIn || t.StartNext > co)) t.StartNext = -1; if (t.FadeOut >= 0 && (t.FadeOut < t.CueIn || t.FadeOut >= co)) t.FadeOut = -1;
                        _selected = idx; State(global::Radiofrog.Core.L.F("Cue In {0}, Cue Out {1}, Länge {2}.", Fmt1(t.CueIn), Fmt1(t.EffectiveCueOut), Fmt1(t.PlayLength))); return;
                    }
                    case "fade":
                    {
                        if (idx < 0) return; var it = _p.Items[idx]; double fi = (double?)m["in"] ?? it.FadeIn, fo = (double?)m["out"] ?? it.FadeOut;
                        if (double.IsNaN(fi) || double.IsNaN(fo) || fi > 60 || fo > 60) throw new ArgumentException(global::Radiofrog.Core.L.T("Ungültige Blende."));
                        Push(); it.FadeIn = fi < 0 ? -1 : fi; it.FadeOut = fo < 0 ? -1 : fo; _selected = idx;
                        State(global::Radiofrog.Core.L.F("Einblenden {0}, Ausblenden {1}.", it.FadeIn < 0 ? global::Radiofrog.Core.L.T("automatisch") : Fmt1(it.FadeIn), it.FadeOut < 0 ? global::Radiofrog.Core.L.T("automatisch") : Fmt1(it.FadeOut))); return;
                    }
                    case "autoArrange":
                        Push(); foreach (var it in _p.Items) { it.Manual = false; it.FadeIn = it.FadeOut = -1; }
                        State(global::Radiofrog.Core.L.T("Alle Bausteine automatisch angeordnet, mit den voreingestellten Übergängen.")); return;
                    case "undo":
                        if (_undo.Count == 0) { State(global::Radiofrog.Core.L.T("Nichts zum Rückgängigmachen.")); return; }
                        _redo.Push(JsonConvert.SerializeObject(_p)); _p = JsonConvert.DeserializeObject<StudioProject>(_undo.Pop()); _dirty = true; State(global::Radiofrog.Core.L.T("Rückgängig gemacht.")); return;
                    case "redo":
                        if (_redo.Count == 0) { State(global::Radiofrog.Core.L.T("Nichts zum Wiederholen.")); return; }
                        _undo.Push(JsonConvert.SerializeObject(_p)); _p = JsonConvert.DeserializeObject<StudioProject>(_redo.Pop()); _dirty = true; State(global::Radiofrog.Core.L.T("Wiederholt.")); return;
                    case "record": RecordToggle((int?)m["channel"]); return;
                    case "preview": if (m["from"] != null) { _fromOverride = Math.Max(0, (double)m["from"]); _lenOverride = (double?)m["length"] ?? 0; } Preview(idx); return;
                    case "previewStop": _previewStop?.Invoke(); State(global::Radiofrog.Core.L.T("Vorhören beendet.")); return;
                    case "export": Export((string)m["path"], (int?)m["kbps"] ?? 192); return;
                    case "cancel": _cancel?.Cancel(); return;
                    case "tracklist":
                    {
                        var path = (string)m["path"]; if (string.IsNullOrEmpty(path)) return;
                        File.WriteAllText(path, _p.TrackList(Corr), new System.Text.UTF8Encoding(true)); Status(global::Radiofrog.Core.L.F("Musikfolge gespeichert: {0}", Path.GetFileName(path))); return;
                    }
                    case "save": Save((string)m["path"]); return;
                    case "load": Load((string)m["path"]); return;
                    default: return;
                }
            }
            catch (Exception ex) { _emit(new { type = "studio.status", text = ex.Message, error = true }); _e.Say("warn", ex.Message); State(); }
        }

        void Save(string path)
        {
            path = path ?? _file; if (string.IsNullOrEmpty(path)) throw new ArgumentException(global::Radiofrog.Core.L.T("Kein Dateiname."));
            ProductionProject.AtomicFile(path, tmp => File.WriteAllText(tmp, JsonConvert.SerializeObject(_p, Formatting.Indented)));
            _file = path; _dirty = false; State(global::Radiofrog.Core.L.F("Gespeichert: {0}", Path.GetFileName(path)));
        }

        void Load(string path)
        {
            if (Busy) throw new InvalidOperationException(global::Radiofrog.Core.L.T("Bitte warten, bis der Export fertig ist."));
            var p = JsonConvert.DeserializeObject<StudioProject>(File.ReadAllText(path));
            if (p == null || p.FormatVersion != 1 || p.Items == null || p.Items.Count > 500) throw new InvalidDataException(global::Radiofrog.Core.L.T("Das ist keine gültige Sendung."));
            var missing = p.Items.Count(i => string.IsNullOrEmpty(i.Track?.Path) || !File.Exists(i.Track.Path));
            _p = p; _undo.Clear(); _redo.Clear(); _dirty = false; _file = path; _selected = 0;
            State(global::Radiofrog.Core.L.F("Sendung geladen: {0}.", p.Title) + (missing > 0 ? " " + global::Radiofrog.Core.L.F("{0} Datei(en) fehlen und müssen ersetzt werden.", missing) : ""));
        }

        void RecordToggle(int? channel)
        {
            if (_rec.Running)
            {
                if (_recChannel >= 0 && _recChannel < _e.Inputs.Count) _e.Inputs[_recChannel].RecordTap = null;
                var path = _rec.Stop(); _recChannel = -1;
                if (path == null) { Status(global::Radiofrog.Core.L.T("Aufnahme zu kurz oder fehlgeschlagen – nichts gespeichert."), true); State(); return; }
                Insert(new[] { MakeItem(path, "voice") }, _p.Items.Count == 0 ? 0 : _selected + 1);
                State(global::Radiofrog.Core.L.F("Moderation aufgenommen, {0}, an Position {1} eingefügt.", Fmt(_p.Items[_selected].Track.PlayLength), _selected + 1));
                return;
            }
            int ch = channel ?? _e.Inputs.FindIndex(x => x.Connected);
            if (ch < 0 || ch >= _e.Inputs.Count || !_e.Inputs[ch].Connected) throw new InvalidOperationException(global::Radiofrog.Core.L.T("Kein Mikrofon verbunden. Bitte unter Audio-Eingänge ein Mikrofon einrichten."));
            if (_e.Inputs[ch].RecordTap != null) throw new InvalidOperationException(L.T("Dieses Mikrofon wird bereits für eine Moderationsaufnahme verwendet."));
            _recChannel = ch; _rec.Start(_p.Title == "Meine Sendung" ? null : null);
            _e.Inputs[ch].RecordTap = _rec;
            State(global::Radiofrog.Core.L.F("Aufnahme läuft über {0}. Zum Beenden dieselbe Taste noch einmal drücken.", _e.Inputs[ch].Name));
        }

        double _fromOverride = -1, _lenOverride = 0;
        void Preview(int idx)
        {
            if (_p.Items.Count == 0) throw new InvalidOperationException(global::Radiofrog.Core.L.T("Die Sendung ist noch leer."));
            if (Busy) throw new InvalidOperationException(global::Radiofrog.Core.L.T("Bitte warten, bis der Export fertig ist."));
            var proj = _p.Compile(Corr); if (idx < 0) idx = 0;
            var clip = proj.Clips[Math.Min(idx, proj.Clips.Count - 1)];
            // Übergang hören: ab 8 s vor dem Beginn dieses Bausteins, 20 s lang – oder ab einer gewählten Zeit
            double from = Math.Max(0, clip.Start - 8), len = Math.Min(20, proj.Duration - from);
            if (_fromOverride >= 0) { from = Math.Min(_fromOverride, Math.Max(0, proj.Duration - 0.5)); len = Math.Min(_lenOverride > 0 ? _lenOverride : 30, proj.Duration - from); _fromOverride = -1; }
            Directory.CreateDirectory(PreviewDir);
            var path = Path.Combine(PreviewDir, "studio-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".wav");
            Status(global::Radiofrog.Core.L.T("Vorhören wird vorbereitet …"));
            _cancel = new CancellationTokenSource(); var token = _cancel.Token;
            _work = Task.Run(() =>
            {
                try { ProductionRenderer.Render(proj, _dec, path, token, null, from, len, _e.Rate); _previewPlay?.Invoke(path); _emit(new { type = "studio.status", text = global::Radiofrog.Core.L.T("Vorhören läuft über das Vorhörgerät."), error = false }); }
                catch (OperationCanceledException) { }
                catch (Exception ex) { _emit(new { type = "studio.status", text = global::Radiofrog.Core.L.T("Vorhören fehlgeschlagen: ") + ex.Message, error = true }); }
                finally { _emit(new { type = "studio.busy", busy = false }); }
            });
        }

        void Export(string path, int kbps)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException(global::Radiofrog.Core.L.T("Kein Dateiname."));
            if (Busy) throw new InvalidOperationException(global::Radiofrog.Core.L.T("Es läuft schon ein Export."));
            if (Array.IndexOf(new[] { 96, 128, 160, 192, 256, 320 }, kbps) < 0) kbps = 192;
            if (!path.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase)) path += ".mp3";
            var warnings = new List<string>(); var proj = _p.Compile(Corr, warnings);
            if (_p.Items.Any(i => string.Equals(Path.GetFullPath(i.Track.Path), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))) throw new IOException(global::Radiofrog.Core.L.T("Die Ausgabe darf keine Quelldatei überschreiben."));
            var wav = Path.Combine(Path.GetTempPath(), "radiofrog-studio-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".wav");
            _cancel = new CancellationTokenSource(); var token = _cancel.Token;
            var total = proj.Duration; var title = _p.Title; int lastPct = -1;
            Status(global::Radiofrog.Core.L.F("Die Sendung wird erzeugt, {0} Länge. Das geht schneller als Echtzeit.", Fmt(total)));
            _work = Task.Run(() =>
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
                    ProductionRenderer.Render(proj, _dec, wav, token, f =>
                    {
                        int pct = (int)(f * 90); if (pct / 10 != lastPct / 10) { lastPct = pct; _emit(new { type = "studio.progress", percent = pct, text = global::Radiofrog.Core.L.F("Mischen {0} %", pct) }); }
                    }, 0, -1, _e.Rate);
                    _emit(new { type = "studio.progress", percent = 92, text = global::Radiofrog.Core.L.T("MP3 wird geschrieben …") });
                    StudioExport.ToMp3(_e.Encoders, wav, path, kbps, _e.Rate, token);
                    var size = new FileInfo(path).Length;
                    _emit(new { type = "studio.done", path, bytes = size, text = global::Radiofrog.Core.L.F("Fertig: {0}, {1}, {2:0.0} MB.", Path.GetFileName(path), Fmt(total), size / 1048576.0) });
                    _e.Say("info", global::Radiofrog.Core.L.F("Sendung fertig: {0}, {1}.", title, Fmt(total)));
                }
                catch (OperationCanceledException) { _emit(new { type = "studio.status", text = global::Radiofrog.Core.L.T("Export abgebrochen."), error = false }); _e.Say("info", global::Radiofrog.Core.L.T("Export abgebrochen.")); }
                catch (Exception ex) { _emit(new { type = "studio.status", text = global::Radiofrog.Core.L.T("Export fehlgeschlagen: ") + ex.Message, error = true }); _e.Say("warn", global::Radiofrog.Core.L.T("Export fehlgeschlagen: ") + ex.Message); }
                finally { try { File.Delete(wav); } catch { } _emit(new { type = "studio.busy", busy = false }); }
            });
            State();
        }

        public void Dispose()
        {
            try { _cancel?.Cancel(); } catch { }
            if (_rec.Running) { if (_recChannel >= 0 && _recChannel < _e.Inputs.Count) _e.Inputs[_recChannel].RecordTap = null; _rec.Stop(); }
        }
    }
}
