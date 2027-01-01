using System;
using System.Linq;

namespace Radiofrog.Core
{
    /// <summary>
    /// Moderation direkt aufnehmen (unabhängig vom Sendungs-Studio): Befehl VOICETRACK RECORD startet und beendet die Aufnahme
    /// über das erste verbundene Mikrofon; die fertige Aufnahme kommt als Moderation in die Playlist, direkt hinter den laufenden
    /// bzw. bereits geladenen Titel.
    /// </summary>
    public sealed partial class Engine
    {
        VoiceRecorder _voice; int _voiceChannel = -1;
        public bool VoiceRecording => _voice != null && _voice.Running;
        public double VoiceSeconds => _voice?.Seconds ?? 0;

        void StopVoiceRecording()
        {
            if (_voiceChannel >= 0 && _voiceChannel < Inputs.Count && ReferenceEquals(Inputs[_voiceChannel].RecordTap, _voice)) Inputs[_voiceChannel].RecordTap = null;
            _voice?.Stop(); _voiceChannel = -1;
        }

        public void VoiceRecordToggle()
        {
            lock (Sync)
            {
                if (VoiceRecording)
                {
                    if (_voiceChannel >= 0 && _voiceChannel < Inputs.Count && ReferenceEquals(Inputs[_voiceChannel].RecordTap, _voice)) Inputs[_voiceChannel].RecordTap = null;
                    var path = _voice.Stop(); _voiceChannel = -1;
                    if (path == null) { Say("warn", global::Radiofrog.Core.L.T("Aufnahme zu kurz oder fehlgeschlagen – nichts gespeichert.")); Changed(); return; }
                    var item = MakeItem(path); var t = item.Track;
                    if (t.Duration <= 0) t.Duration = ProbeDuration(path);
                    t.Type = "voice"; t.CueIn = 0; t.CueOut = -1; t.Intro = -1; t.StartNext = -1;
                    int last = Playlist.FindLastIndex(i => i.State == ItemState.Playing || i.State == ItemState.Loaded);
                    int pending = Playlist.FindIndex(i => i.State == ItemState.Pending);
                    int at = last >= 0 ? last + 1 : pending >= 0 ? pending : Playlist.Count;
                    Insert(at, new[] { item });
                    Changed();
                    Say("info", global::Radiofrog.Core.L.F("Moderation aufgenommen, {0:0.0} Sekunden, an Position {1} in die Playlist eingefügt.", t.Duration, at + 1));
                    return;
                }
                int ch = Inputs.FindIndex(x => x.Connected && x.Number <= 4);
                if (ch < 0) ch = Inputs.FindIndex(x => x.Connected);
                if (ch < 0) { Say("warn", global::Radiofrog.Core.L.T("Kein Mikrofon verbunden. Bitte unter Audio-Eingänge ein Mikrofon einrichten.")); return; }
                if (Inputs[ch].RecordTap != null) { Say("warn", L.T("Dieses Mikrofon wird bereits für eine Moderationsaufnahme verwendet.")); return; }
                if (_voice == null) _voice = new VoiceRecorder(Rate);
                _voiceChannel = ch; _voice.Start();
                Inputs[ch].RecordTap = _voice;
                Changed();
                Say("info", global::Radiofrog.Core.L.F("Aufnahme läuft über {0}. Zum Beenden denselben Befehl noch einmal auslösen.", Inputs[ch].Name));
            }
        }
    }
}
