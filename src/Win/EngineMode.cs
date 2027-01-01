using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Radiofrog.Core;

namespace Radiofrog.Win
{
    /// <summary>
    /// Engine ohne Fenster („Radiofrog.exe --engine“): dieselbe Engine und dieselbe Bridge wie in der WPF-Oberfläche,
    /// aber die Nachrichten laufen als JSON-Zeilen über stdin/stdout. Die Rust-Oberfläche (Vorschau) startet dieses Programm.
    /// </summary>
    public static class EngineMode
    {
        static readonly object OutLock = new object();
        static readonly JsonSerializerSettings Js = new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore, Formatting = Formatting.None };
        static StreamWriter _out;
        public static void EmitRaw(string json) { lock (OutLock) { if (_out == null) { _out = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" }; } _out.WriteLine(json); } }
        public static void Emit(object msg) => EmitRaw(msg is JObject j ? j.ToString(Formatting.None) : JsonConvert.SerializeObject(msg, Js));

        public static int Run()
        {
            Core.L.Bootstrap();
            Settings.ProtectSecret = s => Convert.ToBase64String(System.Security.Cryptography.ProtectedData.Protect(Encoding.UTF8.GetBytes(s), null, System.Security.Cryptography.DataProtectionScope.CurrentUser));
            Settings.UnprotectSecret = s => Encoding.UTF8.GetString(System.Security.Cryptography.ProtectedData.Unprotect(Convert.FromBase64String(s), null, System.Security.Cryptography.DataProtectionScope.CurrentUser));
            Bridge bridge = null;
            JsonFile.Problem += text => bridge?.Post(new { type = "notice", kind = "error", text });
            Emit(new { type = "started" });
            var settings = Settings.Load();
            MfDecoders.Startup();
            int rate = AudioHost.ChooseRate(settings);
            var engine = new Engine(rate, settings, new MfDecoders(), new MfEncoders());
            engine.Invoke(() => { engine.LoadState(); return 0; });
            var audio = new AudioHost(engine);
            audio.Start();
            var midi = new MidiHost(engine);
            midi.Connect();
            var lib = new Library();
            lib.Updated += () => bridge?.Post(new { type = "library.updated", count = lib.Count, status = lib.Status });
            bridge = new Bridge(new Host(engine), engine, new WinAudioInfo(audio), new WinMidiInfo(midi), lib, new WinUpdater());
            engine.Notice += (kind, text) => bridge.Post(new { type = "notice", kind, text });
            midi.Activity += (s, d1, d2) => bridge.Post(new { type = "midi.activity", desc = MidiRouter.Describe(s, d1, d2) });
            System.Threading.Tasks.Task.Run(() =>
            {
                lib.LoadIndex();
                bridge.Post(new { type = "library.updated", count = lib.Count, status = lib.Status });
                if (settings.LibraryFolders.Count > 0) lib.Rescan(settings.LibraryFolders);
            });
            var history = new StationHistory(engine);
            _ = history.Refresh();

            bool ready = false;
            var cancel = new CancellationTokenSource();
            var ticker = new Thread(() =>
            {
                int n = 0;
                while (!cancel.IsCancellationRequested)
                {
                    try
                    {
                        if (ready) bridge.Tick();
                        n++;
                        if (n % 20 == 0) { midi.UpdateLeds(); _ = history.Refresh(); engine.Post(() => engine.UpdateRotationWarnings()); }
                        if (n % 60 == 0) midi.Poll();
                        if (n % 1200 == 0) { engine.Post(engine.SaveState); try { lock (engine.Sync) engine.Settings.Save(); } catch { } }
                        if (audio.DevicesChanged) { audio.DevicesChanged = false; if (audio.Reconcile()) bridge.Post(new { type = "notice", kind = "info", text = Core.L.T("Audiogerät wieder verbunden.") }); }
                    }
                    catch (Exception ex) { Emit(new { type = "notice", kind = "error", text = ex.Message }); }
                    Thread.Sleep(50);
                }
            }) { IsBackground = true, Name = "Radiofrog-Takt" };
            ticker.Start();

            string line;
            var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
            while ((line = input.ReadLine()) != null)
            {
                try
                {
                    var m = JObject.Parse(line);
                    var type = (string)m["type"];
                    if (type == "quit") break;
                    if (type == "ready") { ready = true; Emit(new { type = "ember.midiactions", list = MidiActions.All.Select(a => new { display = a.Display, command = a.Command, level = a.Level }).ToList() }); }
                    bridge.Handle(m, null);
                }
                catch (Exception ex) { Emit(new { type = "notice", kind = "error", text = ex.Message }); }
            }
            cancel.Cancel();
            try { engine.Post(engine.SaveState); lock (engine.Sync) engine.Settings.Save(); } catch { }
            Thread.Sleep(300);
            return 0;
        }

        sealed class Host : IBridgeHost
        {
            readonly Engine _e;
            public Host(Engine e) { _e = e; }
            public void PostJson(string json) => EmitRaw(json);
            public void SaveSettings() { try { lock (_e.Sync) _e.Settings.Save(); } catch (Exception ex) { Emit(new { type = "notice", kind = "error", text = ex.Message }); } }
            public void ApplyThemePref(string mode) => Emit(new { type = "theme", mode });
            public void Close() => Emit(new { type = "app.quit" });
            public void ForceClose() => Emit(new { type = "app.restart" });
            // Die Rust-Oberfläche wählt Dateien selbst und schickt die Pfade mit.
            public string[] OpenFiles(string title, string[] filters, bool multi) => null;
            public string SaveFile(string title, string filter, string name) => null;
            public string PickFolder(string title) => null;
            public void OpenFolder(string path) { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true }); } catch { } }
            public void OpenUrl(string url) { if (url != null && (url.StartsWith("https://") || url.StartsWith("http://"))) { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); } catch { } } }
            public void SayStatus(string text, bool urgent) => Emit(new { type = "say", text, urgent });
            public List<string> ExpandFiles(IEnumerable<string> paths) => MainWindow.ExpandFiles(paths);
            public IDecoderFactory Decoders { get; } = new MfDecoders();
        }

    }
}
