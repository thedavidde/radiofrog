"""MIDI-Controller (AKAI APC mini mk1/mk2 oder anderer) über ALSA mit mido/python-rtmidi.
Eingehende Nachrichten gehen roh an die Engine (Belegung und Lernen dort, wie unter Windows), die Engine schickt die LEDs."""
from gi.repository import GLib
from kit import T


def detect(name):
    n = (name or '').lower()
    if 'apc' not in n or 'mini' not in n:
        return None
    return 'mk2' in n or 'mkii' in n or 'mk 2' in n


class Midi:
    def __init__(self, app):
        self.app = app
        self.cfg = {}
        self.inp = self.out = None
        self.in_name = ''
        self.sent = {}
        self.names = None
        self.status = T('kein Gerät')
        try:
            import mido
            mido.set_backend('mido.backends.rtmidi')
            self.mido = mido
        except Exception as ex:  # ohne python3-rtmidi kein MIDI, Sendung läuft trotzdem
            self.mido = None
            self.status = T('MIDI nicht verfügbar: ') + str(ex)
        GLib.timeout_add(3000, self.poll)

    def configure(self, cfg):
        old = self.cfg
        self.cfg = dict(cfg or {})
        if any(old.get(k) != self.cfg.get(k) for k in ('Profile', 'InputDevice', 'OutputDevice', 'Leds')) or not old:
            self.reconnect()

    def lists(self):
        if not self.mido:
            return [], []
        try:
            return [n for n in self.mido.get_input_names() if 'Midi Through' not in n], [n for n in self.mido.get_output_names() if 'Midi Through' not in n]
        except Exception:
            return [], []

    @staticmethod
    def pick(names, wanted):
        if wanted:
            for n in names:
                if n.lower() == wanted.lower():
                    return n
            return next((n for n in names if wanted.lower() in n.lower()), None)
        return next((n for n in names if detect(n) is not None), None)

    def close(self):
        for p in (self.inp, self.out):
            try:
                if p:
                    p.close()
            except Exception:
                pass
        self.inp = self.out = None

    def reconnect(self):
        self.close()
        self.sent = {}
        ins, outs = self.lists()
        self.names = (tuple(ins), tuple(outs))
        cfg = self.cfg
        profile = cfg.get('Profile') or 'auto'
        apc = mk2 = False
        if not self.mido:
            pass
        elif profile == 'none':
            self.status = T('aus')
        else:
            name = self.pick(ins, cfg.get('InputDevice'))
            if not name:
                self.status = T('kein APC mini gefunden') if not cfg.get('InputDevice') else '„' + cfg['InputDevice'] + T('“ nicht angeschlossen')
            else:
                try:
                    self.inp = self.mido.open_input(name, callback=self.message)
                    self.in_name = name
                except Exception as ex:
                    self.inp = None
                    self.status = 'MIDI-Eingang belegt? ' + str(ex) + ' (Anderes MIDI-Programm geschlossen?)'
                if self.inp:
                    d = detect(name)
                    apc = profile in ('apcmini', 'apcmini2') or (profile == 'auto' and d is not None)
                    mk2 = profile == 'apcmini2' or (profile == 'auto' and d is True)
                    out = self.pick(outs, cfg.get('OutputDevice') or name.split(':')[0])
                    if out and cfg.get('Leds', True):
                        try:
                            self.out = self.mido.open_output(out)
                        except Exception:
                            self.out = None
                    self.status = name + ((' (mk2)' if mk2 else ' (mk1)') if apc else '') + (T(' · LEDs: kein Ausgang') if self.out is None and cfg.get('Leds', True) else '')
        self.app.send(type='midi.status', connected=self.inp is not None, status=self.status, inputs=ins, outputs=outs, apc=apc, mk2=mk2)

    def message(self, m):
        b = m.bytes()
        if not b or b[0] >= 0xF0:
            return
        d1 = b[1] if len(b) > 1 else 0
        d2 = b[2] if len(b) > 2 else 0
        # aus dem MIDI-Thread direkt an die Engine (Schreiben ist abgesichert) – kein Umweg über die Oberfläche
        self.app.send(type='midi.raw', status=b[0], data1=d1, data2=d2)

    def leds(self, pairs):
        if not self.out:
            return
        for note, raw in pairs:
            if self.sent.get(note) == raw:
                continue
            try:
                self.out.send(self.mido.Message.from_bytes([raw & 0xFF, (raw >> 8) & 0x7F, (raw >> 16) & 0x7F]))
                self.sent[note] = raw
            except Exception:
                self.close()
                self.status = T('Verbindung verloren')
                self.app.send(type='midi.status', connected=False, status=self.status, inputs=[], outputs=[], apc=False, mk2=False)
                return

    def poll(self):
        """Alle paar Sekunden: abgezogen/angesteckt?"""
        if self.app.closing:
            return False
        ins, outs = self.lists()
        if (tuple(ins), tuple(outs)) != self.names:
            if self.inp is None or self.in_name not in ins:
                self.reconnect()
            else:
                self.names = (tuple(ins), tuple(outs))
                self.app.send(type='midi.status', connected=True, status=self.status, inputs=ins, outputs=outs,
                              apc=detect(self.in_name) is not None or (self.cfg.get('Profile') or '').startswith('apcmini'),
                              mk2=(self.cfg.get('Profile') == 'apcmini2') or ((self.cfg.get('Profile') or 'auto') == 'auto' and detect(self.in_name) is True))
        return True
