using System;
using System.Collections.Generic;
using System.Linq;
using NAudio.Midi;
using Radiofrog.Core;

namespace Radiofrog.Win
{
    /// <summary>MIDI-Steuerung (AKAI APC mini mk1/mk2 oder beliebiger Controller) inkl. LED-Rückmeldung.</summary>
    public sealed class MidiHost : IDisposable
    {
        readonly Engine _e;
        MidiIn _in;
        MidiOut _out;
        readonly Dictionary<int, int> _sent = new Dictionary<int, int>();
        public string InputName { get; private set; }
        public string OutputName { get; private set; }
        public bool Mk2 { get; private set; }
        public bool IsApc { get; private set; }
        public string Status { get; private set; } = global::Radiofrog.Core.L.T("kein Gerät");
        /// <summary>Lernmodus: nächste Nachricht an diesen Rückruf statt ausführen.</summary>
        public Action<int, int, int> Learn;
        public event Action<int, int, int> Activity;
        int _lastDeviceCount = -1;

        public MidiHost(Engine e) { _e = e; }

        public static List<string> InputDevices()
        {
            var l = new List<string>();
            try { for (int i = 0; i < MidiIn.NumberOfDevices; i++) l.Add(MidiIn.DeviceInfo(i).ProductName); } catch { }
            return l;
        }

        public static List<string> OutputDevices()
        {
            var l = new List<string>();
            try { for (int i = 0; i < MidiOut.NumberOfDevices; i++) l.Add(MidiOut.DeviceInfo(i).ProductName); } catch { }
            return l;
        }

        public bool Connected => _in != null;

        /// <summary>Gerät öffnen (gewähltes oder automatisch das erste „APC mini“).</summary>
        public void Connect()
        {
            Disconnect();
            var cfg = _e.Settings.Midi;
            if (cfg.Profile == "none") { Status = global::Radiofrog.Core.L.T("aus"); return; }
            var ins = InputDevices();
            int inIdx = Pick(ins, cfg.InputDevice);
            if (inIdx < 0) { Status = string.IsNullOrEmpty(cfg.InputDevice) ? global::Radiofrog.Core.L.T("kein APC mini gefunden") : "„" + cfg.InputDevice + global::Radiofrog.Core.L.T("“ nicht angeschlossen"); return; }
            try
            {
                _in = new MidiIn(inIdx);
                _in.MessageReceived += OnMessage;
                _in.ErrorReceived += (_, __) => { };
                _in.Start();
                InputName = ins[inIdx];
            }
            catch (Exception ex) { _in = null; Status = "MIDI-Eingang belegt? " + ex.Message + " (Anderes MIDI-Programm geschlossen?)"; return; }

            var detected = ApcMini.Detect(InputName);
            IsApc = cfg.Profile == "apcmini" || cfg.Profile == "apcmini2" || (cfg.Profile == "auto" && detected != null);
            Mk2 = cfg.Profile == "apcmini2" || (cfg.Profile == "auto" && detected == true);
            // Ohne eigene Belegung: Standard fürs erkannte Modell
            if (cfg.Map == null || cfg.Map.Count == 0) { cfg.Map = ApcMini.DefaultMap(Mk2); _e.Changed(); }

            var outs = OutputDevices();
            int outIdx = Pick(outs, string.IsNullOrEmpty(cfg.OutputDevice) ? InputName : cfg.OutputDevice);
            if (outIdx >= 0 && cfg.Leds)
            {
                try { _out = new MidiOut(outIdx); OutputName = outs[outIdx]; } catch { _out = null; }
            }
            _sent.Clear();
            Status = InputName + (IsApc ? (Mk2 ? " (mk2)" : " (mk1)") : "") + (_out == null && cfg.Leds ? global::Radiofrog.Core.L.T(" · LEDs: kein Ausgang") : "");
        }

        static int Pick(List<string> names, string wanted)
        {
            if (!string.IsNullOrEmpty(wanted))
            {
                int i = names.FindIndex(n => n.Equals(wanted, StringComparison.OrdinalIgnoreCase));
                if (i >= 0) return i;
                i = names.FindIndex(n => n.IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0);
                return i;
            }
            return names.FindIndex(n => ApcMini.Detect(n) != null);
        }

        void OnMessage(object sender, MidiInMessageEventArgs a)
        {
            int raw = a.RawMessage;
            int status = raw & 0xFF, d1 = (raw >> 8) & 0x7F, d2 = (raw >> 16) & 0x7F;
            if (status >= 0xF0) return; // Clock/Active Sensing
            Activity?.Invoke(status, d1, d2);
            var learn = Learn;
            if (learn != null)
            {
                if ((status & 0xF0) == 0x80 || ((status & 0xF0) == 0x90 && d2 == 0)) return; // Loslassen nicht lernen
                Learn = null; learn(status, d1, d2); return;
            }
            if (IsApc && _e.MidiIntercept(status, d1, d2, Mk2)) return; // APC-Farbmodus
            foreach (var cmd in MidiRouter.Resolve(_e.Settings.Midi.Map, status, d1, d2).ToList()) _e.Execute(cmd);
        }

        /// <summary>Etwa 10× pro Sekunde: LEDs dem Zustand anpassen (nur Änderungen senden).</summary>
        public void UpdateLeds()
        {
            if (_out == null || !IsApc) return;
            Dictionary<int, int> want;
            lock (_e.Sync) want = ApcFeedback.Compute(_e, Mk2);
            foreach (var kv in want)
            {
                if (_sent.TryGetValue(kv.Key, out var v) && v == kv.Value) continue;
                try { _out.Send(kv.Value); _sent[kv.Key] = kv.Value; }
                catch { Disconnect(); Status = "Verbindung verloren"; return; }
            }
        }

        /// <summary>Alle paar Sekunden: abgezogen/angesteckt?</summary>
        public void Poll()
        {
            int n;
            try { n = MidiIn.NumberOfDevices; } catch { return; }
            if (n == _lastDeviceCount) return;
            _lastDeviceCount = n;
            if (!Connected || !InputDevices().Contains(InputName)) Connect();
        }

        void AllOff()
        {
            if (_out == null || !IsApc) return;
            foreach (var note in _sent.Keys.ToList()) { try { _out.Send(0x90 | (note << 8)); } catch { } }
            _sent.Clear();
        }

        public void Disconnect()
        {
            try { AllOff(); } catch { }
            try { _in?.Stop(); } catch { }
            try { _in?.Dispose(); } catch { }
            try { _out?.Dispose(); } catch { }
            _in = null; _out = null;
            Status = "getrennt";
        }

        public void Dispose() => Disconnect();
    }
}
