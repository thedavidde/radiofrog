using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Newtonsoft.Json.Linq;
using Radiofrog.Core;

namespace Radiofrog.Win.Plugins
{
    // Instantiated only in --vst3-worker. Never load third-party DLLs in the broadcasting process.
    internal sealed class Vst3Plugin : IDisposable
    {
        const int Block = 1024;
        IntPtr _module, _factory, _component, _processor, _controller, _componentConnection, _controllerConnection;
        bool _dllInitialized, _componentInitialized, _controllerInitialized, _active, _processing;
        readonly List<IntPtr> _memory = new List<IntPtr>();
        readonly VstChanges _changes = new VstChanges();
        readonly VstHostContext _host;
        readonly float[] _left = new float[Block], _right = new float[Block], _zero = new float[Block];
        IntPtr _inL, _inR, _outL, _outR, _data, _context, _parameterInfo;
        VstAbi.PtrFn _process;
        long _frames;
        internal readonly object Gate = new object();
        internal string Name, ClassId;
        internal int Rate;
        internal uint Latency;
        internal List<PluginParameter> Parameters = new List<PluginParameter>();

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibraryEx(string path, IntPtr reserved, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr module, string name);
        [DllImport("kernel32.dll")] static extern bool FreeLibrary(IntPtr module);
        internal Vst3Plugin() { _host = new VstHostContext((id, value) => { lock (Gate) _changes.Set(id, value); }); }
        IntPtr Alloc(int bytes) { var p = Marshal.AllocHGlobal(bytes); _memory.Add(p); Marshal.Copy(new byte[bytes], 0, p, bytes); return p; }
        IntPtr Struct<T>(T value) { var p = Alloc(Marshal.SizeOf(typeof(T))); Marshal.StructureToPtr(value, p, false); return p; }

        internal static string ResolveBinary(string path)
        {
            path = Path.GetFullPath(path ?? "");
            if (Directory.Exists(path))
            {
                string arch = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64-win" : "x86_64-win";
                var folder = Path.Combine(path, "Contents", arch);
                if (!Directory.Exists(folder)) throw new InvalidDataException(L.F("VST3: {0} fehlt in diesem Plugin-Paket.", arch));
                var binaries = Directory.GetFiles(folder, "*.vst3", SearchOption.TopDirectoryOnly);
                if (binaries.Length != 1) throw new InvalidDataException(L.T("VST3: Genau eine Plugin-Datei im Architektur-Ordner erwartet."));
                path = binaries[0];
            }
            if (!File.Exists(path) || !path.EndsWith(".vst3", StringComparison.OrdinalIgnoreCase)) throw new FileNotFoundException(L.T("VST3-Datei nicht gefunden."), path);
            using (var file = new BinaryReader(File.OpenRead(path)))
            {
                if (file.ReadUInt16() != 0x5a4d) throw new InvalidDataException(L.T("VST3: Keine Windows-Plugin-Datei."));
                file.BaseStream.Position = 0x3c; int offset = file.ReadInt32();
                if (offset < 64 || offset > file.BaseStream.Length - 6) throw new InvalidDataException(L.T("VST3: Ungültiger PE-Header."));
                file.BaseStream.Position = offset;
                if (file.ReadUInt32() != 0x4550) throw new InvalidDataException(L.T("VST3: Ungültiger PE-Header."));
                ushort machine = file.ReadUInt16();
                ushort expected = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? (ushort)0xaa64 : (ushort)0x8664;
                if (machine != expected) throw new InvalidDataException(L.T("VST3: Plugin und Radiofrog benötigen dieselbe Architektur (x64 beziehungsweise ARM64). 32-Bit-Plugins werden nicht unterstützt."));
            }
            return path;
        }

