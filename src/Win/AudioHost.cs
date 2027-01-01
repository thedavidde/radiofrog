using System;
using System.Collections.Generic;
using System.Linq;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Radiofrog.Core;

namespace Radiofrog.Win
{
    public sealed class DeviceInfo
    {
        public string Id, Name;
        public bool IsDefault;
    }

    /// <summary>
    /// Soundkarten: Sendeausgang (Takt des Mischpults), Vorhören, zweiter Abhörausgang, Mikrofone/Line (WASAPI, Shared).
    /// Fällt der Sendeausgang aus (Gerät abgezogen), übernimmt ein Taktgeber – der Stream läuft weiter.
    /// </summary>
    public sealed class AudioHost : IDisposable, IMMNotificationClient
    {
        readonly Engine _e;
        readonly MMDeviceEnumerator _enum = new MMDeviceEnumerator();
        WasapiOut _program, _cue, _monitor;
        TimerClock _clock;
        RingTap _cueTap, _monTap;
        readonly WasapiCapture[] _caps = new WasapiCapture[5];
        public string OutputStatus { get; private set; } = "";
        string _programId;
        public string CueStatus { get; private set; } = "";
        public string MonitorStatus { get; private set; } = "";
        public volatile bool DevicesChanged;

        public AudioHost(Engine e)
        {
            _e = e;
            try { _enum.RegisterEndpointNotificationCallback(this); } catch { }
        }

        /// <summary>Engine-Rate: Rate des Sendeausgangs, wenn 44,1/48 kHz – sonst 48 kHz (Windows rechnet um).</summary>
        public static int ChooseRate(Settings s)
        {
            try
            {
                using (var en = new MMDeviceEnumerator())
                {
                    var dev = Find(en, s.OutputDevice, DataFlow.Render);
                    var r = dev?.AudioClient.MixFormat.SampleRate ?? 48000;
                    return r == 44100 || r == 48000 ? r : 48000;
                }
            }
            catch { return 48000; }
        }

        public List<DeviceInfo> Outputs() => List(DataFlow.Render);
        public List<DeviceInfo> Captures() => List(DataFlow.Capture);

        List<DeviceInfo> List(DataFlow flow)
        {
            var res = new List<DeviceInfo>();
            try
            {
                string def = null;
                try { def = _enum.GetDefaultAudioEndpoint(flow, Role.Multimedia).ID; } catch { }
                foreach (var d in _enum.EnumerateAudioEndPoints(flow, DeviceState.Active))
                    res.Add(new DeviceInfo { Id = d.ID, Name = d.FriendlyName, IsDefault = d.ID == def });
            }
            catch { }
            return res;
        }

        static MMDevice Find(MMDeviceEnumerator en, string id, DataFlow flow)
        {
            try
            {
                if (!string.IsNullOrEmpty(id) && id != "default") return en.GetDevice(id);
                return en.GetDefaultAudioEndpoint(flow, Role.Multimedia);
            }
            catch { return null; }
        }

        /// <summary>Alle Geräte nach den Einstellungen (neu) öffnen.</summary>
        public void Start()
        {
            StartOutputs();
            StartInputs();
        }

        /// <summary>
        /// Nach einer Geräteänderung (USB ein-/ausgesteckt): nur das neu öffnen, was gerade fehlt –
        /// ein laufender Sendeausgang wird dafür nie unterbrochen.
        /// </summary>
        public bool Reconcile()
        {
            var s = _e.Settings;
            bool changed = false;
            if (s.OutputDevice != "none" && _program == null)
            {
                // Sendeausgang war ausgefallen (Taktgeber läuft) – wieder da?
                if (Find(_enum, s.OutputDevice, DataFlow.Render) != null) { StartOutputs(); changed = _program != null; }
            }
            else changed |= StartSecondaries();
            for (int i = 0; i < _caps.Length && i < s.Inputs.Count; i++)
                if (s.Inputs[i].Enabled && !_e.Inputs[i].Connected) { StartInput(i); changed |= _e.Inputs[i].Connected; }
            return changed;
        }

        bool StartSecondaries()
        {
            var s = _e.Settings;
            int lat = Math.Max(20, Math.Min(500, s.LatencyMs));
            bool any = false;
            if (!string.IsNullOrEmpty(s.CueDevice) && _cue == null)
            {
                _cue = OpenSecondary(s.CueDevice, lat, out _cueTap, out var st, LostCue); CueStatus = st;
                _e.Mixer.SetCueTap(_cueTap); any |= _cue != null;
            }
            if (!string.IsNullOrEmpty(s.MonitorDevice) && _monitor == null)
            {
                _monitor = OpenSecondary(s.MonitorDevice, lat, out _monTap, out var st, LostMonitor); MonitorStatus = st;
                if (_monTap != null) { _e.Mixer.AddTap(_monTap); _e.Mixer.SetGuestTap(_monTap); } any |= _monitor != null;
            }
            return any;
        }

