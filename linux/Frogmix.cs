using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Radiofrog.Core;
namespace Radiofrog.Linux;

/// <summary>
/// Frogmix unter Linux: Arbeitskopie, Rückgängig, Vorhören und Export laufen in der Engine (gleiche Core-Klassen wie
/// der Windows-Dialog). Die GTK-Oberfläche schickt Bearbeitungsschritte und bekommt nach jedem Schritt den Stand.
/// </summary>
public sealed class FrogmixSession
{
    readonly Engine _e;
    readonly IDecoderFactory _dec;
    readonly Action<object> _emit;
    readonly Action<JObject> _bridge;
    ProductionProject _project, _original;
    readonly Stack<ProductionProject> _undo = new(), _redo = new();
    bool _dirty;
    CancellationTokenSource _cancel;
    Task _work;
    string _preview;
    static string PreviewDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Radiolist", "vorproduktion-preview");

    public FrogmixSession(Engine e, IDecoderFactory dec, Action<object> emit, Action<JObject> bridge) { _e = e; _dec = dec; _emit = emit; _bridge = bridge; }

    bool Busy => _work != null && !_work.IsCompleted;
    void Status(string text, bool error = false) => _emit(new { type = "production.status", text, error });

    void Send(int index, string message = null)
    {
        if (_project == null) { _emit(new { type = "production", project = (object)null }); return; }
        index = Math.Max(0, Math.Min(_project.Clips.Count - 1, index));
        _emit(new
        {
            type = "production",
            index,
            message = message == null ? null : message + " " + ProductionEditing.Describe(_project, index),
            duration = _project.Duration,
            masterDb = _project.MasterDb,
            duckVoice = _project.DuckVoice,
            undo = _undo.Count,
            redo = _redo.Count,
            dirty = _dirty,
            clips = _project.Clips.Select((c, i) => new
            {
                id = c.Id, label = c.Label, timing = c.Timing, description = c.Description, kind = c.Kind,
                start = c.Start, end = c.End, length = c.Length, fadeIn = c.FadeIn, fadeOut = c.FadeOut,
                type = c.Track.Type, title = c.Track.Title, artist = c.Track.Artist, display = c.Track.Display,
                cueIn = c.Track.CueIn, cueOut = c.Track.EffectiveCueOut, intro = c.Track.Intro, gain = c.Track.GainDb,
                describe = ProductionEditing.Describe(_project, i),
                original = _original?.Clips.Any(o => o.Id == c.Id) ?? false,
            }),
        });
    }

    void SaveUndo()
    {
        _undo.Push(_project.Snapshot());
        if (_undo.Count > 20) { var keep = _undo.Take(20).Reverse().ToArray(); _undo.Clear(); foreach (var p in keep) _undo.Push(p); }
        _redo.Clear();
    }

    void Change(int index, Action<ProductionProject> action, string message)
    {
        try
        {
            var p = _project.Snapshot();
            action(p);
            p.Validate();
            SaveUndo();
            _project = p; _dirty = true;
            StopPreview();
            Send(index, message);
        }
        catch (Exception ex) { Status(ex.Message, true); }
    }

    static double D(JObject j, string k) => j.Value<double?>(k) ?? 0;

