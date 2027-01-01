using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Interop;
using Radiofrog.Core;

namespace Radiofrog.Ui
{
    /// <summary>
    /// Ansagen für Screenreader, ohne den Fokus zu verschieben.
    /// Reihenfolge bei „auto“: NVDA direkt (nvdaControllerClient), JAWS direkt (FreedomSci.JawsApi),
    /// sonst Windows-UIA-Benachrichtigung (Sprachausgabe/Narrator, auch NVDA/JAWS), notfalls Live-Region.
    /// </summary>
    public sealed class Speech
    {
        readonly Window _w;
        readonly TextBlock _live;
        public string Via = "auto";
        static string _mode="both";
        public string OutputMode { get => _mode; set { _mode=value=="speech"||value=="braille"?value:"both";if(_live!=null)AutomationProperties.SetLiveSetting(_live,_mode=="braille"?AutomationLiveSetting.Off:AutomationLiveSetting.Polite); } }
        public bool BrailleTest(string text) { bool ok=Nvda.Running()&&Nvda.Braille(text); LastChannel=ok?"NVDA-Braille":global::Radiofrog.Core.L.T("NVDA-Braille nicht erreichbar"); return ok; }

        public Speech(Window w, TextBlock liveRegion) { _w = w; _live = liveRegion; }

        /// <summary>Was zuletzt benutzt wurde (für die Systemsteuerung).</summary>
        public string LastChannel { get; private set; } = "";

        public void Say(string text, bool urgent = false)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            // Prüfhilfe: RADIOFROG_SPEECHLOG=<Datei> schreibt jede Ansage mit (für Tests ohne Screenreader)
            var log = Environment.GetEnvironmentVariable("RADIOFROG_SPEECHLOG");
            if (!string.IsNullOrEmpty(log)) { try { File.AppendAllText(log, DateTime.Now.ToString("HH:mm:ss ") + (urgent ? "! " : "") + text + Environment.NewLine); } catch { } }
            try
            {
                bool braille=StatusOutput.Braille(OutputMode)&&Nvda.Running()&&Nvda.Braille(text);
                if(!StatusOutput.Speech(OutputMode)) {
                    if(_live!=null)_live.Text=text;
                    LastChannel=braille?"NVDA-Braille":global::Radiofrog.Core.L.T("NVDA-Braille nicht erreichbar; Status bleibt als Text verfügbar");
                    return;
                }
                var via = Via ?? "auto";
                if ((via == "auto" || via == "nvda") && Nvda.Running())
                {
                    if (urgent) Nvda.Cancel();
                    if (Nvda.Speak(text)) { LastChannel = braille?"NVDA + Braille":"NVDA"; return; }
                }
                if ((via == "auto" || via == "jaws") && Jaws.Speak(text, urgent)) { LastChannel = "JAWS"; return; }
                if (Uia(text, urgent)) { LastChannel = "Windows (UIA)"; return; }
                Live(text);
                LastChannel = global::Radiofrog.Core.L.T("Live-Region");
            }
            catch (Exception ex) { App.LogCrash(ex); }
        }

        public static void Status(TextBlock field,string text)
        {
            if(field.Text==text)return;
            field.Text=text;
            if(!StatusOutput.Speech(_mode))return;
            var peer=UIElementAutomationPeer.FromElement(field)??UIElementAutomationPeer.CreatePeerForElement(field);
            peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }

        // ── Windows-UIA-Benachrichtigung (Windows 10 1709+) ──
        enum NotificationKind { ItemAdded, ItemRemoved, ActionCompleted, ActionAborted, Other }
        enum NotificationProcessing { ImportantAll, ImportantMostRecent, All, MostRecent, CurrentThenMostRecent }

        [DllImport("UIAutomationCore.dll", CharSet = CharSet.Unicode)]
        static extern int UiaRaiseNotificationEvent(IRawElementProviderSimple provider, NotificationKind kind, NotificationProcessing processing,
            [MarshalAs(UnmanagedType.BStr)] string displayString, [MarshalAs(UnmanagedType.BStr)] string activityId);

        [DllImport("UIAutomationCore.dll")]
        static extern bool UiaClientsAreListening();