        public void StartOutputs()
        {
            StopOutputs();
            var s = _e.Settings;
            int lat = Math.Max(20, Math.Min(500, s.LatencyMs));

            // Sendeausgang
            if (s.OutputDevice == "none") StartClock("ohne Soundkarte (Taktgeber)");
            else
            {
                var dev = Find(_enum, s.OutputDevice, DataFlow.Render);
                if (dev == null) StartClock(global::Radiofrog.Core.L.T("Ausgang nicht gefunden – Taktgeber läuft"));
                else
                {
                    try
                    {
                        _program = new WasapiOut(dev, AudioClientShareMode.Shared, true, lat);
                        var prog = _program;
                        prog.PlaybackStopped += (_, a) =>
                        {
                            if (a.Exception == null || prog != _program) return;
                            _program = null; // Reconcile öffnet neu, sobald das Gerät wieder da ist
                            StartClock(global::Radiofrog.Core.L.T("Ausgang ausgefallen – Stream läuft weiter (") + a.Exception.Message + ")");
                            DevicesChanged = true;
                            try { prog.Dispose(); } catch { }
                        };
                        _program.Init(new SampleToWaveProvider(_e.Mixer));
                        _program.Play();
                        OutputStatus = dev.FriendlyName;
                        _programId = dev.ID;
                    }
                    catch (Exception ex)
                    {
                        _program?.Dispose(); _program = null;
                        StartClock(global::Radiofrog.Core.L.T("Ausgang lässt sich nicht öffnen (") + ex.Message + global::Radiofrog.Core.L.T(") – Taktgeber läuft"));
                    }
                }
            }

            // Vorhören
            _cue = OpenSecondary(s.CueDevice, lat, out _cueTap, out var cueStatus, LostCue);
            CueStatus = cueStatus;
            _e.Mixer.SetCueTap(_cueTap);
            // Zweiter Abhörausgang (Sendesignal)
            _monitor = OpenSecondary(s.MonitorDevice, lat, out _monTap, out var monStatus, LostMonitor);
            MonitorStatus = monStatus;
            if (_monTap != null) { _e.Mixer.AddTap(_monTap); _e.Mixer.SetGuestTap(_monTap); }
        }

        void LostCue(WasapiOut o) { if (o != _cue) return; _cue = null; _e.Mixer.SetCueTap(null); CueStatus = "ausgefallen"; DevicesChanged = true; }
        void LostMonitor(WasapiOut o) { if (o != _monitor) return; _monitor = null; if (_monTap != null) { _e.Mixer.RemoveTap(_monTap); _e.Mixer.SetGuestTap(null); } _monTap = null; MonitorStatus = "ausgefallen"; DevicesChanged = true; }

        WasapiOut OpenSecondary(string id, int lat, out RingTap tap, out string status, Action<WasapiOut> lost)
        {
            tap = null; status = global::Radiofrog.Core.L.T("aus");
            if (string.IsNullOrEmpty(id)) return null;
            var dev = Find(_enum, id, DataFlow.Render);
            // Gleiches Gerät wie der Sendeausgang: das Signal käme doppelt und ~80 ms versetzt heraus
            // → Hall und doppelte Lautstärke (übersteuert). Beim Abhörausgang deshalb nie öffnen.
            if (dev != null && lost == (Action<WasapiOut>)LostMonitor && dev.ID == _programId)
            {
                tap = null; status = global::Radiofrog.Core.L.T("aus – gleiches Gerät wie der Sendeausgang (würde hallen)");
                return null;
            }
            if (dev == null) { status = global::Radiofrog.Core.L.T("Gerät nicht gefunden"); return null; }
            try
            {
                tap = new RingTap(_e.Rate, lat / 1000.0 + 0.02);
                var o = new WasapiOut(dev, AudioClientShareMode.Shared, true, lat);
                o.PlaybackStopped += (_, a) => { if (a.Exception != null) { lost(o); try { o.Dispose(); } catch { } } };
                o.Init(new SampleToWaveProvider(tap));
                o.Play();
                status = dev.FriendlyName;
                return o;
            }
            catch (Exception ex) { tap = null; status = global::Radiofrog.Core.L.T("Fehler: ") + ex.Message; return null; }
        }

        void StartClock(string status)
        {
            OutputStatus = status;
            if (_clock == null) _clock = new TimerClock(_e.Mixer);
        }