        internal JArray Inspect(string path)
        {
            if (_module != IntPtr.Zero) throw new InvalidOperationException(L.T("VST3 module already loaded"));
            path = ResolveBinary(path);
            _module = LoadLibraryEx(path, IntPtr.Zero, 8);
            if (_module == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), L.T("VST3: Plugin konnte nicht geladen werden."));
            var init = GetProcAddress(_module, "InitDll");
            if (init != IntPtr.Zero) { if (!((VstAbi.ModuleFn)Marshal.GetDelegateForFunctionPointer(init, typeof(VstAbi.ModuleFn)))()) throw new InvalidOperationException(L.T("VST3 InitDll fehlgeschlagen.")); _dllInitialized = true; }
            var factory = GetProcAddress(_module, "GetPluginFactory");
            if (factory == IntPtr.Zero) throw new InvalidDataException(L.T("VST3: GetPluginFactory fehlt."));
            _factory = ((VstAbi.EntryFn)Marshal.GetDelegateForFunctionPointer(factory, typeof(VstAbi.EntryFn)))();
            if (_factory == IntPtr.Zero) throw new InvalidDataException(L.T("VST3: Leere Plugin-Factory."));
            var factory3 = VstAbi.Query(_factory, new Guid("4555A2AB-C123-4E57-9B12-291036878931"));
            if (factory3 != IntPtr.Zero) { VstAbi.Fn<VstAbi.PtrFn>(factory3, 9)(factory3, _host.Pointer); VstAbi.Release(ref factory3); }
            var classes = new JArray(); var info = Alloc(116);
            int count = VstAbi.Fn<VstAbi.ResultFn>(_factory, 4)(_factory);
            if (count < 0 || count > 1024) throw new InvalidDataException(L.T("VST3: Ungültige Klassenanzahl."));
            for (int i = 0; i < count; i++)
            {
                if (VstAbi.Fn<VstAbi.IndexPtrFn>(_factory, 5)(_factory, i, info) != 0 || VstAbi.Utf8(IntPtr.Add(info, 20), 32) != "Audio Module Class") continue;
                var cid = new byte[16]; Marshal.Copy(info, cid, 0, 16);
                classes.Add(new JObject { ["id"] = new Guid(cid).ToString("D"), ["name"] = VstAbi.Utf8(IntPtr.Add(info, 52), 64) });
            }
            if (classes.Count == 0) throw new InvalidDataException(L.T("VST3: Keine Audio-Effektklasse gefunden."));
            return classes;
        }

