using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Radiofrog.Core;
using Wpf.Ui.Controls;
using Button = System.Windows.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = System.Windows.Controls.TextBox;
using ListBox = System.Windows.Controls.ListBox;
using PasswordBox = System.Windows.Controls.PasswordBox;

namespace Radiofrog.Ui
{
    /// <summary>
    /// Systemsteuerung mit klarer Navigation: links Bereiche, rechts Einstellungen. Gespeichert wird mit „OK“ (und schließen) oder „Übernehmen“ (offen lassen).
    /// Jedes Feld hat eine Beschriftung (LabeledBy) und den Hinweis als Hilfetext – Screenreader lesen beides.
    /// </summary>
    public sealed class SettingsWindow : FluentWindow
    {
        public static SettingsWindow Current;
        // { Kennung, Name, Symbol, Gruppe }. Gruppen stehen als Überschrift in der Liste, wie in den Windows-11-Einstellungen.
        static readonly string[][] Sections =
        {
            new[] { "audio", global::Radiofrog.Core.L.T("Audio-Ausgänge"), "Speaker224", "Sendung" },
            new[] { "inputs", global::Radiofrog.Core.L.T("Mikrofone und Gäste"), "Mic24", "Sendung" },
            new[] { "talkover", "Talkover", "Options24", "Sendung" },
            new[] { "stream", "Stream (Encoder)", "Globe24", "Sendung" },
            new[] { "record", global::Radiofrog.Core.L.T("Aufnahme"), "Record24", "Sendung" },
            new[] { "automation", global::Radiofrog.Core.L.T("Playlist und Automation"), "TextBulletListLtr24", "Programm" },
            new[] { "cartwall", "Cartwall", "Grid24", "Programm" },
            new[] { "library", global::Radiofrog.Core.L.T("Bibliothek"), "Library24", "Programm" },
            new[] { "lautfm", global::Radiofrog.Core.L.T("laut.fm: Werbung und Nachrichten"), "Cloud24", "Dienste" },
            new[] { "listeners", global::Radiofrog.Core.L.T("Hörerstatistik"), "People24", "Dienste" },
            new[] { "remote", global::Radiofrog.Core.L.T("Tablet-Fernbedienung"), "Tablet24", "Dienste" },
            new[] { "midi", global::Radiofrog.Core.L.T("Fernsteuerung (MIDI)"), "PlugConnected24", "Bedienung" },
            new[] { "keys", global::Radiofrog.Core.L.T("Tastatur"), "Keyboard24", "Bedienung" },
            new[] { "look", global::Radiofrog.Core.L.T("Darstellung und Barrierefreiheit"), "Accessibility24", "Bedienung" },
            new[] { "language", "Sprache / Language", "LocalLanguage24", "Bedienung" },
            new[] { "about", global::Radiofrog.Core.L.T("Über und Updates"), "Info24", "Radiofrog" },
        };
        static string GroupName(string g) => g == "Sendung" ? global::Radiofrog.Core.L.T("Sendung") : g == "Programm" ? global::Radiofrog.Core.L.T("Programm") : g == "Dienste" ? global::Radiofrog.Core.L.T("Dienste") : g == "Bedienung" ? global::Radiofrog.Core.L.T("Bedienung") : "Radiofrog";

        readonly NativeView _v;
        SettingsPayload _p;
        Settings W;
        string _section = "audio";
        readonly ListBox _nav = new ListBox { Width = 290, BorderThickness = new Thickness(0), Background = Brushes.Transparent };
        readonly StackPanel _body = new StackPanel { Margin = new Thickness(20, 4, 24, 20) };
        readonly ScrollViewer _scroll;
        readonly TextBlock _heading = new TextBlock { FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(20, 8, 20, 4) };
        static readonly JsonSerializer Js = JsonSerializer.Create(JsonFile.Settings);

        SettingsWindow(NativeView v)
        {
            _v = v;
            Owner = Window.GetWindow(v);
            Title = global::Radiofrog.Core.L.T("Systemsteuerung");
            Width = 1080; Height = Math.Min(860, SystemParameters.WorkArea.Height - 40);
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            ExtendsContentIntoTitleBar = true;
            WindowBackdropType = WindowBackdropType.Mica;
            SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");

            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.Children.Add(new TitleBar { Title = global::Radiofrog.Core.L.T("Systemsteuerung"), ShowMinimize = false });
            var main = new Grid();
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            string lastGroup = null;
            foreach (var s in Sections)
            {
                if (s[3] != lastGroup)
                {
                    lastGroup = s[3];
                    // Gruppenüberschrift: nicht wählbar, die Pfeiltasten springen darüber
                    var head = new ListBoxItem { Content = GroupName(s[3]), Tag = "group:" + s[3], IsEnabled = false, Focusable = false, IsHitTestVisible = false, Padding = new Thickness(10, 12, 10, 2), FontSize = 12, FontWeight = FontWeights.SemiBold };
                    head.SetResourceReference(ForegroundProperty, "TextFillColorSecondaryBrush");
                    AutomationProperties.SetName(head, GroupName(s[3]));
                    TextSearch.SetText(head, "\u0001");   // Tippen (z. B. „P“) darf die Überschrift „Programm“ nicht treffen
                    _nav.Items.Add(head);
                }
                SymbolRegular sym; if (!Enum.TryParse(s[2], out sym)) sym = SymbolRegular.Settings24;
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                var icon = new SymbolIcon { Symbol = sym, FontSize = 18, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(icon, "");
                row.Children.Add(icon);
                row.Children.Add(new TextBlock { Text = s[1], VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 200 });
                var li = new ListBoxItem { Content = row, Tag = s[0], Padding = new Thickness(10, 7, 24, 7) };
                AutomationProperties.SetName(li, s[1]);
                AutomationProperties.SetHelpText(li, GroupName(s[3]));
                TextSearch.SetText(li, s[1]);          // Schnellsuche per Tippen nach dem Namen des Bereichs
                _nav.Items.Add(li);
            }
            AutomationProperties.SetName(_nav, global::Radiofrog.Core.L.T("Bereiche"));
            AutomationProperties.SetHelpText(_nav, global::Radiofrog.Core.L.T("Pfeiltasten wählen den Bereich, Tab springt zu den Einstellungen."));
            _nav.SelectionChanged += (_, __) => { if (_nav.SelectedItem is ListBoxItem li && !((string)li.Tag).StartsWith("group:") && (string)li.Tag != _section) { _section = (string)li.Tag; Render(); } };
            _nav.Margin = new Thickness(12, 0, 0, 0);
            ScrollViewer.SetHorizontalScrollBarVisibility(_nav, ScrollBarVisibility.Disabled);
            main.Children.Add(_nav);
            var right = new DockPanel();
            DockPanel.SetDock(_heading, Dock.Top);
            right.Children.Add(_heading);
            _scroll = new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
            right.Children.Add(_scroll);
            Grid.SetColumn(right, 1); main.Children.Add(right);
            Grid.SetRow(main, 1); g.Children.Add(main);

            var foot = new DockPanel { Margin = new Thickness(20, 8, 20, 16), LastChildFill = false };
            Button FootBtn(string text, Action a, Dock dock, bool primary = false, bool cancel = false)
            {
                var b = new Wpf.Ui.Controls.Button { Content = text, Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(dock == Dock.Left ? 0 : 8, 0, dock == Dock.Left ? 8 : 0, 0), IsCancel = cancel };
                if (primary) b.Appearance = ControlAppearance.Primary;
                b.Click += (_, __) => a();
                DockPanel.SetDock(b, dock);
                foot.Children.Add(b);
                return b;
            }
            FootBtn(global::Radiofrog.Core.L.T("Geräte neu suchen"), () => { v.Send(new { type = "devices.refresh" }); v.Toast(global::Radiofrog.Core.L.T("Geräte werden neu gesucht …")); }, Dock.Left);
            // Windows-Standard: OK = speichern und schließen, Abbrechen = verwerfen, Übernehmen = speichern und offen lassen
            var apply = FootBtn(global::Radiofrog.Core.L.T("Übernehmen"), () => Save(false), Dock.Right);
            AutomationProperties.SetHelpText(apply, global::Radiofrog.Core.L.T("Speichert alle Bereiche, die Systemsteuerung bleibt offen."));
            FootBtn(global::Radiofrog.Core.L.T("Abbrechen"), Close, Dock.Right, cancel: true);
            var ok = FootBtn("OK", () => Save(true), Dock.Right, primary: true);
            ok.MinWidth = 90;
            AutomationProperties.SetHelpText(ok, global::Radiofrog.Core.L.T("Speichert alle Bereiche und schließt die Systemsteuerung."));
            Grid.SetRow(foot, 2); g.Children.Add(foot);
            Content = g;
            TextElement_SetFontSize(g, 14);

            Closed += (_, __) => { v.Send(new { type = "midi.learnCancel" }); if (Current == this) Current = null; };
            PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && !e.Handled && !(Keyboard.FocusedElement is ComboBoxItem)) { e.Handled = true; Close(); } };
        }

        static void TextElement_SetFontSize(DependencyObject d, double s) => System.Windows.Documents.TextElement.SetFontSize(d, s);

        public static void Open(NativeView v, string section)
        {
            if (Current != null)
            {
                if (section != null) Current.Select(section);
                Current.Activate();
                return;
            }
            var w = new SettingsWindow(v);
            Current = w;
            if (section != null) w._section = section;
            if (v.Set != null) w.Init(v.Set);
            else v.Send(new { type = "settings.get" });
            w.Show();
        }

        void Init(SettingsPayload p)
        {
            _p = p;
            W = JsonConvert.DeserializeObject<Settings>(JsonConvert.SerializeObject(p.Settings, JsonFile.Settings), JsonFile.Settings);
            UpdateLautfmNavigation();
            Select(_section);
            Render();
            Dispatcher.BeginInvoke((Action)(() => (_nav.ItemContainerGenerator.ContainerFromItem(_nav.SelectedItem) as ListBoxItem)?.Focus()), System.Windows.Threading.DispatcherPriority.Input);
        }

        void Select(string section)
        {
            _section = section;
            foreach (ListBoxItem li in _nav.Items) if ((string)li.Tag == section) { _nav.SelectedItem = li; break; }
            if (W != null) Render();
        }

        /// <summary>Neue Geräteliste o. Ä. von der Engine – Arbeitskopie behalten, nur Listen erneuern.</summary>
        public void OnPayload(SettingsPayload p)
        {
            if (W == null) { Init(p); return; }
            _p = p;
            // gespeicherte Ordnerliste übernehmen (wird direkt gespeichert)
            W.LibraryFolders = p.Settings.LibraryFolders;
            Render();
        }

        string _keyError;
        void Save(bool close)
        {
            if (W == null) return;
            if(_keyError!=null){_v.Say(_keyError,true);System.Windows.MessageBox.Show(this,_keyError,global::Radiofrog.Core.L.T("Tastenbelegung prüfen"));return;}
            if(W.Language=="custom"){try{L.ValidateFile(L.CustomPath);}catch(Exception ex){System.Windows.MessageBox.Show(this,ex.Message,L.T("Sprachdatei prüfen"));return;}}
            _v.Send(new JObject { ["type"] = "settings.save", ["settings"] = JObject.FromObject(W, Js) });
            if (close) Close();
        }

        // ══════════════ Bausteine ══════════════
        void Clear(string title)
        {
            _body.Children.Clear();
            _heading.Text = title;
            _scroll.ScrollToTop();
        }