        public void StartInputs()
        {
            for (int i = 0; i < _caps.Length && i < _e.Settings.Inputs.Count; i++) StartInput(i);
        }

        void StartInput(int i)
        {
            StopInput(i);
            {
                var cfg = _e.Settings.Inputs[i];
                var ch = _e.Inputs[i];
                if (!cfg.Enabled) { ch.Detach(global::Radiofrog.Core.L.T("aus")); return; }
                var dev = cfg.Loopback ? Find(_enum, cfg.Device, DataFlow.Render) : Find(_enum, cfg.Device, DataFlow.Capture);
                if (dev == null) { ch.Detach(global::Radiofrog.Core.L.T("Gerät nicht gefunden")); return; }
                // Manche Treiber (Bluetooth, virtuelle Geräte, einige USB-Mikrofone) kennen den schnellen,
                // ereignisgesteuerten Modus mit 10 ms nicht und melden „Nicht implementiert“. Dann der Reihe nach
                // langsamere Modi probieren; ein Loopback-Eingang hat keine Wahl.
                var tries = cfg.Loopback ? new[] { (true, 0) }
                    : new[] { (true, 10), (true, 30), (false, 30), (false, 100) };
                Exception last = null;
                foreach (var (evt, ms) in tries)
                {
                    WasapiCapture cap = null;
                    try
                    {
                        cap = cfg.Loopback ? new WasapiLoopbackCapture(dev) : new WasapiCapture(dev, evt, ms);
                        var wf = cap.WaveFormat;
                        float[] scratch = null;
                        var capLocal = cap;
                        cap.DataAvailable += (_, a2) =>
                        {
                            if (a2.BytesRecorded <= 0) return;
                            var f = StreamConverter.ToFloat(a2.Buffer, a2.BytesRecorded, wf, ref scratch, out int samples);
                            ch.Feed(f, samples / wf.Channels);
                        };
                        int idx = i;
                        cap.RecordingStopped += (_, a2) => { if (a2.Exception != null && _caps[idx] == capLocal) { _caps[idx] = null; ch.Detach("ausgefallen: " + a2.Exception.Message); DevicesChanged = true; } };
                        ch.Attach(wf.SampleRate, wf.Channels);
                        ch.Status = dev.FriendlyName;
                        cap.StartRecording();
                        _caps[i] = cap;
                        if (cfg.StartOn) ch.On = true;
                        last = null;
                        break;
                    }
                    catch (Exception ex)
                    {
                        last = ex;
                        try { cap?.Dispose(); } catch { }
                    }
                }
                if (last != null)
                {
                    var msg = last.Message;
                    if (last is System.Runtime.InteropServices.COMException ce && ce.HResult == unchecked((int)0x80004001))
                        msg = global::Radiofrog.Core.L.T("Das Gerät unterstützt diese Aufnahme nicht (Nicht implementiert). Anderes Gerät oder anderen Treiber wählen.");
                    ch.Detach(global::Radiofrog.Core.L.T("Fehler: ") + msg);
                }
            }
        }

        bool IsOwnOutput(string id)
        {
            var s = _e.Settings;
            if (s.OutputDevice == "none") return false;
            var prog = Find(_enum, s.OutputDevice, DataFlow.Render);
            return prog != null && prog.ID == id;
        }

        void StopInput(int i)
        {
            var c = _caps[i];
            _caps[i] = null;
            if (c == null) return;
            try { c.StopRecording(); } catch { }
            try { c.Dispose(); } catch { }
        }

        void StopOutputs()
        {
            _e.Mixer.SetCueTap(null);
            if (_monTap != null) { _e.Mixer.RemoveTap(_monTap); _e.Mixer.SetGuestTap(null); _monTap = null; }
            foreach (var o in new[] { _program, _cue, _monitor })
            {
                if (o == null) continue;
                try { o.Stop(); } catch { }
                try { o.Dispose(); } catch { }
            }
            _program = _cue = _monitor = null;
            _programId = null;
            _clock?.Dispose(); _clock = null;
        }

        public bool UsingClock => _clock != null;

        public void Dispose()
        {
            try { _enum.UnregisterEndpointNotificationCallback(this); } catch { }
            for (int i = 0; i < _caps.Length; i++) StopInput(i);
            StopOutputs();
        }

        // Geräte kommen/gehen → Oberfläche fragt nach und öffnet neu
        public void OnDeviceStateChanged(string deviceId, DeviceState newState) => DevicesChanged = true;
        public void OnDeviceAdded(string pwstrDeviceId) => DevicesChanged = true;
        public void OnDeviceRemoved(string deviceId) => DevicesChanged = true;
        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId) { }
        public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
    }
}
