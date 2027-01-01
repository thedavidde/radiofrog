using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using NAudio.MediaFoundation;
using NAudio.Wave;
using Radiofrog.Core;

namespace Radiofrog.Win
{
    /// <summary>
    /// Dateien über Media Foundation öffnen (MP3, AAC/M4A, WMA, FLAC, WAV …) – in Windows eingebaut, auch auf ARM64.
    /// SingleReaderObject: der Reader entsteht beim Laden (Steuer-Thread, MTA) statt beim ersten Lesen im Audio-Thread –
    /// sonst würde das Öffnen der Datei den Ausgabepuffer aufhalten.
    /// </summary>
    public sealed class MfDecoders : IDecoderFactory
    {
        static bool _started;
        public static void Startup() { if (!_started) { MediaFoundationApi.Startup(); _started = true; } }

        public WaveStream Open(string path)
        {
            if (!File.Exists(path)) throw new FileNotFoundException(global::Radiofrog.Core.L.T("Datei nicht gefunden"), path);
            Startup();
            if (Path.GetExtension(path).Equals(".wav", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var w = new WaveFileReader(path);
                    var enc = w.WaveFormat.Encoding;
                    if (enc == WaveFormatEncoding.Pcm || enc == WaveFormatEncoding.IeeeFloat || enc == WaveFormatEncoding.Extensible) return w;
                    w.Dispose();
                }
                catch { }
            }
            return new MediaFoundationReader(path, new MediaFoundationReader.MediaFoundationReaderSettings { RequestFloatOutput = true, SingleReaderObject = true });
        }
    }

    /// <summary>MP3-/AAC-Encoder aus Windows (Media Foundation Transform), ohne zusätzliche DLL.</summary>
    public sealed class MfEncoders : IEncoderFactory
    {
        public IEncoder Create(string format, int sampleRate, int bitrateKbps) => new MfEncoder(format, sampleRate, bitrateKbps);
    }

    public sealed class MfEncoder : IEncoder
    {
        static readonly Guid ClsidMp3 = new Guid("11103421-354C-4CCA-A7A3-1AFF9A5B6701");
        static readonly Guid ClsidAac = new Guid("93AF0C51-2275-45D2-A35B-F2BA21CAED00");
        static readonly Guid IidTransform = new Guid("bf94c121-5b05-4e6f-8000-ba598961414d");
        const int NeedMoreInput = unchecked((int)0xC00D6D72);
        const int NotAccepting = unchecked((int)0xC00D36B5);
        const int StreamChange = unchecked((int)0xC00D6D61);

        readonly IMFTransform _t;
        readonly int _rate;           // Encoder-Rate (44,1 oder 48 kHz)
        readonly StreamConverter _rs; // falls die Engine anders läuft
        readonly bool _providesSamples;
        readonly int _outSize;
        long _time;
        byte[] _pcm = new byte[0];
        readonly MemoryStream _out = new MemoryStream();
        public string ContentType { get; }

        public MfEncoder(string format, int engineRate, int kbps)
        {
            MfDecoders.Startup();
            bool aac = format == "aac";
            ContentType = aac ? "audio/aac" : "audio/mpeg";
            _rate = engineRate == 44100 || engineRate == 48000 ? engineRate : 48000;
            if (_rate != engineRate) _rs = new StreamConverter(engineRate, 2, _rate);
            if (aac && kbps > 192) kbps = 192; // Windows-AAC: 96/128/160/192

            var inFmt = new WaveFormat(_rate, 16, 2);
            var outType = MediaFoundationEncoder.SelectMediaType(aac ? AudioSubtypes.MFAudioFormat_AAC : AudioSubtypes.MFAudioFormat_MP3, inFmt, kbps * 1000)
                ?? throw new InvalidOperationException((aac ? "AAC" : "MP3") + global::Radiofrog.Core.L.T("-Encoder von Windows nicht verfügbar (bei Windows N: „Media Feature Pack“ installieren)."));
            if (aac) outType.SetUInt32(MediaFoundationAttributes.MF_MT_AAC_PAYLOAD_TYPE, 1); // ADTS – nötig für Icecast

            _t = Create(aac ? ClsidAac : ClsidMp3, aac ? "AAC" : "MP3");
            var inType = MediaFoundationApi.CreateMediaTypeFromWaveFormat(inFmt);
            try
            {
                _t.SetOutputType(0, outType.MediaFoundationObject, _MFT_SET_TYPE_FLAGS.None);
                _t.SetInputType(0, inType, _MFT_SET_TYPE_FLAGS.None);
            }
            catch (COMException)
            {
                // manche Encoder wollen erst den Eingang
                _t.SetInputType(0, inType, _MFT_SET_TYPE_FLAGS.None);
                _t.SetOutputType(0, outType.MediaFoundationObject, _MFT_SET_TYPE_FLAGS.None);
            }
            _t.GetOutputStreamInfo(0, out var info);
            _providesSamples = (info.dwFlags & (_MFT_OUTPUT_STREAM_INFO_FLAGS.MFT_OUTPUT_STREAM_PROVIDES_SAMPLES | _MFT_OUTPUT_STREAM_INFO_FLAGS.MFT_OUTPUT_STREAM_CAN_PROVIDE_SAMPLES)) != 0;
            _outSize = Math.Max(info.cbSize, 16384);
            _t.ProcessMessage(MFT_MESSAGE_TYPE.MFT_MESSAGE_NOTIFY_BEGIN_STREAMING, IntPtr.Zero);
            _t.ProcessMessage(MFT_MESSAGE_TYPE.MFT_MESSAGE_NOTIFY_START_OF_STREAM, IntPtr.Zero);
        }