        TextBlock Hint(string text, bool warn = false)
        {
            var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 10), FontSize = 13 };
            t.SetResourceReference(TextBlock.ForegroundProperty, warn ? "Rl.OnAir" : "TextFillColorSecondaryBrush");
            _body.Children.Add(t);
            return t;
        }

        void H(string text) => _body.Children.Add(new TextBlock { Text = text, FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 4) });

        T Labeled<T>(string label, T c, string hint, Panel into = null) where T : FrameworkElement
        {
            into = into ?? _body;
            var l = new Label { Content = label, Target = c, Padding = new Thickness(0), Margin = new Thickness(0, 6, 0, 3) };
            into.Children.Add(l);
            AutomationProperties.SetName(c, label);
            AutomationProperties.SetLabeledBy(c,l);
            if (hint != null) { AutomationProperties.SetHelpText(c, hint); }
            c.Margin = new Thickness(0, 0, 0, hint == null ? 6 : 2);
            c.MaxWidth = 560; c.HorizontalAlignment = HorizontalAlignment.Left;
            if (c is TextBox || c is ComboBox || c is PasswordBox) c.MinWidth = 320;
            into.Children.Add(c);
            if (hint != null)
            {
                var t = new TextBlock { Text = hint, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8), FontSize = 12.5, MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left };
                t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
                into.Children.Add(t);
            }
            return c;
        }

        CheckBox Chk(string label, bool value, Action<bool> set, string hint = null, Panel into = null)
        {
            var c = new CheckBox { Content = label, IsChecked = value, Margin = new Thickness(0, 6, 0, hint == null ? 6 : 0) };
            c.Checked += (_, __) => set(true); c.Unchecked += (_, __) => set(false);
            (into ?? _body).Children.Add(c);
            if (hint != null)
            {
                AutomationProperties.SetHelpText(c, hint);
                var t = new TextBlock { Text = hint, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(28, 0, 0, 8), FontSize = 12.5, MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left };
                t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
                (into ?? _body).Children.Add(t);
            }
            return c;
        }

        TextBox Txt(string label, string value, Action<string> set, string hint = null, Panel into = null)
        {
            var t = new TextBox { Text = value ?? "" };
            t.TextChanged += (_, __) => set(t.Text);
            return Labeled(label, t, hint, into);
        }

        PasswordBox Pwd(string label, string value, Action<string> set, string hint = null, Panel into = null)
        {
            var t = new PasswordBox { Password = value ?? "" };
            t.PasswordChanged += (_, __) => set(t.Password);
            return Labeled(label, t, hint, into);
        }

        TextBox Num(string label, double value, Action<double> set, double min, double max, string hint = null, Panel into = null)
        {
            var t = new TextBox { Text = value.ToString("0.###", CultureInfo.GetCultureInfo("de-DE")), MinWidth = 120 };
            var range = $"Erlaubt: {Fmt.Num(min, "0.###")} bis {Fmt.Num(max, "0.###")}.";
            t.TextChanged += (_, __) =>
            {
                var s = t.Text.Trim().Replace("−", "-").Replace(',', '.');
                if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && x >= min && x <= max)
                {
                    set(x); t.ClearValue(Control.BorderBrushProperty); AutomationProperties.SetItemStatus(t, "");
                }
                else { t.SetResourceReference(Control.BorderBrushProperty, "Rl.OnAir"); AutomationProperties.SetItemStatus(t, global::Radiofrog.Core.L.T("ungültig. ") + range); }
            };
            var c = Labeled(label, t, (hint == null ? "" : hint + " ") + range, into);
            c.MinWidth = 120;
            return c;
        }

        int _selSeq, _refocusSel = -1;
        ComboBox Sel(string label, IEnumerable<(string v, string t)> opts, string value, Action<string> set, string hint = null, Panel into = null)
        {
            var c = new ComboBox();
            if (_selSeq++ == _refocusSel) { _refocusSel = -1; c.Loaded += (_, __) => c.Focus(); } // Fokus bleibt nach Neuaufbau auf derselben Auswahl
            foreach (var (v, text) in opts) c.Items.Add(new ComboBoxItem { Content = text, Tag = v });
            c.SelectedItem = c.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals((string)i.Tag, value ?? "", StringComparison.Ordinal)) ?? c.Items.OfType<ComboBoxItem>().FirstOrDefault();
            c.SelectionChanged += (_, __) => { if (c.SelectedItem is ComboBoxItem i) set((string)i.Tag); };
            return Labeled(label, c, hint, into);
        }

        void Folder(string label, string value, Action<string> set, string title, string placeholder = null)
        {
            var row = new DockPanel { MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Left };
            var t = new TextBox { Text = value ?? "", MinWidth = 320 };
            if (placeholder != null) t.ToolTip = placeholder;
            t.TextChanged += (_, __) => set(t.Text);
            var b = new Button { Content = global::Radiofrog.Core.L.T("Wählen …"), Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(12, 4, 12, 4) };
            AutomationProperties.SetName(b, label + global::Radiofrog.Core.L.T(" wählen"));
            b.Click += (_, __) => _v.Request(new JObject { ["type"] = "pickFolder", ["title"] = title }, m => { var p = (string)m["path"]; if (!string.IsNullOrEmpty(p)) t.Text = p; });
            DockPanel.SetDock(b, Dock.Right);
            row.Children.Add(b); row.Children.Add(t);
            var l = new Label { Content = label, Target = t, Padding = new Thickness(0), Margin = new Thickness(0, 6, 0, 3) };
            AutomationProperties.SetName(t, label);
            if (placeholder != null) AutomationProperties.SetHelpText(t, global::Radiofrog.Core.L.T("Leer: ") + placeholder);
            _body.Children.Add(l); _body.Children.Add(row);
        }

        Button Btn(string text, Action a, Panel into = null, string name = null)
        {
            var b = new Button { Content = text, Margin = new Thickness(0, 4, 8, 4), Padding = new Thickness(12, 5, 12, 5), HorizontalAlignment = HorizontalAlignment.Left };
            if (name != null) AutomationProperties.SetName(b, name);
            b.Click += (_, __) => a();
            (into ?? _body).Children.Add(b);
            return b;
        }

        Border Card(string title, out StackPanel inner, Action remove = null)
        {
            var b = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 6, 0, 8), MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left };
            b.SetResourceReference(Border.BorderBrushProperty, "Rl.Line");
            b.SetResourceReference(Border.BackgroundProperty, "Rl.Layer");
            AutomationProperties.SetName(b, title);
            inner = new StackPanel();
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            if (remove != null) { var rb = new Button { Content = global::Radiofrog.Core.L.T("Entfernen"), Padding = new Thickness(10, 3, 10, 3) }; AutomationProperties.SetName(rb, title + " entfernen"); rb.Click += (_, __) => remove(); DockPanel.SetDock(rb, Dock.Right); head.Children.Add(rb); }
            head.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 15, VerticalAlignment = VerticalAlignment.Center });
            inner.Children.Add(head);
            b.Child = inner;
            _body.Children.Add(b);
            return b;
        }

        static IEnumerable<(string, string)> Devs(List<DeviceDto> list, params (string, string)[] first) => first.Concat(list.Select(d => (d.Id, d.Name + (d.IsDefault ? " (Standard)" : ""))));

        // ══════════════ Bereiche ══════════════
        void Render()
        {
            if (W == null) return;
            _selSeq = 0;
            var title = Sections.First(s => s[0] == _section)[1];
            Clear(title);
            switch (_section)
            {
                case "audio": Audio(); break;
                case "inputs": Inputs(); break;
                case "talkover": Talkover(); break;
                case "stream": Streams(); break;
                case "lautfm": Lautfm(); break;
                case "record": Record(); break;
                case "listeners": ListenersSection(); break;
                case "remote": RemoteSection(); break;
                case "automation": Automation(); break;
                case "cartwall": Cartwall(); break;
                case "midi": Midi(); break;
                case "keys": Keys(); break;
                case "library": Library(); break;
                case "language": LanguageSettings(); break;
                case "look": Look(); break;
                case "about": About(); break;
            }
        }

        TextBlock _devWarn;
        void Audio()
        {
            Hint(global::Radiofrog.Core.L.T("Radiofrog braucht kein Mischpult: Musik, Carts und Mikrofone werden in der Software gemischt. Der Sendeausgang ist das, was auf Sendung geht (und was du hörst). Fällt das Gerät aus, läuft der Stream trotzdem weiter."));
            Sel(global::Radiofrog.Core.L.T("Sendeausgang"), Devs(_p.Outputs, ("", global::Radiofrog.Core.L.T("Windows-Standardgerät")), ("none", global::Radiofrog.Core.L.T("Keiner – nur Stream/Aufnahme"))), W.OutputDevice, v => { W.OutputDevice = v; CheckDevices(); });
            Sel(global::Radiofrog.Core.L.T("Vorhören (PFL)"), Devs(_p.Outputs, ("", global::Radiofrog.Core.L.T("Aus"))), W.CueDevice, v => { W.CueDevice = v; CheckDevices(); }, global::Radiofrog.Core.L.T("Z. B. Kopfhörer am zweiten Ausgang. Ohne eigenes Gerät gibt es kein Vorhören."));
            Sel(global::Radiofrog.Core.L.T("Zweiter Abhörausgang"), Devs(_p.Outputs, ("", global::Radiofrog.Core.L.T("Aus"))), W.MonitorDevice, v => { W.MonitorDevice = v; CheckDevices(); }, global::Radiofrog.Core.L.T("Gibt das Sendesignal zusätzlich auf einem weiteren Gerät aus – praktisch für Kopfhörer von Gästen."));
            _devWarn = Hint("", true);
            AutomationProperties.SetLiveSetting(_devWarn, AutomationLiveSetting.Assertive);
            CheckDevices();
            Num(global::Radiofrog.Core.L.T("Puffer (Millisekunden)"), W.LatencyMs, v => W.LatencyMs = (int)v, 20, 500, global::Radiofrog.Core.L.T("Kleiner = schneller, größer = stabiler. 60 ms passen meistens."));
            Num(global::Radiofrog.Core.L.T("Lautstärke Vorhören (0 bis 1)"), W.PflLevel, v => W.PflLevel = v, 0, 1);
            Chk(global::Radiofrog.Core.L.T("Begrenzer im Summenausgang (kein Übersteuern bei −1 dBFS)"), W.Limiter, v => W.Limiter = v);
            H(global::Radiofrog.Core.L.T("Sendepegel"));
            Hint(global::Radiofrog.Core.L.T("Wie ein Sendeprozessor beim Radio: Radiofrog misst laufend die Lautheit der ganzen Sendung (Musik und Stimmen) und regelt sie weich auf den Zielwert – für Stream, Aufnahme und Abhören gleich. Pausen und Raumrauschen werden nicht hochgezogen."));
            Chk(global::Radiofrog.Core.L.T("Sendepegel automatisch angleichen"), W.Agc, v => W.Agc = v);
            Num(global::Radiofrog.Core.L.T("Ziel (LUFS)"), W.AgcTargetLufs, v => W.AgcTargetLufs = v, -24, -9, global::Radiofrog.Core.L.T("−14 ist üblich für Webradio und Streaming. Leiser: −16 bis −18."));
            Num(global::Radiofrog.Core.L.T("Höchstens regeln um (± dB)"), W.AgcMaxDb, v => W.AgcMaxDb = v, 1, 12, global::Radiofrog.Core.L.T("Wie stark der Sendepegel nach oben und unten korrigiert werden darf. Klein (3 bis 4) lässt die Dynamik der Musik fast unberührt, groß gleicht stärker an, kann aber Stellen zu leise oder zu laut machen."));
        }

        void LoopbackWarn(string dev)
        {
            var def = _p.Outputs.FirstOrDefault(d => d.IsDefault)?.Id;
            string Eff(string v) => string.IsNullOrEmpty(v) || v == "default" ? def : v;
            if (W.OutputDevice != "none" && Eff(dev) == Eff(W.OutputDevice))
                _v.Say(global::Radiofrog.Core.L.T("Hinweis: Dieses Gerät ist auch der Sendeausgang. Der Eingang nimmt dann die Sendung selbst auf (Rückkopplung). Wenn das nicht gewollt ist, ein anderes Gerät wählen."), true);
        }

        void CheckDevices()
        {
            if (_devWarn == null || _p == null) return;
            var def = _p.Outputs.FirstOrDefault(d => d.IsDefault)?.Id;
            string Eff(string v) => string.IsNullOrEmpty(v) || v == "default" ? def : v;
            var msgs = new List<string>();
            if (!string.IsNullOrEmpty(W.MonitorDevice) && W.OutputDevice != "none" && Eff(W.MonitorDevice) == Eff(W.OutputDevice))
                msgs.Add(global::Radiofrog.Core.L.T("Der zweite Abhörausgang ist dasselbe Gerät wie der Sendeausgang. Die Sendung käme dort doppelt und versetzt heraus (Hall, übersteuert) – Radiofrog lässt ihn deshalb aus. Bitte „Aus“ oder ein anderes Gerät wählen."));
            if (!string.IsNullOrEmpty(W.CueDevice) && W.OutputDevice != "none" && Eff(W.CueDevice) == Eff(W.OutputDevice))
                msgs.Add(global::Radiofrog.Core.L.T("Hinweis: Vorhören läuft über dieselben Lautsprecher wie die Sendung. Das geht nicht auf Sendung, ist aber im Studio zu hören. Besser: Kopfhörer an einem eigenen Ausgang."));
            var warn = string.Join(" ", msgs);
            if (warn.Length > 0 && warn != _devWarn.Text) _v.Say(warn, true); // nicht nur sichtbar, auch ansagen
            _devWarn.Text = warn;
            _devWarn.Visibility = msgs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }


        void Inputs()
        {
            Hint(global::Radiofrog.Core.L.T("Jede Person bekommt ein eigenes Mikrofon (z. B. USB-Mikrofon oder Headset) – Radiofrog mischt sie wie ein Pult. Gäste aus der Ferne: Discord, Teams oder Zoom auf ein eigenes Wiedergabegerät stellen (z. B. ein virtuelles Kabel) und hier als „Wiedergabe mitschneiden“ eintragen. Damit die Gäste die Sendung hören, das Sendesignal über den zweiten Abhörausgang als Mikrofon in das Konferenzprogramm geben."));
            H(global::Radiofrog.Core.L.T("Discord, Teams, Zoom"));
            Hint(global::Radiofrog.Core.L.T("Ein Klick richtet den Eingang Aux / Gäste so ein, dass er hört, was Windows auf dem Standard-Ausgabegerät wiedergibt – also die Stimmen aus Discord. Radiofrog selbst sollte dafür auf einem anderen Ausgang spielen (Audio-Ausgänge), sonst nimmt der Gast-Eingang die Sendung mit auf. Danach Übernehmen."));
            var cableTools = new WrapPanel(); _body.Children.Add(cableTools);
            Btn(global::Radiofrog.Core.L.T("Gast-Eingang für Discord einrichten"), () =>
            {
                var aux = W.Inputs[W.Inputs.Count - 1];
                aux.Enabled = true; aux.Loopback = true; aux.Device = ""; aux.Name = "Discord / Gäste"; aux.Ducks = false; aux.Denoise = 2;
                _v.Say(global::Radiofrog.Core.L.T("Aux / Gäste ist jetzt für Discord eingerichtet. Mit Übernehmen speichern."));
                Render();
            }, cableTools);
            for (int i = 0; i < W.Inputs.Count; i++)
            {
                var c = W.Inputs[i];
                Card(i < 4 ? global::Radiofrog.Core.L.T("Kanal ") + (i + 1) + (string.IsNullOrWhiteSpace(c.Name) ? "" : ": " + c.Name) : "Aux: " + c.Name, out var p);
                Chk(global::Radiofrog.Core.L.T("Kanal benutzen"), c.Enabled, v => c.Enabled = v, null, p);
                Txt("Name", c.Name, v => c.Name = v, "Z. B. Moderation, Gast 1", p);
                int quelleIdx = _selSeq;
                Sel(global::Radiofrog.Core.L.T("Quelle"), new[] { ("false", global::Radiofrog.Core.L.T("Mikrofon / Line-Eingang")), ("true", global::Radiofrog.Core.L.T("Wiedergabe mitschneiden (Gäste per Discord, Teams, Zoom …)")) }, c.Loopback ? "true" : "false",
                    v => { _refocusSel = quelleIdx; c.Loopback = v == "true"; c.Device = ""; if (c.Loopback) { c.Ducks = false; if (c.Denoise == 0) c.Denoise = 2; } Dispatcher.BeginInvoke((Action)Render); }, null, p);
                Sel(global::Radiofrog.Core.L.T("Gerät"), Devs(c.Loopback ? _p.Outputs : _p.Captures, ("", c.Loopback ? global::Radiofrog.Core.L.T("Windows-Standardausgabe") : global::Radiofrog.Core.L.T("Windows-Standardmikrofon"))), c.Device, v => { c.Device = v; if (c.Loopback) LoopbackWarn(v); }, global::Radiofrog.Core.L.T("Jedes Wiedergabegerät ist erlaubt, auch normale Soundkarten. Nimmt der Eingang den eigenen Sendeausgang auf, entsteht eine Rückkopplung."), p);
                Num(global::Radiofrog.Core.L.T("Vorverstärkung (dB)"), c.GainDb, v => c.GainDb = v, -20, 30, null, p);
                Chk(global::Radiofrog.Core.L.T("Talkover: Musik absenken, wenn dieser Kanal an ist"), c.Ducks, v => c.Ducks = v,
                    global::Radiofrog.Core.L.T("Ist das an, wird die Musik immer leiser, sobald dieser Kanal AN ist – auch wenn gerade niemand spricht. Für Gäste-Leitungen (Discord, Teams, Zoom) besser aus. Welcher Kanal gerade absenkt, steht im Mischpult unter den Reglern."), p);
                Sel(global::Radiofrog.Core.L.T("Rauschfilter"), new[] { ("0", global::Radiofrog.Core.L.T("Aus")), ("1", global::Radiofrog.Core.L.T("Leicht")), ("2", global::Radiofrog.Core.L.T("Mittel (empfohlen für Discord)")), ("3", global::Radiofrog.Core.L.T("Stark")) }, c.Denoise.ToString(),
                    v => c.Denoise = int.TryParse(v, out var dn) ? dn : 0,
                    global::Radiofrog.Core.L.T("Nimmt gleichbleibendes Rauschen heraus und dämpft Atmen und Tastaturklappern in den Sprechpausen. Was gleichzeitig mit der Stimme klingt, bleibt hörbar. Stärker = mehr Wirkung, aber die Stimme klingt etwas dünner."), p);
                Chk(global::Radiofrog.Core.L.T("Beim Start gleich einschalten"), c.StartOn, v => c.StartOn = v, null, p);
            }
            H(global::Radiofrog.Core.L.T("Eigene Stimme im Kopfhörer"));
            Hint(global::Radiofrog.Core.L.T("Radiofrog mischt im Computer – deine Stimme käme dadurch etwa eine Zehntelsekunde verspätet im Kopfhörer an und klingt wie ein Echo. Besser: dich selbst verzögerungsfrei über das Audio-Interface hören (z. B. „Direct Monitor“ am Focusrite oder den Kopfhörerausgang am USB-Mikrofon). Stream und Aufnahme enthalten die Mikrofone immer; Gäste (Aux) hörst du weiterhin."));
            Chk(global::Radiofrog.Core.L.T("Eigene Mikrofone trotzdem im Sendeausgang (Kopfhörer) mithören"), W.MonitorMics, v => W.MonitorMics = v, global::Radiofrog.Core.L.T("Nur sinnvoll ohne Direct Monitor – dann hörst du dich mit Verzögerung."));
            Chk(global::Radiofrog.Core.L.T("Musik im Kopfhörer leiser stellen (Player und Carts)"), W.MonitorMusicDuck, v => W.MonitorMusicDuck = v, global::Radiofrog.Core.L.T("Nur für dich im Sendeausgang (Kopfhörer/Lautsprecher), damit du zum Beispiel deinen Screenreader besser hörst. Stream, Aufnahme und der zweite Abhörausgang bleiben unverändert, ebenso deine Mikrofone und die Gäste-Leitung. Tasten dafür legst du unter Tastatur mit einem Knopf an: Strg+Alt+M schaltet ein und aus, Strg+Alt+Bild ab macht die Musik 3 dB leiser, Strg+Alt+Bild auf wieder lauter."));
            Num(global::Radiofrog.Core.L.T("Musik im Kopfhörer absenken um (dB, negativ)"), W.MonitorMusicDb, v => W.MonitorMusicDb = v, -40, 0);
            Chk(global::Radiofrog.Core.L.T("Zweiter Abhörausgang: Musik nur auf Tastendruck (für Discord/Gast über virtuelles Audiokabel)"), W.GuestFeedByKey, v => W.GuestFeedByKey = v, global::Radiofrog.Core.L.T("Der zweite Ausgang überträgt dann nur deine Mikrofone (nie die Gäste-Leitung Aux – so hört der Gast sich nicht selbst). Die Musik und die Carts kommen erst dazu, wenn du den Befehl „Musik für den Gast an/aus“ (GUESTMUSIC ON/OFF) auslöst – am besten auf eine Taste legen (Einstellungen › Tasten). Aus = der zweite Ausgang bekommt wie bisher alles."));
            H(global::Radiofrog.Core.L.T("Mikrofon-Automatik"));
            Hint(global::Radiofrog.Core.L.T("Hebt leise Stimmen weich auf Sprechlautstärke an und bremst laute ab – jedes Mikrofon für sich. Sprechpausen bleiben leise."));
            Chk(global::Radiofrog.Core.L.T("Mikrofone automatisch angleichen"), W.MicAgc, v => W.MicAgc = v);
            Num(global::Radiofrog.Core.L.T("Ziel für Stimmen (LUFS)"), W.MicAgcTargetLufs, v => W.MicAgcTargetLufs = v, -26, -12, global::Radiofrog.Core.L.T("−18 passt meist; die Summen-Automatik bringt danach alles auf den Sendepegel."));
            Num(global::Radiofrog.Core.L.T("Eingangspuffer (Millisekunden)"), W.InputLatencyMs, v => W.InputLatencyMs = v, 10, 200, global::Radiofrog.Core.L.T("Bei Aussetzern erhöhen."));
        }

        void Talkover()
        {
            Hint(global::Radiofrog.Core.L.T("Sobald ein Mikrofon an ist, wird die Musik (Player und Carts) weich abgesenkt – wie ein Moderationspult mit Ducking."));
            Chk(global::Radiofrog.Core.L.T("Automatisch absenken, wenn ein Mikrofon an ist"), W.AutoTalkover, v => W.AutoTalkover = v);
            Num(global::Radiofrog.Core.L.T("Absenkung (dB)"), W.TalkoverDb, v => W.TalkoverDb = v, -40, 0);
            Num(global::Radiofrog.Core.L.T("Absenken in (Sekunden)"), W.TalkoverAttack, v => W.TalkoverAttack = v, 0.01, 3);
            Num(global::Radiofrog.Core.L.T("Zurück in (Sekunden)"), W.TalkoverRelease, v => W.TalkoverRelease = v, 0.05, 5);
            H(global::Radiofrog.Core.L.T("Mikrofon vergessen?"));
            Hint(global::Radiofrog.Core.L.T("Radiofrog warnt, wenn ein Mikrofon (Kanal 1 bis 4) länger an ist, während Musik läuft – als Meldung, die der Screenreader sofort vorliest, und rot im Mischpult. Danach erinnert es jede Minute neu. Gäste-Leitungen zählen nicht."));
            Num(global::Radiofrog.Core.L.T("Warnen nach (Sekunden, 0 = nie)"), W.MicOpenWarnSeconds, v => W.MicOpenWarnSeconds = (int)v, 0, 600);
        }

        void UpdateLautfmNavigation()
        {
            if(W==null)return;
            foreach(ListBoxItem li in _nav.Items)if((string)li.Tag=="lautfm")li.Visibility=LautfmIntegration.Active(W)?Visibility.Visible:Visibility.Collapsed;
            if(_section=="lautfm"&&!LautfmIntegration.Active(W))_section="stream";
        }
        void Streams()
        {
            var integration=Chk(global::Radiofrog.Core.L.T("laut.fm-Funktionen aktivieren"),W.LautfmFeaturesEnabled,value=>{W.LautfmFeaturesEnabled=value;UpdateLautfmNavigation();},global::Radiofrog.Core.L.T("Schaltet automatische Titelwarnungen, Werbung und Nachrichten gemeinsam ein oder aus. Der Encoder bleibt nutzbar. Mit Übernehmen wirksam."));
            integration.Visibility=LautfmIntegration.HasEncoder(W)?Visibility.Visible:Visibility.Collapsed;

            Hint(global::Radiofrog.Core.L.T("Radiofrog sendet direkt an Icecast- oder Shoutcast-Server – kein zusätzliches Programm nötig. Für laut.fm: Zugangsdaten aus der laut.fm-Verwaltung (Live-Sendung) eintragen, Mountpoint = Stationsname."));
            H(global::Radiofrog.Core.L.T("Stille-Alarm"));
            Chk(global::Radiofrog.Core.L.T("Warnen, wenn auf Sendung nichts zu hören ist"), W.SilenceAlarm, v => W.SilenceAlarm = v, global::Radiofrog.Core.L.T("Gilt, solange ein Stream oder die Aufnahme läuft. Radiofrog sagt die Warnung sofort an (Sprache und Braille) und wiederholt sie alle 30 Sekunden. Abgerissene Streams werden ebenfalls gemeldet."));
            Num(global::Radiofrog.Core.L.T("Warnen nach (Sekunden Stille)"), W.SilenceSeconds, v => W.SilenceSeconds = (int)v, 3, 120);
            Num(global::Radiofrog.Core.L.T("Als Stille gilt leiser als (dB)"), W.SilenceDb, v => W.SilenceDb = v, -80, -20, global::Radiofrog.Core.L.T("Standard −50 dB. Bei leisem Hintergrundrauschen ggf. höher stellen."));
            Chk(global::Radiofrog.Core.L.T("Stille-Retter: bei Stille selbst den nächsten Titel starten"), W.SilenceRescue, v => W.SilenceRescue = v, global::Radiofrog.Core.L.T("Nur wenn ein Encoder (Stream) verbunden ist und kein Mikrofon offen ist. Radiofrog startet den nächsten Titel der Playlist; ist keiner da, kommt ein zufälliger Titel aus dem Musikautomatik-Ordner oder der Bibliothek dazu. Radiofrog sagt an, was gestartet wurde."));
            Num(global::Radiofrog.Core.L.T("Stille-Retter greift nach (Sekunden Stille)"), W.SilenceRescueSeconds, v => W.SilenceRescueSeconds = (int)v, 5, 300);
            H("Streams");
            if (W.Streams.Count == 0) Hint(global::Radiofrog.Core.L.T("Noch kein Stream eingerichtet."));
            foreach (var s in W.Streams.ToList())
            {
                var st = s;
                Card(string.IsNullOrWhiteSpace(s.Name) ? "Stream" : s.Name, out var p, () => { W.Streams.Remove(st); Render(); });
                Txt("Name", s.Name, v => s.Name = v, null, p);
                Chk(global::Radiofrog.Core.L.T("Mit „Stream an“ (Kopfleiste / MIDI) starten"), s.Enabled, v => s.Enabled = v, null, p);
                Sel("Server", new[] { ("icecast", "Icecast 2 (auch laut.fm)"), ("shoutcast", "Shoutcast 1/2 (Legacy)") }, s.Server, v => s.Server = v, null, p);
                TextBlock warn = null;
                TextBox mount = null;
                void CheckMount(bool fix)
                {
                    var m = Regex.Match((s.Host ?? "").Trim(), @"^([a-z0-9_-]+)\.stream\.laut\.fm$", RegexOptions.IgnoreCase);
                    var want = m.Success ? "/" + m.Groups[1].Value.ToLowerInvariant() : null;
                    if (want != null && fix && (string.IsNullOrWhiteSpace(s.Mount) || Regex.IsMatch(s.Mount.Trim(), "^/?live$", RegexOptions.IgnoreCase))) { s.Mount = want; if (mount != null && mount.Text != want) mount.Text = want; }
                    bool bad = want != null && ("/" + (s.Mount ?? "").Trim().TrimStart('/')).ToLowerInvariant() != want;
                    if (warn != null) { warn.Text = bad ? global::Radiofrog.Core.L.F("Bei laut.fm muss der Mountpoint „{0}“ heißen (Stationsname) – sonst lehnt der Server ab.",want) : ""; warn.Visibility = bad ? Visibility.Visible : Visibility.Collapsed; }
                }
                Sel(global::Radiofrog.Core.L.T("Anbieter"), new[]{("auto",global::Radiofrog.Core.L.T("Automatisch erkennen")),("lautfm","laut.fm"),("generic",global::Radiofrog.Core.L.T("Anderer Anbieter"))},s.Provider,value=>{s.Provider=value;UpdateLautfmNavigation();integration.Visibility=LautfmIntegration.HasEncoder(W)?Visibility.Visible:Visibility.Collapsed;},null,p);
                Txt(global::Radiofrog.Core.L.T("Server-Adresse"), s.Host, v => { s.Host = v; CheckMount(true);UpdateLautfmNavigation();integration.Visibility=LautfmIntegration.HasEncoder(W)?Visibility.Visible:Visibility.Collapsed; }, "Z. B. meinsender.stream.laut.fm", p);
                Num("Port", s.Port, v => s.Port = (int)v, 1, 65535, null, p);
                mount = Txt("Mountpoint", s.Mount, v => { s.Mount = v; CheckMount(false); }, global::Radiofrog.Core.L.T("Nur Icecast. Bei laut.fm der Stationsname, z. B. /meinsender."), p);
                warn = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 8) };
                warn.SetResourceReference(TextBlock.ForegroundProperty, "Rl.OnAir");
                AutomationProperties.SetLiveSetting(warn, AutomationLiveSetting.Assertive);
                p.Children.Add(warn);
                CheckMount(false);
                Txt(global::Radiofrog.Core.L.T("Benutzer"), s.User, v => s.User = v, "Meist „source“.", p);
                Pwd(global::Radiofrog.Core.L.T("Passwort"), s.Password, v => s.Password = v, global::Radiofrog.Core.L.T("Wird verschlüsselt gespeichert."), p);
                Sel("Format", new[] { ("mp3", "MP3"), ("aac", "AAC (ADTS)") }, s.Format, v => s.Format = v, null, p);
                Sel("Bitrate", new[] { ("96", "96 kbit/s"), ("128", "128 kbit/s"), ("160", "160 kbit/s"), ("192", "192 kbit/s"), ("256", global::Radiofrog.Core.L.T("256 kbit/s (nur MP3)")), ("320", global::Radiofrog.Core.L.T("320 kbit/s (nur MP3)")) }, s.Bitrate.ToString(), v => s.Bitrate = int.Parse(v), null, p);
                Sel(global::Radiofrog.Core.L.T("Abtastrate des Streams"), new[] { ("0", global::Radiofrog.Core.L.T("Wie das Audiogerät")), ("44100", "44100 Hz") }, s.SampleRate == 44100 ? "44100" : "0", v => s.SampleRate = int.Parse(v), global::Radiofrog.Core.L.T("44100 Hz rechnet nur den Stream um; dein Audiogerät bleibt, wie es ist. Hilfreich, wenn der Server die Verbindung immer wieder trennt."), p);
                Txt(global::Radiofrog.Core.L.T("Sendername"), s.StationName, v => s.StationName = v, null, p);
                Txt("Genre", s.Genre, v => s.Genre = v, null, p);
                Txt(global::Radiofrog.Core.L.T("Webseite"), s.Url, v => s.Url = v, null, p);
                Chk(global::Radiofrog.Core.L.T("In Verzeichnissen anzeigen (öffentlich)"), s.Public, v => s.Public = v, null, p);
                Chk(global::Radiofrog.Core.L.T("Titel an den Server senden"), s.SendMetadata, v => s.SendMetadata = v, null, p);
                Txt(global::Radiofrog.Core.L.T("Titelanzeige"), s.MetaTemplate, v => s.MetaTemplate = v, global::Radiofrog.Core.L.T("%a = Interpret, %t = Titel"), p);
                p.Children.Add(new TextBlock { Text = global::Radiofrog.Core.L.T("Nicht als Titel senden:"), Margin = new Thickness(0, 8, 0, 2) });
                var skip = new WrapPanel();
                AutomationProperties.SetName(skip, global::Radiofrog.Core.L.T("Nicht als Titel senden"));
                foreach (var kv in new[] { ("jingle", "Jingles"), ("ad", global::Radiofrog.Core.L.T("Werbung")), ("news", global::Radiofrog.Core.L.T("Nachrichten")), ("voice", global::Radiofrog.Core.L.T("Wort")), ("other", global::Radiofrog.Core.L.T("Sonstiges")), ("music", global::Radiofrog.Core.L.T("Musik")) })
                {
                    var type = kv.Item1;
                    var c = new CheckBox { Content = kv.Item2, IsChecked = s.MetaSkipTypes.Contains(type), Margin = new Thickness(0, 2, 16, 2) };
                    AutomationProperties.SetName(c, kv.Item2 + global::Radiofrog.Core.L.T(" nicht als Titel senden"));
                    c.Checked += (_, __) => { if (!s.MetaSkipTypes.Contains(type)) s.MetaSkipTypes.Add(type); };
                    c.Unchecked += (_, __) => s.MetaSkipTypes.Remove(type);
                    skip.Children.Add(c);
                }
                p.Children.Add(skip);
                Sel(global::Radiofrog.Core.L.T("Stattdessen anzeigen"), new[] { ("keep", global::Radiofrog.Core.L.T("Letzten Titel stehen lassen")), ("station", global::Radiofrog.Core.L.T("Sendername")), ("text", global::Radiofrog.Core.L.T("Eigenen Text")) }, s.MetaOnSkip, v => s.MetaOnSkip = v, global::Radiofrog.Core.L.T("Gilt für die oben ausgeschlossenen Arten. Carts senden nie Titel."), p);
                Txt(global::Radiofrog.Core.L.T("Eigener Text"), s.MetaSkipText, v => s.MetaSkipText = v, global::Radiofrog.Core.L.T("Nur bei „Eigenen Text“, z. B. „Mein Sender – Die besten Hits“."), p);
                Chk(global::Radiofrog.Core.L.T("Bei Abbruch automatisch neu verbinden"), s.AutoReconnect, v => s.AutoReconnect = v, null, p);
                Num(global::Radiofrog.Core.L.T("Live-Puffer (Sekunden, nur laut.fm)"), s.LiveBuffer, v => s.LiveBuffer = (int)v, 0, 90, global::Radiofrog.Core.L.T("0 = Standard (15 s). Sonst 15 bis 90: größer übersteht wackelige Leitungen besser, Hörer hören dich aber später."), p);
                Chk(global::Radiofrog.Core.L.T("Laufenden AutoDJ-Titel nicht abschneiden (nur laut.fm)"), s.WaitForSongEnd, v => s.WaitForSongEnd = v, global::Radiofrog.Core.L.T("Du gehst erst nach Ende des Titels auf Sendung – unter Umständen einen ganzen Song später."), p);
                Btn(global::Radiofrog.Core.L.T("Diesen Stream klonen"), () =>
                {
                    // Kopie mit allen Einstellungen, aber eigener Kennung – danach nur noch Name und Mountpoint anpassen
                    var copy = Newtonsoft.Json.JsonConvert.DeserializeObject<StreamConfig>(Newtonsoft.Json.JsonConvert.SerializeObject(st));
                    copy.Id = Guid.NewGuid().ToString("N").Substring(0, 8);
                    copy.Name = (string.IsNullOrWhiteSpace(st.Name) ? "Stream" : st.Name) + global::Radiofrog.Core.L.T(" (Kopie)");
                    W.Streams.Insert(W.Streams.IndexOf(st) + 1, copy);
                    Render();
                    _v.Say(global::Radiofrog.Core.L.F("Stream geklont: {0}. Passe Name und Mountpoint an.", copy.Name));
                }, p, global::Radiofrog.Core.L.F("Stream {0} klonen", st.Name));
            }
            Btn(global::Radiofrog.Core.L.T("+ Stream hinzufügen"), () =>
            {
                W.Streams.Add(new StreamConfig { Name = "Stream " + (W.Streams.Count + 1), StationName = string.IsNullOrWhiteSpace(W.StationName) ? "Radiofrog" : W.StationName });
                Render();
                _v.Say(global::Radiofrog.Core.L.T("Stream hinzugefügt"));
            });
        }

        void Lautfm()
        {
            H(global::Radiofrog.Core.L.T("Werbung bei Live-Sendungen"));
            Hint(global::Radiofrog.Core.L.T("laut.fm verlangt bei Live-Sendungen einen Werbe-Trigger pro halber Stunde, mit mindestens 15 Minuten Abstand. Danach spielt laut.fm jedem Hörer bis zu drei Werbungen (max. 100 Sekunden) ein. Radiofrog zeigt oben, wann die Werbung fällig ist, und löst sie per Knopf „Werbung“ aus (oder Befehl ADBREAK für MIDI/Tastatur). Schaltet sich laut.fm selbst ein: 50 Minuten nach dem letzten Trigger wird für den nächsten Titelwechsel vorgemerkt, nach 60 Minuten hart eingefügt."));
            Hint(global::Radiofrog.Core.L.T("Werbe-Trigger im Titel: Enthält Titel oder Interpret einer Datei AD_BREAK, AD_BREAK_BEFORE, AD_BREAK_AFTER oder START_AD_BREAK (z. B. „AD_BREAK Superradio Jingle“), ist der Titel selbst der Trigger. Radiofrog schickt seine Titelanzeige dann immer an laut.fm – auch bei Jingles – und zählt die halbe Stunde als erledigt. Bei AD_BREAK_AFTER kommt die Werbung nach dem Titel, sonst davor. laut.fm entfernt das Trigger-Wort aus der Anzeige."));
            Chk(global::Radiofrog.Core.L.T("Werbe-Erinnerung und Knopf anzeigen"), W.AdEnabled, v => W.AdEnabled = v);
            Chk(global::Radiofrog.Core.L.T("Nur erinnern, wenn ein Stream verbunden ist"), W.AdOnlyWhenLive, v => W.AdOnlyWhenLive = v);
            Num(global::Radiofrog.Core.L.T("Erinnern ab (Minuten vor Ende der halben Stunde)"), W.AdWarnMinutes, v => W.AdWarnMinutes = (int)v, 1, 25);
            Chk(global::Radiofrog.Core.L.T("Automatisch: fällige Werbung beim nächsten Titelwechsel auslösen"), W.AdAuto, v => W.AdAuto = v, global::Radiofrog.Core.L.T("In der letzten Minute einer halben Stunde löst Radiofrog sofort aus, falls noch nichts gelaufen ist."));
            Sel(global::Radiofrog.Core.L.T("Auslösen über"), new[] { ("auto", global::Radiofrog.Core.L.T("laut.fm-Werbeschnittstelle, sonst Titel „START_AD_BREAK“ (empfohlen)")), ("api", global::Radiofrog.Core.L.T("Nur laut.fm-Werbeschnittstelle")), ("meta", global::Radiofrog.Core.L.T("Nur Titel „START_AD_BREAK“")) }, W.AdMethod, v => W.AdMethod = v, global::Radiofrog.Core.L.T("Die Schnittstelle nutzt die Live-Zugangsdaten aus „Stream (Encoder)“."));
            var row = new DockPanel { MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Left };
            var file = new TextBox { Text = W.AdTriggerFile ?? "", MinWidth = 320 };
            file.TextChanged += (_, __) => W.AdTriggerFile = file.Text;
            var pick = new Button { Content = global::Radiofrog.Core.L.T("Wählen …"), Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(12, 4, 12, 4) };
            AutomationProperties.SetName(pick, global::Radiofrog.Core.L.T("Audio beim Auslösen wählen"));
            pick.Click += (_, __) => _v.Request(new JObject { ["type"] = "pickFile", ["title"] = global::Radiofrog.Core.L.T("Audio zum Werbe-Trigger") }, m => { var pth = (string)m["path"]; if (!string.IsNullOrEmpty(pth)) file.Text = pth; });
            DockPanel.SetDock(pick, Dock.Right); row.Children.Add(pick); row.Children.Add(file);
            _body.Children.Add(new Label { Content = global::Radiofrog.Core.L.T("Audio beim Auslösen (optional)"), Target = file, Padding = new Thickness(0), Margin = new Thickness(0, 6, 0, 3) });
            AutomationProperties.SetName(file, global::Radiofrog.Core.L.T("Audio beim Auslösen (optional)"));
            AutomationProperties.SetHelpText(file, global::Radiofrog.Core.L.T("Z. B. Jingle „Gleich geht’s weiter“"));
            _body.Children.Add(row);

            H(global::Radiofrog.Core.L.T("laut.fm-Nachrichten"));
            Hint(global::Radiofrog.Core.L.T("Der Knopf „Nachrichten“ lädt die aktuelle Ausgabe von laut.fm und plant sie als Nächstes ein (oder spielt sie sofort). Dafür brauchst du den Stationsnamen und den API-Schlüssel – du kannst auch die ganze Adresse von laut.fm in das Feld „Station“ einfügen, Radiofrog trennt sie."));
            PasswordBox key = null; ComboBox kind = null;
            TextBox st = null;
            st = Txt("Station", W.LautfmStation, v =>
            {
                var m = Regex.Match(v.Trim(), @"^https?://([^:@/]+):([^@/]+)@api\.radioadmin\.laut\.fm(?:/news/([123]))?", RegexOptions.IgnoreCase);
                if (m.Success)
                {
                    W.LautfmStation = Uri.UnescapeDataString(m.Groups[1].Value); W.LautfmKey = Uri.UnescapeDataString(m.Groups[2].Value);
                    if (m.Groups[3].Success) W.NewsKind = int.Parse(m.Groups[3].Value);
                    Dispatcher.BeginInvoke((Action)(() => { st.Text = W.LautfmStation; if (key != null) key.Password = W.LautfmKey; if (kind != null) kind.SelectedIndex = W.NewsKind - 1; _v.Toast(global::Radiofrog.Core.L.T("Station und API-Schlüssel übernommen.")); }));
                    return;
                }
                W.LautfmStation = v;
            }, "Z. B. hitradiod1");
            key = Pwd(global::Radiofrog.Core.L.T("API-Schlüssel"), W.LautfmKey, v => W.LautfmKey = v, global::Radiofrog.Core.L.T("Wird verschlüsselt gespeichert."));
            kind = Sel(global::Radiofrog.Core.L.T("Standard"), new[] { ("1", global::Radiofrog.Core.L.T("Nachrichten + Wetter (etwa 3 Minuten)")), ("2", global::Radiofrog.Core.L.T("Nur Nachrichten (etwa 2,5 Minuten)")), ("3", global::Radiofrog.Core.L.T("Nur Wetter (etwa 30 Sekunden)")) }, W.NewsKind.ToString(), v => W.NewsKind = int.Parse(v));
        }

        void Record()
        {
            Hint(global::Radiofrog.Core.L.T("Schneidet das Sendesignal mit (Kopfleiste „REC“ oder Befehl RECORD ON/OFF)."));
            Btn(global::Radiofrog.Core.L.T("R als Aufnahmetaste einrichten"),()=>{if(Hotkeys.TryGet(W.Keys,"R",out var previous)&&previous!="RECORD ON/OFF"&&previous!="RECORD START/STOP"){_v.Say(global::Radiofrog.Core.L.T("R ist bereits belegt. Bitte unter Tastatur prüfen und dort ändern."),true);return;}W.Keys["R"]="RECORD ON/OFF";_v.Say(global::Radiofrog.Core.L.T("R schaltet nach dem Speichern die Aufnahme ein und aus. In Textfeldern bleibt R ein Buchstabe."));});
            Folder(global::Radiofrog.Core.L.T("Ordner"), W.Recorder.Folder, v => W.Recorder.Folder = v, global::Radiofrog.Core.L.T("Ordner für Aufnahmen"), global::Radiofrog.Core.L.T("Musik\\Radiofrog Aufnahmen"));
            Sel("Format", new[] { ("mp3", "MP3"), ("aac", "AAC"), ("wav", global::Radiofrog.Core.L.T("WAV (unkomprimiert)")) }, W.Recorder.Format, v => W.Recorder.Format = v);
            Sel("Bitrate", new[] { ("128", "128 kbit/s"), ("192", "192 kbit/s"), ("256", "256 kbit/s"), ("320", "320 kbit/s") }, W.Recorder.Bitrate.ToString(), v => W.Recorder.Bitrate = int.Parse(v));
            Chk(global::Radiofrog.Core.L.T("Zur vollen Stunde neue Datei beginnen"), W.Recorder.SplitHourly, v => W.Recorder.SplitHourly = v);
            Chk(global::Radiofrog.Core.L.T("Cue-Datei mit den Titelzeiten anlegen"), W.Recorder.Cue, v => W.Recorder.Cue = v, global::Radiofrog.Core.L.T("Legt neben jeder Aufnahme eine gleichnamige .cue-Datei an. Sie enthält zu jedem Titel Interpret, Titel und die genaue Startzeit, damit Player wie Winamp, foobar2000 oder VLC beim Abspielen den richtigen Titel anzeigen."));
        }

        void Automation()
        {
            Num(global::Radiofrog.Core.L.T("„Weiter“ blendet aus in (Sekunden)"), W.NextFade, v => W.NextFade = v, 0, 10);
            Num(global::Radiofrog.Core.L.T("Stopp-Taste blendet aus in (Sekunden)"), W.StopFade, v => W.StopFade = v, 0, 10, global::Radiofrog.Core.L.T("0 = sofort stoppen"));
            Num(global::Radiofrog.Core.L.T("„Ausblenden“-Taste: Dauer (Sekunden)"), W.FadeOutSeconds, v => W.FadeOutSeconds = v, 0.5, 20, global::Radiofrog.Core.L.T("F7 / F8 oder der Knopf im Player"));
            Hint(Radiofrog.Core.L.T("Radiofrog startet immer mit leerer Playlist. Gespeicherte M3U-Playlisten lassen sich über Öffnen laden. Automation wird ausdrücklich gestartet."));
            Chk(global::Radiofrog.Core.L.T("Gespielte Titel in der Playlist behalten"), W.KeepPlayedRows, v => W.KeepPlayedRows = v, global::Radiofrog.Core.L.T("Aus (Standard): Ein Titel verschwindet aus der Playlist, sobald er gespielt ist. Das Sendeprotokoll führt ihn weiter."));
            Num(global::Radiofrog.Core.L.T("Dabei höchstens so viele gespielte behalten"), W.KeepPlayed, v => W.KeepPlayed = (int)v, 0, 500);
            H(global::Radiofrog.Core.L.T("Lautheit"));
            Hint(global::Radiofrog.Core.L.T("Heutige Musik ist sehr unterschiedlich laut gemastert. Der Lautheitsausgleich misst jeden Titel (EBU R128) und bringt ihn auf denselben Wert – so springt die Lautstärke nicht zwischen den Titeln."));
            Chk(global::Radiofrog.Core.L.T("Lautheit aller Titel angleichen"), W.Normalize, v => W.Normalize = v);
            Num(global::Radiofrog.Core.L.T("Ziel-Lautheit (LUFS)"), W.TargetLufs, v => W.TargetLufs = v, -30, -9, global::Radiofrog.Core.L.T("−18 passt für Webradio mit Moderation. Leiser: −23 (Rundfunk-Norm), lauter: −14 (wie Spotify)."));
            Num(global::Radiofrog.Core.L.T("Leise Titel höchstens lauter um (dB)"), W.MaxBoostDb, v => W.MaxBoostDb = v, 0, 15);
            Chk("Auch Carts (Jingles, Effekte) angleichen", W.NormalizeCarts, v => W.NormalizeCarts = v);
            H(global::Radiofrog.Core.L.T("Automatische Cue-Punkte"));
            Hint(global::Radiofrog.Core.L.T("Beim Hinzufügen wird jeder Titel einmal analysiert: Stille am Anfang und Ende wird übersprungen, und „Start Next“ liegt dort, wo die Musik ausklingt. Von Hand gesetzte Punkte merkt sich Radiofrog pro Datei."));
            Chk(global::Radiofrog.Core.L.T("Titel automatisch analysieren"), W.AutoAnalyze, v => W.AutoAnalyze = v);
            Num(global::Radiofrog.Core.L.T("Cue-In ab Pegel (dB)"), W.CueInDb, v => W.CueInDb = v, -80, -10);
            Num(global::Radiofrog.Core.L.T("Cue-Out unter Pegel (dB)"), W.CueOutDb, v => W.CueOutDb = v, -80, -10);
            Num(global::Radiofrog.Core.L.T("Start Next unter Pegel (dB)"), W.StartNextDb, v => W.StartNextDb = v, -40, -3, global::Radiofrog.Core.L.T("Höher = der nächste Titel startet früher."));
            Num(global::Radiofrog.Core.L.T("Höchstens so früh vor dem Ende (Sekunden)"), W.MaxOverlap, v => W.MaxOverlap = v, 0, 30);
            H(global::Radiofrog.Core.L.T("Playlist und Papierkorb"));
            Chk(global::Radiofrog.Core.L.T("Immer mit leerer Playlist starten"), W.StartEmptyPlaylist, v => W.StartEmptyPlaylist = v, global::Radiofrog.Core.L.T("Aus: Die Playlist bleibt nach Neustart oder Update erhalten, wie die Cartwall."));
            Chk(global::Radiofrog.Core.L.T("Papierkorb verwenden"), W.TrashEnabled, v => W.TrashEnabled = v, global::Radiofrog.Core.L.T("Entfernte Playlist-Titel landen im Papierkorb. Aus: Titel werden sofort entfernt, der Reiter Papierkorb verschwindet nach dem Neustart des Fensters."));
            Chk(global::Radiofrog.Core.L.T("Papierkorb beim Beenden leeren"), W.TrashClearOnExit, v => W.TrashClearOnExit = v);
            H(global::Radiofrog.Core.L.T("Musikautomatik"));
            Hint(global::Radiofrog.Core.L.T("Wird die Playlist in der Automation leer, legt Radiofrog zufällig Titel aus diesem Ordner nach – so gibt es nie Stille."));
            Chk(global::Radiofrog.Core.L.T("Leere Playlist automatisch auffüllen"), W.AutoFill, v => W.AutoFill = v);
            Folder(global::Radiofrog.Core.L.T("Ordner für die Musikautomatik"), W.AutoFillFolder, v => W.AutoFillFolder = v, global::Radiofrog.Core.L.T("Musikordner für die Automatik"));
        }

        void Cartwall()
        {
            Hint(global::Radiofrog.Core.L.T("Jede Seite hat 64 Tasten (8 × 8) – genau wie das Grid des APC mini. Auf dem APC wird immer die gerade gewählte Seite gesteuert."));
            Num(global::Radiofrog.Core.L.T("Anzahl Seiten"), W.CartPages, v => W.CartPages = (int)v, 1, 12);
            Chk(global::Radiofrog.Core.L.T("Immer nur ein Cart gleichzeitig (startet ein neues, stoppt das alte)"), W.CartExclusive, v => W.CartExclusive = v);
            Chk(global::Radiofrog.Core.L.T("Lautstärkeregler an den Cart-Tasten zeigen"), W.CartFaders, v => W.CartFaders = v);
        }

        // ── MIDI ──
        string _lastMidi = "–";
        TextBlock _midiLast;
        Action<JObject> _learnCb;

        public void OnMidiActivity(string desc) { _lastMidi = desc; if (_midiLast != null) _midiLast.Text = global::Radiofrog.Core.L.T("Zuletzt: ") + desc; }

        TextBlock _remAddr, _remPin, _remInfo;

        void RemoteSection()
        {
            Hint(global::Radiofrog.Core.L.T("Mit der Fernbedienung bedienst du Radiofrog von einem Tablet im selben WLAN aus: Playlist, Player, Cartwall, Mikrofone, Notizen, Musikdatenbank und Hörerzahl. Der Ton bleibt auf diesem Rechner. Auf dem Tablet gibst du die Adresse dieses Rechners ein und koppelst es einmal mit der PIN. Einstellungen und Dateidialoge sind auf dem Tablet gesperrt."));
            Chk(global::Radiofrog.Core.L.T("Tablet-Fernbedienung einschalten"), W.RemoteEnabled, v => W.RemoteEnabled = v, global::Radiofrog.Core.L.T("Erst nach Übernehmen aktiv. Die Verbindung ist nicht verschlüsselt; benutze sie nur in deinem eigenen, vertrauenswürdigen Netzwerk. Windows fragt beim ersten Einschalten, ob die Firewall den Zugriff im privaten Netzwerk zulassen soll."));
            Num(global::Radiofrog.Core.L.T("Port"), W.RemotePort, v => W.RemotePort = (int)v, 1024, 65535, global::Radiofrog.Core.L.T("Standard 8787."));
            H(global::Radiofrog.Core.L.T("Verbindung"));
            _remAddr = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = global::Radiofrog.Core.L.T("Noch nicht abgefragt."), Margin = new Thickness(0, 2, 0, 2) };
            AutomationProperties.SetName(_remAddr, global::Radiofrog.Core.L.T("Adresse für das Tablet")); _body.Children.Add(_remAddr);
            _remPin = new TextBlock { FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 2) };
            AutomationProperties.SetName(_remPin, global::Radiofrog.Core.L.T("PIN zum Koppeln")); _body.Children.Add(_remPin);
            _remInfo = Hint("");
            AutomationProperties.SetName(_remInfo, global::Radiofrog.Core.L.T("Status der Fernbedienung"));
            var tools = new WrapPanel(); _body.Children.Add(tools);
            Btn(global::Radiofrog.Core.L.T("Neue PIN erzeugen"), () => _v.Send(new { type = "remote.newPin" }), tools);
            Btn(global::Radiofrog.Core.L.T("Alle Tablets abmelden"), () => { _v.Send(new { type = "remote.revoke" }); _v.Toast(global::Radiofrog.Core.L.T("Alle Tablets abgemeldet.")); }, tools);
            Btn(global::Radiofrog.Core.L.T("Aktualisieren"), () => _v.Send(new { type = "remote.state" }), tools);
            _v.Send(new { type = "remote.state" });
        }

        public void OnRemote(Newtonsoft.Json.Linq.JObject m)
        {
            if (_remAddr == null || !_remAddr.IsVisible && _remAddr.Parent == null) return;
            bool on = (bool?)m["enabled"] ?? false;
            var urls = ((m["urls"] as Newtonsoft.Json.Linq.JArray) ?? new Newtonsoft.Json.Linq.JArray()).Select(x => (string)x).ToList();
            _remAddr.Text = !on ? global::Radiofrog.Core.L.T("Ausgeschaltet. Einschalten und Übernehmen, dann erscheint hier die Adresse.")
                : urls.Count == 0 ? global::Radiofrog.Core.L.T("Keine Netzwerkadresse gefunden. Ist der Rechner mit dem WLAN oder LAN verbunden?")
                : global::Radiofrog.Core.L.T("Adresse im Tablet-Browser oder in der Radiofrog-App: ") + string.Join("   ", urls);
            var pin = (string)m["pin"] ?? "";
            _remPin.Text = on && pin.Length > 0 ? global::Radiofrog.Core.L.T("PIN: ") + string.Join(" ", pin.ToCharArray()) : "";
            var err = (string)m["error"];
            _remInfo.Text = err ?? ((bool?)m["running"] ?? false ? global::Radiofrog.Core.L.F("Läuft auf Port {0}. {1} Tablet(s) verbunden, {2} gekoppelt.", (int?)m["port"] ?? 0, (int?)m["clients"] ?? 0, (int?)m["paired"] ?? 0) : "");
        }

        void ListenersSection()
        {
            var c = W.Listeners ?? (W.Listeners = new Radiofrog.Core.ListenerConfig());
            Hint(global::Radiofrog.Core.L.T("Zeigt, wie viele Hörer gerade zuhören. Entweder fragt Radiofrog deinen eigenen Icecast-Server ab (mit dem Admin-Zugang) oder die öffentliche Schnittstelle von laut.fm. Das Fenster öffnest du unter Live → Hörerstatistik, die Zahl vorlesen lässt du dir mit Strg+Umschalt+H."));
            Sel(global::Radiofrog.Core.L.T("Quelle"), new[] { ("icecast", global::Radiofrog.Core.L.T("Eigener Icecast-Server")), ("lautfm", "laut.fm") }, c.Source, v => { c.Source = v; Dispatcher.BeginInvoke((Action)Render); });
            if (c.Source == "lautfm")
            {
                Txt(global::Radiofrog.Core.L.T("laut.fm-Stationsname"), c.Station, v => c.Station = v?.Trim(), global::Radiofrog.Core.L.T("Der Name aus der Adresse, z. B. meinradio bei laut.fm/meinradio. Leer = der Name aus den laut.fm-Einstellungen."));
            }
            else
            {
                Txt(global::Radiofrog.Core.L.T("Server (Adresse)"), c.Host, v => c.Host = v?.Trim(), global::Radiofrog.Core.L.T("Zum Beispiel radio.example.org – ohne http://"));
                Num(global::Radiofrog.Core.L.T("Port"), c.Port, v => c.Port = (int)v, 1, 65535);
                Chk(global::Radiofrog.Core.L.T("Verschlüsselte Verbindung (https) verwenden"), c.Https, v => c.Https = v);
                Txt(global::Radiofrog.Core.L.T("Admin-Benutzer"), c.AdminUser, v => c.AdminUser = v?.Trim(), global::Radiofrog.Core.L.T("Meist admin"));
                Pwd(global::Radiofrog.Core.L.T("Admin-Kennwort"), c.AdminPassword, v => c.AdminPassword = v, global::Radiofrog.Core.L.T("Wird verschlüsselt gespeichert."));
                Txt(global::Radiofrog.Core.L.T("Mountpoint"), c.Mount, v => c.Mount = v?.Trim(), global::Radiofrog.Core.L.T("Zum Beispiel /live. Leer = alle Mountpoints zusammen zählen."));
            }
            H(global::Radiofrog.Core.L.T("Überwachung"));
            Chk(global::Radiofrog.Core.L.T("Hörer regelmäßig prüfen und Änderungen ansagen"), c.Watch, v => c.Watch = v);
            Num(global::Radiofrog.Core.L.T("Prüfung alle … Sekunden"), c.IntervalSec, v => c.IntervalSec = (int)v, 10, 600);
            Chk(global::Radiofrog.Core.L.T("Neue und gegangene Hörer ansagen"), c.AnnounceChanges, v => c.AnnounceChanges = v);
            var tools = new WrapPanel(); _body.Children.Add(tools);
            Btn(global::Radiofrog.Core.L.T("Hörerstatistik-Fenster öffnen"), () => ListenersDialog.Show(_v), tools);
            Hint(global::Radiofrog.Core.L.T("Nach dem Eintragen mit Übernehmen speichern und dann das Fenster öffnen: Es fragt sofort ab und zeigt, ob der Zugang stimmt."));
        }

        void Midi()
        {
            var m = W.Midi;
            Hint(global::Radiofrog.Core.L.T("Der AKAI APC mini wird automatisch erkannt (mk1 und mk2): Grid = Cartwall 1–64, Tasten unten = Player/Weiter/Automation, Tasten rechts = Mikrofone, Fader 1–2 = Player A/B, Fader 3–9 = Lautstärke von Cart 1–7. Die Tasten leuchten passend zum Zustand. Vorhandene MIDI-Belegungen lassen sich importieren."));
            var t = _v.Tick?.Midi ?? new MidiTick();
            var status = new TextBlock { Text = (t.Connected ? global::Radiofrog.Core.L.T("Verbunden: ") : global::Radiofrog.Core.L.T("Nicht verbunden: ")) + t.Status, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 2) };
            status.SetResourceReference(TextBlock.ForegroundProperty, t.Connected ? "Rl.Go" : "Rl.OnAir");
            _body.Children.Add(status);
            _midiLast = new TextBlock { Text = global::Radiofrog.Core.L.T("Zuletzt: ") + _lastMidi, Margin = new Thickness(0, 0, 0, 8) };
            _midiLast.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            _body.Children.Add(_midiLast);
            Hint(global::Radiofrog.Core.L.T("Jeder MIDI-Controller funktioniert, nicht nur der AKAI APC mini. Mit MIDI-Learn belegst du eine Taste, einen Regler oder einen Drehknopf in zwei Schritten: erst am Gerät bedienen, dann die Aktion aus einer Liste wählen. Du brauchst keine Tastencodes und keine Befehle."));
            var learnTools = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            _body.Children.Add(learnTools);
            var learnBtn = Btn(global::Radiofrog.Core.L.T("Taste oder Regler per MIDI-Learn belegen …"), () => RunMidiLearn(t), learnTools);
            UiKit.SetIconText(learnBtn, Wpf.Ui.Controls.SymbolRegular.PlugConnected24, global::Radiofrog.Core.L.T("Taste oder Regler per MIDI-Learn belegen …"));
            AutomationProperties.SetName(learnBtn, global::Radiofrog.Core.L.T("Taste oder Regler per MIDI-Learn belegen"));
            GreenBtn(learnBtn, true);
            Sel(global::Radiofrog.Core.L.T("Gerät"), new[] { ("auto", global::Radiofrog.Core.L.T("Automatisch (APC mini suchen)")), ("apcmini", "AKAI APC mini (mk1)"), ("apcmini2", "AKAI APC mini mk2"), ("other", global::Radiofrog.Core.L.T("Anderer MIDI-Controller")), ("none", global::Radiofrog.Core.L.T("Aus")) }, m.Profile, v => m.Profile = v);
            Sel(global::Radiofrog.Core.L.T("MIDI-Eingang"), new[] { ("", global::Radiofrog.Core.L.T("automatisch")) }.Concat(_p.MidiIn.Select(n => (n, n))), m.InputDevice, v => m.InputDevice = v);
            Sel(global::Radiofrog.Core.L.T("MIDI-Ausgang (LEDs)"), new[] { ("", global::Radiofrog.Core.L.T("wie Eingang")) }.Concat(_p.MidiOut.Select(n => (n, n))), m.OutputDevice, v => m.OutputDevice = v);
            Chk(global::Radiofrog.Core.L.T("LED-Rückmeldung senden"), m.Leds, v => m.Leds = v);

            H(global::Radiofrog.Core.L.T("APC-Farbmodus"));
            Hint(global::Radiofrog.Core.L.T("Cart-Farben direkt am APC mini vergeben: Farbmodus starten (oder am Gerät Shift + Taste rechts 8 drücken). Mit den rechten Tasten 1–8 wählst du einen Pinsel (Rot, Orange, Gelb, Grün, Türkis, Blau, Lila, Pink), mit der unteren Taste 1 die ganze Palette. Jeder Druck auf ein Cart-Pad färbt es. Radiofrog sagt Pinsel und Cart jedes Mal an. Beim mk1 zeigen die Pads nur Rot, Grün und Gelb, die gewählte Farbe wird aber gespeichert."));
            var colorTools = new WrapPanel();
            _body.Children.Add(colorTools);
            Btn(global::Radiofrog.Core.L.T("Farbmodus starten oder beenden"), () => _v.Send(new { type = "cmd", command = "APC COLORMODE ON/OFF" }), colorTools);
            Btn(global::Radiofrog.Core.L.T("LED-Test"), () => _v.Send(new { type = "cmd", command = "APC TEST" }), colorTools);
            H(global::Radiofrog.Core.L.T("Farbschemata"));
            Hint(global::Radiofrog.Core.L.T("Ein Klick setzt alle vier LED-Farben auf einmal. Mit Übernehmen aktivieren, mit dem LED-Test ansehen."));
            var presetTools = new WrapPanel();
            _body.Children.Add(presetTools);
            void Preset(string name, string loaded, string playing, string ending, string pfl, bool blink) =>
                Btn(name, () => { m.LedLoaded = loaded; m.LedPlaying = playing; m.LedEnding = ending; m.LedPfl = pfl; m.LedBlinkEnding = blink; _v.Say(global::Radiofrog.Core.L.F("Farbschema gewählt: {0}. Mit Übernehmen aktivieren.", name)); Render(); }, presetTools);
            Preset(global::Radiofrog.Core.L.T("Standard"), "cart", "#e81123", "#e81123", "#ffb900", true);
            Preset(global::Radiofrog.Core.L.T("Ampel"), "#107c10", "#e81123", "#ffb900", "#0078d4", true);
            Preset(global::Radiofrog.Core.L.T("Dezent"), "cart", "#107c10", "#ffb900", "#0078d4", true);
            Preset(global::Radiofrog.Core.L.T("Alles in Cart-Farben"), "cart", "cart", "cart", "cart", true);
            H("LED-Farben – einfacher Modus");
            Hint(global::Radiofrog.Core.L.T("Farben nach Zustand auswählen und mit Übernehmen aktivieren. Beim mk1 stehen hardwarebedingt nur Rot, Grün und Gelb zur Verfügung; mk2 nutzt RGB. Die Funktions- und Mikrofontasten behalten ihre Zustandsanzeige."));
            var colors = new[] { ("cart", global::Radiofrog.Core.L.T("Farbe der Cart-Taste")), ("#e81123", global::Radiofrog.Core.L.T("Rot")), ("#107c10", global::Radiofrog.Core.L.T("Grün")), ("#ffb900", global::Radiofrog.Core.L.T("Gelb")), ("#0078d4", global::Radiofrog.Core.L.T("Blau (mk2)")), ("#5c2d91", global::Radiofrog.Core.L.T("Lila (mk2)")), ("#00b7c3", global::Radiofrog.Core.L.T("Türkis (mk2)")) };
            Sel(global::Radiofrog.Core.L.T("Belegt / bereit"), colors, m.LedLoaded, x => m.LedLoaded = x);
            Sel(global::Radiofrog.Core.L.T("Spielt"), colors, m.LedPlaying, x => m.LedPlaying = x);
            Sel(global::Radiofrog.Core.L.T("Endet bald"), colors, m.LedEnding, x => m.LedEnding = x);
            Sel(global::Radiofrog.Core.L.T("Vorhören"), colors, m.LedPfl, x => m.LedPfl = x);
            Chk(global::Radiofrog.Core.L.T("Bei nahendem Ende blinken"), m.LedBlinkEnding, x => m.LedBlinkEnding = x);
            H(global::Radiofrog.Core.L.T("Belegung"));
            var tools = new WrapPanel();
            _body.Children.Add(tools);
            Btn("APC mini mk1 – Standard", () => _v.Send(new { type = "midi.default", mk2 = false }), tools);
            Btn("APC mini mk2 – Standard", () => _v.Send(new { type = "midi.default", mk2 = true }), tools);
            Btn(global::Radiofrog.Core.L.T("Fader 3–9 steuern Cart 1–7"), () => SetFaders(true), tools);
            Btn(global::Radiofrog.Core.L.T("Fader 3–9 steuern Mikros und Summe"), () => SetFaders(false), tools);
            Btn(global::Radiofrog.Core.L.T("MIDI-Belegung importieren …"), () => _v.Send(new { type = "midi.import" }), tools);
            Btn(global::Radiofrog.Core.L.T("Exportieren …"), () => { _v.Send(new JObject { ["type"] = "settings.save", ["settings"] = JObject.FromObject(W, Js) }); _v.Send(new { type = "midi.export" }); }, tools);
            Btn("+ Zeile", () => { m.Map.Add(new MidiMapping { Status = 144, Condition = "Greater", Command = "", Enabled = true, Label = "" }); Render(); FocusLastRow(); }, tools);

            Hint(global::Radiofrog.Core.L.T("Status: 144 = Taste (Note On), 176 = Regler/Fader (CC). Bedingung „größer 0“ reagiert nur aufs Drücken. In Befehlen steht $DATA2 für den Reglerwert (0–127), z. B. „PLAYER 1-1 VOLUME $DATA2/127“."));
            // Liste aller Zeilen (schnell, auch bei 89 Einträgen) + Bearbeitung der gewählten Zeile darunter
            _mapList = new ListBox { Height = 260, Width = 720, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 8) };
            VirtualizingPanel.SetIsVirtualizing(_mapList, true);
            AutomationProperties.SetName(_mapList, "Belegung, " + m.Map.Count + " Zeilen");
            AutomationProperties.SetHelpText(_mapList, global::Radiofrog.Core.L.T("Pfeiltasten wählen eine Zeile, darunter lässt sie sich bearbeiten. Entf löscht die Zeile."));
            foreach (var r in m.Map) _mapList.Items.Add(new MapItem(r));
            _body.Children.Add(_mapList);
            _mapEdit = new StackPanel { MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left };
            _body.Children.Add(_mapEdit);
            _mapList.SelectionChanged += (_, __) => { if (!_suppressEdit) EditMap(_mapList.SelectedItem as MapItem); };
            _mapList.KeyDown += (_, e) => { if (e.Key == Key.Delete && _mapList.SelectedItem is MapItem mi) { e.Handled = true; DeleteMap(mi); } };
            if (_mapList.Items.Count > 0) _mapList.SelectedIndex = _mapSel >= 0 && _mapSel < _mapList.Items.Count ? _mapSel : 0;
        }
        ListBox _mapList;
        StackPanel _mapEdit;
        int _mapSel = -1;
        bool _suppressEdit;

        sealed class MapItem
        {
            public readonly MidiMapping M;
            public MapItem(MidiMapping m) { M = m; }
            public override string ToString()
            {
                var kind = (M.Status & 0xF0) == 0xB0 ? global::Radiofrog.Core.L.T("Regler") : global::Radiofrog.Core.L.T("Taste");
                return $"{(string.IsNullOrWhiteSpace(M.Label) ? kind + " " + M.Data1 : M.Label)}: {(string.IsNullOrWhiteSpace(M.Command) ? global::Radiofrog.Core.L.T("kein Befehl") : MidiActions.Name(M.Command))}{(M.Enabled ? "" : global::Radiofrog.Core.L.T(" (aus)"))}";
            }
        }

        void FocusLastRow() => Dispatcher.BeginInvoke((Action)(() =>
        {
            if (_mapList == null || _mapList.Items.Count == 0) return;
            _mapList.SelectedIndex = _mapList.Items.Count - 1;
            _mapList.ScrollIntoView(_mapList.SelectedItem);
            _mapEdit.Children.OfType<TextBox>().FirstOrDefault()?.Focus();
        }), System.Windows.Threading.DispatcherPriority.Input);

        /// <summary>Angezeigten Text der gewählten Zeile erneuern, ohne die Bearbeitung neu aufzubauen.</summary>
        void RefreshMapItem()
        {
            int i = _mapList?.SelectedIndex ?? -1;
            if (i < 0) return;
            var keep = Keyboard.FocusedElement;
            _suppressEdit = true;
            _mapList.Items[i] = new MapItem(((MapItem)_mapList.Items[i]).M);
            _mapList.SelectedIndex = i;
            _suppressEdit = false;
            if (keep != null && !(keep is ListBoxItem)) keep.Focus();
        }

        void DeleteMap(MapItem mi)
        {
            int i = _mapList.Items.IndexOf(mi);
            W.Midi.Map.Remove(mi.M);
            _mapList.Items.Remove(mi);
            if (_mapList.Items.Count > 0) _mapList.SelectedIndex = Math.Min(i, _mapList.Items.Count - 1);
            _v.Say(global::Radiofrog.Core.L.T("Zeile gelöscht"));
            (_mapList.ItemContainerGenerator.ContainerFromIndex(_mapList.SelectedIndex) as ListBoxItem)?.Focus();
        }

        System.Windows.Threading.DispatcherTimer _mapRefresh;
        void MapChanged()
        {
            // nicht bei jedem Tastendruck – kurz warten, dann Listentext erneuern
            if (_mapRefresh == null)
            {
                _mapRefresh = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
                _mapRefresh.Tick += (_, __) => { _mapRefresh.Stop(); RefreshMapItem(); };
            }
            _mapRefresh.Stop(); _mapRefresh.Start();
        }

        void EditMap(MapItem mi)
        {
            _mapEdit.Children.Clear();
            if (mi == null) return;
            _mapSel = _mapList.SelectedIndex;
            var r = mi.M;
            _mapEdit.Children.Add(new TextBlock { Text = global::Radiofrog.Core.L.T("Gewählte Zeile bearbeiten"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 2) });
            Txt(global::Radiofrog.Core.L.T("Bezeichnung"), r.Label, v => { r.Label = v; MapChanged(); }, null, _mapEdit);
            var row = new WrapPanel();
            _mapEdit.Children.Add(row);
            var st = new StackPanel { Margin = new Thickness(0, 0, 12, 0) }; row.Children.Add(st);
            Num("Status", r.Status, v => { r.Status = (int)v; MapChanged(); }, 128, 255, global::Radiofrog.Core.L.T("144 = Taste, 176 = Regler."), st);
            var d1 = new StackPanel { Margin = new Thickness(0, 0, 12, 0) }; row.Children.Add(d1);
            Num("Data1", r.Data1, v => { r.Data1 = (int)v; MapChanged(); }, 0, 127, null, d1);
            Sel(global::Radiofrog.Core.L.T("Bedingung"), new[] { ("Greater", global::Radiofrog.Core.L.T("größer 0 (nur Drücken)")), ("Any", global::Radiofrog.Core.L.T("immer (Regler)")), ("Equal", global::Radiofrog.Core.L.T("gleich")), ("Less", global::Radiofrog.Core.L.T("kleiner")) }, r.Condition, v => { r.Condition = v; MapChanged(); }, null, _mapEdit);
            var cond = _mapEdit.Children.OfType<ComboBox>().LastOrDefault();
            var action = new ComboBox { MinWidth = 420 };
            foreach (var a in MidiActions.All) action.Items.Add(new ComboBoxItem { Content = a.Display + (a.Level ? "  ·  " + global::Radiofrog.Core.L.T("Regler") : ""), Tag = a });
            action.SelectedItem = action.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals(((MidiAction)i.Tag).Command, r.Command, StringComparison.OrdinalIgnoreCase));
            Labeled(global::Radiofrog.Core.L.T("Aktion"), action, global::Radiofrog.Core.L.T("Aktion aus der Liste wählen. Tippen eines Anfangsbuchstabens springt in der Liste. Wer lieber einen Befehl eintippt, nutzt das Feld „Befehl“ darunter."), _mapEdit);
            var cmd = new ComboBox { IsEditable = true, MinWidth = 420 };
            foreach (var c in _p.Commands) cmd.Items.Add(c);
            cmd.Text = r.Command ?? "";
            cmd.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, __) => { r.Command = cmd.Text; MapChanged(); }));
            Labeled(global::Radiofrog.Core.L.T("Befehl (erweitert)"), cmd, global::Radiofrog.Core.L.T("Für Fortgeschrittene: Befehl direkt eintippen, z. B. CARTWALL 5 START/STOP"), _mapEdit);
            bool syncing = false;
            action.SelectionChanged += (_, __) =>
            {
                if (syncing || !(action.SelectedItem is ComboBoxItem it) || !(it.Tag is MidiAction act)) return;
                syncing = true; cmd.Text = act.Command; syncing = false;
                r.Command = act.Command;
                var want = act.Level ? "Any" : (r.Condition == "Any" ? "Greater" : r.Condition);
                if (cond != null) cond.SelectedItem = cond.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == want);
                else r.Condition = want;
                MapChanged();
            };
            cmd.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, __) =>
            {
                if (syncing) return;
                syncing = true;
                action.SelectedItem = action.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals(((MidiAction)i.Tag).Command, cmd.Text, StringComparison.OrdinalIgnoreCase));
                syncing = false;
            }));
            Chk(global::Radiofrog.Core.L.T("Zeile aktiv"), r.Enabled, v => { r.Enabled = v; MapChanged(); }, null, _mapEdit);
            var tools = new WrapPanel();
            _mapEdit.Children.Add(tools);
            Button learn = null;
            learn = Btn(global::Radiofrog.Core.L.T("Taste lernen"), () => Learn(learn, j =>
            {
                int s2 = (int)j["status"]; bool cc = (s2 & 0xF0) == 0xB0;
                r.Status = cc ? s2 : (s2 & 0x0F) | 0x90; r.Data1 = (int)j["data1"]; r.Condition = cc ? "Any" : "Greater"; r.Label = (string)j["desc"];
                RefreshMapItem(); EditMap(_mapList.SelectedItem as MapItem);
            }), tools, global::Radiofrog.Core.L.T("Taste am Controller lernen für diese Zeile"));
            Btn(global::Radiofrog.Core.L.T("Zeile löschen"), () => DeleteMap(mi), tools);
        }

        /// <summary>Geführtes MIDI-Learn: Dialog öffnen, Zuordnung ersetzen oder anhängen, auf Wunsch gleich die nächste lernen.</summary>
        void RunMidiLearn(MidiTick tick)
        {
            var m = W.Midi;
            while (true)
            {
                var t = _v.Tick?.Midi ?? tick;
                var res = MidiLearnDialog.Ask(this, t.Connected, t.Status,
                    cb => { _learnCb = cb; _v.Send(new { type = "midi.learn" }); },
                    () => { _learnCb = null; _v.Send(new { type = "midi.learnCancel" }); },
                    text => _v.Say(text),
                    (st, d1) => m.Map.FirstOrDefault(x => x.Status == st && x.Data1 == d1),
                    out bool next, out MidiMapping replaced);
                if (res == null) { Render(); return; }
                if (replaced != null) { var i = m.Map.IndexOf(replaced); if (i >= 0) m.Map[i] = res; else m.Map.Add(res); }
                else m.Map.Add(res);
                _v.Say(global::Radiofrog.Core.L.F("Zugeordnet: {0} löst „{1}“ aus. Mit „OK“ oder „Übernehmen“ speichern.", res.Label, MidiActions.Name(res.Command)));
                _mapSel = m.Map.IndexOf(res);
                Render();
                if (!next) return;
            }
        }

        void Learn(Button b, Action<JObject> cb)
        {
            b.Content = global::Radiofrog.Core.L.T("Drück eine Taste …");
            _v.Say(global::Radiofrog.Core.L.T("Jetzt eine Taste oder einen Regler am Controller bewegen"));
            _learnCb = cb;
            _v.Send(new { type = "midi.learn" });
        }

        void SetFaders(bool carts)
        {
            for (int i = 2; i < 9; i++)
            {
                var cmdText = carts ? $"CARTWALL {i - 1} VOLUME $DATA2/127" : ApcMini.FaderChannelCommands[i];
                var row = W.Midi.Map.FirstOrDefault(m => (m.Status & 0xF0) == 0xB0 && m.Data1 == 48 + i);
                if (row != null) { row.Command = cmdText; row.Label = "Fader " + (i + 1); }
                else W.Midi.Map.Add(new MidiMapping { Status = 176, Data1 = 48 + i, Condition = "Any", Command = cmdText, Enabled = true, Label = "Fader " + (i + 1) });
            }
            _v.Toast(carts ? global::Radiofrog.Core.L.T("Fader 3–9 steuern jetzt Cart 1–7. Mit „OK“ speichern.") : global::Radiofrog.Core.L.T("Fader 3–9 steuern jetzt Carts gesamt, Mikros, Aux und Summe. Mit „OK“ speichern."));
            Render();
        }

        public void OnMessage(JObject m)
        {
            switch ((string)m["type"])
            {
                case "update.info": OnUpdateInfo(m); break;
                case "update.progress": UpdSay(global::Radiofrog.Core.L.F("Lade herunter … {0} von {1} MB",(long)m["loaded"] / 1048576,(long)m["total"] / 1048576), false, false); break;
                case "update.result": UpdSay((bool?)m["ok"] == true ? (string)m["message"] : global::Radiofrog.Core.L.T("Update fehlgeschlagen: ") + (string)m["error"], (bool?)m["ok"] != true); break;
                case "midi.learned":
                    if (_learnCb != null) { var cb = _learnCb; _learnCb = null; _v.Say(global::Radiofrog.Core.L.T("Gelernt: ") + (string)m["desc"]); cb(m); }
                    break;
                case "midi.map":
                    if (W == null) return;
                    W.Midi.Map = m["map"].ToObject<List<MidiMapping>>(Js);
                    var imported = (int?)m["imported"];
                    if (imported > 0) _v.Toast(global::Radiofrog.Core.L.F("{0} MIDI-Befehle übernommen. Mit „OK“ speichern.",imported));
                    else _v.Toast(global::Radiofrog.Core.L.T("Standardbelegung geladen. Mit „OK“ speichern."));
                    if (_section == "midi") Render();
                    break;
            }
        }

        // ── Tastatur ──
        void Keys()
        {
            Hint(global::Radiofrog.Core.L.T("Belegbar sind auch Alt+F1, Strg+F1 und Win+F1. Mit Erfassen die Kombination drücken oder den Namen eintippen. Windows kann Kombinationen reservieren; dann erscheint beim Aktivieren eine Meldung. Eigene Belegungen gehen der Tastaturhilfe vor; Hilfe bleibt im Menü erreichbar. Buchstaben wie R lösen in Texteingaben nichts aus. Aufnahme: RECORD ON/OFF oder RECORD START/STOP."));
            // F6 ist unter Windows der Standard zum Wechseln zwischen Bereichen – wahlweise statt Talkover
            bool f6Free = !W.Keys.ContainsKey("F6");
            Chk(global::Radiofrog.Core.L.T("F6 wechselt zwischen den Bereichen (Windows-Standard), Talkover liegt dann auf Strg+T"), f6Free, on =>
            {
                if (on)
                {
                    if (W.Keys.TryGetValue("F6", out var c) && !string.IsNullOrWhiteSpace(c) && !W.Keys.ContainsKey("Ctrl+T")) W.Keys["Ctrl+T"] = c;
                    W.Keys.Remove("F6");
                    _v.Say(global::Radiofrog.Core.L.T("F6 wechselt jetzt die Bereiche, Talkover liegt auf Steuerung T. Mit OK speichern."));
                }
                else
                {
                    if (W.Keys.TryGetValue("Ctrl+T", out var c) && c == "TALKOVER ON/OFF") W.Keys.Remove("Ctrl+T");
                    W.Keys["F6"] = "TALKOVER ON/OFF";
                    _v.Say(global::Radiofrog.Core.L.T("F6 schaltet wieder Talkover. Mit OK speichern."));
                }
                Dispatcher.BeginInvoke((Action)(() => { Render(); _body.Children.OfType<CheckBox>().FirstOrDefault()?.Focus(); }));
            }, global::Radiofrog.Core.L.T("Strg+F6 wechselt immer die Bereiche, egal wie F6 belegt ist."));
            var list = W.Keys.ToList();
            var rows = new StackPanel();
            AutomationProperties.SetName(rows, global::Radiofrog.Core.L.T("Tastenbelegung"));
            _body.Children.Add(rows);
            void Rebuild() {
                var keys=new Dictionary<string,string>();_keyError=null;
                foreach(var panel in rows.Children.OfType<Panel>()) {
                    var raw=(panel.Children[0] as TextBox)?.Text.Trim();if(string.IsNullOrEmpty(raw))continue;
                    var name=Hotkeys.Normalize(raw);
                    if(name==null){_keyError=global::Radiofrog.Core.L.T("Ungültige Tastenkombination: ")+raw;return;}
                    if(keys.ContainsKey(name)){_keyError=global::Radiofrog.Core.L.T("Tastenkombination doppelt belegt: ")+name;return;}
                    keys[name]=(panel.Children[1] as ComboBox)?.Text.Trim()??"";
                }
                W.Keys=keys;
            }
            void AddRow(string k, string v)
            {
                var row = new WrapPanel { Margin = new Thickness(0, 2, 0, 2) };
                var kt = new TextBox { Text = k, Width = 150, Margin = new Thickness(0, 0, 6, 0) };
                AutomationProperties.SetName(kt, global::Radiofrog.Core.L.T("Taste"));
                var cmd = new ComboBox { IsEditable = true, Width = 340, Margin = new Thickness(0, 0, 6, 0) };
                foreach (var c in _p.Commands) cmd.Items.Add(c);
                cmd.Text = v;
                AutomationProperties.SetName(cmd, global::Radiofrog.Core.L.T("Befehl für ") + (string.IsNullOrEmpty(k) ? global::Radiofrog.Core.L.T("neue Taste") : k));
                kt.TextChanged += (_, __) => { AutomationProperties.SetName(cmd, global::Radiofrog.Core.L.T("Befehl für ") + kt.Text); Rebuild(); };
                cmd.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, __) => Rebuild()));
                cmd.SelectionChanged += (_, __) => Dispatcher.BeginInvoke((Action)Rebuild);
                var del = new Button { Content = new Wpf.Ui.Controls.SymbolIcon { Symbol = Wpf.Ui.Controls.SymbolRegular.Dismiss24 } };
                AutomationProperties.SetName(del, global::Radiofrog.Core.L.T("Taste ") + k + global::Radiofrog.Core.L.T(" löschen"));
                del.Click += (_, __) => { rows.Children.Remove(row); Rebuild(); _v.Say(global::Radiofrog.Core.L.T("Taste gelöscht")); };
                row.Children.Add(kt); row.Children.Add(cmd); row.Children.Add(del);
                bool capturing=false;Button capture=null;
                capture=new Button {Content=global::Radiofrog.Core.L.T("Erfassen"),Margin=new Thickness(6,0,0,0)};
                AutomationProperties.SetName(capture,global::Radiofrog.Core.L.T("Tastenkombination erfassen für ")+(string.IsNullOrEmpty(k)?global::Radiofrog.Core.L.T("neue Taste"):k));
                capture.Click+=(_,__)=>{capturing=true;capture.Content=global::Radiofrog.Core.L.T("Taste drücken …");kt.Focus();_v.Say(global::Radiofrog.Core.L.T("Jetzt Tastenkombination drücken. Escape bricht ab; Tab verlässt die Erfassung."));};
                kt.PreviewKeyDown+=(_,e)=>{
                    if(!capturing)return;
                    var key=e.Key==Key.System?e.SystemKey:e.Key;
                    if(key==Key.Tab){capturing=false;capture.Content=global::Radiofrog.Core.L.T("Erfassen");return;}
                    e.Handled=true;
                    if(key==Key.Escape&&Keyboard.Modifiers==ModifierKeys.None){capturing=false;capture.Content=global::Radiofrog.Core.L.T("Erfassen");capture.Focus();return;}
                    if(key==Key.LeftCtrl||key==Key.RightCtrl||key==Key.LeftAlt||key==Key.RightAlt||key==Key.LeftShift||key==Key.RightShift||key==Key.LWin||key==Key.RWin)return;
                    var mods=Keyboard.Modifiers;
                    string keyName=key>=Key.D0&&key<=Key.D9?((int)(key-Key.D0)).ToString():key==Key.OemPlus?"+":key==Key.OemMinus?"-":key.ToString();
                    var combination=Hotkeys.Normalize(((mods&ModifierKeys.Control)!=0?"Ctrl+":"")+((mods&ModifierKeys.Alt)!=0?"Alt+":"")+((mods&ModifierKeys.Shift)!=0?"Shift+":"")+((mods&ModifierKeys.Windows)!=0?"Win+":"")+keyName);
                    if(combination==null){_v.Say(global::Radiofrog.Core.L.T("Diese Taste konnte nicht erfasst werden."));return;}
                    kt.Text=combination;capturing=false;capture.Content=global::Radiofrog.Core.L.T("Erfassen");cmd.Focus();_v.Say(combination+global::Radiofrog.Core.L.T(" erfasst. Jetzt den Befehl wählen."));
                };
                kt.LostKeyboardFocus+=(_,__)=>{capturing=false;capture.Content=global::Radiofrog.Core.L.T("Erfassen");};
                row.Children.Add(capture);
                rows.Children.Add(row);
            }
            foreach (var kv in list) AddRow(kv.Key, kv.Value);
            Rebuild();
            Btn(global::Radiofrog.Core.L.T("+ Taste"), () => { AddRow("", ""); (rows.Children.OfType<Panel>().Last().Children[0] as TextBox)?.Focus(); });
            H(global::Radiofrog.Core.L.T("Cartwall direkt per Tastatur"));
            Hint(global::Radiofrog.Core.L.T("Cart 1 bis 64 bezieht sich immer auf die gerade aktive Cart-Seite. Die Playlist behält dabei den Fokus. Nach einem Seitenwechsel lösen dieselben Kürzel die Carts der neuen Seite aus. Alt+Umschalt+F4 ist ebenfalls frei belegbar. Alle Änderungen werden mit OK gespeichert."));
            var target = new ComboBox { MinWidth = 340 };
            foreach (int number in Enumerable.Range(1, 64)) target.Items.Add(new ComboBoxItem { Content = global::Radiofrog.Core.L.F("Cart {0} der aktiven Seite starten/stoppen", number), Tag = "CARTWALL " + number + " START/STOP" });
            foreach (int page in Enumerable.Range(1, W.CartPages)) target.Items.Add(new ComboBoxItem { Content = global::Radiofrog.Core.L.F("Cart-Seite {0} wählen", page), Tag = "CARTWALL PAGE " + page });
            target.Items.Add(new ComboBoxItem { Content = global::Radiofrog.Core.L.T("Nächste Cart-Seite"), Tag = "CARTWALL PAGE NEXT" });
            target.Items.Add(new ComboBoxItem { Content = global::Radiofrog.Core.L.T("Vorige Cart-Seite"), Tag = "CARTWALL PAGE PREV" }); target.SelectedIndex = 0;
            Labeled(global::Radiofrog.Core.L.T("Cart oder Seitenaktion"), target, null, _body);
            Btn(global::Radiofrog.Core.L.T("Taste für diese Cartwall-Aktion hinzufügen"), () => { if (target.SelectedItem is ComboBoxItem choice) { AddRow("", (string)choice.Tag); (rows.Children.OfType<Panel>().Last().Children[0] as TextBox)?.Focus(); _v.Say(global::Radiofrog.Core.L.T("Jetzt die gewünschte Kombination eintippen oder mit Erfassen aufnehmen.")); } });
            void Preset(IEnumerable<KeyValuePair<string, string>> suggestions)
            {
                Rebuild(); if (_keyError != null) { _v.Say(_keyError, true); return; }
                var before = W.Keys.Keys.ToList();
                var conflicts = Hotkeys.AddMissing(W.Keys, suggestions);
                var added = W.Keys.Where(p => !before.Contains(p.Key)).ToArray();
                foreach (var entry in added) AddRow(entry.Key, entry.Value);
                Rebuild();
                _v.Say(global::Radiofrog.Core.L.F("{0} Kürzel ergänzt. Vorhandene Belegungen bleiben erhalten. Mit OK speichern.", added.Length));
                if (conflicts.Count > 0) _v.Say(global::Radiofrog.Core.L.F("Bereits anders belegt und übersprungen: {0}", string.Join(", ", conflicts)), true);
            }
            Btn(global::Radiofrog.Core.L.T("Alt+F1 bis Alt+F12 für Carts 1–12 ergänzen"), () => Preset(Hotkeys.CartPreset(1, false)));
            Btn(global::Radiofrog.Core.L.T("Alt+Umschalt+F1 bis F12 für Carts 13–24 ergänzen"), () => Preset(Hotkeys.CartPreset(13, true)));
            Btn(global::Radiofrog.Core.L.T("Alt+Bild auf/ab für Seitenwechsel ergänzen"), () => Preset(new[] { new KeyValuePair<string, string>("Alt+PageUp", "CARTWALL PAGE PREV"), new KeyValuePair<string, string>("Alt+PageDown", "CARTWALL PAGE NEXT") }));
            Btn(global::Radiofrog.Core.L.T("Strg+Alt+Bild auf/ab und Strg+Alt+M für „Musik im Kopfhörer leiser“ ergänzen"), () => Preset(new[] { new KeyValuePair<string, string>("Ctrl+Alt+PageDown", "MONITORMUSIC DOWN"), new KeyValuePair<string, string>("Ctrl+Alt+PageUp", "MONITORMUSIC UP"), new KeyValuePair<string, string>("Ctrl+Alt+M", "MONITORMUSIC ON/OFF") }));
        }

        void Library()
        {
            Hint(global::Radiofrog.Core.L.T("Ordner mit deiner Musik, deinen Jingles und Werbung. Unterordner werden mitgelesen; Jingles/Werbung/Nachrichten erkennt Radiofrog am Ordnernamen."));
            if (W.LibraryFolders.Count == 0) Hint(global::Radiofrog.Core.L.T("Noch keine Ordner."));
            foreach (var f in W.LibraryFolders.ToList())
            {
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2), MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left };
                var rm = new Button { Content = global::Radiofrog.Core.L.T("Entfernen"), Padding = new Thickness(10, 3, 10, 3) };
                AutomationProperties.SetName(rm, global::Radiofrog.Core.L.T("Ordner ") + f + " entfernen");
                var folder = f;
                rm.Click += (_, __) => { _v.Send(new { type = "library.removeFolder", folder }); W.LibraryFolders.Remove(folder); Render(); _v.Say(global::Radiofrog.Core.L.T("Ordner entfernt")); };
                DockPanel.SetDock(rm, Dock.Right);
                row.Children.Add(rm);
                row.Children.Add(new TextBox { Text = f, IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Margin = new Thickness(0, 0, 8, 0) }.Named(global::Radiofrog.Core.L.T("Ordner")));
                _body.Children.Add(row);
            }
            var tools = new WrapPanel();
            _body.Children.Add(tools);
            Btn(global::Radiofrog.Core.L.T("Ordner hinzufügen …"), () => _v.Send(new { type = "library.addFolder" }), tools);
            Btn(global::Radiofrog.Core.L.T("Neu einlesen"), () => { _v.Send(new { type = "library.rescan" }); _v.Toast(global::Radiofrog.Core.L.T("Bibliothek wird neu eingelesen …")); }, tools);
            H(global::Radiofrog.Core.L.T("Musikdatenbank"));
            Txt(global::Radiofrog.Core.L.T("Eigene Felder"), W.MusicFields, v => W.MusicFields = v, global::Radiofrog.Core.L.T("Zusätzliche Felder für jeden Titel, durch Komma getrennt, zum Beispiel „Tempo, Anlass“. Sie erscheinen im Bearbeiten-Fenster der Musikdatenbank und sind durchsuchbar."));
            H(global::Radiofrog.Core.L.T("Sendung füllen"));
            Txt(global::Radiofrog.Core.L.T("Nur diese Genres"), W.FillGenres, v => W.FillGenres = v, global::Radiofrog.Core.L.T("Durch Komma getrennt, zum Beispiel „Pop, Rock“. Leer = alle Genres."));
            Txt(global::Radiofrog.Core.L.T("Nur diese Stimmungen"), W.FillMoods, v => W.FillMoods = v, global::Radiofrog.Core.L.T("Durch Komma getrennt, zum Beispiel „ruhig, fröhlich“. Leer = alle. Die Stimmung trägst du in der Musikdatenbank ein."));
            Num(global::Radiofrog.Core.L.T("Titel ruhen lassen (Stunden)"), W.FillRestHours, v => W.FillRestHours = (int)v, 0, 720, global::Radiofrog.Core.L.T("Titel, die in den letzten Stunden liefen, nimmt „Sendung füllen“ nicht. 0 = aus."));
            Chk(global::Radiofrog.Core.L.T("Lange nicht gespielte Titel bevorzugen"), W.FillPreferRested, v => W.FillPreferRested = v, global::Radiofrog.Core.L.T("Nie gespielte und am längsten nicht gespielte Titel kommen zuerst an die Reihe."));
        }

        void LanguageSettings()
        {
            Hint(L.T("Deutsch und Englisch sind enthalten. Eigene Übersetzungen lassen sich als JSON-Sprachdatei importieren."));
            Sel(L.T("Programmsprache"),new[]{("de","Deutsch"),("en","English"),("custom",L.T("Eigene Übersetzung"))},W.Language,v=>W.Language=v,L.T("Die Sprachänderung gilt nach dem Speichern und dem nächsten Programmstart. Eine laufende Sendung wird nicht unterbrochen."));
            Btn(L.T("Sprachdatei importieren …"),()=>{
                var files=Win.Dialogs.OpenFiles(this,L.T("Sprachdatei importieren"),new[]{L.T("JSON-Sprachdatei|*.json")},false);if(files==null||files.Length==0)return;
                try{L.Import(files[0]);W.Language="custom";Render();_v.Say(L.T("Sprachdatei geprüft und importiert. Mit OK speichern und Radiofrog neu starten."));}catch(Exception ex){System.Windows.MessageBox.Show(this,ex.Message,L.T("Sprachdatei nicht importiert"));}
            });
            Btn(L.T("Übersetzungsvorlage exportieren …"),()=>{
                var path=Win.Dialogs.SaveFile(this,L.T("Übersetzungsvorlage speichern"),L.T("JSON-Sprachdatei|*.json"),"Radiofrog-language-template.json");if(path==null)return;
                try{L.ExportTemplate(path);_v.Say(L.T("Übersetzungsvorlage gespeichert. Nur die Werte in strings ändern; Platzhalter und Schlüssel erhalten."));}catch(Exception ex){System.Windows.MessageBox.Show(this,ex.Message,L.T("Speichern fehlgeschlagen"));}
            });
            Hint(L.T("Nur die Übersetzungstexte ändern, nicht die deutschen Schlüssel. Platzhalter wie {0} und {1} müssen erhalten bleiben. Fehlende Einträge verwenden die gewählte Basissprache. Maximal 2 MiB; die Datei enthält keinen ausführbaren Code."));
        }

        void Look()
        {
            H(global::Radiofrog.Core.L.T("Ansicht"));
            Chk(global::Radiofrog.Core.L.T("Mischpult: Sendepegel anzeigen"), W.ShowMixLevel, v => W.ShowMixLevel = v, global::Radiofrog.Core.L.T("Zeigt rechts im Mischpult die aktuelle Lautheit der Sendung und wie stark der Sendepegel-Angleich gerade regelt. Alt+L liest es vor."));
            Chk(global::Radiofrog.Core.L.T("Mischpult: Status (Stream und Aufnahme) anzeigen"), W.ShowMixStatus, v => W.ShowMixStatus = v);
            Chk(global::Radiofrog.Core.L.T("Mischpult: Talkover-Hinweis anzeigen"), W.ShowMixDuck, v => W.ShowMixDuck = v);
            Chk(global::Radiofrog.Core.L.T("Mischpult: Knopf „Mischpult ausblenden“ anzeigen"), W.ShowMixHide, v => W.ShowMixHide = v);
            Chk(global::Radiofrog.Core.L.T("Dritten Player (C) verwenden"), W.ThirdPlayer, v => W.ThirdPlayer = v, global::Radiofrog.Core.L.T("Zeigt neben Player A und B einen dritten Player C, dann sind es drei in einer Reihe. Auch im Mischpult gibt es dann einen Regler dafür, und Alt+3 liest ihn vor. Wirkt nach Übernehmen sofort. Schneller geht es mit dem Plus am rechten Rand der Player: Maus dorthin bewegen oder mit Tab hinspringen."));
            Chk(global::Radiofrog.Core.L.T("Einfache Ansicht"), W.SimpleView, v => W.SimpleView = v, global::Radiofrog.Core.L.T("Zeigt nur den laufenden Titel und die Playlist. Cartwall, Player, Bibliothek, Mischpult, Talkover, Mithören, REC und MIDI sind ausgeblendet, und Tab bleibt in der Playlist. Auch mit Strg+Umschalt+E oder im Menü Ansicht umschaltbar. Mit Übernehmen wirksam."));
            H("Screenreader");
            Hint(global::Radiofrog.Core.L.T("Radiofrog ist ab Version 2.0 eine echte Windows-Oberfläche: alle Knöpfe, Listen und Regler sind für NVDA, JAWS und die Windows-Sprachausgabe beschriftet. Zusätzlich sagt Radiofrog wichtige Ereignisse selbst an."));
            Chk(global::Radiofrog.Core.L.T("Ereignismeldungen aktivieren: Titelstart, Restzeit, Mikrofone, Stream, Aufnahme, Automation, Werbung"), W.Announce, v => W.Announce = v);
            Sel(global::Radiofrog.Core.L.T("Statusausgabe"), new[] {("both",global::Radiofrog.Core.L.T("Sprache und NVDA-Braille")),("speech",global::Radiofrog.Core.L.T("Nur Sprache")),("braille",global::Radiofrog.Core.L.T("Nur NVDA-Braille, ohne automatische Sprache"))},W.StatusOutputMode,v=>W.StatusOutputMode=v,global::Radiofrog.Core.L.T("Für Braille muss NVDA laufen und die Braillezeile eingerichtet sein. Ereignismeldungen eingeschaltet lassen; Restzeitwarnungen gelten auch für Braille. Der Modus steuert Radiofrogs Meldungen, die normale Fokusansage stellst du in NVDA selbst ein."));
            Btn(global::Radiofrog.Core.L.T("Braillezeile testen"),()=>{bool ok=_v.Speech.BrailleTest(global::Radiofrog.Core.L.T("Radiofrog: Player A endet in 10 Sekunden."));System.Windows.MessageBox.Show(this,ok?global::Radiofrog.Core.L.T("Die Testmeldung wurde an NVDA übergeben. Bitte die angeschlossene Braillezeile prüfen."):global::Radiofrog.Core.L.T("NVDA-Braille ist nicht erreichbar. Bitte NVDA starten und die Braillezeile in NVDA einrichten."),global::Radiofrog.Core.L.T("Braille-Test"));});
            Sel(global::Radiofrog.Core.L.T("Ansagen über"), new[] { ("auto", global::Radiofrog.Core.L.T("Automatisch: NVDA direkt, sonst JAWS, sonst Windows")), ("nvda", "NVDA direkt"), ("jaws", "JAWS direkt"), ("uia", global::Radiofrog.Core.L.T("Windows-Benachrichtigung (auch Sprachausgabe/Narrator)")) }, W.SpeechVia, v => W.SpeechVia = v,
                global::Radiofrog.Core.L.T("Zuletzt benutzt: ") + (string.IsNullOrEmpty(_v.Speech.LastChannel) ? global::Radiofrog.Core.L.T("noch keine Ansage") : _v.Speech.LastChannel) + ".");
            Num(global::Radiofrog.Core.L.T("Restzeit ansagen bei (Sekunden)"), W.AnnounceRemain1, v => W.AnnounceRemain1 = (int)v, 0, 300, global::Radiofrog.Core.L.T("Sekunden vor Titelende, 0 = aus"));
            Num(global::Radiofrog.Core.L.T("Zweite Restzeit-Ansage (Sekunden)"), W.AnnounceRemain2, v => W.AnnounceRemain2 = (int)v, 0, 300);
            Btn(global::Radiofrog.Core.L.T("Ansage testen"), () => _v.Say(global::Radiofrog.Core.L.T("Radiofrog spricht. Diese Ansage kam über ") + (string.IsNullOrEmpty(_v.Speech.LastChannel) ? global::Radiofrog.Core.L.T("die Sprachausgabe") : _v.Speech.LastChannel) + "."));
            H(global::Radiofrog.Core.L.T("Darstellung"));
            Txt(global::Radiofrog.Core.L.T("Sendername"), W.StationName, v => W.StationName = v, global::Radiofrog.Core.L.T("Steht oben links und ist Vorgabe für neue Streams."));
            Sel(global::Radiofrog.Core.L.T("Farbschema"), new[] { ("system", global::Radiofrog.Core.L.T("Wie Windows")), ("dark", global::Radiofrog.Core.L.T("Dunkel")), ("light", global::Radiofrog.Core.L.T("Hell")), ("darkHc", global::Radiofrog.Core.L.T("Dunkel, hoher Kontrast")), ("lightHc", global::Radiofrog.Core.L.T("Hell, hoher Kontrast")) }, W.Theme, v => W.Theme = v, global::Radiofrog.Core.L.T("Der Windows-Kontrastmodus wird automatisch übernommen. „Hoher Kontrast“ gilt nur für Radiofrog: reines Schwarz oder Weiß, kräftige Linien, sehr gut lesbare Farben."));
            Sel(global::Radiofrog.Core.L.T("Größe der Oberfläche"), new[] { ("0.8", "80 %"), ("0.9", "90 %"), ("1", "100 %"), ("1.1", "110 %"), ("1.25", "125 %"), ("1.5", "150 %"), ("1.75", "175 %"), ("2", "200 %") },
                W.UiScale.ToString("0.##", CultureInfo.InvariantCulture), v => W.UiScale = double.Parse(v, CultureInfo.InvariantCulture), global::Radiofrog.Core.L.T("Auch mit Strg+Plus und Strg+Minus im Hauptfenster."));
            Chk(global::Radiofrog.Core.L.T("Kompakte Darstellung (mehr Playlist-Zeilen)"), W.Compact, v => W.Compact = v);
            Chk(global::Radiofrog.Core.L.T("Mischpult unten anzeigen"), W.ShowMixer, v => W.ShowMixer = v);
            Chk(global::Radiofrog.Core.L.T("Intro-Countdown groß über der Playlist anzeigen"), W.ShowRamp, v => W.ShowRamp = v, global::Radiofrog.Core.L.T("Erscheint, solange das Intro des laufenden Titels läuft (Punkt „Intro-Ende“ im Cue-Editor setzen – wird pro Datei gemerkt)."));
        }

        // ── Über ──

        static SolidColorBrush Hex(string c) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)); b.Freeze(); return b; }

        void About()
        {
            H(global::Radiofrog.Core.L.T("Diagnose"));
            bool hc = SystemParameters.HighContrast;
            string arch = _p.Arch == "arm64" ? "ARM64" : "x64";
            // ── Kopf: Logo mit Schriftzug auf dunkler Fläche, darunter Version, Plattform, Kurzbeschreibung ──
            var hero = new Border { CornerRadius = new CornerRadius(22), Padding = new Thickness(24, 20, 24, 22), Margin = new Thickness(0, 4, 0, 10), BorderThickness = new Thickness(1) };
            if (hc) { hero.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush"); hero.BorderBrush = SystemColors.WindowTextBrush; }
            else
            {
                var g = new LinearGradientBrush(new GradientStopCollection { new GradientStop((Color)ColorConverter.ConvertFromString("#0b2a1e"), 0), new GradientStop((Color)ColorConverter.ConvertFromString("#050d0a"), 0.6) }, 25);
                g.Freeze(); hero.Background = g; hero.BorderBrush = Hex("#2634e89e");
            }
            var heroCol = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var logoImg = new System.Windows.Controls.Image { Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/banner.png")), MaxWidth = 560, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(logoImg, BitmapScalingMode.HighQuality);
            AutomationProperties.SetName(logoImg, global::Radiofrog.Core.L.T("Radiofrog-Logo: grüner Frosch mit Kopfhörern und Schriftzug"));
            heroCol.Children.Add(logoImg);
            var pills = new WrapPanel { Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
            foreach (var t in new[] { global::Radiofrog.Core.L.F("Version {0}", _p.Version), "Windows " + arch })
            {
                var pill = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(13, 4, 13, 5), Margin = new Thickness(4, 0, 4, 6), BorderThickness = new Thickness(1) };
                var pt = new TextBlock { Text = t, FontSize = 13, FontWeight = FontWeights.SemiBold };
                if (hc) pill.BorderBrush = SystemColors.WindowTextBrush;
                else { pill.Background = Hex("#2234e89e"); pill.BorderBrush = Hex("#7734e89e"); pt.Foreground = Hex("#7dffc0"); }
                pill.Child = pt; pills.Children.Add(pill);
            }
            heroCol.Children.Add(pills);
            var tag = new TextBlock { Text = global::Radiofrog.Core.L.T("Sendesoftware für Webradio, bedienbar mit Maus, Tastatur und Screenreader."), FontSize = 15, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 6, 0, 0), MaxWidth = 560 };
            if (hc) tag.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush"); else tag.Foreground = Hex("#d6efe3");
            heroCol.Children.Add(tag);
            hero.Child = heroCol;
            AutomationProperties.SetName(hero, global::Radiofrog.Core.L.F("Radiofrog Version {0}", _p.Version));
            _body.Children.Add(hero);

            // ── Updates: volle Breite, Zustand links, Knöpfe darunter,  ──
            H("Updates");
            _updCard = new Border { CornerRadius = new CornerRadius(18), Padding = new Thickness(24, 22, 24, 20), Margin = new Thickness(0, 6, 0, 4), BorderThickness = new Thickness(1) };
            _updCard.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
            _updCard.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
            AutomationProperties.SetName(_updCard, "Updates");
            var card = new StackPanel();
            _updCard.Child = card;
            _body.Children.Add(_updCard);
            var top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            // Zustandssymbol: Haken = aktuell, Pfeil = neue Version, Ausrufezeichen = Problem (der Text sagt dasselbe)
            var stateDisc = new Border { Width = 60, Height = 60, CornerRadius = new CornerRadius(30), Margin = new Thickness(0, 2, 20, 0), VerticalAlignment = VerticalAlignment.Top };
            if (hc) { stateDisc.BorderBrush = SystemColors.WindowTextBrush; stateDisc.BorderThickness = new Thickness(1); }
            else stateDisc.Background = Hex(Palette.Dark ? "#2234e89e" : "#1f0f7a45");
            _updIcon = new Wpf.Ui.Controls.SymbolIcon { Symbol = Wpf.Ui.Controls.SymbolRegular.ArrowSync24, FontSize = 32, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            if (!hc) _updIcon.Foreground = FrogGreen(false);
            AutomationProperties.SetName(_updIcon, "");
            stateDisc.Child = _updIcon;
            top.Children.Add(stateDisc);
            var col = new StackPanel();
            Grid.SetColumn(col, 1); top.Children.Add(col);
            card.Children.Add(top);
            var eyebrow = new TextBlock { Text = "UPDATES", FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12, Margin = new Thickness(0, 0, 0, 2) };
            if (!hc) eyebrow.Foreground = FrogGreen(false);
            col.Children.Add(eyebrow);
            _updHead = new TextBlock { Text = global::Radiofrog.Core.L.T("Suche nach Updates …"), FontSize = 28, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 2) };
            col.Children.Add(_updHead);
            var verLine = new TextBlock { Text = global::Radiofrog.Core.L.F("Installiert: Radiofrog {0} · Windows {1}", _p.Version, arch), FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12, Margin = new Thickness(0, 0, 0, 10) };
            verLine.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            col.Children.Add(verLine);
            // Schreibgeschütztes Textfeld statt Textblock: Name „Update-Status“, der Inhalt ist der Wert – so liest der
            // Screenreader (auch im Objektnavigator) den eigentlichen Stand, und das Feld ist mit Tab erreichbar
            _upd = new TextBox { Text = global::Radiofrog.Core.L.T("Prüfe …"), IsReadOnly = true, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 4), BorderThickness = new Thickness(0), Background = Brushes.Transparent, Padding = new Thickness(0), FontSize = 15 };
            AutomationProperties.SetName(_upd, global::Radiofrog.Core.L.T("Update-Status"));
            col.Children.Add(_upd);

            var tools = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
            card.Children.Add(tools);
            _install = Btn(global::Radiofrog.Core.L.T("Update installieren"), () => { UpdSay(global::Radiofrog.Core.L.T("Lade herunter …"), false); _v.Send(new { type = "update.install" }); }, tools);
            UiKit.SetIconText(_install, Wpf.Ui.Controls.SymbolRegular.ArrowDownload24, global::Radiofrog.Core.L.T("Update installieren"));
            AutomationProperties.SetName(_install, global::Radiofrog.Core.L.T("Update installieren"));
            GreenBtn(_install, true);
            _install.Visibility = Visibility.Collapsed;
            _check = Btn(global::Radiofrog.Core.L.T("Nach Updates suchen"), () => { SetHead(global::Radiofrog.Core.L.T("Suche nach Updates …"), false, Wpf.Ui.Controls.SymbolRegular.ArrowSync24); UpdSay(global::Radiofrog.Core.L.T("Prüfe …"), false, false); _v.Send(new { type = "update.check" }); }, tools);
            UiKit.SetIconText(_check, Wpf.Ui.Controls.SymbolRegular.ArrowSync24, global::Radiofrog.Core.L.T("Nach Updates suchen"));
            AutomationProperties.SetName(_check, global::Radiofrog.Core.L.T("Nach Updates suchen"));
            GreenBtn(_check, true);
            var web = Btn(global::Radiofrog.Core.L.T("Webseite"), () => _v.Send(new { type = "openUrl", url = global::Radiofrog.Core.GitHubUpdate.Website }), tools);
            UiKit.SetIconText(web, Wpf.Ui.Controls.SymbolRegular.Globe24, global::Radiofrog.Core.L.T("Webseite"));
            AutomationProperties.SetName(web, global::Radiofrog.Core.L.T("Webseite öffnen"));
            web.Padding = new Thickness(16, 8, 16, 8); web.MinHeight = 40;

            _v.Send(new { type = "update.check" });

            // ── Auf einen Blick: sechs Karten in drei Spalten, in Lesereihenfolge ──
            H(global::Radiofrog.Core.L.T("Auf einen Blick"));
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new Thickness(0, 4, -10, 0) };
            foreach (var (sym, title, text) in new[] {
                (Wpf.Ui.Controls.SymbolRegular.PlayCircle24, global::Radiofrog.Core.L.T("Zwei Player"), global::Radiofrog.Core.L.T("Playlist mit Automation, Intro-Countdown und Cue-Editor.")),
                (Wpf.Ui.Controls.SymbolRegular.Grid24, global::Radiofrog.Core.L.T("Cartwall"), global::Radiofrog.Core.L.T("Jingles, Werbung und Einspieler auf Tastendruck.")),
                (Wpf.Ui.Controls.SymbolRegular.Mic24, global::Radiofrog.Core.L.T("Mikrofone"), global::Radiofrog.Core.L.T("Bis zu vier Mikrofone plus Gäste-Leitung, mit Talkover.")),
                (Wpf.Ui.Controls.SymbolRegular.Cast24, global::Radiofrog.Core.L.T("Stream und Aufnahme"), global::Radiofrog.Core.L.T("Stream an Icecast oder Shoutcast, Aufnahme der Sendung.")),
                (Wpf.Ui.Controls.SymbolRegular.Games24, global::Radiofrog.Core.L.T("AKAI APC mini"), global::Radiofrog.Core.L.T("Steuerung per Hardware – ohne Mischpult.")),
                (Wpf.Ui.Controls.SymbolRegular.Accessibility24, global::Radiofrog.Core.L.T("Bedienung"), global::Radiofrog.Core.L.T("Mit Maus, Tastatur und Screenreader, durchgehend per Tastatur erreichbar.")) })
                grid.Children.Add(InfoTile(sym, title, text));
            _body.Children.Add(grid);


            // ── Speicherorte: je ein beschriftetes Feld, zum Kopieren markierbar ──
            H(global::Radiofrog.Core.L.T("Speicherorte"));
            foreach (var (label, path) in new[] { (global::Radiofrog.Core.L.T("Einstellungen"), _p.Paths.Data), (global::Radiofrog.Core.L.T("Sendeprotokoll"), _p.Paths.Log) })
            {
                var l = new TextBlock { Text = label, FontSize = 12.5, Margin = new Thickness(0, 4, 0, 1) };
                l.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
                _body.Children.Add(l);
                _body.Children.Add(new TextBox { Text = path, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) }.Named(label));
            }
        }

        /// <summary>Karte mit Symbol, optionaler Überschrift und Text (Auf einen Blick, Auf einen Blick).</summary>
        Border InfoTile(Wpf.Ui.Controls.SymbolRegular symbol, string title, string text)
        {
            var b = new Border { CornerRadius = new CornerRadius(16), Padding = new Thickness(16, 14, 16, 14), Margin = new Thickness(0, 0, 10, 10), BorderThickness = new Thickness(1) };
            b.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
            b.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var si = new Wpf.Ui.Controls.SymbolIcon { Symbol = symbol, FontSize = 24, Margin = new Thickness(0, 1, 14, 0), VerticalAlignment = VerticalAlignment.Top };
            if (!SystemParameters.HighContrast) si.Foreground = FrogGreen(false);
            AutomationProperties.SetName(si, "");
            g.Children.Add(si);
            var st = new StackPanel();
            Grid.SetColumn(st, 1); g.Children.Add(st);
            if (title != null) st.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 15, TextWrapping = TextWrapping.Wrap });
            var tx = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, title != null ? 2 : 0, 0, 0) };
            if (title != null) tx.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            st.Children.Add(tx);
            b.Child = g;
            return b;
        }

        TextBox _upd;
        Button _install, _check;
        Border _updCard;
        TextBlock _updHead;
        Wpf.Ui.Controls.SymbolIcon _updIcon;

        /// <summary>Überschrift der Update-Karte; bei neuer Version grüner Rahmen und grüner Installieren-Knopf.</summary>
        void SetHead(string text, bool available, Wpf.Ui.Controls.SymbolRegular icon = Wpf.Ui.Controls.SymbolRegular.CheckmarkCircle24)
        {
            if (_updHead == null) return;
            _updHead.Text = text;
            if (_updIcon != null) _updIcon.Symbol = available ? Wpf.Ui.Controls.SymbolRegular.ArrowDownload24 : icon;
            if (SystemParameters.HighContrast) return;
            if (available) { _updCard.BorderBrush = FrogGreen(false); _updCard.BorderThickness = new Thickness(2); }
            else { _updCard.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush"); _updCard.BorderThickness = new Thickness(1); }
            GreenBtn(_check, !available);
        }

        void UpdSay(string text, bool urgent, bool speak = true)
        {
            if (_upd != null) _upd.Text = text;
            if (speak) _v.Say(text, urgent);
        }

        static int CmpVer(string a, string b)
        {
            var x = (a ?? "0").Split('.').Select(s => int.TryParse(s, out var n) ? n : 0).ToArray();
            var y = (b ?? "0").Split('.').Select(s => int.TryParse(s, out var n) ? n : 0).ToArray();
            for (int i = 0; i < 3; i++) { int p = i < x.Length ? x[i] : 0, q = i < y.Length ? y[i] : 0; if (p != q) return p - q; }
            return 0;
        }

        void OnUpdateInfo(JObject m)
        {
            if (_upd == null || _section != "about") return;
            if ((bool?)m["ok"] != true)
            {
                SetHead(global::Radiofrog.Core.L.T("Update-Prüfung nicht möglich"), false, Wpf.Ui.Controls.SymbolRegular.ErrorCircle24);
                UpdSay(global::Radiofrog.Core.L.T("Update-Server nicht erreichbar: ") + (string)m["error"], false);
                return;
            }
            var ver = (string)m["latest"]?["version"];
            bool newer = CmpVer(ver, _p.Version) > 0;
            UpdSay(newer ? global::Radiofrog.Core.L.F("Neue Version {0} verfügbar", ver) : global::Radiofrog.Core.L.F("Radiofrog ist aktuell ({0}). Zuletzt geprüft um {1} Uhr.", _p.Version, DateTime.Now.ToString("HH:mm")), false);
            _install.Visibility = newer && !string.IsNullOrEmpty((string)m["file"]) ? Visibility.Visible : Visibility.Collapsed;
            SetHead(newer ? global::Radiofrog.Core.L.F("Neue Version {0} verfügbar", ver) : global::Radiofrog.Core.L.T("Radiofrog ist aktuell"), _install.Visibility == Visibility.Visible);
        }

        /// <summary>Grün des neuen Logos: dunkel #34e89e auf #03160c, hell #0f7a45 auf Weiß.</summary>
        static Brush FrogGreen(bool ink)
        {
            var c = Palette.Dark ? (ink ? "#03160c" : "#34e89e") : (ink ? "#ffffff" : "#0f7a45");
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)); b.Freeze(); return b;
        }

        static void GreenBtn(Button b, bool on)
        {
            b.Padding = new Thickness(16, 8, 16, 8); b.MinHeight = 40; b.FontWeight = FontWeights.SemiBold;
            if (SystemParameters.HighContrast || !on) { b.ClearValue(Control.BackgroundProperty); b.ClearValue(Control.ForegroundProperty); b.ClearValue(Control.BorderBrushProperty); return; }
            b.Background = FrogGreen(false); b.BorderBrush = FrogGreen(false); b.Foreground = FrogGreen(true);
        }
    }
}
