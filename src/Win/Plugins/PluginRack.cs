using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Radiofrog.Core;

namespace Radiofrog.Win.Plugins
{
    internal sealed class PluginConfig
    {
        public string Id = Guid.NewGuid().ToString("N"), Path, ClassId, Name;
        public string ComponentState, ControllerState;
    }
    internal sealed class PluginProcess : IDisposable
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int processId);
        readonly object _audioGate = new object(), _controlGate = new object();
        readonly NamedPipeServerStream _pipe;
        readonly MemoryMappedFile _mapped;
        readonly MemoryMappedViewAccessor _memory;
        readonly EventWaitHandle _request, _done;
        readonly Process _process;
        readonly StreamReader _reader;
        readonly StreamWriter _writer;
        readonly float[] _wet = new float[PluginProtocol.MaxSamples];
        readonly float[] _input = new float[PluginProtocol.MaxSamples];
        int _sequence;
        volatile bool _enabled, _failed, _disposed, _controlActive;
        internal bool Enabled { get => _enabled && !_failed && !_disposed; set { if (value && _failed) throw new InvalidOperationException(L.T("Plugin zuerst erneut laden.")); _enabled = value; } }
        internal string Error { get; private set; }
        internal string Name { get; private set; }
        internal List<PluginParameter> Parameters = new List<PluginParameter>();
        internal uint Latency;
        internal PluginProcess()
        {
            string token = Guid.NewGuid().ToString("N"), name = "RadiofrogVst-" + token;
            try
            {
                _pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                _mapped = MemoryMappedFile.CreateNew("Local\\" + name, PluginProtocol.Bytes);
                _memory = _mapped.CreateViewAccessor(0, PluginProtocol.Bytes);
                _request = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\" + name + "-request");
                _done = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\" + name + "-done");
                _process = System.Diagnostics.Process.Start(new ProcessStartInfo(typeof(Program).Assembly.Location, "--vst3-worker " + token + " " + System.Diagnostics.Process.GetCurrentProcess().Id) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory });
                var connected = _pipe.BeginWaitForConnection(null, null);
                using (connected.AsyncWaitHandle) { if (!connected.AsyncWaitHandle.WaitOne(8000)) throw new TimeoutException(L.T("Plugin-Prozess antwortet nicht.")); _pipe.EndWaitForConnection(connected); }
                _reader = new StreamReader(_pipe, new UTF8Encoding(false), false, 4096, true);
                _writer = new StreamWriter(_pipe, new UTF8Encoding(false), 4096, true) { AutoFlush = true };
            }
            catch { Dispose(); throw; }
        }
        internal JObject Call(object command)
        {
            lock (_controlGate)
            {
                if (_disposed || _failed) throw new InvalidOperationException(Error ?? L.T("Plugin ist nicht geladen."));
                string operationName = (string)JObject.FromObject(command)["op"];
                if (operationName == "editor") AllowSetForegroundWindow(_process.Id);
                // Native controllers and state serializers can share locks with DSP. Route
                // dry while a user operation runs instead of timing out healthy audio.
                _controlActive = true;
                try
                {
                    // Synchronize control with a block already in flight before state/parameter access.
                    if (_controlActive) lock (_audioGate) { }
                    string payload = JsonConvert.SerializeObject(command);
                    if (payload.Length > PluginProtocol.MaxMessage) throw new InvalidDataException("VST3 state limit");
                    var operation = Task.Run(() => { _writer.WriteLine(payload); return PluginProtocol.Read(_reader); });
                    if (!operation.Wait(8000)) { Fail(L.T("Plugin reagiert nicht und wurde auf Bypass gesetzt.")); Kill(); throw new TimeoutException(Error); }
                    string line = operation.GetAwaiter().GetResult();
                    if (line == null) throw new IOException(L.T("Plugin-Prozess wurde beendet."));
                    var response = JObject.Parse(line);
                    if (response.Value<bool>("ok") != true) throw new InvalidOperationException((string)response["error"] ?? "VST3 error");
                    if (response["parameters"] is JArray parameters) Parameters = parameters.ToObject<List<PluginParameter>>();
                    return response;
                }
                catch (IOException) { Fail(L.T("Plugin-Prozess wurde beendet. Das unveränderte Signal läuft weiter.")); Kill(); throw; }
                finally { _controlActive = false; }
            }
        }
        internal void Load(PluginConfig config, int rate)
        {
            Name = config.Name;
            var response = Call(new { op = "load", classId = config.ClassId, name = config.Name, rate, componentState = config.ComponentState, controllerState = config.ControllerState });
            Parameters = response["parameters"].ToObject<List<PluginParameter>>(); Latency = response.Value<uint>("latency");
            // Caller explicitly enables the loaded effect, never silently during application startup.
        }
        internal void Process(float[] buffer, int offset, int count)
        {
            if (!Enabled || _controlActive || !Monitor.TryEnter(_audioGate)) return;
            try
            {
                if (!Enabled || _controlActive) return;
                for (int at = 0; at < count; at += PluginProtocol.MaxSamples)
                {
                    int n = Math.Min(PluginProtocol.MaxSamples, count - at), sequence = ++_sequence;
                    Samples.Copy(buffer, offset + at, _input, 0, n);
                    _memory.WriteArray(PluginProtocol.Input, _input, 0, n);
                    _memory.Write(4, n); _memory.Write(0, sequence); _request.Set();
                    if (!_done.WaitOne(12) || _memory.ReadInt32(8) != sequence || _memory.ReadInt32(12) != 0)
                    { Fail(L.T("Plugin ausgefallen oder zu langsam. Bypass ist aktiv; das unveränderte Signal läuft weiter.")); return; }
                    _memory.ReadArray(PluginProtocol.Output, _wet, 0, n);
                    for (int i = 0; i < n; i++) if (float.IsNaN(_wet[i]) || float.IsInfinity(_wet[i]) || Math.Abs(_wet[i]) > 64)
                    { Fail(L.T("Plugin lieferte ungültiges Audio. Bypass ist aktiv.")); return; }
                    // NAudio WaveBuffer can expose an actual byte[] as float[]. Copy bytes explicitly.
                    Samples.Copy(_wet, 0, buffer, offset + at, n);
                }
            }
            catch { Fail(L.T("Plugin-Prozess wurde beendet. Das unveränderte Signal läuft weiter.")); }
            finally { Monitor.Exit(_audioGate); }
        }
        void Fail(string message) { Error = message; _enabled = false; _failed = true; }
        void Kill() { try { if (_process != null && !_process.HasExited) _process.Kill(); } catch { } }
        internal void StopFailedWorker() { if (_failed) Kill(); }
        public void Dispose()
        {
            _enabled = false;
            lock (_audioGate)
            {
                if (_disposed) return; _disposed = true; Kill();
                _pipe?.Dispose(); _memory?.Dispose(); _mapped?.Dispose(); _request?.Dispose(); _done?.Dispose(); _process?.Dispose();
            }
        }
    }

    internal sealed class PluginSlot
    {
        internal PluginConfig Config;
        internal PluginProcess Process;
        internal string LoadError;
        public override string ToString() => Config.Name + " — " + (Process?.Enabled == true ? L.T("aktiv") : Process?.Error ?? LoadError ?? L.T("Bypass / nicht geladen"));
    }
    internal sealed class PluginRack : IDisposable
    {
        readonly int _rate;
        readonly List<PluginSlot> _slots = new List<PluginSlot>();
        readonly HashSet<PluginProcess> _reported = new HashSet<PluginProcess>();
        volatile PluginProcess[] _active = new PluginProcess[0];
        internal PluginSlot[] Slots => _slots.ToArray();
        string ConfigFile => Path.Combine(Settings.Dir, "plugins.json");
        internal PluginRack(int rate)
        {
            _rate = rate;
            if (File.Exists(ConfigFile))
            {
                if (new FileInfo(ConfigFile).Length > 24 * 1024 * 1024) throw new InvalidDataException(L.T("Plugin-Konfiguration ist zu groß."));
                var configs = JsonConvert.DeserializeObject<List<PluginConfig>>(File.ReadAllText(ConfigFile)) ?? new List<PluginConfig>();
                if (configs.Count > 4) throw new InvalidDataException(L.T("Höchstens vier Plugins werden unterstützt."));
                foreach (var config in configs) if (!string.IsNullOrWhiteSpace(config.Path) && Guid.TryParse(config.ClassId, out var id)) _slots.Add(new PluginSlot { Config = config });
            }
        }
        internal void Process(float[] buffer, int offset, int count) { foreach (var plugin in _active) plugin.Process(buffer, offset, count); }
        internal IEnumerable<string> TakeNotices()
        {
            var active = _active;
            _reported.RemoveWhere(p => !active.Contains(p));
            foreach (var process in active) if (process.Error != null && _reported.Add(process)) { process.StopFailedWorker(); yield return L.F("Plugin {0}: {1}", process.Name, process.Error); }
        }
        internal PluginProcess Inspect(string path, out JArray classes)
        {
            var worker = new PluginProcess();
            try { classes = (JArray)worker.Call(new { op = "inspect", path, language = L.Language })["classes"]; return worker; } catch { worker.Dispose(); throw; }
        }
        internal PluginSlot Add(PluginConfig config, PluginProcess worker)
        {
            if (_slots.Count >= 4) throw new InvalidOperationException(L.T("Höchstens vier Plugins werden unterstützt."));
            worker.Load(config, _rate);
            var slot = new PluginSlot { Config = config, Process = worker }; _slots.Add(slot); Rebuild();
            try { Save(false); return slot; } catch { _slots.Remove(slot); Rebuild(); throw; }
        }
        internal void Load(PluginSlot slot)
        {
            slot.Process?.Dispose(); slot.Process = null; slot.LoadError = null; Rebuild();
            PluginProcess worker = null;
            try
            {
                worker = Inspect(slot.Config.Path, out var classes);
                if (!classes.OfType<JObject>().Any(c => (string)c["id"] == slot.Config.ClassId)) throw new InvalidDataException(L.T("Gespeicherte Plugin-Klasse nicht gefunden."));
                worker.Load(slot.Config, _rate); slot.Process = worker; Rebuild();
            }
            catch (Exception ex) { worker?.Dispose(); slot.LoadError = ex.Message; throw; }
        }
        internal void Remove(PluginSlot slot) { _slots.Remove(slot); Rebuild(); slot.Process?.Dispose(); Save(false); }
        internal void Move(PluginSlot slot, int delta) { int index = _slots.IndexOf(slot), next = index + delta; if (index < 0 || next < 0 || next >= _slots.Count) return; _slots.RemoveAt(index); _slots.Insert(next, slot); Rebuild(); Save(false); }
        void Rebuild() { _active = _slots.Where(s => s.Process != null).Select(s => s.Process).ToArray(); }
        internal void Save(bool capture)
        {
            if (capture) foreach (var slot in _slots.Where(s => s.Process != null && s.Process.Error == null))
            {
                var state = slot.Process.Call(new { op = "state" }); slot.Config.ComponentState = (string)state["componentState"]; slot.Config.ControllerState = (string)state["controllerState"];
            }
            JsonFile.Save(ConfigFile, _slots.Select(s => s.Config).ToList());
        }
        public void Dispose() { _active = new PluginProcess[0]; foreach (var slot in _slots) slot.Process?.Dispose(); }
    }
}