        internal void Load(string classId, string name, int rate, string componentState, string controllerState)
        {
            Rate = rate; Name = name; ClassId = classId;
            var iid = VstAbi.Component;
            VstAbi.Check(VstAbi.Fn<VstAbi.CreateFn>(_factory, 6)(_factory, new Guid(classId).ToByteArray(), ref iid, out _component), "VST3 create component");
            VstAbi.Check(VstAbi.Fn<VstAbi.PtrFn>(_component, 3)(_component, _host.Pointer), "VST3 initialize component"); _componentInitialized = true;
            _processor = VstAbi.Query(_component, VstAbi.Processor);
            if (_processor == IntPtr.Zero) throw new InvalidDataException(L.T("VST3: Kein Audio-Prozessor."));
            _controller = VstAbi.Query(_component, VstAbi.Controller);
            if (_controller == IntPtr.Zero)
            {
                var cid = Alloc(16);
                if (VstAbi.Fn<VstAbi.PtrFn>(_component, 5)(_component, cid) == 0)
                {
                    var b = new byte[16]; Marshal.Copy(cid, b, 0, 16); iid = VstAbi.Controller;
                    VstAbi.Check(VstAbi.Fn<VstAbi.CreateFn>(_factory, 6)(_factory, b, ref iid, out _controller), "VST3 create controller");
                    VstAbi.Check(VstAbi.Fn<VstAbi.PtrFn>(_controller, 3)(_controller, _host.Pointer), "VST3 initialize controller"); _controllerInitialized = true;
                }
            }
            if (_controller != IntPtr.Zero)
            {
                VstAbi.Check(VstAbi.Fn<VstAbi.PtrFn>(_controller, 16)(_controller, _host.Handler), "VST3 component handler");
                _componentConnection = VstAbi.Query(_component, VstAbi.Connection); _controllerConnection = VstAbi.Query(_controller, VstAbi.Connection);
                if (_componentConnection != IntPtr.Zero && _controllerConnection != IntPtr.Zero)
                {
                    VstAbi.Check(VstAbi.Fn<VstAbi.PtrFn>(_componentConnection, 3)(_componentConnection, _controllerConnection), "VST3 connect processor");
                    VstAbi.Check(VstAbi.Fn<VstAbi.PtrFn>(_controllerConnection, 3)(_controllerConnection, _componentConnection), "VST3 connect controller");
                }
            }
            // One active stereo main bus each way. Optional auxiliary/sidechain buses stay inactive.
            var busCount = VstAbi.Fn<VstAbi.BusCountFn>(_component, 7);
            int inputs = busCount(_component, 0, 0), outputs = busCount(_component, 0, 1);
            if (inputs < 1 || outputs < 1 || inputs > 8 || outputs > 8) throw new InvalidDataException(L.T("VST3: Stereo-Effekte benötigen einen Haupt-Ein- und Ausgang; Instrumente werden noch nicht unterstützt."));
            var inputArrangement = Arrangements(0, inputs); var outputArrangement = Arrangements(1, outputs);
            VstAbi.Check(VstAbi.Fn<VstAbi.ArrangeFn>(_processor, 3)(_processor, inputArrangement, inputs, outputArrangement, outputs), "VST3 stereo arrangement");
            var bus = Alloc(276);
            for (int direction = 0; direction < 2; direction++)
            {
                for (int index = 0; index < (direction == 0 ? inputs : outputs); index++)
                {
                    VstAbi.Check(VstAbi.Fn<VstAbi.BusInfoFn>(_component, 8)(_component, 0, direction, index, bus), "VST3 bus info");
                    int channels = Marshal.ReadInt32(bus, 8), type = Marshal.ReadInt32(bus, 268);
                    if ((index == 0 && (channels != 2 || type != 0)) || (index > 0 && (type != 1 || channels < 1 || channels > 64)) || (Marshal.ReadInt32(bus, 272) & 2) != 0) throw new InvalidDataException(L.T("VST3: Nur ein gewöhnlicher Stereo-Hauptbus je Richtung wird unterstützt."));
                    VstAbi.Check(VstAbi.Fn<VstAbi.ActivateFn>(_component, 10)(_component, 0, direction, index, (byte)(index == 0 ? 1 : 0)), "VST3 activate audio bus");
                }
                for (int i = 0; i < busCount(_component, 1, direction); i++) VstAbi.Fn<VstAbi.ActivateFn>(_component, 10)(_component, 1, direction, i, 0);
            }
            VstAbi.Check(VstAbi.Fn<VstAbi.IntFn>(_processor, 5)(_processor, 0), "VST3 32-bit samples");
            var setup = Struct(new VstAbi.Setup { Mode = 0, Size = 0, MaxBlock = Block, Rate = rate });
            VstAbi.Check(VstAbi.Fn<VstAbi.PtrFn>(_processor, 7)(_processor, setup), "VST3 setup processing");
            if (!string.IsNullOrEmpty(componentState)) using (var stream = new VstStream(Convert.FromBase64String(componentState))) VstAbi.Check(VstAbi.Fn<VstAbi.PtrFn>(_component, 12)(_component, stream.Pointer), "VST3 restore component state");
            SyncController();
            if (_controller != IntPtr.Zero && !string.IsNullOrEmpty(controllerState)) using (var stream = new VstStream(Convert.FromBase64String(controllerState))) VstAbi.Check(VstAbi.Fn<VstAbi.PtrFn>(_controller, 6)(_controller, stream.Pointer), "VST3 restore controller state");
            ReadParameters();
            _inL = Alloc(Block * 4); _inR = Alloc(Block * 4); _outL = Alloc(Block * 4); _outR = Alloc(Block * 4);
            IntPtr inputPtrs = Alloc(16), outputPtrs = Alloc(16); Marshal.WriteIntPtr(inputPtrs, _inL); Marshal.WriteIntPtr(inputPtrs, 8, _inR); Marshal.WriteIntPtr(outputPtrs, _outL); Marshal.WriteIntPtr(outputPtrs, 8, _outR);
            _context = Alloc(128); Marshal.WriteInt32(_context, 2 | (1 << 17)); Marshal.WriteInt64(_context, 8, BitConverter.DoubleToInt64Bits(rate));
            _data = Struct(new VstAbi.ProcessData { NumInputs = inputs, NumOutputs = outputs,
                Inputs = AudioBuses(0, inputs, inputPtrs), Outputs = AudioBuses(1, outputs, outputPtrs), InputChanges = _changes.Pointer, Context = _context });
            _process = VstAbi.Fn<VstAbi.PtrFn>(_processor, 9);
            VstAbi.Check(VstAbi.Fn<VstAbi.BoolFn>(_component, 11)(_component, 1), "VST3 activate component"); _active = true;
            int startResult = VstAbi.Fn<VstAbi.BoolFn>(_processor, 8)(_processor, 1);
            // Steinberg's AudioEffect base returns kNotImplemented unless overridden.
            if (startResult != unchecked((int)0x80004001)) VstAbi.Check(startResult, "VST3 start processing");
            _processing = true;
            Latency = (uint)VstAbi.Fn<VstAbi.ResultFn>(_processor, 6)(_processor);
            // Warm up JIT, IPC processing and plug-in allocation before the main process enables it.
            _host.RestartFlags = 0;
            var silence = new float[Block * 2]; Process(silence, silence.Length);
        }

