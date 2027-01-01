using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Radiofrog.Core;

namespace Radiofrog.Win.Plugins
{
    // The vendor editor lives in the disposable worker too. The main application always retains
    // a separate, native keyboard/screenreader parameter editor.
    internal sealed class PluginEditor : Window
    {
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int ResizeFn(IntPtr s, IntPtr view, IntPtr rect);
        IntPtr _view;
        readonly VstObject _frame;
        readonly EditorHost _host;
        bool _attached;
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
        internal PluginEditor(Vst3Plugin plugin, IntPtr owner)
        {
            Title = plugin.Name + " — " + L.T("Plugin-Oberfläche"); SizeToContent = SizeToContent.WidthAndHeight; ResizeMode = ResizeMode.NoResize;
            if (owner != IntPtr.Zero && IsWindow(owner)) new WindowInteropHelper(this).Owner = owner;
            _view = plugin.CreateView();
            if (_view == IntPtr.Zero) throw new InvalidOperationException(L.T("Dieses Plugin bietet keine eigene Oberfläche an."));
            var platform = Marshal.StringToHGlobalAnsi("HWND");
            try { VstAbi.Check(VstAbi.Fn<VstAbi.PtrFn>(_view, 3)(_view, platform), "VST3 editor platform"); }
            catch { VstAbi.Release(ref _view); throw; }
            finally { Marshal.FreeHGlobal(platform); }
            _frame = new VstObject(new Guid("367FAF01-AFA9-4693-8D4D-A2A0ED0882A3"), new ResizeFn((s, view, rect) => {
                try { if (view != _view) return VstAbi.Invalid; Resize(rect); return 0; } catch { return VstAbi.Invalid; }
            }));
            _host = new EditorHost(this);
            var panel = new DockPanel();
            var close = new Button { Content = L.T("Schließen"), Margin = new Thickness(10), Padding = new Thickness(16, 7, 16, 7), IsCancel = true };
            close.Click += (_, __) => Close(); DockPanel.SetDock(close, Dock.Bottom); panel.Children.Add(close); panel.Children.Add(_host); Content = panel;
            var size = Marshal.AllocHGlobal(16);
            try { VstAbi.Check(VstAbi.Fn<VstAbi.PtrFn>(_view, 9)(_view, size), "VST3 editor size"); Resize(size, false); }
            catch { _frame.Dispose(); VstAbi.Release(ref _view); throw; }
            finally { Marshal.FreeHGlobal(size); }
            Closed += (_, __) => {
                if (_view != IntPtr.Zero) { if (_attached) VstAbi.Fn<VstAbi.ResultFn>(_view, 5)(_view); VstAbi.Fn<VstAbi.PtrFn>(_view, 12)(_view, IntPtr.Zero); VstAbi.Release(ref _view); }
                _frame.Dispose();
                if (owner != IntPtr.Zero && IsWindow(owner)) SetForegroundWindow(owner);
            };
            PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
        }
        void Resize(IntPtr rect, bool notify = true)
        {
            int width = Marshal.ReadInt32(rect, 8) - Marshal.ReadInt32(rect), height = Marshal.ReadInt32(rect, 12) - Marshal.ReadInt32(rect, 4);
            if (width < 32 || width > 4096 || height < 32 || height > 4096) throw new InvalidOperationException("VST3 invalid editor size");
            var transform = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
            var size = transform.Transform(new Point(width, height)); _host.Width = size.X; _host.Height = size.Y;
            if (notify) VstAbi.Check(VstAbi.Fn<VstAbi.PtrFn>(_view, 10)(_view, rect), "VST3 editor resize");
        }
        sealed class EditorHost : HwndHost
        {
            readonly PluginEditor _owner;
            [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(int ex, string cls, string name, int style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
            [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr hwnd);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int AttachFn(IntPtr s, IntPtr hwnd, [MarshalAs(UnmanagedType.LPStr)] string type);
            internal EditorHost(PluginEditor owner) { _owner = owner; }
            protected override HandleRef BuildWindowCore(HandleRef parent)
            {
                var hwnd = CreateWindowEx(0, "STATIC", "Radiofrog VST3", 0x50000000, 0, 0, (int)Width, (int)Height, parent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                if (hwnd == IntPtr.Zero) throw new InvalidOperationException("VST3 editor window creation failed");
                try
                {
                    VstAbi.Check(VstAbi.Fn<VstAbi.PtrFn>(_owner._view, 12)(_owner._view, _owner._frame.Pointer), "VST3 set editor frame");
                    VstAbi.Check(VstAbi.Fn<AttachFn>(_owner._view, 4)(_owner._view, hwnd, "HWND"), "VST3 attach editor"); _owner._attached = true;
                    return new HandleRef(this, hwnd);
                }
                catch { DestroyWindow(hwnd); throw; }
            }
            protected override void DestroyWindowCore(HandleRef hwnd) { if (_owner._attached && _owner._view != IntPtr.Zero) { VstAbi.Fn<VstAbi.ResultFn>(_owner._view, 5)(_owner._view); _owner._attached = false; } DestroyWindow(hwnd.Handle); }
        }
    }
}
