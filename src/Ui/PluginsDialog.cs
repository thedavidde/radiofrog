using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Radiofrog.Core;
using Radiofrog.Win.Plugins;
using Newtonsoft.Json.Linq;

namespace Radiofrog.Ui
{
    internal sealed class PluginsDialog : Dlg
    {
        readonly PluginRack _rack;
        readonly Speech _speech;
        readonly ListBox _list;
        readonly ComboBox _parameters;
        readonly TextBox _current, _value;
        readonly CheckBox _enabled;
        readonly TextBlock _status;
        readonly List<Control> _actions = new List<Control>();
        bool _busy, _loading, _needValue;
        PluginSlot Slot => _list.SelectedItem as PluginSlot;
        PluginParameter Parameter => _parameters.SelectedItem as PluginParameter;
        static PluginsDialog _instance;
        internal static void Open(NativeView view, PluginRack rack)
        {
            if (_instance != null) { _instance.Activate(); return; }
            _instance = new PluginsDialog(Window.GetWindow(view), rack); _instance.Closed += (_, __) => _instance = null; _instance.Show();
        }
        PluginsDialog(Window owner, PluginRack rack) : base(owner, L.T("VST3-Plugins – Sendesumme"), 760)
        {
            _rack = rack;
            _speech = (owner as MainWindow)?.Native?.Speech;
            Hint(L.T("Stereo-Effekte wirken in dieser Reihenfolge auf Stream, Aufnahme und den vollständigen Abhör-Ausgang, vor dem Spitzenbegrenzer. Vorhören und die lokale Abhöre ohne eigene Mikrofone bleiben trocken."));
            Hint(L.T("Beim Programmstart bleiben gespeicherte Plugins zunächst ungeladen. Laden und Aktivieren erfolgt hier bewusst. Änderungen wirken direkt auf die Sendung; Einstellungen mit Speichern sichern."));
            _list = Field(L.T("_Effektkette"), new ListBox { Height = 160 }, L.T("Pfeiltasten wählen ein Plugin. Tab führt zu Laden, Aktivieren und den Parametern."));
            _list.SelectionChanged += (_, __) => { if (!_loading) SelectSlot(); };
            var buttons = new WrapPanel(); Body.Children.Add(buttons);
            Button(buttons, L.T("Plugin hinzufügen …"), Add);
            Button(buttons, L.T("Laden / neu laden"), () => Run(async () => { var slot = Required(); await Task.Run(() => _rack.Load(slot)); SelectSlot(); Status(L.T("Plugin geladen. Mit Aktivieren auf die Sendesumme schalten.")); }));
            Button(buttons, L.T("Nach oben"), () => { var slot = Required(); _rack.Move(slot, -1); Refresh(slot); });
            Button(buttons, L.T("Nach unten"), () => { var slot = Required(); _rack.Move(slot, 1); Refresh(slot); });
            Button(buttons, L.T("Entfernen"), () => { var slot = Required(); _rack.Remove(slot); Refresh(null); Status(L.T("Plugin entfernt.")); });
            _enabled = Check(L.T("_Aktivieren (aus = Bypass)"), false);
            AutomationProperties.SetName(_enabled, L.T("Gewähltes Plugin aktivieren (aus = Bypass)"));
            _actions.Add(_enabled); Body.Children.Add(_enabled);
            _enabled.Checked += (_, __) => Enable(true); _enabled.Unchecked += (_, __) => Enable(false);
            Hint(L.T("Während der Plugin-Bedienung läuft das Signal vorübergehend ohne diesen Effekt weiter."));
            Heading(L.T("Parameter ohne Plugin-Oberfläche bearbeiten"));
            _parameters = Field(L.T("_Parameter"), CreateParameterList());
            _parameters.SelectionChanged += (_, __) => { if (!_loading) ReadValue(); };
            _current = Field(L.T("Aktueller _Wert"), new TextBox { IsReadOnly = true });
            _value = Field(L.T("_Neuer Wert"), new TextBox(), L.T("Wert in der Einheit des Plugins eingeben, zum Beispiel -6 für dB. Anschließend Übernehmen wählen."));
            var edit = new WrapPanel(); Body.Children.Add(edit);
            Button(edit, L.T("Übernehmen"), () => SetParameter(false)); Button(edit, L.T("Standardwert"), () => SetParameter(true));
            Button(edit, L.T("Werte aktualisieren"), ReadValue);
            Button(edit, L.T("Plugin-Oberfläche öffnen"), () => Run(async () => { var worker = RequireLoaded(); long ownerHandle = new System.Windows.Interop.WindowInteropHelper(this).Handle.ToInt64(); await Task.Run(() => worker.Call(new { op = "editor", owner = ownerHandle })); Status(L.T("Plugin-Oberfläche geöffnet. Die nativen Parameter bleiben hier erreichbar.")); }));
            Button(edit, L.T("VST3-Lizenzhinweise"), () => new PluginLicenseDialog(this).ShowDialog());
            Hint(L.T("Ob die Originaloberfläche mit Screenreader bedienbar ist, hängt vom Plugin ab. Der native Parametereditor bleibt als Alternative verfügbar. Instrumente, Sidechains und 32-Bit-Plugins werden zunächst nicht unterstützt; Plugin und Radiofrog müssen dieselbe Architektur haben."));
            _status = Hint(L.T("Bereit.")); _status.Focusable = true; AutomationProperties.SetName(_status, L.T("Plugin-Status")); AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
            _actions.Add(FootBtn(L.T("Einstellungen speichern"), () => Run(async () => { await Task.Run(() => _rack.Save(true)); Status(L.T("Plugin-Einstellungen gespeichert.")); })));
            PreviewKeyDown += (_, e) => { if (e.SystemKey == System.Windows.Input.Key.A && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Alt) { e.Handled = true; if (!e.IsRepeat && !_busy) _enabled.IsChecked = _enabled.IsChecked != true; return; } if (e.Key == System.Windows.Input.Key.S && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control) { e.Handled = true; if (!e.IsRepeat) Run(async () => { await Task.Run(() => _rack.Save(true)); Status(L.T("Plugin-Einstellungen gespeichert.")); }); } };
            FootBtn(L.T("Schließen"), Close, cancel: true);
            AccessibleColors();
            Closing += (_, e) => { if (_busy) { e.Cancel = true; Status(L.T("Plugin-Vorgang läuft noch …")); } };
            Loaded += (_, __) => { Refresh(_rack.Slots.FirstOrDefault()); _list.Focus(); };
            var watch = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            string previousError = null;
            watch.Tick += (_, __) => { if (_busy) return; var error = Slot?.Process?.Error; if (error != null && error != previousError) { previousError = error; _loading = true; _enabled.IsChecked = false; _loading = false; Refresh(Slot); Status(error); } };
            watch.Start(); Closed += (_, __) => watch.Stop();
        }
        internal static ComboBox CreateParameterList()
        {
            var list = new ComboBox { DisplayMemberPath = nameof(PluginParameter.Name) };
            var style = new Style(typeof(ComboBoxItem));
            style.Setters.Add(new Setter(AutomationProperties.NameProperty,
                new System.Windows.Data.Binding(nameof(PluginParameter.Name))));
            list.ItemContainerStyle = style;
            return list;
        }
        void Button(Panel panel, string title, Action action) { var b = UiKit.Btn(title, title, null, () => { if (_busy) return; try { action(); } catch (Exception ex) { Status(ex.Message); } }); panel.Children.Add(b); _actions.Add(b); }
        PluginSlot Required() => Slot ?? throw new InvalidOperationException(L.T("Bitte zuerst ein Plugin wählen."));
        PluginProcess RequireLoaded() => Required().Process ?? throw new InvalidOperationException(L.T("Plugin zuerst laden."));
        void Status(string message) { if (_status.Text == message) return; if (_speech != null) { _status.Text = message; _speech.Say(message); } else Speech.Status(_status, message); }
        async void Run(Func<Task> action, UIElement focusAfter = null)
        {
            if (_busy) return; var focus = focusAfter ?? System.Windows.Input.Keyboard.FocusedElement as UIElement;
            _busy = true; foreach (var b in _actions) b.IsEnabled = false;
            _list.IsEnabled = false; _parameters.IsEnabled = false; _value.IsEnabled = false;
            try { await action(); } catch (Exception ex) { Status(ex.GetBaseException().Message); }
            finally { _busy = false; foreach (var b in _actions) b.IsEnabled = true; _list.IsEnabled = true; _parameters.IsEnabled = true; _value.IsEnabled = Parameter != null && !Parameter.ReadOnly; if (focusAfter != null && IsVisible) Activate(); if ((IsActive || focusAfter != null) && focus?.IsEnabled == true && focus.IsVisible) focus.Focus(); if (_needValue) { _needValue = false; ReadValue(); } }
        }
        void Refresh(PluginSlot selected)
        {
            _loading = true; _list.ItemsSource = null; _list.ItemsSource = _rack.Slots; _list.SelectedItem = selected ?? _rack.Slots.FirstOrDefault(); _loading = false;
            SelectSlot();
        }
        void SelectSlot()
        {
            _loading = true; _enabled.IsChecked = Slot?.Process?.Enabled == true; _parameters.ItemsSource = Slot?.Process?.Parameters; _parameters.SelectedIndex = _parameters.Items.Count > 0 ? 0 : -1; _current.Text = ""; _value.Text = ""; _loading = false;
            _value.IsEnabled = Parameter != null && !Parameter.ReadOnly;
            if (Parameter != null) { if (_busy) _needValue = true; else ReadValue(); }
        }
        void Enable(bool value)
        {
            if (_loading || _busy) return;
            try { RequireLoaded().Enabled = value; var selected = Slot; Refresh(selected); Status(value ? L.T("Plugin aktiv auf der Sendesumme.") : L.T("Bypass aktiv. Plugin wird nicht in die Sendesumme eingerechnet.")); }
            catch (Exception ex) { _loading = true; _enabled.IsChecked = false; _loading = false; Status(ex.Message); }
        }
        void ReadValue()
        {
            if (_busy || Slot?.Process == null || Parameter == null) return;
            var parameter = Parameter; var worker = Slot.Process;
            Run(async () => { var result = await Task.Run(() => worker.Call(new { op = "values" })); var value = result["values"].OfType<JObject>().FirstOrDefault(x => x.Value<uint>("id") == parameter.Id); if (value == null) throw new InvalidDataException(L.T("Parameter nicht gefunden.")); _loading = true; _parameters.ItemsSource = worker.Parameters; _parameters.SelectedItem = worker.Parameters.FirstOrDefault(x => x.Id == parameter.Id); _loading = false; var updated = Parameter ?? parameter; _current.Text = (string)value["text"] + (string.IsNullOrWhiteSpace(updated.Units) ? "" : " " + updated.Units); _value.Text = (string)value["text"]; });
        }
        void SetParameter(bool reset)
        {
            var parameter = Parameter;
            if (parameter == null || parameter.ReadOnly) { Status(L.T("Dieser Parameter ist nicht bearbeitbar.")); return; }
            var worker = RequireLoaded(); string text = _value.Text;
            Run(async () => { var result = await Task.Run(() => worker.Call(new { op = "set", id = parameter.Id, text, value = reset ? (double?)parameter.Default : null })); var value = result["values"].OfType<JObject>().First(x => x.Value<uint>("id") == parameter.Id); _current.Text = (string)value["text"] + " " + parameter.Units; _value.Text = (string)value["text"]; Status(L.F("{0}: {1}", parameter.Name, _current.Text)); });
        }
        void Add()
        {
            if (_rack.Slots.Length >= 4) { Status(L.T("Höchstens vier Plugins werden unterstützt.")); return; }
            string path = PluginPicker.Choose(this); if (path == null) return;
            Run(async () => {
                PluginProcess worker = null;
                try
                {
                    JArray classes = null; worker = await Task.Run(() => _rack.Inspect(path, out classes));
                    var selected = classes.Count == 1 ? (JObject)classes[0] : PluginClassPicker.Choose(this, classes);
                    if (selected == null) return;
                    var config = new PluginConfig { Path = path, ClassId = (string)selected["id"], Name = (string)selected["name"] };
                    var slot = await Task.Run(() => _rack.Add(config, worker)); worker = null;
                    Refresh(slot); Status(L.T("Plugin geladen. Mit Aktivieren auf die Sendesumme schalten."));
                }
                finally { worker?.Dispose(); }
            }, _list);
        }
    }

