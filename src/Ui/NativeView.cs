using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using Newtonsoft.Json.Linq;

namespace Radiofrog.Ui
{
    /// <summary>Bereich mit Namen – Screenreader sagen beim Betreten „Playlist, Gruppe“.</summary>
    public sealed class Pane : Border
    {
        public Pane(string name)
        {
            AutomationProperties.SetName(this, name);
            CornerRadius = new CornerRadius(8);
            BorderThickness = new Thickness(1);
            Padding = new Thickness(10, 8, 10, 10);
            SetResourceReference(BackgroundProperty, "Rl.Layer");
            SetResourceReference(BorderBrushProperty, "Rl.Line");
        }
        protected override AutomationPeer OnCreateAutomationPeer() => new GroupPeer(this);
        sealed class GroupPeer : FrameworkElementAutomationPeer
        {
            public GroupPeer(FrameworkElement o) : base(o) { }
            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;
            protected override string GetClassNameCore() => "Pane";
            protected override bool IsControlElementCore() => true;
        }
    }

    /// <summary>
    /// Native Sendeoberfläche (WPF) – ersetzt ab 2.0 die Web-Oberfläche. Spricht mit der Engine über dieselben
    /// Nachrichten wie früher die Webseite (Bridge): „full“ bei Änderungen, „tick“ 20× pro Sekunde, Befehle zurück.
    /// </summary>
    public sealed partial class NativeView : Grid
    {
        readonly MainWindow _w;
        readonly Action<JObject> _send;
        public Speech Speech;
        public TickDto Tick;
        public FullDto Full;
        public SettingsPayload Set;
        readonly Dictionary<string, byte[]> _waves = new Dictionary<string, byte[]>();
        readonly HashSet<string> _waveRequested = new HashSet<string>();
        readonly ResourceDictionary _tpl;
        readonly ScaleTransform _zoom = new ScaleTransform(1, 1);
        readonly StackPanel _toasts = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 18, 18), MaxWidth = 460 };
        readonly TextBlock _live = new TextBlock { Width = 1, Height = 1, Opacity = 0, IsHitTestVisible = false };
        LayoutHost _host;
        bool _simple, _viewAnnounce, _viewReady;
        Border _simpleNow; TextBlock _simpleTitle; QuietText _simpleTime;

        public NativeView(MainWindow w, Action<JObject> send)
        {
            _w = w; _send = send;
            _tpl = new ResourceDictionary { Source = new Uri("pack://application:,,,/Radiofrog;component/Ui/Templates.xaml") };
            Resources.MergedDictionaries.Add(_tpl);
            AutomationProperties.SetLiveSetting(_live, AutomationLiveSetting.Assertive);
            Speech = new Speech(w, _live);

            LayoutTransform = _zoom;
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            SetResourceReference(TextElement.ForegroundProperty, "Rl.Fg");

            var top = BuildTop();
            SetRow(top, 0); Children.Add(top);

            _host = new LayoutHost();
            var players = BuildPlayers();
            // Einfache Ansicht: statt der Player eine einzige Zeile „Läuft gerade“
            _simpleTitle = new TextBlock { FontSize = 18, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            _simpleTime = new QuietText { FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 18, Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            var nowRow = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(_simpleTime, Dock.Right); nowRow.Children.Add(_simpleTime); nowRow.Children.Add(_simpleTitle);
            _simpleNow = new Border { Child = nowRow, Padding = new Thickness(14, 10, 14, 10), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed };
            _simpleNow.SetResourceReference(Border.BackgroundProperty, "Rl.Layer"); _simpleNow.SetResourceReference(Border.BorderBrushProperty, "Rl.Line");
            AutomationProperties.SetName(_simpleNow, global::Radiofrog.Core.L.T("Läuft gerade"));
            var pl = BuildPlaylist();
            var carts = BuildCarts();
            var browser = BuildBrowser();
            var mixer = BuildMixer();
            mixer.Margin = new Thickness(0);
            _host.Register("players", players); _host.Register("playlist", pl); _host.Register("carts", carts); _host.Register("library", browser); _host.Register("mixer", mixer);
            _host.SimpleNow = _simpleNow; _host.Children.Add(_simpleNow);
            SetRow(_host, 1); Children.Add(_host);

            SetRowSpan(_toasts, 3); Children.Add(_toasts);
            Children.Add(_live);

            Loaded += (_, __) =>
            {
                Send(new { type = "ready" });
                Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)(() => _plList.Focus()));
            };
            InitKeys();
            // Prüfhilfe: RADIOFROG_TEST_LAYOUT=<Datei> schreibt die Bildschirm-Lage der Bereiche (für Screenshots der Anleitung)
            var layout = Environment.GetEnvironmentVariable("RADIOFROG_TEST_LAYOUT");
            if (!string.IsNullOrEmpty(layout))
            {
                var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                t.Tick += (_, __) =>
                {
                    try
                    {
                        var o = new JObject();
                        void R(string k, FrameworkElement e) { if (e == null || !e.IsVisible) return; var p = e.PointToScreen(new Point(0, 0)); var q = e.PointToScreen(new Point(e.ActualWidth, e.ActualHeight)); o[k] = new JArray(Math.Round(p.X), Math.Round(p.Y), Math.Round(q.X - p.X), Math.Round(q.Y - p.Y)); }
                        R("window", this); R("top", (FrameworkElement)Children[0]); R("players", _playersPanel); R("playlist", _plPane); R("carts", _cartPane); R("browser", _browserPane); R("mixer", _mixerPane);
                        System.IO.File.WriteAllText(layout, o.ToString());
                    }
                    catch { }
                };
                t.Start();
            }
        }

        // ══════════════ Verbindung zur Engine ══════════════

        public void Send(object msg) => _send(msg as JObject ?? JObject.FromObject(msg));
        public void Cmd(string command) => Send(new { type = "cmd", command });

        readonly Dictionary<string, Action<JObject>> _replies = new Dictionary<string, Action<JObject>>();
        int _seq;
        /// <summary>Anfrage mit Antwort (Antwort trägt dieselbe id).</summary>
        public void Request(JObject msg, Action<JObject> reply)
        {
            var id = "n" + ++_seq;
            msg["id"] = id;
            _replies[id] = reply;
            Send(msg);
        }

        /// <summary>Wie beim Laden der Datei: Listen ERSETZEN statt an die Standardwerte anzuhängen (sonst 10 statt 5 Mikrofone).</summary>
        static readonly Newtonsoft.Json.JsonSerializer Js = Newtonsoft.Json.JsonSerializer.Create(Core.JsonFile.Settings);

        public void Receive(JObject m)
        {
            var type = (string)m["type"];
            var id = (string)m["id"];
            if (id != null && _replies.TryGetValue(id, out var cb)) { _replies.Remove(id); cb(m); return; }
            try
            {
                switch (type)
                {
                    case "tick": OnTick(m.ToObject<TickDto>(Js)); break;
                    case "full": OnFull(m.ToObject<FullDto>(Js)); break;
                    case "settings": Set = m.ToObject<SettingsPayload>(Js); OnSettings(); SettingsWindow.Current?.OnPayload(Set); break;
                    case "notice": Toast((string)m["text"], (string)m["kind"] ?? "info"); break;
                    case "wave":
                    {
                        var path = (string)m["path"];
                        var b64 = (string)m["peaks"];
                        if (path != null && m["auto"] is JObject au) AutoCues[path] = new[] { (double?)au["cueIn"] ?? 0, (double?)au["cueOut"] ?? 0, (double?)au["startNext"] ?? 0 };
                        if (path != null && b64 != null) { _waves[path] = Convert.FromBase64String(b64); RedrawWaves(); }
                        break;
                    }
                    case "cue.wave": CueEditor.Current?.OnDetail(m); break;
                    case "otone.result": SoundBitesDialog.Current?.OnResult(m); break;
                    case "studio.wave": StudioDialog.OnWave(m); break;
                    case "studio": case "studio.status": case "studio.progress": case "studio.busy": case "studio.done": StudioDialog.Current?.OnMessage(m); break;
                    case "listeners": ListenersDialog.Current?.OnState(m); break;
                    case "remote": SettingsWindow.Current?.OnRemote(m); break;
                    case "library.updated": Search(); break;
                    case "midi.activity": SettingsWindow.Current?.OnMidiActivity((string)m["desc"]); break;
                    case "update.info": case "update.progress": case "update.result":
                        if (SettingsWindow.Current != null) SettingsWindow.Current.OnMessage(m);
                        else if (type == "update.result") Say(UpdateText(m), !((bool?)m["ok"] ?? false));
                        break;
                    case "midi.learned": case "midi.map": SettingsWindow.Current?.OnMessage(m); break;
                }
            }
            catch (Exception ex) { App.LogCrash(ex); }
        }



        /// <summary>Automatisch erkannte Punkte je Datei (Cue-In, Cue-Out, Start Next) aus der Analyse.</summary>
        public readonly Dictionary<string, double[]> AutoCues = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase);

        public byte[] Peaks(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (_waves.TryGetValue(path, out var p)) return p;
            if (_waveRequested.Add(path)) Send(new { type = "wave", path });
            return null;
        }
        /// <summary>Wellenform noch nicht analysiert? Gelegentlich erneut anfragen.</summary>
        static string UpdateText(JObject m) =>
            (bool?)m["ok"] == true ? (string)m["message"] : global::Radiofrog.Core.L.T("Update fehlgeschlagen: ") + (string)m["error"];
        void RetryWaves() { if (_waveRequested.Count > 0) foreach (var p in _waveRequested.Where(x => !_waves.ContainsKey(x)).ToList()) _waveRequested.Remove(p); }

        void OnFull(FullDto f)
        {
            bool first = Full == null;
            var oldMixer = Full?.Settings.ShowMixer;
            Full = f;
            ApplyNotes(); ApplyTrashVisibility();
            UiKit.Text(_station, string.IsNullOrWhiteSpace(f.Settings.Station) ? "Radiofrog" : f.Settings.Station);
            RenderPlaylist();
            if (_pendingFocusIndex >= 0 && _plList.IsKeyboardFocusWithin) RestorePlaylistFocus(); else _pendingFocusIndex = -1;
            RenderCarts();
            RenderLog();
            UiKit.Vis(_mixerPane, f.Settings.ShowMixer && !f.Settings.SimpleView);
            ApplyView(f.Settings.SimpleView);
            ApplyLayout();
            ApplyMixerParts();
            if (first) { Search(); if (!f.Settings.TourDone) Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, (Action)(() => Tour.Show(this))); }
            ApplyCompact(f.Settings.Compact);
        }

        int _tickCount;
        void OnTick(TickDto t)
        {
            var prev = Tick;
            Tick = t;
            RenderVoice(t);
            if(_rotationInfo!=null) {
                UiKit.Vis(_rotationInfo,t.LautfmActive);
                string status=t.RotationStatus??global::Radiofrog.Core.L.T("Verlauf wird geladen …");
                UiKit.Text(_rotationInfo,t.RotationConflicts>0 ? "laut.fm: "+t.RotationConflicts+global::Radiofrog.Core.L.T(" Warnung(en)") : status.Contains(Core.L.T("fehlgeschlagen")) ? global::Radiofrog.Core.L.T("laut.fm: Abruf fehlgeschlagen") : status.Contains(Core.L.T("keine auswertbaren")) ? global::Radiofrog.Core.L.T("laut.fm: keine Songdaten") : status.Contains(Core.L.T("bitte den Stationsnamen")) ? global::Radiofrog.Core.L.T("laut.fm: Station fehlt") : status);
                _rotationInfo.ToolTip=global::Radiofrog.Core.L.T("Automatische Prüfung: ")+status;
                AutomationProperties.SetHelpText(_rotationInfo,status);
                _rotationInfo.SetResourceReference(TextBlock.ForegroundProperty,t.RotationConflicts>0?"Rl.OnAir":"Rl.Fg2");
            }
            CueEditor.Current?.PreviewPosition(t.EditorPreview);
            ProductionDialog.Current?.PreviewPosition(t.EditorPreview);
            if (Full == null) return;
            if (prev == null || prev.Carts.Page != t.Carts.Page) RenderCarts();
            if (prev == null || prev.Inputs.Count != t.Inputs.Count || !prev.Inputs.Select(i => i.Name).SequenceEqual(t.Inputs.Select(i => i.Name))) BuildStrips();
            ApplyPlayerCount(t.Players.Any(p => p.Name == "C"));
            RenderTop(t);
            RenderSimpleNow(t);
            RenderPlayers(t);
            RenderRamp(t);
            Watch(prev, t);
            TickCarts(t);
            TickMixer(t);
            UpdateSchedule();
            if (_tabs.SelectedItem == _tabEnc) RenderEncoders(t);
            UiKit.Text(_libStatus, t.Library.Scanning ? t.Library.Status ?? "" : t.Library.Count > 0 ? t.Library.Count + global::Radiofrog.Core.L.T(" Titel") : "");
            if (++_tickCount % 60 == 0) RetryWaves();
        }

        void OnSettings()
        {
            BuildStrips();
            if (Set?.Settings != null)
            {
                Speech.Via = Set.Settings.SpeechVia;
                Speech.OutputMode = Set.Settings.StatusOutputMode;
                _windowsKeys?.Refresh();
                SetZoom(Set.Settings.UiScale, false);
                ShowCartFaders(Set.Settings.CartFaders, false);
            }
        }

        // ══════════════ Hinweise ══════════════

        public void Toast(string text, string kind = "info")
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            var b = new Border
            {
                CornerRadius = new CornerRadius(6), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 6, 0, 0),
                BorderThickness = new Thickness(1, 1, 1, 1),
                Child = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13.5 },
            };
            b.SetResourceReference(Border.BackgroundProperty, "Rl.Solid");
            b.SetResourceReference(Border.BorderBrushProperty, kind == "error" ? "Rl.OnAir" : kind == "warn" ? "Rl.Pfl" : "Rl.LineStrong");
            if (kind == "error" || kind == "warn") b.BorderThickness = new Thickness(4, 1, 1, 1);
            _toasts.Children.Add(b);
            while (_toasts.Children.Count > 4) _toasts.Children.RemoveAt(0);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(kind == "error" ? 9 : 5) };
            timer.Tick += (_, __) => { timer.Stop(); _toasts.Children.Remove(b); };
            timer.Start();
            // Fehler sofort vorlesen, Hinweise höflich
            Say(text, kind == "error");
        }

        /// <summary>Ansage für Screenreader (nur wenn Ansagen eingeschaltet sind – Abfragen per Alt-Taste immer).</summary>
        public void Say(string text, bool urgent = false) => Speech.Say(text, urgent);

        // ══════════════ Darstellung ══════════════

        public void SetZoom(double z, bool save)
        {
            z = Math.Max(0.7, Math.Min(2.0, Math.Round(z * 20) / 20));
            if (Math.Abs(_zoom.ScaleX - z) < 0.001) return;
            _zoom.ScaleX = _zoom.ScaleY = z;
            if (save && Set?.Settings != null)
            {
                Set.Settings.UiScale = z;
                Send(new JObject { ["type"] = "ui.prefs", ["uiScale"] = z });
                Say("Zoom " + Math.Round(z * 100) + " Prozent");
            }
        }

        /// <summary>Einfache Ansicht ein/aus: nur Playlist, „Läuft gerade“ und die wichtigsten Knöpfe; Tab bleibt in der Playlist.</summary>
        void ApplyView(bool simple)
        {
            bool changed = simple != _simple;
            _simple = simple;
            UiKit.Vis(_playersPanel, !simple);
            UiKit.Vis(_simpleNow, simple);
            UiKit.Vis(_cartPane, !simple);
            UiKit.Vis(_browserPane, !simple);
            _host.Simple = simple;
            foreach (var b in new FrameworkElement[] { _talk, _autoNext, _mon, _rec, _midiChip }) if (b != null) UiKit.Vis(b, !simple);
            if (simple) { UiKit.Vis(_ad, false); UiKit.Vis(_news, false); }
            bool first = !_viewReady;
            _viewReady = true;
            if (!changed) return;
            Dispatcher.BeginInvoke((Action)(() => FocusArea("playlist")), DispatcherPriority.Input);
            if (!first)
            {
                _viewAnnounce = false;
                Say(simple ? global::Radiofrog.Core.L.T("Einfache Ansicht. Nur Playlist und laufender Titel. Tab bleibt in der Playlist, F6 springt zur Kopfleiste, Alt öffnet die Menüleiste. Zurück mit Strg+Umschalt+E.")
                           : global::Radiofrog.Core.L.T("Erweiterte Ansicht. Alle Bereiche sind wieder da."), true);
            }
        }

        void SetView(bool simple)
        {
            if (simple == _simple) return;
            _viewAnnounce = true;
            Send(new { type = "ui.prefs", simpleView = simple });
        }

        /// <summary>Einfache Ansicht: laufender Titel und Restzeit.</summary>
        void RenderSimpleNow(TickDto t)
        {
            if (!_simple) return;
            PlayerTick pd = t.Players.Where(p => p.State == "playing").OrderBy(p => p.Pos).FirstOrDefault();
            var tr = pd != null ? PlayerTrack(pd.Name) : null;
            if (pd == null || tr == null) { UiKit.Text(_simpleTitle, global::Radiofrog.Core.L.T("Nichts läuft")); _simpleTime.SetText(""); return; }
            UiKit.Text(_simpleTitle, (string.IsNullOrWhiteSpace(tr.Title) ? System.IO.Path.GetFileNameWithoutExtension(tr.Path ?? "") : tr.Title) + (string.IsNullOrWhiteSpace(tr.Artist) ? "" : " – " + tr.Artist));
            var left = Math.Max(0, tr.CueOut - pd.Pos);
            _simpleTime.SetText("−" + Fmt.Time(left, false));
        }

        void ApplyCompact(bool on)
        {
            var size = on ? 12.5 : 14;
            if (Math.Abs(TextElement.GetFontSize(this) - size) > 0.01) TextElement.SetFontSize(this, size);
        }

        /// <summary>Farbschema gewechselt: selbst gezeichnete Teile neu malen.</summary>
        public void InvalidateAll()
        {
            foreach (var p in _players.Values) { p.Wave.InvalidateVisual(); p.Meter.InvalidateVisual(); }
            foreach (var s in _stripList) s.Meter.InvalidateVisual();
            foreach (var t in _tiles) t.Vol.InvalidateVisual();
            if (Full != null) RenderCarts();
        }

        /// <summary>Bereich für die Hervorhebung in der Einführung.</summary>
        public FrameworkElement AreaElement(string area)
        {
            switch (area)
            {
                case "players": return _players["A"].Root;
                case "playlist": return _plPane;
                case "carts": return _cartPane;
                case "library": return _browserPane;
                case "mixer": return _mixerPane.Visibility == Visibility.Visible ? _mixerPane : null;
                default: return null;
            }
        }

        void RedrawWaves()
        {
            foreach (var p in _players.Values) p.Wave.InvalidateVisual();
            CueEditor.Current?.Redraw();
        }
    }
}