        static IMFTransform Create(Guid clsid, string name)
        {
            try { return (IMFTransform)Activator.CreateInstance(Type.GetTypeFromCLSID(clsid, true)); }
            catch { }
            // Fallback: unter den registrierten Audio-Encodern nach Namen suchen
            foreach (var act in MediaFoundationApi.EnumerateTransforms(MediaFoundationTransformCategories.AudioEncoder))
            {
                try
                {
                    act.GetAllocatedString(MediaFoundationAttributes.MFT_FRIENDLY_NAME_Attribute, out var fn, out _);
                    if (fn != null && fn.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        act.ActivateObject(IidTransform, out var o);
                        return (IMFTransform)o;
                    }
                }
                catch { }
            }
            throw new InvalidOperationException(name + global::Radiofrog.Core.L.T("-Encoder nicht gefunden."));
        }

        public byte[] Encode(float[] interleaved, int count)
        {
            float[] src = interleaved; int n = count;
            if (_rs != null) src = _rs.Convert(interleaved, count / 2, out n);
            if (_pcm.Length < n * 2) _pcm = new byte[n * 2];
            for (int i = 0; i < n; i++)
            {
                var v = (int)Math.Round(Math.Max(-1f, Math.Min(1f, src[i])) * 32767);
                _pcm[i * 2] = (byte)v; _pcm[i * 2 + 1] = (byte)(v >> 8);
            }
            _out.SetLength(0);
            var buf = MediaFoundationApi.CreateMemoryBuffer(n * 2);
            buf.Lock(out var p, out _, out _);
            Marshal.Copy(_pcm, 0, p, n * 2);
            buf.Unlock();
            buf.SetCurrentLength(n * 2);
            var sample = MediaFoundationApi.CreateSample();
            sample.AddBuffer(buf);
            long dur = (long)(n / 2) * 10_000_000L / _rate;
            sample.SetSampleTime(_time); sample.SetSampleDuration(dur);
            _time += dur;
            try
            {
                for (int tries = 0; ; tries++)
                {
                    try { _t.ProcessInput(0, sample, 0); break; }
                    catch (COMException ex) when (ex.HResult == NotAccepting && tries < 3) { Drain(); }
                }
                Drain();
            }
            finally
            {
                Marshal.ReleaseComObject(sample);
                Marshal.ReleaseComObject(buf);
            }
            return _out.ToArray();
        }

        void Drain()
        {
            while (true)
            {
                IMFSample outSample = null; IMFMediaBuffer outBuf = null;
                if (!_providesSamples)
                {
                    outSample = MediaFoundationApi.CreateSample();
                    outBuf = MediaFoundationApi.CreateMemoryBuffer(_outSize);
                    outSample.AddBuffer(outBuf);
                }
                var db = new MFT_OUTPUT_DATA_BUFFER[1];
                db[0].pSample = outSample;
                int hr = _t.ProcessOutput(_MFT_PROCESS_OUTPUT_FLAGS.None, 1, db, out _);
                try
                {
                    if (hr == NeedMoreInput) return;
                    if (hr == StreamChange) continue;
                    Marshal.ThrowExceptionForHR(hr);
                    var s = db[0].pSample;
                    if (s == null) return;
                    s.ConvertToContiguousBuffer(out var cb);
                    cb.Lock(out var p, out _, out var len);
                    if (len > 0)
                    {
                        var tmp = new byte[len];
                        Marshal.Copy(p, tmp, 0, len);
                        _out.Write(tmp, 0, len);
                    }
                    cb.Unlock();
                    if (!ReferenceEquals(cb, outBuf)) Marshal.ReleaseComObject(cb);
                    if (_providesSamples) Marshal.ReleaseComObject(s);
                }
                finally
                {
                    if (outBuf != null) Marshal.ReleaseComObject(outBuf);
                    if (outSample != null) Marshal.ReleaseComObject(outSample);
                    if (db[0].pEvents != null) Marshal.ReleaseComObject(db[0].pEvents);
                }
            }
        }

        public void Dispose()
        {
            try { _t.ProcessMessage(MFT_MESSAGE_TYPE.MFT_MESSAGE_NOTIFY_END_OF_STREAM, IntPtr.Zero); } catch { }
            try { Marshal.ReleaseComObject(_t); } catch { }
        }
    }
}
