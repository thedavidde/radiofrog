using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Radiofrog.Core;

namespace Radiofrog.Win
{
    /// <summary>Windows-Seite der gemeinsamen Bridge: WPF-Fenster, Datei-Dialoge, Explorer, Sprachausgabe.</summary>
    public sealed class WinBridgeHost : IBridgeHost
    {
        readonly MainWindow _w;
        public WinBridgeHost(MainWindow w) { _w = w; }
        public void PostJson(string json) => _w.PostJson(json);
        public void SaveSettings() => _w.SaveSettings();
        public void ApplyThemePref(string mode) => _w.ApplyThemePref(mode);
        public void Close() => _w.Close();
        public void ForceClose() => _w.Dispatcher.Invoke(_w.ForceClose);
        public string[] OpenFiles(string title, string[] filters, bool multi) => Dialogs.OpenFiles(_w, title, filters, multi);
        public string SaveFile(string title, string filter, string name) => Dialogs.SaveFile(_w, title, filter, name);
        public string PickFolder(string title) => Dialogs.PickFolder(_w, title);
        public void OpenFolder(string path) { try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true }); } catch { } }
        public void OpenUrl(string url) => MainWindow.OpenExternal(url);
        public void SayStatus(string text, bool urgent) =>
            _w.Dispatcher.BeginInvoke((Action)(() =>
            {
                var s = _w.Engine?.Settings;
                var speech = new Radiofrog.Ui.Speech(_w, null) { Via = s?.SpeechVia, OutputMode = s?.StatusOutputMode };
                speech.Say(text, urgent);
            }));
        public List<string> ExpandFiles(IEnumerable<string> paths) => MainWindow.ExpandFiles(paths);
        public IDecoderFactory Decoders { get; } = new MfDecoders();
    }

    public sealed class WinAudioInfo : IAudioHostInfo
    {
        readonly AudioHost _a;
        public WinAudioInfo(AudioHost a) { _a = a; }
        public string OutputStatus => _a.OutputStatus;
        public string CueStatus => _a.CueStatus;
        public string MonitorStatus => _a.MonitorStatus;
        public bool UsingClock => _a.UsingClock;
        public void Start() => _a.Start();
        public object Outputs() => _a.Outputs();
        public object Captures() => _a.Captures();
    }

    public sealed class WinMidiInfo : IMidiHostInfo
    {
        readonly MidiHost _m;
        public WinMidiInfo(MidiHost m) { _m = m; }
        public bool Connected => _m.Connected;
        public string Status => _m.Status;
        public void Connect() => _m.Connect();
        public Action<int, int, int> Learn { get => _m.Learn; set => _m.Learn = value; }
        public List<string> InputDevices() => MidiHost.InputDevices();
        public List<string> OutputDevices() => MidiHost.OutputDevices();
    }

    public sealed class WinUpdater : IUpdaterHost
    {
        public Task<object> CheckAsync() => Core.GitHubUpdate.CheckAsync(Updater.FileName);
        public Task<string> InstallAsync(Action<long, long> progress) => Updater.InstallAsync(progress);
    }
}