    public void Handle(JObject j)
    {
        var type = (string)j["type"];
        int index = j.Value<int?>("index") ?? 0;
        if (Busy && type != "production.cancel" && type != "production.close") { Status(L.T("Bitte den laufenden Vorgang abwarten oder abbrechen.")); return; }
        switch (type)
        {
            case "production.new":
            {
                var ids = j["ids"]?.Values<string>().ToList() ?? new List<string>();
                var items = _e.Invoke(() => ids.Select(id => _e.FindItem(id)).Where(i => i?.Track != null).Select(i => (Id: i.Id, Track: i.Track.Clone())).ToList());
                _project = ProductionProject.FromTracks(items.Select(i => i.Track));
                for (int i = 0; i < items.Count; i++) _project.Clips[i].PlaylistId = items[i].Id;
                _original = _project.Snapshot(); _undo.Clear(); _redo.Clear(); _dirty = false;
                Send(items.Count > 1 ? 1 : 0);
                break;
            }
            case "production.close": _cancel?.Cancel(); StopPreview(); _project = null; _original = null; _undo.Clear(); _redo.Clear(); break;
            case "production.nudge": Change(index, p => ProductionEditing.Nudge(p, index, D(j, "seconds")), D(j, "seconds") < 0 ? L.T("Einsatz früher.") : L.T("Einsatz später.")); break;
            case "production.transition": Change(index, p => ProductionEditing.SetTransition(p, index, D(j, "overlap")), D(j, "overlap") > 0 ? L.T("Weiche Überblendung.") : L.T("Direkter Anschluss.")); break;
            case "production.voice": Change(index, p => ProductionEditing.PutVoiceOverMusic(p, index), L.T("Sprache über Musik gelegt; Absenkung an.")); break;
            case "production.arrange": Change(index, p => p.Arrange(2), L.T("Alle Übergänge neu angeordnet und weich gesetzt.")); break;
            case "production.fade":
            {
                bool set = j["value"] != null;
                Change(index, p =>
                {
                    if (index < 1) throw new ArgumentException(L.T("Bitte einen Übergang ab Position 2 wählen."));
                    var a = p.Clips[index - 1];
                    a.FadeOut = set ? Math.Min(a.Length, Math.Max(0, D(j, "value"))) : Math.Max(0, Math.Min(a.Length, a.FadeOut + D(j, "seconds")));
                }, set ? L.T("Blende gesetzt.") : L.T("Blende geändert."));
                break;
            }
            case "production.move":
            {
                int dir = j.Value<int?>("direction") ?? 0;
                if (index < 0 || index + dir < 0 || index + dir >= _project.Clips.Count) break;
                Change(index + dir, p => { var c = p.Clips[index]; p.Clips.RemoveAt(index); p.Clips.Insert(index + dir, c); p.Arrange(2); }, L.T("Element verschoben; Übergänge neu angeschlossen."));
                break;
            }
            case "production.remove":
            {
                var ids = j["ids"]?.Values<string>().ToList() ?? new List<string>();
                if (ids.Count == 0) break;
                if (ids.Count >= _project.Clips.Count) { Status(L.T("Mindestens ein Element muss in der Sendung bleiben.")); break; }
                Change(Math.Max(0, index - 1), p => { p.Clips.RemoveAll(c => ids.Contains(c.Id)); p.Arrange(2); }, L.T("Auswahl entfernt; verbleibende Elemente angeschlossen."));
                break;
            }
            case "production.history":
            {
                bool redo = j.Value<bool?>("redo") ?? false;
                var source = redo ? _redo : _undo; var target = redo ? _undo : _redo;
                if (source.Count == 0) { Status(L.T("Keine Änderung zum ") + (redo ? L.T("Wiederholen.") : L.T("Rückgängigmachen."))); break; }
                target.Push(_project.Snapshot()); _project = source.Pop(); _dirty = true; StopPreview();
                Send(index, redo ? L.T("Wiederholt.") : L.T("Rückgängig."));
                break;
            }
            case "production.commit":
            {
                // Nur geänderte Felder für die gewählten Elemente (die Oberfläche hat Zeiten und Zahlen schon geprüft)
                var ids = j["ids"]?.Values<string>().ToList() ?? new List<string>();
                var f = (JObject)j["fields"] ?? new JObject();
                Change(index, p =>
                {
                    if (f["masterDb"] != null) p.MasterDb = (double)f["masterDb"];
                    if (f["duckVoice"] != null) p.DuckVoice = (bool)f["duckVoice"];
                    foreach (var c in p.Clips.Where(c => ids.Contains(c.Id)))
                    {
                        if (f["start"] != null) c.Start = (double)f["start"];
                        if (f["cueIn"] != null) c.Track.CueIn = (double)f["cueIn"];
                        if (f["cueOut"] != null) c.Track.CueOut = (double)f["cueOut"];
                        if (f["intro"] != null) c.Track.Intro = (double)f["intro"];
                        if (f["gain"] != null) c.Track.GainDb = (double)f["gain"];
                        if (f["fadeIn"] != null) c.FadeIn = (double)f["fadeIn"];
                        if (f["fadeOut"] != null) c.FadeOut = (double)f["fadeOut"];
                        if (f["title"] != null) c.Track.Title = (string)f["title"];
                        if (f["artist"] != null) c.Track.Artist = (string)f["artist"];
                        if (f["type"] != null) c.Track.Type = (string)f["type"];
                    }
                }, L.T("Änderungen übernommen."));
                break;
            }
            case "production.add":
            {
                var paths = j["paths"]?.Values<string>().Where(File.Exists).ToList() ?? new List<string>();
                if (paths.Count == 0) break;
                if (paths.Count + (_project?.Clips.Count ?? 0) > 500) { Status(L.T("Höchstens 500 Elemente pro Sendung.")); break; }
                Work(token =>
                {
                    var tracks = new List<TrackInfo>();
                    foreach (var path in paths)
                    {
                        token.ThrowIfCancellationRequested();
                        var t = Library.ReadTags(path);
                        using (var src = _dec.Open(path)) t.Duration = src.TotalTime.TotalSeconds;
                        tracks.Add(t);
                    }
                    var added = ProductionProject.FromTracks(tracks);
                    if (_project == null) { _project = added; _original = added.Snapshot(); _dirty = true; Send(0, paths.Count + L.T(" Dateien hinzugefügt.")); return; }
                    var p = _project.Snapshot(); double at = p.Duration;
                    foreach (var c in added.Clips) { c.Start += at; p.Clips.Add(c); }
                    p.Validate(); SaveUndo(); _project = p; _dirty = true;
                    Send(p.Clips.Count - added.Clips.Count, paths.Count + L.T(" Dateien hinzugefügt."));
                });
                break;
            }
            case "production.save":
                try { _project.Save((string)j["path"]); _dirty = false; Send(index, L.T("Projekt gespeichert.")); } catch (Exception ex) { Status(ex.Message, true); }
                break;
            case "production.open":
                try { var p = ProductionProject.Load((string)j["path"]); _undo.Clear(); _redo.Clear(); _project = p; _original = p.Snapshot(); _dirty = false; StopPreview(); Send(p.Clips.Count > 1 ? 1 : 0, L.T("Projekt geöffnet.")); }
                catch (Exception ex) { Status(ex.Message, true); }
                break;
            case "production.apply":
                if (_project == null) break;
                {
                    var snap = _project.Snapshot();
                    _e.Post(() => { try { int c = _e.ApplyProductionMetadata(snap); _e.Say("info", c + L.T(" Playlist-Einträge aus der Vorproduktion aktualisiert.")); } catch (Exception ex) { _e.Say("warn", L.T("Titeldaten nicht übernommen: ") + ex.Message); } });
                }
                break;
            case "production.cancel": _cancel?.Cancel(); break;
            case "production.stop": StopPreview(); break;
            case "production.pause":
                if (_preview != null) _bridge(JObject.FromObject(new { type = "preview.production.pause", path = _preview, paused = j.Value<bool?>("paused") ?? false }));
                break;
            case "production.preview":
            {
                if (_project == null) break;
                bool original = j.Value<bool?>("original") ?? false;
                ProductionProject p;
                double from = D(j, "from");
                try
                {
                    p = original ? _original?.Snapshot() : _project.Snapshot();
                    if (p == null) throw new ArgumentException(L.T("Für dieses hinzugefügte Element gibt es noch keinen Originalübergang."));
                    if (original)
                    {
                        var id = (string)j["clip"]; var clip = p.Clips.FirstOrDefault(c => c.Id == id);
                        if (clip == null) throw new ArgumentException(L.T("Für dieses hinzugefügte Element gibt es noch keinen Originalübergang."));
                        from = Math.Max(0, clip.Start - 5);
                    }
                    p.Validate();
                }
                catch (Exception ex) { Status(ex.Message, true); break; }
                StopPreview();
                var path = Path.Combine(PreviewDir, Guid.NewGuid().ToString("N") + ".wav");
                Work(token =>
                {
                    Directory.CreateDirectory(PreviewDir);
                    ProductionRenderer.Render(p, _dec, path, token, null, from, 30);
                    _preview = path;
                    _bridge(JObject.FromObject(new { type = "preview.production", path }));
                    _emit(new { type = "production.previewing", path, from });
                    Status((original ? L.T("Originalübergang") : L.T("Aktueller Übergang")) + L.T(" zum Vorhören angefordert."));
                });
                break;
            }
            case "production.waves":
            {
                if (_project == null) break;
                double from = D(j, "from"), seconds = Math.Max(5, Math.Min(120, D(j, "seconds")));
                int bins = Math.Max(50, Math.Min(1600, j.Value<int?>("bins") ?? 600));
                var ids = j["ids"]?.Values<string>().ToList() ?? new List<string>();
                var clips = _project.Clips.Where(c => ids.Contains(c.Id)).Select(c => new ProductionClip { Id = c.Id, Track = c.Track.Clone(), Start = c.Start }).ToList();
                var req = (string)j["req"];
                Task.Run(() =>
                {
                    try
                    {
                        var peaks = clips.ToDictionary(c => c.Id, c => ProductionWaveform.Read(_dec, c, from, seconds, bins, CancellationToken.None).Select(v => Math.Round(v, 3)).ToArray());
                        _emit(new { type = "production.waves", req, from, seconds, peaks });
                    }
                    catch (Exception ex) { Status(L.T("Wellenform nicht verfügbar: ") + ex.Message); }
                });
                break;
            }
            case "production.export":
            {
                if (_project == null) break;
                ProductionProject p;
                try { p = _project.Snapshot(); p.Validate(); } catch (Exception ex) { Status(ex.Message, true); break; }
                var path = (string)j["path"]; bool insert = j.Value<bool?>("insert") ?? false;
                StopPreview();
                Work(token =>
                {
                    int last = -1;
                    var result = ProductionRenderer.Render(p, _dec, path, token, v => { int n = (int)(v * 10); if (n == last) return; last = n; Status(L.T("Sendung exportieren: ") + Math.Round(v * 100) + L.T(" Prozent")); _emit(new { type = "production.progress", value = v }); });
                    if (insert) _bridge(JObject.FromObject(new { type = "playlist.add", paths = new[] { path }, index = -1 }));
                    Status(L.T("Sendung gespeichert: ") + path + " · " + TimeSpan.FromSeconds(Math.Max(0, result.Seconds)).ToString(@"hh\:mm\:ss\.f"));
                });
                break;
            }
        }
    }

    void Work(Action<CancellationToken> action)
    {
        _cancel?.Dispose(); _cancel = new CancellationTokenSource(); var token = _cancel.Token;
        _emit(new { type = "production.busy", busy = true });
        _work = Task.Run(() =>
        {
            try { action(token); }
            catch (OperationCanceledException) { Status(L.T("Abgebrochen. Eine vorhandene Ausgabedatei bleibt erhalten.")); }
            catch (Exception ex) { Status(L.T("Nicht abgeschlossen: ") + ex.Message, true); }
            finally { _emit(new { type = "production.busy", busy = false }); _emit(new { type = "production.progress", value = -1 }); }
        });
    }

    public void StopPreview()
    {
        var p = _preview; _preview = null;
        if (!string.IsNullOrEmpty(p)) _bridge(JObject.FromObject(new { type = "preview.production.stop", path = p }));
    }

    public void Dispose() { _cancel?.Cancel(); try { _work?.Wait(5000); } catch { } StopPreview(); }
}
