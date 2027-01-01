// VST 3 interface declarations adapted from Steinberg pluginterfaces (MIT).
// Copyright (c) 2026 Steinberg Media Technologies GmbH. See Assets/vst3/LICENSE-Steinberg.txt.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Radiofrog.Win.Plugins
{
    // Windows x64/ARM64 use the same 64-bit layouts. No COM RCWs or .NET 9 runtime required.
    internal static class VstAbi
    {
        internal const int NoInterface = unchecked((int)0x80004002), Invalid = unchecked((int)0x80070057);
        internal static readonly Guid Unknown = new Guid("00000000-0000-0000-C000-000000000046");
        internal static readonly Guid Component = new Guid("E831FF31-F2D5-4301-928E-BBEE25697802");
        internal static readonly Guid Processor = new Guid("42043F99-B7DA-453C-A569-E79D9AAEC33D");
        internal static readonly Guid Controller = new Guid("DCD7BBE3-7742-448D-A874-AACC979C759E");
        internal static readonly Guid Connection = new Guid("70A4156F-6E6E-4026-9891-48BFAA60D8D1");
        internal static T Fn<T>(IntPtr self, int slot) where T : class => Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(Marshal.ReadIntPtr(self), slot * IntPtr.Size), typeof(T)) as T;
        internal static IntPtr Query(IntPtr self, Guid iid) { IntPtr p; return Fn<QueryFn>(self, 0)(self, ref iid, out p) == 0 ? p : IntPtr.Zero; }
        internal static void Release(ref IntPtr p) { if (p == IntPtr.Zero) return; var q = p; p = IntPtr.Zero; Fn<RefFn>(q, 2)(q); }
        internal static void Check(int result, string operation) { if (result != 0) throw new InvalidOperationException(operation + " (VST3 0x" + result.ToString("X8") + ")"); }
        internal static string Utf8(IntPtr p, int max) { var b = new byte[max]; int n = 0; for (; n < max; n++) { b[n] = Marshal.ReadByte(p, n); if (b[n] == 0) break; } return Encoding.UTF8.GetString(b, 0, n); }
        internal static void Wide(IntPtr p, string value, int chars = 128) { var b = new byte[chars * 2]; var text = Encoding.Unicode.GetBytes((value ?? "").Substring(0, Math.Min((value ?? "").Length, chars - 1))); Array.Copy(text, b, text.Length); Marshal.Copy(b, 0, p, b.Length); }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate int QueryFn(IntPtr s, ref Guid iid, out IntPtr value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate uint RefFn(IntPtr s);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate int ResultFn(IntPtr s);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate int PtrFn(IntPtr s, IntPtr p);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate int IntFn(IntPtr s, int value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate int BoolFn(IntPtr s, byte value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate int IndexPtrFn(IntPtr s, int index, IntPtr p);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate int CreateFn(IntPtr s, byte[] cid, ref Guid iid, out IntPtr p);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate IntPtr EntryFn();
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] [return: MarshalAs(UnmanagedType.I1)] internal delegate bool ModuleFn();
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate int BusCountFn(IntPtr s, int media, int direction);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate int BusInfoFn(IntPtr s, int media, int direction, int index, IntPtr info);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate int ActivateFn(IntPtr s, int media, int direction, int index, byte active);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate int ArrangeFn(IntPtr s, ulong[] ins, int ni, ulong[] outs, int no);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate int GetArrangementFn(IntPtr s, int direction, int index, out ulong arrangement);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate int ParamTextFn(IntPtr s, uint id, double value, IntPtr text);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate int ParamParseFn(IntPtr s, uint id, IntPtr text, out double value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate double ParamGetFn(IntPtr s, uint id);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate int ParamSetFn(IntPtr s, uint id, double value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate IntPtr ViewFn(IntPtr s, [MarshalAs(UnmanagedType.LPStr)] string type);

        [StructLayout(LayoutKind.Sequential)] internal struct Setup { public int Mode, Size, MaxBlock; public double Rate; }
        [StructLayout(LayoutKind.Sequential)] internal struct AudioBus { public int Channels; public ulong Silence; public IntPtr Buffers; }
        [StructLayout(LayoutKind.Sequential)] internal struct ProcessData
        {
            public int Mode, Size, Samples, NumInputs, NumOutputs;
            public IntPtr Inputs, Outputs, InputChanges, OutputChanges, InputEvents, OutputEvents, Context;
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] internal struct ParameterInfo
        {
            public uint Id;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Title;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string ShortTitle;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Units;
            public int Steps; public double Default; public int Unit, Flags;
        }
    }

    // A small, explicitly owned C++ interface object. Delegates stay rooted as long as native code
    // holds references; memory is released only after the plug-in has released the interface.
    internal class VstObject : IDisposable
    {
        static readonly HashSet<VstObject> Roots = new HashSet<VstObject>();
        readonly HashSet<Guid> _ids;
        readonly List<Delegate> _methods = new List<Delegate>();
        IntPtr _table;
        int _references = 1;
        bool _disposed;
        public IntPtr Pointer { get; private set; }
        internal VstObject(Guid iid, params Delegate[] methods)
        {
            _ids = new HashSet<Guid> { VstAbi.Unknown, iid };
            _methods.Add(new VstAbi.QueryFn(Query));
            _methods.Add(new VstAbi.RefFn(AddRef));
            _methods.Add(new VstAbi.RefFn(Release));
            _methods.AddRange(methods);
            _table = Marshal.AllocHGlobal(_methods.Count * IntPtr.Size);
            for (int i = 0; i < _methods.Count; i++) Marshal.WriteIntPtr(_table, i * IntPtr.Size, Marshal.GetFunctionPointerForDelegate(_methods[i]));
            Pointer = Marshal.AllocHGlobal(IntPtr.Size); Marshal.WriteIntPtr(Pointer, _table);
            lock (Roots) Roots.Add(this);
        }
        int Query(IntPtr s, ref Guid iid, out IntPtr p) { p = IntPtr.Zero; if (!_ids.Contains(iid)) return VstAbi.NoInterface; p = Pointer; AddRef(s); return 0; }
        uint AddRef(IntPtr s) => (uint)Interlocked.Increment(ref _references);
        uint Release(IntPtr s) { int n = Interlocked.Decrement(ref _references); if (n == 0) Free(); return (uint)Math.Max(n, 0); }
        protected virtual void Free()
        {
            if (_disposed) return; _disposed = true;
            Marshal.FreeHGlobal(Pointer); Marshal.FreeHGlobal(_table); Pointer = IntPtr.Zero;
            lock (Roots) Roots.Remove(this);
        }
        public void Dispose() { if (!_disposed) Release(Pointer); }
    }

    internal sealed class VstStream : VstObject
    {
        const int Limit = 2 * 1024 * 1024;
        readonly MemoryStream _stream;
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int TransferFn(IntPtr s, IntPtr buffer, int count, IntPtr transferred);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SeekFn(IntPtr s, long offset, int origin, IntPtr position);
        sealed class State
        {
            internal MemoryStream Stream = new MemoryStream();
            internal int Transfer(bool write, IntPtr b, int count, IntPtr n)
            {
                if (n != IntPtr.Zero) Marshal.WriteInt32(n, 0);
                if (count < 0 || count > Limit || (write && Stream.Position + count > Limit)) return VstAbi.Invalid;
                try { var data = new byte[count]; int got = count; if (write) { Marshal.Copy(b, data, 0, count); Stream.Write(data, 0, count); } else { got = Stream.Read(data, 0, count); Marshal.Copy(data, 0, b, got); } if (n != IntPtr.Zero) Marshal.WriteInt32(n, got); return got > 0 || count == 0 ? 0 : 1; } catch { return VstAbi.Invalid; }
            }
            internal int Seek(IntPtr s, long offset, int origin, IntPtr p) { try { long next = (origin == 0 ? 0 : origin == 1 ? Stream.Position : origin == 2 ? Stream.Length : -Limit * 2L) + offset; if (next < 0 || next > Limit) return VstAbi.Invalid; Stream.Position = next; if (p != IntPtr.Zero) Marshal.WriteInt64(p, next); return 0; } catch { return VstAbi.Invalid; } }
        }
        internal VstStream(byte[] data = null) : this(new State(), data) { }
        VstStream(State state, byte[] data) : base(new Guid("C3BF6EA2-3099-4752-9B6B-F9901EE33E9B"),
            new TransferFn((s, b, n, got) => state.Transfer(false, b, n, got)), new TransferFn((s, b, n, got) => state.Transfer(true, b, n, got)),
            new SeekFn(state.Seek), new VstAbi.PtrFn((s, p) => { if (p == IntPtr.Zero) return VstAbi.Invalid; Marshal.WriteInt64(p, state.Stream.Position); return 0; }))
        { _stream = state.Stream; if (data != null) { if (data.Length > Limit) throw new InvalidDataException("VST3 state exceeds 2 MiB"); _stream.Write(data, 0, data.Length); _stream.Position = 0; } }
        internal byte[] Data => _stream.ToArray();
        internal void Rewind() { _stream.Position = 0; }
    }

    internal sealed class VstChanges : VstObject
    {
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr DataFn(IntPtr s, int index);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr AddFn(IntPtr s, IntPtr id, IntPtr index);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate uint IdFn(IntPtr s);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int PointFn(IntPtr s, int index, IntPtr offset, IntPtr value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int AddPointFn(IntPtr s, int offset, double value, IntPtr index);
        internal sealed class Value { internal uint Id; internal double Number; internal bool Dirty; }
        sealed class State
        {
            internal readonly object Gate = new object();
            internal readonly Dictionary<uint, Tuple<Value, VstObject>> Queues = new Dictionary<uint, Tuple<Value, VstObject>>();
            internal readonly IntPtr[] Active = new IntPtr[4096]; internal int Count;
        }
        readonly State _state;
        internal VstChanges() : this(new State()) { }
        VstChanges(State state) : base(new Guid("A4779663-0BB6-4A56-B443-84A8466FEB9D"), new VstAbi.ResultFn(s => state.Count),
            new DataFn((s, index) => index >= 0 && index < state.Count ? state.Active[index] : IntPtr.Zero),
            new AddFn((IntPtr s, IntPtr id, IntPtr index) => { if (index != IntPtr.Zero) Marshal.WriteInt32(index, -1); return IntPtr.Zero; })) { _state = state; }
        internal void Set(uint id, double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) throw new ArgumentOutOfRangeException(nameof(value));
            lock (_state.Gate)
            {
                if (!_state.Queues.TryGetValue(id, out var tuple))
                {
                    if (_state.Queues.Count >= 4096) throw new InvalidOperationException("VST3 parameter limit");
                    var v = new Value { Id = id };
                    var obj = new VstObject(new Guid("01263A18-ED07-4F6F-98C9-D3564686F9BA"), new IdFn(s => v.Id), new VstAbi.ResultFn(s => 1),
                        new PointFn((s, index, offset, number) => { if (index != 0 || offset == IntPtr.Zero || number == IntPtr.Zero) return VstAbi.Invalid; Marshal.WriteInt32(offset, 0); Marshal.WriteInt64(number, BitConverter.DoubleToInt64Bits(v.Number)); return 0; }),
                        new AddPointFn((s, offset, number, index) => VstAbi.Invalid));
                    tuple = Tuple.Create(v, obj); _state.Queues.Add(id, tuple);
                }
                tuple.Item1.Number = Math.Max(0, Math.Min(1, value)); tuple.Item1.Dirty = true;
            }
        }
        // Called under the processor gate; setParam cannot mutate these queues while process runs.
        internal void BeginBlock() { lock (_state.Gate) { _state.Count = 0; foreach (var q in _state.Queues.Values) if (q.Item1.Dirty) { _state.Active[_state.Count++] = q.Item2.Pointer; q.Item1.Dirty = false; } } }
        internal void EndBlock() { _state.Count = 0; }
        protected override void Free() { foreach (var q in _state.Queues.Values) q.Item2.Dispose(); base.Free(); }
    }
}