        ulong[] Arrangements(int direction, int count)
        {
            var arrangements = new ulong[count]; arrangements[0] = 3;
            for (int i = 1; i < count; i++) VstAbi.Check(VstAbi.Fn<VstAbi.GetArrangementFn>(_processor, 4)(_processor, direction, i, out arrangements[i]), "VST3 auxiliary arrangement");
            return arrangements;
        }
        IntPtr AudioBuses(int direction, int count, IntPtr mainBuffers)
        {
            int size = Marshal.SizeOf(typeof(VstAbi.AudioBus)); var result = Alloc(size * count); var info = Alloc(276);
            for (int i = 0; i < count; i++)
            {
                VstAbi.Check(VstAbi.Fn<VstAbi.BusInfoFn>(_component, 8)(_component, 0, direction, i, info), "VST3 auxiliary bus info");
                int channels = Marshal.ReadInt32(info, 8);
                Marshal.StructureToPtr(new VstAbi.AudioBus { Channels = channels, Buffers = i == 0 ? mainBuffers : Alloc(channels * IntPtr.Size), Silence = i == 0 ? 0 : ulong.MaxValue }, IntPtr.Add(result, i * size), false);
            }
            return result;
        }

        void SyncController()
        {
            if (_controller == IntPtr.Zero) return;
            using (var stream = new VstStream()) if (VstAbi.Fn<VstAbi.PtrFn>(_component, 13)(_component, stream.Pointer) == 0)
            { stream.Rewind(); VstAbi.Fn<VstAbi.PtrFn>(_controller, 5)(_controller, stream.Pointer); }
        }
        void ReadParameters()
        {
            if (_controller == IntPtr.Zero) return;
            int count = VstAbi.Fn<VstAbi.ResultFn>(_controller, 8)(_controller);
            if (count < 0 || count > 4096) throw new InvalidDataException(L.T("VST3: Höchstens 4096 Parameter werden unterstützt."));
            Parameters.Clear();
            if (_parameterInfo == IntPtr.Zero) _parameterInfo = Alloc(Marshal.SizeOf(typeof(VstAbi.ParameterInfo)));
            var info = _parameterInfo;
            for (int i = 0; i < count; i++)
            {
                if (VstAbi.Fn<VstAbi.IndexPtrFn>(_controller, 9)(_controller, i, info) != 0) continue;
                var p = (VstAbi.ParameterInfo)Marshal.PtrToStructure(info, typeof(VstAbi.ParameterInfo));
                if ((p.Flags & 16) != 0) continue;
                Parameters.Add(new PluginParameter { Id = p.Id, Name = p.Title, Units = p.Units, Steps = p.Steps, Default = p.Default, ReadOnly = (p.Flags & 2) != 0 });
            }
        }
        internal JArray Values()
        {
            lock (Gate)
            {
                if ((_host.RestartFlags & 16) != 0) { ReadParameters(); int before; do { before = _host.RestartFlags; } while (System.Threading.Interlocked.CompareExchange(ref _host.RestartFlags, before & ~16, before) != before); }
                var result = new JArray(); if (_controller == IntPtr.Zero) return result;
                using (var text = new LocalMemory(256)) foreach (var p in Parameters)
                {
                    double value = VstAbi.Fn<VstAbi.ParamGetFn>(_controller, 14)(_controller, p.Id);
                    string display = value.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
                    if (VstAbi.Fn<VstAbi.ParamTextFn>(_controller, 10)(_controller, p.Id, value, text.Pointer) == 0) display = Marshal.PtrToStringUni(text.Pointer);
                    result.Add(new JObject { ["id"] = p.Id, ["value"] = value, ["text"] = display });
                }
                return result;
            }
        }
        internal void Set(uint id, string text, double? normalized)
        {
            lock (Gate)
            {
                var p = Parameters.FirstOrDefault(x => x.Id == id);
                if (p == null || p.ReadOnly) throw new InvalidOperationException(L.T("VST3: Parameter kann nicht verändert werden."));
                double value;
                if (normalized.HasValue) value = normalized.Value;
                else using (var str = new LocalMemory(512)) { if (System.Text.RegularExpressions.Regex.IsMatch(text ?? "", @"^\s*[-+]?\d+,\d+(\s*[A-Za-z%°/]+)?\s*$")) text = text.Replace(',', '.'); VstAbi.Wide(str.Pointer, text, 256); VstAbi.Check(VstAbi.Fn<VstAbi.ParamParseFn>(_controller, 11)(_controller, id, str.Pointer, out value), L.T("VST3: Parameterwert nicht erkannt")); }
                if (double.IsNaN(value) || double.IsInfinity(value) || value < 0 || value > 1) throw new InvalidOperationException(L.T("VST3: Parameterwert muss im gültigen Bereich liegen."));
                VstAbi.Check(VstAbi.Fn<VstAbi.ParamSetFn>(_controller, 15)(_controller, id, value), "VST3 set parameter"); _changes.Set(id, value);
            }
        }
        internal void Process(float[] interleaved, int count)
        {
            lock (Gate)
            {
                if ((_host.RestartFlags & (1 | 2 | 8)) != 0) throw new InvalidOperationException(L.T("VST3: Plugin verlangt erneutes Laden oder eine andere Buskonfiguration."));
                for (int offset = 0; offset < count; offset += Block * 2)
                {
                    int frames = Math.Min(Block, (count - offset) / 2);
                    for (int i = 0; i < frames; i++) { _left[i] = interleaved[offset + 2 * i]; _right[i] = interleaved[offset + 2 * i + 1]; }
                    Marshal.Copy(_left, 0, _inL, frames); Marshal.Copy(_right, 0, _inR, frames);
                    Marshal.Copy(_zero, 0, _outL, frames); Marshal.Copy(_zero, 0, _outR, frames);
                    Marshal.WriteInt32(_data, 8, frames); Marshal.WriteInt64(_context, 16, _frames); Marshal.WriteInt64(_context, 32, _frames);
                    _changes.BeginBlock(); VstAbi.Check(_process(_processor, _data), "VST3 process"); _changes.EndBlock();
                    Marshal.Copy(_outL, _left, 0, frames); Marshal.Copy(_outR, _right, 0, frames);
                    for (int i = 0; i < frames; i++) { interleaved[offset + 2 * i] = _left[i]; interleaved[offset + 2 * i + 1] = _right[i]; }
                    _frames += frames;
                }
            }
        }
        internal JObject State()
        {
            lock (Gate) using (var component = new VstStream()) using (var controller = new VstStream())
            {
                VstAbi.Check(VstAbi.Fn<VstAbi.PtrFn>(_component, 13)(_component, component.Pointer), "VST3 save component state");
                if (_controller != IntPtr.Zero) VstAbi.Fn<VstAbi.PtrFn>(_controller, 7)(_controller, controller.Pointer);
                return new JObject { ["componentState"] = Convert.ToBase64String(component.Data), ["controllerState"] = Convert.ToBase64String(controller.Data) };
            }
        }
        internal IntPtr CreateView() => _controller == IntPtr.Zero ? IntPtr.Zero : VstAbi.Fn<VstAbi.ViewFn>(_controller, 17)(_controller, "editor");
        public void Dispose()
        {
            lock (Gate)
            {
                if (_processing) { VstAbi.Fn<VstAbi.BoolFn>(_processor, 8)(_processor, 0); _processing = false; }
                if (_active) { VstAbi.Fn<VstAbi.BoolFn>(_component, 11)(_component, 0); _active = false; }
                if (_controller != IntPtr.Zero) VstAbi.Fn<VstAbi.PtrFn>(_controller, 16)(_controller, IntPtr.Zero);
                if (_componentConnection != IntPtr.Zero && _controllerConnection != IntPtr.Zero)
                {
                    VstAbi.Fn<VstAbi.PtrFn>(_componentConnection, 4)(_componentConnection, _controllerConnection);
                    VstAbi.Fn<VstAbi.PtrFn>(_controllerConnection, 4)(_controllerConnection, _componentConnection);
                }
                VstAbi.Release(ref _componentConnection); VstAbi.Release(ref _controllerConnection);
                if (_controllerInitialized) VstAbi.Fn<VstAbi.ResultFn>(_controller, 4)(_controller);
                VstAbi.Release(ref _controller); VstAbi.Release(ref _processor);
                if (_componentInitialized) VstAbi.Fn<VstAbi.ResultFn>(_component, 4)(_component);
                VstAbi.Release(ref _component); VstAbi.Release(ref _factory);
                _changes.Dispose(); _host.Dispose(); foreach (var p in _memory) Marshal.FreeHGlobal(p); _memory.Clear();
                if (_module != IntPtr.Zero) { var exit = GetProcAddress(_module, "ExitDll"); if (_dllInitialized && exit != IntPtr.Zero) ((VstAbi.ModuleFn)Marshal.GetDelegateForFunctionPointer(exit, typeof(VstAbi.ModuleFn)))(); FreeLibrary(_module); _module = IntPtr.Zero; }
            }
        }
        sealed class LocalMemory : IDisposable { internal IntPtr Pointer; internal LocalMemory(int bytes) { Pointer = Marshal.AllocHGlobal(bytes); Marshal.Copy(new byte[bytes], 0, Pointer, bytes); } public void Dispose() => Marshal.FreeHGlobal(Pointer); }
    }
    internal sealed class PluginParameter
    {
        public uint Id { get; set; }
        public string Name { get; set; }
        public string Units { get; set; }
        public int Steps { get; set; }
        public double Default { get; set; }
        public bool ReadOnly { get; set; }
        // WPF automation peers may use the data item rather than DisplayMemberPath.
        public override string ToString() => Name ?? "";
    }
}
