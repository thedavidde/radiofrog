using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Wpf.Ui.Controls;
using Button = System.Windows.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = System.Windows.Controls.TextBox;

namespace Radiofrog.Ui
{
    /// <summary>
    /// Grundgerüst für Dialoge: Mica, Titelleiste, Inhalt, Knopfleiste. Esc = Abbrechen, Eingabe = Standardknopf.
    /// Der Fenstertitel ist der Dialogname, den Screenreader beim Öffnen vorlesen.
    /// </summary>
    public class Dlg : FluentWindow
    {
        protected readonly StackPanel Body = new StackPanel { Margin = new Thickness(20, 8, 20, 12) };
        protected readonly DockPanel Foot = new DockPanel { Margin = new Thickness(20, 0, 20, 16), LastChildFill = false };
        protected readonly ScrollViewer Scroll;

        public Dlg(Window owner, string title, double width = 520)
        {
            Owner = owner;
            Title = title;
            Width = width;
            SizeToContent = SizeToContent.Height;
            MaxHeight = SystemParameters.WorkArea.Height - 40;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            ExtendsContentIntoTitleBar = true;
            WindowBackdropType = WindowBackdropType.Mica;
            ResizeMode = ResizeMode.CanResize;
            SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.Children.Add(new TitleBar { Title = title, ShowMinimize = false, ShowMaximize = false });
            Scroll = new ScrollViewer { Content = Body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
            Grid.SetRow(Scroll, 1); g.Children.Add(Scroll);
            Grid.SetRow(Foot, 2); g.Children.Add(Foot);
            Content = g;
            if (owner is MainWindow mw && mw.Native != null) TextElement.SetFontSize(g, 14);
        }

        protected Button FootBtn(string text, Action click, bool primary = false, bool cancel = false, bool left = false)
        {
            var b = new Wpf.Ui.Controls.Button { Content = text, Margin = new Thickness(left ? 0 : 8, 0, left ? 8 : 0, 0), Padding = new Thickness(16, 6, 16, 6), IsDefault = primary, IsCancel = cancel };
            if (primary) b.Appearance = ControlAppearance.Primary;
            b.Click += (_, __) => click?.Invoke();
            DockPanel.SetDock(b, left ? Dock.Left : Dock.Right);
            // rechte Knöpfe in Lesereihenfolge: zuerst eingefügt = ganz rechts
            Foot.Children.Add(b);
            return b;
        }

        protected TextBlock Hint(string text, Panel into = null)
        {
            var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 8), FontSize = 12.5 };
            t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            (into ?? Body).Children.Add(t);
            return t;
        }

