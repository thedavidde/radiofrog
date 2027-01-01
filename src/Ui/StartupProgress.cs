using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Radiofrog.Ui
{
    /// <summary>Startbild: rahmenlos, runde Ecken, Acrylic (Windows 11 22H2+), sonst deckend. Bei hohem Kontrast Systemfarben.</summary>
    public sealed class StartupProgress : Window
    {
        const int Stages = 8; // Anzahl der Report-Aufrufe beim Start
        const double BarWidth = 456;
        static StartupProgress Current;
        readonly TextBlock _stage = new TextBlock { Text = global::Radiofrog.Core.L.T("Programm wird vorbereitet …"), TextWrapping = TextWrapping.Wrap, FontSize = 13.5, MinHeight = 38 };
        readonly Border _fill = new Border { Width = 18, Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left };
        readonly Grid _root = new Grid();
        readonly bool _contrast = SystemParameters.HighContrast;
        int _step;

        public StartupProgress()
        {
            Current = this;
            Title = global::Radiofrog.Core.L.T("Radiofrog startet");
            Width = 520; Height = 250; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterScreen;
            WindowStyle = WindowStyle.None; UseLayoutRounding = true;
            FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI");
            WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0, GlassFrameThickness = new Thickness(-1), ResizeBorderThickness = new Thickness(0), UseAeroCaptionButtons = false });
            Background = Brushes.Transparent;

            Brush ink = _contrast ? SystemColors.WindowTextBrush : Solid("#F2FFF8");
            Brush dim = _contrast ? SystemColors.WindowTextBrush : Solid("#B7D6C7");
            Brush mint = _contrast ? SystemColors.HighlightBrush : new LinearGradientBrush(Rgb("#34E89E"), Rgb("#8CF26B"), 0);
            Foreground = ink;
            _root.Background = _contrast ? SystemColors.WindowBrush : Tint(0xFF);

            if (!_contrast)
                _root.Children.Add(new Border { IsHitTestVisible = false, Background = new RadialGradientBrush(Rgba(0x55, "#34E89E"), Rgba(0, "#34E89E")) { Center = new Point(0.08, 0), GradientOrigin = new Point(0.08, 0), RadiusX = 0.75, RadiusY = 1.0 } });

            var body = new StackPanel { Margin = new Thickness(32, 30, 32, 24) };
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            var icon = new Image { Source = new BitmapImage(new Uri("pack://application:,,,/Assets/icon-256.png")), Width = 84, Height = 84, Margin = new Thickness(0, 0, 20, 0) };
            RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
            if (!_contrast) icon.Effect = new DropShadowEffect { Color = Rgb("#34E89E"), BlurRadius = 28, ShadowDepth = 0, Opacity = 0.45 };
            head.Children.Add(icon);
            var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var word = new TextBlock { FontSize = 40, FontWeight = FontWeights.Bold };
            word.Inlines.Add(new System.Windows.Documents.Run("Radio"));
            word.Inlines.Add(new System.Windows.Documents.Run("frog") { Foreground = mint });
            AutomationProperties.SetName(word, Core.ReleaseInfo.DisplayName);
            names.Children.Add(word);
            names.Children.Add(new TextBlock { Text = "Dein Radio. Dein Ablauf.", FontSize = 14, Foreground = dim });
            head.Children.Add(names);
            body.Children.Add(head);

            _stage.Foreground = ink; _stage.Margin = new Thickness(0, 30, 0, 8);
            body.Children.Add(_stage);
            var track = new Grid { Width = BarWidth, HorizontalAlignment = HorizontalAlignment.Left };
            track.Children.Add(new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = _contrast ? SystemColors.GrayTextBrush : Solid("#26FFFFFF") });
            _fill.Background = mint;
            track.Children.Add(_fill);
            body.Children.Add(track);
            var version = typeof(StartupProgress).Assembly.GetName().Version.ToString(3);
            body.Children.Add(new TextBlock { Text = "Version " + version, FontSize = 11.5, Foreground = dim, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) });
            _root.Children.Add(body);
            Content = _root;

            AutomationProperties.SetName(_stage, global::Radiofrog.Core.L.T("Startfortschritt"));
            AutomationProperties.SetLiveSetting(_stage, AutomationLiveSetting.Polite);
            MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
            SourceInitialized += (_, __) => ApplyBackdrop();
            Closed += (_, __) => { if (Current == this) Current = null; };
        }

        void ApplyBackdrop()
        {
            if (_contrast) return;
            try
            {
                var handle = new WindowInteropHelper(this).Handle;
                int round = 2, dark = 1, acrylic = 3;
                DwmSetWindowAttribute(handle, 33, ref round, sizeof(int));  // runde Ecken
                DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));   // dunkles Material
                // Systemhintergrund gibt es erst ab Windows 11 22H2; sonst bleibt die Fläche deckend.
                if (DwmSetWindowAttribute(handle, 38, ref acrylic, sizeof(int)) != 0) return;
                HwndSource.FromHwnd(handle).CompositionTarget.BackgroundColor = Colors.Transparent;
                _root.Background = Tint(0xB8);
            }
            catch (Exception ex) { App.LogCrash(ex); } // Das Startbild darf den Start nie verhindern.
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        static Color Rgb(string hex) => (Color)ColorConverter.ConvertFromString(hex);
        static Color Rgba(byte alpha, string hex) { var c = Rgb(hex); c.A = alpha; return c; }
        static Brush Solid(string hex) => new SolidColorBrush(Rgb(hex));
        static Brush Tint(byte alpha) => new LinearGradientBrush(Rgba(alpha, "#0F2C20"), Rgba(alpha, "#07130E"), 60);

        public static void Report(string stage)
        {
            StartupTrace.Mark(stage);
            var current = Current;
            if (current == null) return;
            current._step = Math.Min(Stages, current._step + 1);
            current._fill.Width = BarWidth * current._step / Stages;
            Speech.Status(current._stage, stage);
            // Display progress before the next synchronous Windows driver operation.
            current.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Render);
        }
    }
}