    internal sealed class PluginLicenseDialog : Dlg
    {
        internal PluginLicenseDialog(Window owner) : base(owner, L.T("VST3-Lizenzhinweise"), 700)
        {
            using (var stream = typeof(Program).Assembly.GetManifestResourceStream("licenses.vst3.txt"))
            using (var reader = new StreamReader(stream))
            {
                var text = Field(L.T("Steinberg VST3-Schnittstellen – MIT-Lizenz"), new TextBox { Text = reader.ReadToEnd(), IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 340, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
                Loaded += (_, __) => { text.Focus(); text.CaretIndex = 0; };
            }
            FootBtn(L.T("Schließen"), Close, cancel: true);
            AccessibleColors();
        }
    }

    internal sealed class PluginPicker : Dlg
    {
        string _result;
        readonly ListBox _list;
        PluginPicker(Window owner) : base(owner, L.T("VST3-Plugin hinzufügen"), 670)
        {
            Hint(L.T("Ein installiertes Plugin wählen oder eine VST3-Datei beziehungsweise einen VST3-Paketordner öffnen. Es werden nur Dateinamen gesucht; Plugins werden erst nach der Auswahl geladen."));
            _list = Field(L.T("Installierte VST3-Pakete"), new ListBox { Height = 260 });
            foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) }.Where(x => !string.IsNullOrEmpty(x)))
            {
                var folder = Path.Combine(root, root.EndsWith("Local", StringComparison.OrdinalIgnoreCase) ? @"Programs\Common\VST3" : "VST3");
                if (!Directory.Exists(folder)) continue;
                try { foreach (var p in Directory.EnumerateFileSystemEntries(folder).Where(p => p.EndsWith(".vst3", StringComparison.OrdinalIgnoreCase)).Take(1000)) _list.Items.Add(p); } catch { }
            }
            var buttons = new WrapPanel(); Body.Children.Add(buttons);
            buttons.Children.Add(UiKit.Btn(L.T("VST3-Datei …"), null, null, () => { var paths = Win.Dialogs.OpenFiles(this, L.T("VST3-Datei wählen"), new[] { "VST3|*.vst3" }, false); if (paths?.Length > 0) { _result = paths[0]; DialogResult = true; } }));
            buttons.Children.Add(UiKit.Btn(L.T("VST3-Paketordner …"), null, null, () => { var folder = Win.Dialogs.PickFolder(this, L.T("Den Ordner mit der Endung .vst3 wählen")); if (folder != null) { _result = folder; DialogResult = true; } }));
            FootBtn(L.T("Abbrechen"), Close, cancel: true);
            FootBtn(L.T("Ausgewähltes Plugin laden"), () => { if (_list.SelectedItem is string path) { _result = path; DialogResult = true; } }, primary: true);
            AccessibleColors();
            Loaded += (_, __) => { if (_list.Items.Count > 0) _list.SelectedIndex = 0; _list.Focus(); };
        }
        internal static string Choose(Window owner) { var d = new PluginPicker(owner); return d.ShowDialog() == true ? d._result : null; }
    }
    internal sealed class PluginClassPicker : Dlg
    {
        JObject _result;
        PluginClassPicker(Window owner, JArray classes) : base(owner, L.T("Effekt aus Plugin-Paket wählen"), 520)
        {
            var list = Field(L.T("Effekt"), new ListBox { Height = 240, ItemsSource = classes.OfType<JObject>().ToArray(), DisplayMemberPath = "[name]", SelectedIndex = 0 });
            FootBtn(L.T("Abbrechen"), Close, cancel: true); FootBtn(L.T("Laden"), () => { _result = list.SelectedItem as JObject; if (_result != null) DialogResult = true; }, primary: true);
            AccessibleColors();
            Loaded += (_, __) => list.Focus();
        }
        internal static JObject Choose(Window owner, JArray classes) { var d = new PluginClassPicker(owner, classes); return d.ShowDialog() == true ? d._result : null; }
    }
}
