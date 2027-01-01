using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Radiofrog.Win.Plugins
{
    internal sealed class VstHostContext : IDisposable
    {
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int HostCreateFn(IntPtr s, ref Guid cid, ref Guid iid, out IntPtr obj);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int EditFn(IntPtr s, uint id, double value);
        readonly VstObject _host, _handler;
        internal IntPtr Pointer => _host.Pointer;
        internal IntPtr Handler => _handler.Pointer;
        internal int RestartFlags;
        internal VstHostContext(Action<uint, double> edit)
        {
            _host = new VstObject(new Guid("58E595CC-DB2D-4969-8B6A-AF8C36A664E5"),
                new VstAbi.PtrFn((s, p) => { VstAbi.Wide(p, "Radiofrog"); return 0; }), new HostCreateFn(Create));
            _handler = new VstObject(new Guid("93A0BEA3-0BD0-45DB-8E89-0B0CC1E46AC6"),
                new VstAbi.IntFn((s, id) => 0), new EditFn((s, id, value) => { try { edit(id, value); return 0; } catch { return VstAbi.Invalid; } }),
                new VstAbi.IntFn((s, id) => 0), new VstAbi.IntFn((s, flags) => { int before; do { before = RestartFlags; } while (System.Threading.Interlocked.CompareExchange(ref RestartFlags, before | flags, before) != before); return 0; }));
        }
        int Create(IntPtr s, ref Guid cid, ref Guid iid, out IntPtr obj)
        {
            obj = IntPtr.Zero;
            try
            {
                if (cid == VstMessage.Iid && iid == cid) { obj = new VstMessage().Pointer; return 0; }
                if (cid == VstAttributes.Iid && iid == cid) { obj = new VstAttributes().Pointer; return 0; }
            }
            catch { return VstAbi.Invalid; }
            return VstAbi.NoInterface;
        }
        public void Dispose() { _handler.Dispose(); _host.Dispose(); }
    }

    internal sealed class VstMessage : VstObject
    {
        internal static readonly Guid Iid = new Guid("936F033B-C6C0-47DB-BB08-82F813C1E613");
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr GetFn(IntPtr s);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void SetFn(IntPtr s, IntPtr value);
        sealed class State { internal IntPtr Id; internal readonly VstAttributes Attributes = new VstAttributes(); }
        readonly State _state;
        internal VstMessage() : this(new State()) { }
        VstMessage(State state) : base(Iid, new GetFn(s => state.Id), new SetFn((s, p) => {
            if (state.Id != IntPtr.Zero) Marshal.FreeCoTaskMem(state.Id);
            state.Id = Marshal.StringToCoTaskMemAnsi(p == IntPtr.Zero ? "" : VstAbi.Utf8(p, 128));
        }), new GetFn(s => state.Attributes.Pointer)) { _state = state; }
        protected override void Free() { if (_state.Id != IntPtr.Zero) Marshal.FreeCoTaskMem(_state.Id); _state.Attributes.Dispose(); base.Free(); }
    }

    internal sealed class VstAttributes : VstObject
    {
        internal static readonly Guid Iid = new Guid("1E5F0AEB-CC7F-4533-A254-401138AD5EE4");
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetIntFn(IntPtr s, [MarshalAs(UnmanagedType.LPStr)] string id, long v);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetIntFn(IntPtr s, [MarshalAs(UnmanagedType.LPStr)] string id, out long v);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetFloatFn(IntPtr s, [MarshalAs(UnmanagedType.LPStr)] string id, double v);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetFloatFn(IntPtr s, [MarshalAs(UnmanagedType.LPStr)] string id, out double v);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetStringFn(IntPtr s, [MarshalAs(UnmanagedType.LPStr)] string id, IntPtr v);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetStringFn(IntPtr s, [MarshalAs(UnmanagedType.LPStr)] string id, IntPtr v, uint bytes);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetBinaryFn(IntPtr s, [MarshalAs(UnmanagedType.LPStr)] string id, IntPtr v, uint bytes);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetBinaryFn(IntPtr s, [MarshalAs(UnmanagedType.LPStr)] string id, out IntPtr v, out uint bytes);
        sealed class State
        {
            internal readonly Dictionary<string, object> Values = new Dictionary<string, object>();
            internal readonly Dictionary<string, Tuple<IntPtr, uint>> Blobs = new Dictionary<string, Tuple<IntPtr, uint>>();
            internal bool Valid(string key) => key != null && key.Length <= 256 && Values.Count + Blobs.Count < 1024;
        }
        readonly State _state;
        internal VstAttributes() : this(new State()) { }
        VstAttributes(State state) : base(Iid,
            new SetIntFn((s, id, v) => { if (!state.Valid(id)) return VstAbi.Invalid; state.Values[id] = v; return 0; }),
            new GetIntFn((IntPtr s, string id, out long v) => { v = 0; if (id == null || !state.Values.TryGetValue(id, out var value) || !(value is long)) return 1; v = (long)value; return 0; }),
            new SetFloatFn((s, id, v) => { if (!state.Valid(id)) return VstAbi.Invalid; state.Values[id] = v; return 0; }),
            new GetFloatFn((IntPtr s, string id, out double v) => { v = 0; if (id == null || !state.Values.TryGetValue(id, out var value) || !(value is double)) return 1; v = (double)value; return 0; }),
            new SetStringFn((s, id, v) => { if (!state.Valid(id) || v == IntPtr.Zero) return VstAbi.Invalid; string value = Marshal.PtrToStringUni(v); if (value.Length > 8192) return VstAbi.Invalid; state.Values[id] = value; return 0; }),
            new GetStringFn((s, id, v, bytes) => { if (id == null || v == IntPtr.Zero || bytes < 2 || bytes > 65536 || !state.Values.TryGetValue(id, out var value) || !(value is string)) return 1; VstAbi.Wide(v, (string)value, (int)bytes / 2); return 0; }),
            new SetBinaryFn((s, id, v, bytes) => { if (!state.Valid(id) || bytes > 1024 * 1024) return VstAbi.Invalid; if (state.Blobs.TryGetValue(id, out var old)) Marshal.FreeHGlobal(old.Item1); var p = Marshal.AllocHGlobal((int)Math.Max(bytes, 1)); var b = new byte[bytes]; if (bytes > 0) { Marshal.Copy(v, b, 0, b.Length); Marshal.Copy(b, 0, p, b.Length); } state.Blobs[id] = Tuple.Create(p, bytes); return 0; }),
            new GetBinaryFn((IntPtr s, string id, out IntPtr v, out uint bytes) => { v = IntPtr.Zero; bytes = 0; if (id == null || !state.Blobs.TryGetValue(id, out var value)) return 1; v = value.Item1; bytes = value.Item2; return 0; })) { _state = state; }
        protected override void Free() { foreach (var b in _state.Blobs.Values) Marshal.FreeHGlobal(b.Item1); base.Free(); }
    }
}