        bool _uiaBroken;
        bool Uia(string text, bool urgent)
        {
            if (_uiaBroken) return false;
            try
            {
                var hwnd = new WindowInteropHelper(_w).Handle;
                if (hwnd == IntPtr.Zero) return false;
                if (!UiaClientsAreListening()) return true; // niemand hört zu – nichts zu tun
                var provider = AutomationInteropProvider.HostProviderFromHandle(hwnd);
                int hr = UiaRaiseNotificationEvent(provider, NotificationKind.Other,
                    urgent ? NotificationProcessing.ImportantMostRecent : NotificationProcessing.All, text, "Radiofrog");
                return hr >= 0;
            }
            catch (Exception) { _uiaBroken = true; return false; } // älteres Windows: Live-Region
        }

        void Live(string text)
        {
            if (_live == null) return;
            _live.Text = text;
            var peer = UIElementAutomationPeer.FromElement(_live) ?? UIElementAutomationPeer.CreatePeerForElement(_live);
            peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }

        // ── NVDA ──
        static class Nvda
        {
            delegate int SpeakFn([MarshalAs(UnmanagedType.LPWStr)] string text);
            delegate int VoidFn();
            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibrary(string path);
            [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr mod, string name);

            static bool _tried;
            static SpeakFn _speak, _braille;
            static VoidFn _test, _cancel;
            static DateTime _checked;
            static bool _running;

            static void Load()
            {
                if (_tried) return;
                _tried = true;
                try
                {
                    var arch = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64";
                    var dir = Path.Combine(MainWindow.DataDir, "runtime", arch);
                    Directory.CreateDirectory(dir);
                    var target = Path.Combine(dir, "nvdaControllerClient.dll");
                    using (var src = Assembly.GetExecutingAssembly().GetManifestResourceStream("native." + arch + ".nvdaControllerClient.dll"))
                    {
                        if (src == null) return;
                        var bytes = new byte[src.Length];
                        int read = 0; while (read < bytes.Length) { int n = src.Read(bytes, read, bytes.Length - read); if (n <= 0) break; read += n; }
                        if (!File.Exists(target) || new FileInfo(target).Length != bytes.Length) File.WriteAllBytes(target, bytes);
                    }
                    var mod = LoadLibrary(target);
                    if (mod == IntPtr.Zero) return;
                    IntPtr p;
                    if ((p = GetProcAddress(mod, "nvdaController_brailleMessage")) != IntPtr.Zero) _braille = Marshal.GetDelegateForFunctionPointer<SpeakFn>(p);
                    if ((p = GetProcAddress(mod, "nvdaController_speakText")) != IntPtr.Zero) _speak = Marshal.GetDelegateForFunctionPointer<SpeakFn>(p);
                    if ((p = GetProcAddress(mod, "nvdaController_testIfRunning")) != IntPtr.Zero) _test = Marshal.GetDelegateForFunctionPointer<VoidFn>(p);
                    if ((p = GetProcAddress(mod, "nvdaController_cancelSpeech")) != IntPtr.Zero) _cancel = Marshal.GetDelegateForFunctionPointer<VoidFn>(p);
                }
                catch (Exception ex) { App.LogCrash(ex); }
            }

            public static bool Running()
            {
                // nicht bei jeder Ansage nachfragen – höchstens alle 5 s
                if ((DateTime.UtcNow - _checked).TotalSeconds < 5) return _running;
                _checked = DateTime.UtcNow;
                Load();
                try { _running = _test != null && _test() == 0; } catch { _running = false; }
                return _running;
            }

            public static bool Braille(string text) { try { return _braille != null && _braille(text) == 0; } catch { return false; } }
            public static bool Speak(string text) { try { return _speak != null && _speak(text) == 0; } catch { return false; } }
            public static void Cancel() { try { _cancel?.Invoke(); } catch { } }
        }

        // ── JAWS ──
        static class Jaws
        {
            static object _api;
            static DateTime _checked;
            static bool _running;

            public static bool Speak(string text, bool flush)
            {
                if ((DateTime.UtcNow - _checked).TotalSeconds >= 5)
                {
                    _checked = DateTime.UtcNow;
                    try { _running = Process.GetProcessesByName("jfw").Length > 0; } catch { _running = false; }
                    if (!_running) _api = null;
                }
                if (!_running) return false;
                try
                {
                    if (_api == null)
                    {
                        var t = Type.GetTypeFromProgID("FreedomSci.JawsApi");
                        if (t == null) return false;
                        _api = Activator.CreateInstance(t);
                    }
                    var r = _api.GetType().InvokeMember("SayString", BindingFlags.InvokeMethod, null, _api, new object[] { text, flush });
                    return !(r is bool b) || b;
                }
                catch { _api = null; return false; }
            }
        }
    }
}
