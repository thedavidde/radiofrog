using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Newtonsoft.Json.Linq;
using Radiofrog.Core;
using Radiofrog.Ui;
using Radiofrog.Win;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace Radiofrog
{
    public partial class MainWindow : FluentWindow
    {
        Engine _engine;
        /// <summary>Für die gemeinsame Bridge (Sprachausgabe-Einstellungen).</summary>
        public Engine Engine => _engine;
        internal double? EditorPreviewPosition(string path) => _engine?.Invoke<double?>(() => _engine.CapturePreviewPosition(path));
        AudioHost _audio;
        internal Win.Plugins.PluginRack Plugins { get; private set; }
        MidiHost _midi;
        Library _library;
        Bridge _bridge;
        public StationHistory History;
        DispatcherTimer _fast, _slow;
        bool _forceClose, _ready;
        /// <summary>Die Windows-Oberfläche (WPF).</summary>
        public NativeView Native { get; private set; }

        [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint param, out bool value, uint winIni);
        /// <summary>Läuft ein Screenreader? (NVDA, JAWS und die Windows-Sprachausgabe setzen SPI_GETSCREENREADER)</summary>
        public static bool ScreenReaderRunning()
        {
            try { return SystemParametersInfo(0x0046, 0, out var on, 0) && on; } catch { return false; }
        }

        public static string DataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Radiolist");

        public MainWindow()
        {
            InitializeComponent();
            StartEngine();

            Loaded += (_, __) => ApplyModeAccent();
            Loaded += (_, __) =>
            {
                ApplyThemePref(_engine.Settings.Theme);
                ApplicationThemeManager.Changed += (t, a) => PushTheme();
                SystemParameters.StaticPropertyChanged += (s, e) => { if (e.PropertyName == nameof(SystemParameters.HighContrast)) PushTheme(); };
                if (StartNative()) StartupTrace.Mark(global::Radiofrog.Core.L.T("Windows-Oberfläche bereit"));
                else ShowError(global::Radiofrog.Core.L.T("Die Windows-Oberfläche konnte nicht starten: ") + _nativeError);
            };
            Closing += (_, e) =>
            {
                if (_forceClose) return;
                bool live = _engine.Streams.Any(s => s.Running) || _engine.Recorder.Running || _engine.Players.Any(p => p.IsOnAir);
                if (live && System.Windows.MessageBox.Show(this,
                        global::Radiofrog.Core.L.T("Es läuft gerade etwas (Musik, Stream oder Aufnahme). Beim Beenden bricht alles ab. Trotzdem beenden?"),
                        "Radiofrog", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning, System.Windows.MessageBoxResult.No) != System.Windows.MessageBoxResult.Yes)
                {
                    e.Cancel = true; return;
                }
                Shutdown();
            };
        }

        /// <summary>Windows-Oberfläche starten. false = ging nicht (dann erscheint eine Fehlermeldung).</summary>
        bool StartNative()
        {
            try
            {
                PushTheme();
                var view = new NativeView(this, m =>
                {
                    if ((string)m["type"] == "ready") _ready = true;
                    try { _bridge.Handle(m, null); }
                    catch (Exception ex) { App.LogCrash(ex); _bridge.Post(new { type = "notice", kind = "error", text = ex.Message }); }
                });
                Native = view;
                _bridge.Native = j =>
                {
                    if (Dispatcher.CheckAccess()) view.Receive(j);
                    else Dispatcher.BeginInvoke((Action)(() => view.Receive(j)));
                };
                NativeHost.Content = view;
                ShowContent(NativeHost);
                return true;
            }
            catch (Exception ex)
            {
                App.LogCrash(ex);
                Native = null;
                if (_bridge != null) _bridge.Native = null;
                NativeHost.Content = null;
                _nativeError = ex.Message;
                return false;
            }
        }
        string _nativeError;

        public void ShowContent(FrameworkElement el)
        {
            Loading.Visibility = Visibility.Collapsed;
            el.Visibility = Visibility.Visible;
        }

        static readonly Color RadioGreen = Color.FromRgb(0x2D, 0x9B, 0x55);
        void ApplyModeAccent()
        {
            bool hc = _themeMode == "darkHc" || _themeMode == "lightHc";
            if (!hc)
            {
                try { ApplicationAccentColorManager.Apply(RadioGreen, ApplicationThemeManager.GetAppTheme(), false); } catch (Exception ex) { App.LogCrash(ex); }
                PushTheme();
            }
        }

        public void ShowError(string text)
        {
            Loading.Visibility = Visibility.Collapsed;
            ErrorPanel.Visibility = Visibility.Visible;
            ErrorText.Text = text;
        }

        void StartEngine()
        {
            // Stream-Passwörter nur verschlüsselt auf die Platte (DPAPI: nur dieses Windows-Konto kann sie lesen)
            Settings.ProtectSecret = s => Convert.ToBase64String(System.Security.Cryptography.ProtectedData.Protect(System.Text.Encoding.UTF8.GetBytes(s), null, System.Security.Cryptography.DataProtectionScope.CurrentUser));
            Settings.UnprotectSecret = s => System.Text.Encoding.UTF8.GetString(System.Security.Cryptography.ProtectedData.Unprotect(Convert.FromBase64String(s), null, System.Security.Cryptography.DataProtectionScope.CurrentUser));
            JsonFile.Problem += text => { App.LogCrash(new Exception(text)); _bridge?.Post(new { type = "notice", kind = "error", text }); };
            StartupProgress.Report(global::Radiofrog.Core.L.T("Einstellungen laden …"));
            var settings = Settings.Load();
            StartupProgress.Report(global::Radiofrog.Core.L.T("Windows-Audiokomponenten laden …"));
            MfDecoders.Startup();
            StartupProgress.Report(global::Radiofrog.Core.L.T("Audiogeräte abfragen …"));
            int rate = AudioHost.ChooseRate(settings);
            _engine = new Engine(rate, settings, new MfDecoders(), new MfEncoders());
            try { Plugins = new Win.Plugins.PluginRack(rate); _engine.Mixer.ProgramEffects = Plugins.Process; }
            catch (Exception ex) { App.LogCrash(ex); } // An unreadable effect profile must not prevent starting Radiofrog.
            StartupProgress.Report(Radiofrog.Core.L.T("Leere Playlist vorbereiten und Cartwall laden …"));
            _engine.Invoke(() => { _engine.LoadState(); return 0; });
            // Every launch starts with an empty playlist; automation is started explicitly.
            _audio = new AudioHost(_engine);
            StartupProgress.Report(global::Radiofrog.Core.L.T("Audioausgänge und Mikrofone verbinden …"));
            Updater.Cleanup();
            _audio.Start();
            StartupProgress.Report(global::Radiofrog.Core.L.T("MIDI-Gerät verbinden …"));
            _midi = new MidiHost(_engine);
            _midi.Connect();
            _library = new Library();
            _library.Updated += () => _bridge?.Post(new { type = "library.updated", count = _library.Count, status = _library.Status });
            _bridge = new Bridge(new WinBridgeHost(this), _engine, new WinAudioInfo(_audio), new WinMidiInfo(_midi), _library, new WinUpdater());
            _bridge.StartRemote(path =>
            {
                using (var st = typeof(MainWindow).Assembly.GetManifestResourceStream("web/" + path))
                {
                    if (st == null) return null;
                    using (var ms = new System.IO.MemoryStream()) { st.CopyTo(ms); return ms.ToArray(); }
                }
            });
            System.Threading.Tasks.Task.Run(() => {
                StartupTrace.Mark(global::Radiofrog.Core.L.T("Bibliotheksindex im Hintergrund laden"));
                _library.LoadIndex();
                _bridge.Post(new { type = "library.updated", count = _library.Count, status = _library.Status });
                if (settings.LibraryFolders.Count > 0) _library.Rescan(settings.LibraryFolders);
                StartupTrace.Mark("Bibliotheksindex geladen");
            });
            StartupProgress.Report(global::Radiofrog.Core.L.T("Oberfläche vorbereiten …"));
            History = new StationHistory(_engine);
            _ = History.Refresh();
            _engine.Notice += (kind, text) => _bridge.Post(new { type = "notice", kind, text });
            _midi.Activity += (s, d1, d2) => _bridge.Post(new { type = "midi.activity", desc = MidiRouter.Describe(s, d1, d2) });

            // Oberfläche: 20× pro Sekunde Positionen/Pegel, 1× pro Sekunde Geräte prüfen, alle 30 s sichern
            _fast = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(50) };
            _fast.Tick += (_, __) => { if (_ready) { try { _bridge.Tick(); } catch (Exception ex) { App.LogCrash(ex); } } };
            _fast.Start();
            int slowCount = 0;
            _slow = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _slow.Tick += (_, __) =>
            {
                _midi.UpdateLeds();
                if (Plugins != null) foreach (var message in Plugins.TakeNotices()) _bridge.Post(new { type = "notice", kind = "warn", text = message });
                _ = History.Refresh();
                _engine.Post(() => _engine.UpdateRotationWarnings());
                if (++slowCount % 3 == 0) _midi.Poll();
                if (_audio.DevicesChanged)
                {
                    _audio.DevicesChanged = false;
                    if (_audio.Reconcile()) _bridge.Post(new { type = "notice", kind = "info", text = global::Radiofrog.Core.L.T("Audiogerät wieder verbunden.") });
                }
                if (slowCount % 30 == 0) { _engine.Post(_engine.SaveState); SaveSettings(); }
            };
            _slow.Start();
            // LEDs flüssiger als 1 s
            var leds = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            leds.Tick += (_, __) => _midi.UpdateLeds();
            leds.Start();
        }

        public void SaveSettings()
        {
            try { lock (_engine.Sync) _engine.Settings.Save(); }
            catch (Exception ex)
            {
                // nicht mehr still verschlucken: melden + protokollieren
                App.LogCrash(ex);
                _bridge?.Post(new { type = "notice", kind = "error", text = global::Radiofrog.Core.L.T("Einstellungen konnten nicht gespeichert werden: ") + ex.Message + " (Details: %LOCALAPPDATA%\\Radiolist\\fehler.log)" });
            }
        }

        void Shutdown()
        {
            _fast?.Stop(); _slow?.Stop();
            History?.Dispose();
            try { _engine.Invoke(() => { _engine.SaveState(); return 0; }); } catch { }
            SaveSettings();
            _midi?.Dispose();
            _audio?.Dispose();
            Plugins?.Dispose();
            _engine?.Dispose();
        }

        public void ForceClose() { _forceClose = true; Shutdown(); Close(); }

        /// <summary>Ordner → enthaltene Audiodateien (sortiert); M3U-Listen bleiben als Datei (die Oberfläche lädt sie).</summary>
        public static List<string> ExpandFiles(IEnumerable<string> paths)
        {
            var res = new List<string>();
            foreach (var p in paths ?? Enumerable.Empty<string>())
            {
                if (Directory.Exists(p))
                {
                    try { res.AddRange(Directory.EnumerateFiles(p, "*.*", SearchOption.AllDirectories).Where(TrackInfo.IsAudioFile).OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase)); } catch { }
                }
                else if (TrackInfo.IsAudioFile(p) || p.EndsWith(".m3u", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase)) res.Add(p);
            }
            return res;
        }

        /// <summary>Nachrichten gehen an die Windows-Oberfläche; der JSON-Weg wird nicht mehr gebraucht.</summary>
        public void PostJson(string json) { }

        // ── Farbschema ─────────────────────────────────────────
        string _themeMode;
        public void ApplyThemePref(string mode)
        {
            mode = mode == "light" || mode == "dark" || mode == "darkHc" || mode == "lightHc" ? mode : "system";
            if (mode == _themeMode) return;
            _themeMode = mode;
            bool strong = mode == "darkHc" || mode == "lightHc";
            try
            {
                if (mode != "system")
                {
                    try { SystemThemeWatcher.UnWatch(this); } catch { }
                    bool dark = mode == "dark" || mode == "darkHc";
                    ApplicationThemeManager.Apply(dark ? ApplicationTheme.Dark : ApplicationTheme.Light, strong ? WindowBackdropType.None : WindowBackdropType.Mica, true);
                    WindowBackdropType = strong ? WindowBackdropType.None : WindowBackdropType.Mica;
                }
                else
                {
                    ApplicationThemeManager.ApplySystemTheme(true);
                    SystemThemeWatcher.Watch(this, WindowBackdropType.Mica, true);
                    WindowBackdropType = WindowBackdropType.Mica;
                }
            }
            catch { }
            ApplyStrongResources(strong, mode == "darkHc");
            PushTheme();
        }

        // Fenster- und Textfarben von Wpf-UI für den hohen Kontrast überschreiben (liegen oben in den Anwendungsressourcen, die Theme-Wörterbücher bleiben unberührt)
        static readonly string[] StrongKeys = { "ApplicationBackgroundBrush", "TextFillColorPrimaryBrush", "TextFillColorSecondaryBrush", "TextFillColorTertiaryBrush", "TextFillColorDisabledBrush", "CardBackgroundFillColorDefaultBrush", "CardStrokeColorDefaultBrush" };
        void ApplyStrongResources(bool strong, bool dark)
        {
            var r = Application.Current.Resources;
            foreach (var k in StrongKeys) r.Remove(k);
            if (!strong) return;
            SolidColorBrush B(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }
            r["ApplicationBackgroundBrush"] = B(dark ? "#000000" : "#ffffff");
            r["TextFillColorPrimaryBrush"] = B(dark ? "#ffffff" : "#000000");
            r["TextFillColorSecondaryBrush"] = B(dark ? "#f2f2f2" : "#141414");
            r["TextFillColorTertiaryBrush"] = B(dark ? "#e6e6e6" : "#1f1f1f");
            r["TextFillColorDisabledBrush"] = B(dark ? "#bdbdbd" : "#4a4a4a");
            r["CardBackgroundFillColorDefaultBrush"] = B(dark ? "#0a0a0a" : "#ffffff");
            r["CardStrokeColorDefaultBrush"] = B(dark ? "#ffffff" : "#000000");
        }

        void PushTheme()
        {
            Color Col(string key) => (TryFindResource(key) as SolidColorBrush)?.Color ?? (TryFindResource(key) is Color c ? c : Colors.DodgerBlue);
            bool dark;
            try { dark = ApplicationThemeManager.GetAppTheme() != ApplicationTheme.Light; } catch { dark = true; }
            if (_themeMode == "darkHc") dark = true; else if (_themeMode == "lightHc") dark = false;
            try { Palette.Apply(dark, Col("AccentFillColorDefaultBrush"), Col("TextOnAccentFillColorPrimaryBrush"), _themeMode == "darkHc" || _themeMode == "lightHc"); } catch (Exception ex) { App.LogCrash(ex); }
            ApplyIcon(dark);
            Native?.InvalidateAll();
        }

        static System.Windows.Media.ImageSource _iconCache(string name)
        {
            var b = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/" + name));
            b.Freeze(); return b;
        }

        /// <summary>Dunkles Symbol im dunklen, helles Symbol im hellen Design (Titelleiste und Taskleiste des Fensters).</summary>
        void ApplyIcon(bool dark)
        {
            try
            {
                TitleIcon.Source = _iconCache(dark ? "icon-64.png" : "icon-light-64.png");
                Icon = _iconCache(dark ? "icon-256.png" : "icon-light-256.png");
            }
            catch (Exception ex) { App.LogCrash(ex); }
        }

        // ── Hilfen ──────────────────────────────────────────────
        public static void OpenExternal(string url)
        {
            if (string.IsNullOrEmpty(url) || !(url.StartsWith("https://") || url.StartsWith("http://") || url.StartsWith("mailto:"))) return;
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }

    }
}