        protected TextBlock Heading(string text, Panel into = null)
        {
            var t = new TextBlock { Text = text, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 4) };
            (into ?? Body).Children.Add(t);
            return t;
        }

        protected void AccessibleColors()
        {
            if (Application.Current.TryFindResource("Rl.Fg") == null) return;
            SetResourceReference(ForegroundProperty, "Rl.Fg");
            foreach (var child in Body.Children)
            {
                if (child is TextBlock text) text.SetResourceReference(TextBlock.ForegroundProperty, "Rl.Fg2");
                if (child is Label label) label.SetResourceReference(Control.ForegroundProperty, "Rl.Fg");
            }
        }

        /// <summary>Beschriftetes Feld: Beschriftung ist per LabeledBy mit dem Feld verbunden, der Hinweis wird als Hilfetext vorgelesen.</summary>
        protected T Field<T>(string label, T control, string hint = null, Panel into = null) where T : FrameworkElement
        {
            var l = new Label { Content = label, Target = control, Padding = new Thickness(0), Margin = new Thickness(0, 6, 0, 2) };
            (into ?? Body).Children.Add(l);
            AutomationProperties.SetName(control, label.TrimEnd(':').Replace("_", ""));
            AutomationProperties.SetLabeledBy(control,l);
            if (hint != null) AutomationProperties.SetHelpText(control, hint);
            control.Margin = new Thickness(0, 0, 0, hint == null ? 6 : 2);
            (into ?? Body).Children.Add(control);
            if (hint != null) Hint(hint, into);
            return control;
        }

        protected static CheckBox Check(string label, bool value, string hint = null)
        {
            var c = new CheckBox { Content = label, IsChecked = value, Margin = new Thickness(0, 4, 0, 4) };
            if (hint != null) { AutomationProperties.SetHelpText(c, hint); c.ToolTip = hint; }
            return c;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Key == Key.Escape && !e.Handled) { e.Handled = true; Close(); }
        }
    }

    /// <summary>Einfache Texteingabe (z. B. Seitenname).</summary>
    public sealed class InputDialog : Dlg
    {
        string _result;
        InputDialog(Window owner, string title, string label, string value) : base(owner, title, 420)
        {
            var tb = Field(label, new TextBox { Text = value ?? "" });
            FootBtn(global::Radiofrog.Core.L.T("Abbrechen"), Close, cancel: true);
            FootBtn(global::Radiofrog.Core.L.T("Übernehmen"), () => { _result = tb.Text; DialogResult = true; }, primary: true);
            Loaded += (_, __) => { tb.Focus(); tb.SelectAll(); };
        }
        public static string Ask(Window owner, string title, string label, string value)
        {
            var d = new InputDialog(owner, title, label, value);
            return d.ShowDialog() == true ? d._result : null;
        }
    }

    /// <summary>Tastatur-Ersatz für Ziehen auf die Cartwall: Seite und Tastennummer wählen.</summary>
    public sealed class AskCart : Dlg
    {
        AskCart(NativeView v, int? defPage, Action<int, int> cb) : base(Window.GetWindow(v), global::Radiofrog.Core.L.T("Auf Cart-Taste legen"), 440)
        {
            var pages = v.Full.CartPages;
            int cur = defPage ?? v.Tick?.Carts.Page ?? 0;
            var page = Field(global::Radiofrog.Core.L.T("_Seite"), new ComboBox());
            for (int i = 0; i < pages.Count; i++) page.Items.Add(new PageRow { Index = i, Name = string.IsNullOrWhiteSpace(pages[i].Name) ? global::Radiofrog.Core.L.T("Seite ") + (i + 1) : pages[i].Name });
            page.SelectedIndex = Math.Min(cur, pages.Count - 1);
            var free = pages.ElementAtOrDefault(cur)?.Slots.FindIndex(s => s == null) ?? -1;
            var num = Field(global::Radiofrog.Core.L.T("_Taste (1 bis 64)"), new TextBox { Text = (free >= 0 ? free + 1 : 1).ToString() });
            var info = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
            AutomationProperties.SetLiveSetting(info, AutomationLiveSetting.Polite);
            Body.Children.Add(info);
            int Num() => int.TryParse(num.Text.Trim(), out var n) ? n - 1 : -1;
            void Info()
            {
                int n = Num(), pg = page.SelectedIndex;
                var s = pages.ElementAtOrDefault(pg)?.Slots.ElementAtOrDefault(n);
                info.Text = n >= 0 && n < 64 ? (s != null ? global::Radiofrog.Core.L.F("Taste {0} ist belegt mit „{1}“ und wird ersetzt.",n + 1,s.Title) : global::Radiofrog.Core.L.F("Taste {0} ist frei.",n + 1)) : global::Radiofrog.Core.L.T("Bitte eine Zahl von 1 bis 64.");
            }
            num.TextChanged += (_, __) => Info();
            page.SelectionChanged += (_, __) => Info();
            Info();
            FootBtn(global::Radiofrog.Core.L.T("Abbrechen"), Close, cancel: true);
            FootBtn(global::Radiofrog.Core.L.T("Übernehmen"), () => { int n = Num(); if (n < 0 || n > 63) { num.Focus(); return; } DialogResult = true; cb(page.SelectedIndex, n); }, primary: true);
            Loaded += (_, __) => { num.Focus(); num.SelectAll(); };
        }
        public static void Show(NativeView v, int? defPage, Action<int, int> cb) { if (v.Full != null) new AskCart(v, defPage, cb).ShowDialog(); }
    }

    /// <summary>Cart-Taste bearbeiten: Beschriftung, Farbe, Schleife, Verhalten, Lautstärke.</summary>
    public sealed class CartEditor : Dlg
    {
        static readonly string[][] Colors =
        {
            new[] { "", global::Radiofrog.Core.L.T("ohne") }, new[] { "#e81123", global::Radiofrog.Core.L.T("Rot") }, new[] { "#ff8c00", "Orange" }, new[] { "#ffb900", global::Radiofrog.Core.L.T("Gelb") }, new[] { "#107c10", global::Radiofrog.Core.L.T("Grün") },
            new[] { "#00b7c3", global::Radiofrog.Core.L.T("Türkis") }, new[] { "#0078d4", global::Radiofrog.Core.L.T("Blau") }, new[] { "#5c2d91", global::Radiofrog.Core.L.T("Lila") }, new[] { "#e3008c", "Pink" }, new[] { "#7a7574", global::Radiofrog.Core.L.T("Grau") },
        };

        CartEditor(NativeView v, int page, int index, SlotDto s) : base(Window.GetWindow(v), "Cart " + (index + 1) + " bearbeiten", 480)
        {
            var title = Field(global::Radiofrog.Core.L.T("_Beschriftung"), new TextBox { Text = s.Title ?? "" });
            var color = Field(global::Radiofrog.Core.L.T("_Farbe"), new ComboBox());
            foreach (var c in Colors)
            {
                var item = new ComboBoxItem { Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 8, 0), Background = Palette.FromHex(c[0]) ?? Brushes.Transparent, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(c[0] == "" ? 1 : 0) }, new TextBlock { Text = c[1] } } }, Tag = c[0] };
                AutomationProperties.SetName(item, c[1]);
                color.Items.Add(item);
            }
            color.SelectedIndex = Math.Max(0, Array.FindIndex(Colors, c => string.Equals(c[0], s.Color ?? "", StringComparison.OrdinalIgnoreCase)));
            var loop = Check(global::Radiofrog.Core.L.T("In _Schleife (Bett/Hintergrund)"), s.Loop);
            Body.Children.Add(loop);
            var retrig = Field(global::Radiofrog.Core.L.T("_Erneut drücken"), new ComboBox { Items = { global::Radiofrog.Core.L.T("stoppt das Cart"), global::Radiofrog.Core.L.T("startet von vorn") } });
            retrig.SelectedIndex = s.Retrigger == "restart" ? 1 : 0;
            var fade = Field(global::Radiofrog.Core.L.T("_Ausblenden beim Stopp (Sekunden)"), new TextBox { Text = Fmt.Num(s.StopFade, "0.0") });
            var gain = Field(global::Radiofrog.Core.L.T("_Lautstärke-Korrektur (dB)"), new TextBox { Text = Fmt.Num(s.Gain, "0.0").Replace("−", "-") }, global::Radiofrog.Core.L.T("Zwischen −30 und +12 dB."));
            var path = new TextBox { Text = s.Path ?? "", IsReadOnly = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0), Background = Brushes.Transparent };
            Field(global::Radiofrog.Core.L.T("Datei"), path);
            double Num(TextBox t, double def) => double.TryParse(t.Text.Replace("−", "-").Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x) ? x : def;
            FootBtn(global::Radiofrog.Core.L.T("Andere Datei …"), () => { Close(); v.Send(new { type = "cart.pick", page, index }); }, left: true);
            FootBtn(global::Radiofrog.Core.L.T("Abbrechen"), Close, cancel: true);
            FootBtn(global::Radiofrog.Core.L.T("Speichern"), () =>
            {
                v.Send(new
                {
                    type = "cart.edit", page, index,
                    slot = new { title = title.Text, color = (string)((ComboBoxItem)color.SelectedItem)?.Tag ?? "", loop = loop.IsChecked == true, retrigger = retrig.SelectedIndex == 1 ? "restart" : "stop", stopFade = Math.Max(0, Math.Min(10, Num(fade, 0.3))), gain = Math.Max(-30, Math.Min(12, Num(gain, 0))) },
                });
                Close();
            }, primary: true);
            Loaded += (_, __) => { title.Focus(); title.SelectAll(); };
        }
        public static void Show(NativeView v, int page, int index, SlotDto s) { if (s != null) new CartEditor(v, page, index, s).ShowDialog(); }
    }

    /// <summary>Schieberegler 0–100 für die Mischung. Screenreader hören statt „30 Prozent“ den echten Anteil an der Sendung.</summary>
    public sealed class MixSlider : Slider
    {
        public Func<string> Say = () => "";
        static Style _style;
        /// <summary>Schlanker Regler wie in Windows 11: dünne Leiste, gefüllter Teil in der Akzentfarbe, runder Griff mit Ring; Tastaturfokus zeigt einen dickeren Ring.</summary>
        static Style ModernStyle()
        {
            if (_style != null) return _style;
            const string xaml = @"<Style TargetType='Slider' xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Setter Property='Template'><Setter.Value>
    <ControlTemplate TargetType='Slider'>
      <Grid Height='30' Background='Transparent' SnapsToDevicePixels='True'>
        <Border Height='4' CornerRadius='2' Margin='13,0' VerticalAlignment='Center' Background='{DynamicResource Rl.Line}'/>
        <Border x:Name='PART_Fill' Height='4' CornerRadius='2' Margin='13,0,0,0' Width='0' HorizontalAlignment='Left' VerticalAlignment='Center' Background='{DynamicResource Rl.Accent}'/>
        <Track x:Name='PART_Track' VerticalAlignment='Center'>
          <Track.DecreaseRepeatButton>
            <RepeatButton Command='{x:Static Slider.DecreaseLarge}' IsTabStop='False' Focusable='False'>
              <RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Grid Background='Transparent' Height='30'/></ControlTemplate></RepeatButton.Template>
            </RepeatButton>
          </Track.DecreaseRepeatButton>
          <Track.IncreaseRepeatButton>
            <RepeatButton Command='{x:Static Slider.IncreaseLarge}' IsTabStop='False' Focusable='False'>
              <RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Grid Background='Transparent' Height='30'/></ControlTemplate></RepeatButton.Template>
            </RepeatButton>
          </Track.IncreaseRepeatButton>
          <Track.Thumb>
            <Thumb Width='26' Height='26' Focusable='False'>
              <Thumb.Template><ControlTemplate TargetType='Thumb'>
                <Grid Background='Transparent' Width='26' Height='26'>
                  <Ellipse Width='26' Height='26' StrokeThickness='2' Fill='Transparent' IsHitTestVisible='False'>
                    <Ellipse.Style><Style TargetType='Ellipse'>
                      <Setter Property='Stroke' Value='Transparent'/>
                      <Style.Triggers><DataTrigger Binding='{Binding IsKeyboardFocused, RelativeSource={RelativeSource AncestorType=Slider}}' Value='True'><Setter Property='Stroke' Value='{DynamicResource Rl.Accent}'/></DataTrigger></Style.Triggers>
                    </Style></Ellipse.Style>
                  </Ellipse>
                  <Ellipse Width='20' Height='20' Fill='{DynamicResource Rl.Fg}' IsHitTestVisible='False'/>
                  <Ellipse IsHitTestVisible='False' Fill='{DynamicResource Rl.Accent}'>
                    <Ellipse.Style><Style TargetType='Ellipse'>
                      <Setter Property='Width' Value='12'/><Setter Property='Height' Value='12'/>
                      <Style.Triggers><DataTrigger Binding='{Binding IsMouseOver, RelativeSource={RelativeSource AncestorType=Thumb}}' Value='True'><Setter Property='Width' Value='15'/><Setter Property='Height' Value='15'/></DataTrigger></Style.Triggers>
                    </Style></Ellipse.Style>
                  </Ellipse>
                </Grid>
              </ControlTemplate></Thumb.Template>
            </Thumb>
          </Track.Thumb>
        </Track>
      </Grid>
    </ControlTemplate>
  </Setter.Value></Setter>
  <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
</Style>";
            try { _style = (Style)System.Windows.Markup.XamlReader.Parse(xaml); }
            catch { _style = new Style(typeof(Slider)); } // zur Sicherheit: bei einem Fehler im Entwurf der normale Regler
            return _style;
        }
        public MixSlider()
        {
            Style = ModernStyle();
            Minimum = 0; Maximum = 100; SmallChange = 5; LargeChange = 20; TickFrequency = 5; IsSnapToTickEnabled = true;
            IsMoveToPointEnabled = true; Focusable = true; MinWidth = 120; VerticalAlignment = VerticalAlignment.Center;
            PreviewMouseWheel += (_, e) => { Value = Math.Max(0, Math.Min(100, Value + Math.Sign(e.Delta) * 5)); e.Handled = true; };
        }
        string _text = "";
        Border _fill;
        public override void OnApplyTemplate() { base.OnApplyTemplate(); _fill = GetTemplateChild("PART_Fill") as Border; UpdateFill(); }
        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo) { base.OnRenderSizeChanged(sizeInfo); UpdateFill(); }
        /// <summary>Gefüllter Teil der Leiste (links vom Griff) in der Akzentfarbe.</summary>
        void UpdateFill()
        {
            if (_fill == null || Maximum <= Minimum) return;
            var span = Math.Max(0, ActualWidth - 26);
            _fill.Width = Math.Max(0, span * (Value - Minimum) / (Maximum - Minimum));
        }
        protected override void OnValueChanged(double oldValue, double newValue)
        {
            base.OnValueChanged(oldValue, newValue);
            UpdateFill();
            var t = Say();
            if (t != _text) { var old = _text; _text = t; (UIElementAutomationPeer.FromElement(this) as Peer)?.RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, old, t); }
        }
        public void RefreshSpeech() { var t = Say(); if (t != _text) { var old = _text; _text = t; (UIElementAutomationPeer.FromElement(this) as Peer)?.RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, old, t); } }
        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
        sealed class Peer : SliderAutomationPeer, IValueProvider
        {
            readonly MixSlider _s;
            public Peer(MixSlider s) : base(s) { _s = s; }
            public override object GetPattern(PatternInterface p)
            {
                if (p == PatternInterface.Value) return this;
                if (p == PatternInterface.RangeValue) return null; // sonst lesen Screenreader nur „30 Prozent“
                return base.GetPattern(p);
            }
            public string Value => _s.Say();
            public bool IsReadOnly => false;
            public void SetValue(string value)
            {
                var t = (value ?? "").Replace("%", "").Replace(",", ".").Trim();
                if (!double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)) throw new ArgumentException("Zahl von 0 bis 100 angeben");
                _s.Value = Math.Max(0, Math.Min(100, Math.Round(v / 5) * 5));
            }
        }
    }

    /// <summary>
    /// „Sendung füllen“: Länge der Sendung (oder Ende um …), Moderationen werden abgezogen, der Rest wird mit
    /// zufälliger Musik gefüllt (nur Titel mit Interpret und Titel in den Metadaten). Optional Mischung per Schieberegler.
    /// </summary>
    public sealed class FillDialog : Dlg
    {
        readonly NativeView _v;
        readonly string _folder;
        readonly RadioButton _mixNone, _mixDec, _mixGen;
        readonly StackPanel _mixRows = new StackPanel();
        readonly ScrollViewer _mixScroll;
        readonly TextBlock _mixSum;
        readonly Dictionary<string, MixSlider> _pct = new Dictionary<string, MixSlider>();
        readonly Dictionary<string, TextBlock> _pctText = new Dictionary<string, TextBlock>();
        readonly Dictionary<string, string> _pctLabel = new Dictionary<string, string>();
        readonly Dictionary<string, int> _pctCount = new Dictionary<string, int>();
        readonly Dictionary<string, double> _keep = new Dictionary<string, double>();
        Newtonsoft.Json.Linq.JObject _info;
        System.Windows.Threading.DispatcherTimer _poll, _debounce;
        readonly TextBox _len, _end, _mods, _modLen;
        readonly RadioButton _byLen, _byEnd;
        readonly CheckBox _stops;
        readonly TextBlock _sum;
        double _open; int _eligible = -1, _untagged;
        readonly CheckBox _onlyYear, _noXmas;

        Newtonsoft.Json.Linq.JObject InfoReq() => new Newtonsoft.Json.Linq.JObject { ["type"] = "playlist.fillInfo", ["folder"] = _folder, ["thisYear"] = _onlyYear?.IsChecked == true, ["noXmas"] = _noXmas?.IsChecked == true };

        void LoadInfo()
        {
            _v.Request(InfoReq(), m =>
            {
                _open = (double?)m["open"] ?? 0; _eligible = (int?)m["eligible"] ?? 0; _untagged = (int?)m["untagged"] ?? 0;
                _info = m; BuildMix();
                int yc = (int?)m["yearCount"] ?? 0, yr = (int?)m["year"] ?? DateTime.Now.Year;
                _onlyYear.Content = global::Radiofrog.Core.L.F("Nur Titel aus diesem Jahr ({0}) – {1} Titel in der Bibliothek", yr, yc);
                _noXmas.Content = global::Radiofrog.Core.L.F("Weihnachtslieder auslassen – {0} Titel in der Bibliothek erkannt", (int?)m["xmasCount"] ?? 0);
                Update();
            });
        }

        FillDialog(NativeView v, string folder) : base(Window.GetWindow(v), string.IsNullOrEmpty(folder) ? global::Radiofrog.Core.L.T("Sendung füllen") : global::Radiofrog.Core.L.T("Sendung füllen aus Ordner"), 600)
        {
            _v = v; _folder = string.IsNullOrEmpty(folder) ? null : folder;
            var st = v.Set?.Settings ?? new Core.Settings();
            Hint(_folder == null
                ? global::Radiofrog.Core.L.T("Füllt die Playlist mit zufälliger Musik aus der Bibliothek, genau passend zur Sendezeit. Moderationen und schon Geplantes werden abgezogen. Keine Doppelten, gleiche Interpreten nicht hintereinander.")
                : global::Radiofrog.Core.L.F("Nur Titel aus dem Ordner „{0}“ und seinen Unterordnern. Moderationen und schon Geplantes werden abgezogen.", _folder));

            _sum = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6), FontWeight = FontWeights.SemiBold };
            AutomationProperties.SetLiveSetting(_sum, AutomationLiveSetting.Polite);
            Body.Children.Add(_sum);

            // ── Sendung: zwei Spalten ──
            Heading(global::Radiofrog.Core.L.T("Sendung"));
            var g = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) }); g.ColumnDefinitions.Add(new ColumnDefinition());
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _byLen = new RadioButton { Content = global::Radiofrog.Core.L.T("_Länge (Stunden:Minuten)"), GroupName = "fill", IsChecked = true, Margin = new Thickness(0, 0, 0, 2) };
            _len = new TextBox { Text = Hm(st.FillLength) };
            _byEnd = new RadioButton { Content = global::Radiofrog.Core.L.T("_Ende (Uhrzeit)"), GroupName = "fill", Margin = new Thickness(0, 0, 0, 2) };
            _end = new TextBox { Text = DateTime.Now.AddSeconds(st.FillLength).ToString("HH:mm") };
            AutomationProperties.SetName(_len, global::Radiofrog.Core.L.T("Länge der Sendung, Stunden und Minuten")); AutomationProperties.SetHelpText(_len, global::Radiofrog.Core.L.T("Zum Beispiel 1:00 oder 2:30."));
            AutomationProperties.SetName(_end, global::Radiofrog.Core.L.T("Sendung endet um, Uhrzeit")); AutomationProperties.SetHelpText(_end, global::Radiofrog.Core.L.T("Zum Beispiel 21:00. Gerechnet ab jetzt."));
            _mods = new TextBox { Text = st.FillMods.ToString() };
            _modLen = new TextBox { Text = Fmt.Time(st.FillModSeconds) };
            var lMods = new Label { Content = global::Radiofrog.Core.L.T("_Anzahl Moderationen"), Target = _mods, Padding = new Thickness(0), Margin = new Thickness(0, 6, 0, 2) };
            var lModLen = new Label { Content = global::Radiofrog.Core.L.T("_Dauer je Moderation (Min:Sek)"), Target = _modLen, Padding = new Thickness(0), Margin = new Thickness(0, 6, 0, 2) };
            AutomationProperties.SetName(_mods, global::Radiofrog.Core.L.T("Anzahl Moderationen")); AutomationProperties.SetName(_modLen, global::Radiofrog.Core.L.T("Dauer je Moderation, Minuten und Sekunden"));
            AutomationProperties.SetHelpText(_modLen, global::Radiofrog.Core.L.T("Durchschnitt, zum Beispiel 1:30."));
            var c1 = new StackPanel(); c1.Children.Add(_byLen); c1.Children.Add(_len); c1.Children.Add(lMods); c1.Children.Add(_mods);
            var c2 = new StackPanel(); c2.Children.Add(_byEnd); c2.Children.Add(_end); c2.Children.Add(lModLen); c2.Children.Add(_modLen);
            Grid.SetColumn(c1, 0); Grid.SetColumn(c2, 2); g.Children.Add(c1); g.Children.Add(c2);
            Body.Children.Add(g);
            _stops = Check(global::Radiofrog.Core.L.T("_Automation hält für jede Moderation an (Stopp nach dem Song)"), st.FillStops, global::Radiofrog.Core.L.T("Die Moderationen werden gleichmäßig zwischen die Songs gelegt."));
            Body.Children.Add(_stops);

            // ── Auswahl einschränken ──
            Heading(global::Radiofrog.Core.L.T("Auswahl einschränken"));
            _onlyYear = Check(global::Radiofrog.Core.L.T("Nur Titel aus diesem Jahr"), false, global::Radiofrog.Core.L.T("Nimmt nur Titel, deren Jahr (aus den Tags) das aktuelle Jahr ist. Titel ohne Jahr fehlen dann."));
            _noXmas = Check(global::Radiofrog.Core.L.T("Weihnachtslieder auslassen"), false, global::Radiofrog.Core.L.T("Lässt Weihnachtslieder weg, erkannt an Titel, Album und Genre (Christmas, Xmas, Weihnacht, Santa, Jingle, Stille Nacht …)."));
            Body.Children.Add(_onlyYear); Body.Children.Add(_noXmas);
            RoutedEventHandler filterChanged = (_, __) => LoadInfo();
            _onlyYear.Checked += filterChanged; _onlyYear.Unchecked += filterChanged; _noXmas.Checked += filterChanged; _noXmas.Unchecked += filterChanged;

            // ── Mischung ──
            Heading(global::Radiofrog.Core.L.T("Mischung"));
            var seg = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            _mixNone = new RadioButton { Content = global::Radiofrog.Core.L.T("_Keine"), GroupName = "mix", IsChecked = true, Margin = new Thickness(0, 0, 18, 0) };
            _mixDec = new RadioButton { Content = global::Radiofrog.Core.L.T("_Jahrzehnt"), GroupName = "mix", Margin = new Thickness(0, 0, 18, 0) };
            _mixGen = new RadioButton { Content = global::Radiofrog.Core.L.T("_Genre"), GroupName = "mix" };
            AutomationProperties.SetHelpText(_mixDec, global::Radiofrog.Core.L.T("Radiofrog sortiert die Bibliothek aus den Tags nach Jahrzehnt. Mit den Reglern legst du fest, wie viel von der Sendung aus jeder Gruppe kommt."));
            AutomationProperties.SetHelpText(_mixGen, global::Radiofrog.Core.L.T("Radiofrog sortiert die Bibliothek aus den Tags nach Genre. Mit den Reglern legst du fest, wie viel von der Sendung aus jeder Gruppe kommt."));
            AutomationProperties.SetHelpText(_mixNone, global::Radiofrog.Core.L.T("Keine Mischung: alles zufällig aus der ganzen Bibliothek."));
            seg.Children.Add(_mixNone); seg.Children.Add(_mixDec); seg.Children.Add(_mixGen);
            Body.Children.Add(seg);
            _mixScroll = new ScrollViewer { Content = _mixRows, MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Visibility = Visibility.Collapsed };
            Body.Children.Add(_mixScroll);
            _mixSum = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 2) };
            AutomationProperties.SetLiveSetting(_mixSum, AutomationLiveSetting.Polite);
            Body.Children.Add(_mixSum);
            var reset = new Wpf.Ui.Controls.Button { Content = global::Radiofrog.Core.L.T("Alle Regler auf 0"), Padding = new Thickness(10, 3, 10, 3), HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
            reset.Click += (_, __) => { foreach (var s in _pct.Values) s.Value = 0; _v.Say(global::Radiofrog.Core.L.T("Alle Regler auf 0")); };
            Body.Children.Add(reset);
            RoutedEventHandler mixChanged = (_, __) => { BuildMix(); reset.Visibility = MixKind == null ? Visibility.Collapsed : Visibility.Visible; };
            _mixNone.Checked += mixChanged; _mixDec.Checked += mixChanged; _mixGen.Checked += mixChanged;
            _debounce = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _debounce.Tick += (_, __) => { _debounce.Stop(); MixSummary(); };

            foreach (var t in new[] { _len, _end, _mods, _modLen }) t.TextChanged += (_, __) => Update();
            _len.GotFocus += (_, __) => _byLen.IsChecked = true;
            _end.GotFocus += (_, __) => _byEnd.IsChecked = true;
            _byLen.Checked += (_, __) => Update(); _byEnd.Checked += (_, __) => Update();
            FootBtn(global::Radiofrog.Core.L.T("Abbrechen"), Close, cancel: true);
            FootBtn(global::Radiofrog.Core.L.T("Füllen"), Fill, primary: true);
            Loaded += (_, __) => { _len.Focus(); _len.SelectAll(); };
            LoadInfo();
            Update();
        }

        string MixKind => _mixDec.IsChecked == true ? "decade" : _mixGen.IsChecked == true ? "genre" : null;

        void BuildMix()
        {
            foreach (var kv in _pct) _keep[kv.Key] = kv.Value.Value;
            _mixRows.Children.Clear(); _pct.Clear(); _pctText.Clear(); _pctLabel.Clear(); _pctCount.Clear();
            var kind = MixKind;
            _mixScroll.Visibility = kind == null ? Visibility.Collapsed : Visibility.Visible;
            if (kind == null) { _mixSum.Text = ""; return; }
            if (_info == null) { _mixSum.Text = global::Radiofrog.Core.L.T("Gruppen werden geladen …"); return; }
            var cats = _info[kind == "genre" ? "genres" : "decades"] as Newtonsoft.Json.Linq.JArray;
            if (cats == null || cats.Count == 0) { _mixSum.Text = global::Radiofrog.Core.L.T("Keine passenden Titel gefunden."); return; }
            var list = cats.Select(c => new { key = (string)c["key"], label = (string)c["label"], count = (int)c["count"] }).ToList();
            if (kind == "genre") list = list.OrderBy(c => c.key == "?" ? 2 : c.key == "*" ? 1 : 0).ThenByDescending(c => c.count).ToList(); // größte Genres zuerst
            foreach (var c in list)
            {
                var key = kind + ":" + c.key;
                var row = new Grid { Margin = new Thickness(0, 5, 0, 5) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
                var name = new TextBlock { Text = c.label, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, ToolTip = c.label + " (" + c.count + " " + global::Radiofrog.Core.L.T("Titel") + ")" };
                var cnt = new TextBlock { Text = " " + c.count, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
                cnt.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
                var left = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 8, 0) };
                name.MaxWidth = 150; left.Children.Add(name); left.Children.Add(cnt);
                var val = new TextBlock { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(8, 0, 0, 0) };
                var sl = new MixSlider { Value = _keep.TryGetValue(key, out var kv) ? kv : 0 };
                var k = c.key; var label = c.label; int count = c.count;
                sl.Say = () => SayShare(k, label, count);
                AutomationProperties.SetName(sl, c.label + ", " + c.count + " " + global::Radiofrog.Core.L.T("Titel"));
                AutomationProperties.SetHelpText(sl, global::Radiofrog.Core.L.T("Pfeil links und rechts ändern in Fünferschritten, Bild auf und ab in Zwanzigerschritten, Pos1 setzt auf 0. Die Regler sind Verhältnisse, Radiofrog rechnet sie auf 100 Prozent um."));
                sl.ValueChanged += (_, __) => { MixLabels(); _debounce.Stop(); _debounce.Start(); };
                Grid.SetColumn(left, 0); Grid.SetColumn(sl, 1); Grid.SetColumn(val, 2);
                row.Children.Add(left); row.Children.Add(sl); row.Children.Add(val);
                _mixRows.Children.Add(row);
                _pct[k] = sl; _pctText[k] = val; _pctLabel[k] = c.label; _pctCount[k] = c.count;
            }
            MixLabels(); MixSummary();
        }

        double MixTotal() => _pct.Values.Sum(s => s.Value);
        double MusicSeconds() { var len = Length(); var mods = Mods(); var ml = ModLen(); return len == null || mods == null || ml == null ? 0 : Math.Max(0, len.Value - mods.Value * ml.Value - _open); }

        string SayShare(string key, string label, int count)
        {
            if (!_pct.TryGetValue(key, out var s) || s.Value <= 0) return global::Radiofrog.Core.L.F("aus, {0} Titel", count);
            var tot = MixTotal(); var share = tot > 100 ? 100 * s.Value / tot : s.Value; var min = MusicSeconds() * share / 100 / 60;
            return global::Radiofrog.Core.L.F("{0} Prozent der Sendung, etwa {1} Minuten", Math.Round(share), Math.Round(min));
        }

        /// <summary>Anzeige rechts neben jedem Regler: Prozent der Sendung und Minuten. Die Regler sind Prozentwerte; über 100 % wird anteilig gekürzt.</summary>
        void MixLabels()
        {
            var tot = MixTotal(); var music = MusicSeconds();
            foreach (var kv in _pct)
            {
                var v = kv.Value.Value;
                var share = tot > 100 ? 100 * v / tot : v;
                _pctText[kv.Key].Text = v <= 0 ? "–" : Math.Round(share) + " % · " + Math.Round(music * share / 100 / 60) + " " + global::Radiofrog.Core.L.T("Min.");
                kv.Value.RefreshSpeech();
            }
        }

        /// <summary>Zusammenfassung für Screenreader (verzögert, damit beim Drehen am Regler nicht jeder Zwischenschritt vorgelesen wird).</summary>
        void MixSummary()
        {
            if (MixKind == null || _pct.Count == 0) return;
            var tot = MixTotal();
            if (tot <= 0) { _mixSum.Text = global::Radiofrog.Core.L.T("Noch kein Regler gesetzt. Bitte mindestens eine Gruppe aufdrehen."); return; }
            var f = tot > 100 ? 100 / tot : 1;
            var parts = _pct.Where(kv => kv.Value.Value > 0).OrderByDescending(kv => kv.Value.Value).Select(kv => _pctLabel[kv.Key] + " " + Math.Round(kv.Value.Value * f) + " %");
            var txt = global::Radiofrog.Core.L.T("Verteilung: ") + string.Join(", ", parts) + ".";
            if (tot > 100.5) txt += global::Radiofrog.Core.L.F(" Die Summe liegt bei {0} %, Radiofrog kürzt alle anteilig auf 100 %.", Math.Round(tot));
            else if (tot < 99.5) txt += global::Radiofrog.Core.L.F(" Die restlichen {0} % kommen zufällig aus allem.", Math.Round(100 - tot));
            _mixSum.Text = txt;
        }


        static string Hm(double sec) { var t = TimeSpan.FromSeconds(sec); return $"{(int)t.TotalHours}:{t.Minutes:00}"; }

        /// <summary>Sendelänge in Sekunden, null = ungültig.</summary>
        double? Length()
        {
            if (_byEnd.IsChecked == true)
            {
                if (!TimeSpan.TryParse(_end.Text.Trim().Replace('.', ':'), out var end)) return null;
                var now = DateTime.Now;
                var e = now.Date.Add(end); if (e <= now) e = e.AddDays(1);
                return (e - now).TotalSeconds;
            }
            var p = _len.Text.Trim().Replace(',', ':').Replace('.', ':').Split(':');
            if (p.Length == 1 && int.TryParse(p[0], out var min)) return min * 60.0; // nur Minuten
            if (p.Length == 2 && int.TryParse(p[0], out var h) && int.TryParse(p[1], out var mm)) return h * 3600.0 + mm * 60;
            return null;
        }

        int? Mods() => int.TryParse(_mods.Text.Trim(), out var n) && n >= 0 && n <= 60 ? n : (int?)null;
        double? ModLen() { var v = Fmt.ParseTime(_modLen.Text); return v.HasValue && !double.IsNaN(v.Value) ? v : (double?)null; }

        void Update()
        {
            var len = Length(); var mods = Mods(); var ml = ModLen();
            if (len == null || mods == null || ml == null) { _sum.Text = global::Radiofrog.Core.L.T("Bitte Länge, Anzahl und Dauer der Moderationen prüfen."); return; }
            var music = len.Value - mods.Value * ml.Value - _open;
            var txt = $"Sendung {Fmt.Time(len.Value)} − Moderationen {Fmt.Time(mods.Value * ml.Value)}" + (_open > 0 ? $" − schon geplant {Fmt.Time(_open)}" : "") + global::Radiofrog.Core.L.F(" = {0} Musik.",Fmt.Time(Math.Max(0, music)));
            if (music < 60) txt += global::Radiofrog.Core.L.T(" Das reicht für keinen Song.");
            if (_eligible >= 0) txt += global::Radiofrog.Core.L.F(" {0} passende Songs in der Bibliothek",_eligible) + (_untagged > 0 ? global::Radiofrog.Core.L.F(" ({0} Musiktitel ohne Interpret/Titel in den Metadaten werden übergangen).",_untagged) : ".");
            _sum.Text = txt;
            if (_pct.Count > 0) MixLabels();
        }

        void Fill()
        {
            var len = Length(); var mods = Mods(); var ml = ModLen();
            if (len == null) { _v.Say(global::Radiofrog.Core.L.T("Ungültige Länge"), true); (_byEnd.IsChecked == true ? _end : _len).Focus(); return; }
            if (mods == null) { _v.Say(global::Radiofrog.Core.L.T("Ungültige Anzahl Moderationen"), true); _mods.Focus(); return; }
            if (ml == null) { _v.Say(global::Radiofrog.Core.L.T("Ungültige Dauer der Moderation"), true); _modLen.Focus(); return; }
            Dictionary<string, double> mix = null;
            if (MixKind != null)
            {
                mix = new Dictionary<string, double>();
                foreach (var kv in _pct) if (kv.Value.Value > 0) mix[kv.Key] = kv.Value.Value;
                if (mix.Count == 0) { _v.Say(global::Radiofrog.Core.L.T("Bitte mindestens einen Regler aufdrehen oder „Keine“ wählen"), true); (_pct.Values.FirstOrDefault() as FrameworkElement ?? _mixNone).Focus(); return; }
            }
            _v.Send(new { type = "ui.prefs", fillLength = _byLen.IsChecked == true ? len.Value : (_v.Set?.Settings?.FillLength ?? 3600), fillMods = mods.Value, fillModSeconds = ml.Value, fillStops = _stops.IsChecked == true });
            _v.Send(new { type = "playlist.fillShow", seconds = len.Value, mods = mods.Value, modSeconds = ml.Value, stops = _stops.IsChecked == true, folder = _folder, mixMode = MixKind, mix, thisYear = _onlyYear.IsChecked == true, noXmas = _noXmas.IsChecked == true });
            _v.Say(global::Radiofrog.Core.L.T("Playlist wird gefüllt …"));
            Close();
        }

        public static void Show(NativeView v, string folder = null) => new FillDialog(v, folder).ShowDialog();
    }

    /// <summary>Tastaturbedienung – als Text, damit Screenreader Zeile für Zeile lesen können.</summary>
    public sealed class KeyHelp : Dlg
    {
        KeyHelp(NativeView v) : base(Window.GetWindow(v), global::Radiofrog.Core.L.T("Tastaturbedienung"), 640)
        {
            string Name(string k) => k == "Space" ? global::Radiofrog.Core.L.T("Leertaste") : k == "Escape" ? "Esc" : k.Replace("Ctrl+", "Strg+").Replace("Shift+", "Umschalt+");
            var lines = new List<string> { global::Radiofrog.Core.L.T("SENDUNG") };
            foreach (var kv in v.Full?.Settings.Keys ?? new Dictionary<string, string>()) lines.Add($"{Name(kv.Key)}: {NativeView.Describe(kv.Value)}");
            lines.Add("");
            lines.Add(global::Radiofrog.Core.L.T("VORLESEN UND SPRINGEN"));
            foreach (var s in NativeView.StatusHelp) lines.Add($"{s[0]}: {s[1]}");
            lines.Add("");
            lines.Add(global::Radiofrog.Core.L.T("IN LISTEN"));
            lines.AddRange(new[]
            {
                global::Radiofrog.Core.L.T("Pfeil hoch/runter, Pos1, Ende: Eintrag wählen"),
                global::Radiofrog.Core.L.T("Umschalt+Pfeil: Auswahl erweitern"),
                global::Radiofrog.Core.L.T("Strg+Pfeil hoch/runter: Playlist-Eintrag verschieben"),
                global::Radiofrog.Core.L.T("Eingabe: Playlist – als Nächstes laden. Bibliothek – anhängen"),
                global::Radiofrog.Core.L.T("Umschalt+Eingabe: Bibliothek – als Nächstes einfügen"),
                global::Radiofrog.Core.L.T("F2: einen Playlist-Eintrag bearbeiten; bei Mehrfachauswahl Vorproduktion öffnen"),
                global::Radiofrog.Core.L.T("Strg+Umschalt+F9: Moderation direkt aufnehmen/beenden und in die Playlist einfügen – unabhängig vom Sendungs-Studio."),
                global::Radiofrog.Core.L.T("Strg+Umschalt+F2: Sendungs-Studio (markierte Titel werden übernommen). Im Studio: Alt+Pfeil hoch/runter verschiebt, Entf entfernt, Leertaste hört den Übergang, Strg+Punkt stoppt, Strg+R nimmt eine Moderation auf, Strg+Z/Y rückgängig/wiederholen."),
                global::Radiofrog.Core.L.T("Cue-Editor: P spielt oder pausiert, I setzt das Intro-Ende; je Cue-Punkt Zeitfeld, ◀ ▶, AUTO, SET, Entfernen und TEST. Strg+Leertaste hört ab dem gewählten Punkt vor, Strg+Umschalt+Leertaste das Ende, Strg+Punkt stoppt, Strg+Bild auf/ab wechselt zum vorherigen/nächsten Titel."),
                global::Radiofrog.Core.L.T("LED-Einstellungen: benannte Zustände und Farbnamen in Klapplisten, mit Pfeiltasten auswählen."),
                global::Radiofrog.Core.L.T("Entf: Playlist-Einträge entfernen"),
                global::Radiofrog.Core.L.T("Kontextmenü-Taste oder Umschalt+F10: alle Aktionen für den Eintrag"),
                global::Radiofrog.Core.L.T("Cartwall: Pfeiltasten wählen, Eingabe oder Leertaste startet/stoppt, Plus/Minus Lautstärke, F2 bearbeiten"),
                global::Radiofrog.Core.L.T("Fader: Pfeil hoch/runter (mit Umschalt größer), Pos1 = Normalwert, Ende = stumm"),
                global::Radiofrog.Core.L.T("Leertaste auf einem Knopf löst den Knopf aus, sonst gilt sie als „Weiter“."),
                global::Radiofrog.Core.L.T("Umschalt+F5: Auto-Weiter – nach dem laufenden Titel startet einmal der nächste, ohne Automation"),
                global::Radiofrog.Core.L.T("Strg+Umschalt+W: Musikwünsche aus Telegram"),
                global::Radiofrog.Core.L.T("Strg+Umschalt+O: Playlist-Eintrag in O-Töne aufteilen"),
            });
            lines.Add("");
            lines.Add(global::Radiofrog.Core.L.T("Die Sendungstasten lassen sich unter Datei › Systemsteuerung › Tastatur ändern."));
            lines.Add(global::Radiofrog.Core.L.T("VST3-Plugins: Datei › VST3-Plugins. Pfeiltasten wählen den Effekt, Tab erreicht Laden, Aktivieren/Bypass und Parameter. Einen Parameter wählen, den neuen Wert eingeben und Übernehmen wählen. Speichern sichert den Zustand. Die Originaloberfläche ist optional; alle veröffentlichten Plugin-Parameter sind auch nativ erreichbar."));
            lines.Add(global::Radiofrog.Core.L.T("Strg+Umschalt+F12: VST3-Plugins für die Sendesumme öffnen. Alt+A aktiviert das gewählte Plugin; aus bedeutet Bypass. Strg+S speichert die Zustände."));
            var tb = new TextBox
            {
                Text = string.Join(Environment.NewLine, lines), IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true,
                FontSize = 14, MinHeight = 420, MaxHeight = 560, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            };
            AutomationProperties.SetName(tb, global::Radiofrog.Core.L.T("Tastaturbedienung"));
            Body.Children.Add(tb);
            FootBtn(global::Radiofrog.Core.L.T("Schließen"), Close, primary: true, cancel: true);
            Loaded += (_, __) => { tb.Focus(); tb.CaretIndex = 0; };
        }
        public static void Show(NativeView v) => new KeyHelp(v).ShowDialog();
    }

    /// <summary>Einführung beim ersten Start – Schritt für Schritt, der jeweilige Bereich wird hervorgehoben.</summary>
    public sealed class Tour : Dlg
    {
        sealed class Step { public string Title, Text, Area; }
        readonly List<Step> _steps;
        readonly NativeView _v;
        int _i;
        readonly TextBlock _text = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 14.5, Margin = new Thickness(0, 4, 0, 8) };
        readonly TextBlock _count = new TextBlock();
        readonly WrapPanel _actions = new WrapPanel();
        Button _back, _next, _skip;
        FrameworkElement _hl;

        Tour(NativeView v) : base(Window.GetWindow(v), global::Radiofrog.Core.L.T("Einführung"), 480)
        {
            _v = v;
            bool sr = SystemParameters_ScreenReader();
            _steps = new List<Step>
            {
                new Step { Title = global::Radiofrog.Core.L.T("Willkommen bei Radiofrog"), Text = global::Radiofrog.Core.L.T("Radiofrog ist dein Sendepult am Computer: Playlist, Jingles, Mikrofone und Stream in einem Programm – ein Mischpult brauchst du nicht.\n\nIn ein paar Schritten zeige ich dir, wo was ist.") + (sr ? global::Radiofrog.Core.L.T("\n\nScreenreader erkannt: Alt+1 liest jederzeit Player A vor, Strg+F1 zeigt alle Tasten, F6 springt zwischen den Bereichen. Radiofrog sagt Titelwechsel, Mikrofone und Restzeiten selbst an.") : "") },
                new Step { Area = "players", Title = global::Radiofrog.Core.L.T("Player A und B"), Text = global::Radiofrog.Core.L.T("Hier laufen deine Titel. Groß siehst du die Restzeit, darunter die Wellenform mit den Cue-Punkten. Ist ein Player „als Nächstes“ markiert, startet er beim nächsten „Weiter“.\n\nStart und Stopp gehen auch mit F1 (Player A) und F2 (Player B). PFL hört einen Titel vor, ohne dass er auf Sendung geht.") },
                new Step { Area = "playlist", Title = global::Radiofrog.Core.L.T("Die Playlist"), Text = global::Radiofrog.Core.L.T("Zieh Titel aus der Bibliothek oder dem Explorer hierher. Radiofrog lädt die nächsten Titel automatisch in die Player und berechnet die Startzeiten.\n\nDoppelklick öffnet den Cue-Editor, Eingabe lädt einen Titel als Nächstes. Kontextmenü (Rechtsklick oder Kontextmenü-Taste): „Automation danach anhalten“ und mehr.") },
                new Step { Area = "top", Title = global::Radiofrog.Core.L.T("Automation oder Assist"), Text = global::Radiofrog.Core.L.T("Automation: Die Titel laufen von selbst nacheinander und blenden ineinander über.\nAssist: Du startest jeden Titel selbst.\n\nWeiter (Leertaste) startet sofort den nächsten Titel und blendet den laufenden aus.") },
                new Step { Area = "carts", Title = global::Radiofrog.Core.L.T("Die Cartwall"), Text = global::Radiofrog.Core.L.T("64 Tasten für Jingles, Effekte und Betten – genau wie das 8×8-Feld des AKAI APC mini. Ein Klick startet, ein zweiter stoppt.\n\nLeere Taste anklicken oder eine Datei draufziehen, um sie zu belegen. Kontextmenü: Bearbeiten, Farbe, Schleife, Lautstärke.") },
                new Step { Area = "library", Title = global::Radiofrog.Core.L.T("Bibliothek"), Text = global::Radiofrog.Core.L.T("Hier suchst du in deiner Musik. Zuerst einmal deine Ordner hinzufügen (Datei › Systemsteuerung › Bibliothek) – Jingles und Werbung erkennt Radiofrog am Ordnernamen.") },
                new Step { Area = "mixer", Title = global::Radiofrog.Core.L.T("Das Mischpult"), Text = global::Radiofrog.Core.L.T("Statt eines echten Pults: je ein Fader für Player, Carts, bis zu vier Mikrofone und eine Gäste-Leitung. AN schaltet ein Mikrofon auf Sendung (F9 bis F12), die Musik wird dabei automatisch leiser (Talkover).") },
                new Step { Title = "Los geht’s", Text = global::Radiofrog.Core.L.T("Am besten richtest du jetzt das Wichtigste ein. Die Einführung findest du jederzeit wieder unter Hilfe › Einführung.") },
            };
            _count.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            Body.Children.Add(_count);
            Body.Children.Add(_text);
            Body.Children.Add(_actions);
            _skip = FootBtn(global::Radiofrog.Core.L.T("Einführung überspringen"), Finish, left: true, cancel: true);
            _next = FootBtn(global::Radiofrog.Core.L.T("Weiter"), () => { if (_i == _steps.Count - 1) Finish(); else { _i++; ShowStep(); } }, primary: true);
            _back = FootBtn(global::Radiofrog.Core.L.T("Zurück"), () => { _i = Math.Max(0, _i - 1); ShowStep(); });
            Closed += (_, __) => { Highlight(null); v.Send(new { type = "tour.done" }); };
            bool shown = false;
            Loaded += (_, __) => { if (shown) return; shown = true; ShowStep(); };
        }

        static bool SystemParameters_ScreenReader() { try { return MainWindow.ScreenReaderRunning(); } catch { return false; } }

        void Finish() => Close();

        void ShowStep()
        {
            var s = _steps[_i];
            Title = s.Title;
            if (Content is Grid g && g.Children[0] is TitleBar tb) tb.Title = s.Title;
            _count.Text = global::Radiofrog.Core.L.F("Schritt {0} von {1}: {2}",_i + 1,_steps.Count,s.Title);
            _text.Text = s.Text;
            _actions.Children.Clear();
            if (_i == _steps.Count - 1)
            {
                void A(string t, Action a) { var b = new Button { Content = t, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(12, 5, 12, 5) }; b.Click += (_, __) => { Close(); a(); }; _actions.Children.Add(b); }
                A(global::Radiofrog.Core.L.T("Musikordner hinzufügen"), () => _v.Send(new { type = "library.addFolder" }));
                A(global::Radiofrog.Core.L.T("Mikrofone einrichten"), () => SettingsWindow.Open(_v, "inputs"));
                A(global::Radiofrog.Core.L.T("Stream einrichten"), () => SettingsWindow.Open(_v, "stream"));
                A(global::Radiofrog.Core.L.T("Tastenkürzel ansehen"), () => KeyHelp.Show(_v));
            }
            _back.Visibility = _i > 0 ? Visibility.Visible : Visibility.Collapsed;
            _skip.Visibility = _i < _steps.Count - 1 ? Visibility.Visible : Visibility.Collapsed;
            _next.Content = _i == _steps.Count - 1 ? global::Radiofrog.Core.L.T("Fertig") : _i == 0 ? "Los geht’s" : global::Radiofrog.Core.L.T("Weiter");
            Highlight(s.Area);
            _next.Focus();
            // neuer Schritt: Text vorlesen (der Fokus bleibt auf „Weiter“)
            _v.Say(_count.Text + ". " + s.Text.Replace("\n", " "));
        }

        void Highlight(string area)
        {
            if (_hl is Border old) { old.ClearValue(Border.BorderBrushProperty); old.ClearValue(Border.BorderThicknessProperty); }
            _hl = area == null ? null : _v.AreaElement(area);
            if (_hl is Border b) { b.BorderThickness = new Thickness(3); b.SetResourceReference(Border.BorderBrushProperty, "Rl.Accent"); }
        }

        public static void Show(NativeView v)
        {
            var t = new Tour(v);
            t.WindowStartupLocation = WindowStartupLocation.Manual;
            var w = Window.GetWindow(v);
            t.Left = w.Left + w.ActualWidth - 520; t.Top = w.Top + 120;
            t.ShowDialog();
        }
    }
}
