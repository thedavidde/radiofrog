using System;
using System.Collections.Generic;
using System.Linq;

namespace Radiofrog.Core
{
    /// <summary>
    /// APC-Farbmodus: Cart-Farben direkt am Controller vergeben – wie mit einem Pinsel.
    /// Ein: Befehl „APC COLORMODE“ (Menü Live, eigene Taste/MIDI-Zeile) oder Shift + Taste rechts 8.
    /// Cart-Bildschirm: die 8×8-Pads zeigen die Cart-Farben, ein Druck färbt die Cart mit dem Pinsel.
    /// Palette-Bildschirm („Farbe wählen“, Taste unten 1): die obersten Pad-Reihen sind die Farben, ein Druck wählt den Pinsel.
    /// Jede Aktion wird per Screenreader angesagt (Farbnamen, Cart-Nummer), damit der Modus ohne Blick auf die LEDs funktioniert.
    /// Die Bedienung der Software selbst ist nie von Farben abhängig: Cart-Farben lassen sich auch im Cart-Dialog wählen.
    /// </summary>
    public sealed class ApcColorMode
    {
        public readonly struct Swatch
        {
            public readonly string Name, Hex; public readonly int Velocity;
            public Swatch(string name, string hex, int velocity) { Name = name; Hex = hex; Velocity = velocity; }
        }

        /// <summary>Die Palette: Namen wie im Cart-Dialog; Velocity = mk2-Farbwert des Pads.</summary>
        public static readonly Swatch[] Palette =
        {
            new Swatch(L.T("Rot"), "#e81123", 5), new Swatch("Orange", "#ff8c00", 9), new Swatch(L.T("Gelb"), "#ffb900", 13),
            new Swatch(L.T("Grün"), "#107c10", 21), new Swatch(L.T("Mintgrün"), "#00cc6a", 29), new Swatch(L.T("Türkis"), "#00b7c3", 37),
            new Swatch(L.T("Blau"), "#0078d4", 45), new Swatch(L.T("Lila"), "#5c2d91", 49), new Swatch("Magenta", "#b4009e", 53),
            new Swatch("Pink", "#e3008c", 57), new Swatch(L.T("Grau"), "#7a7574", 3),
        };

        readonly Engine _e;
        public bool Active { get; private set; }
        /// <summary>false = Cart-Bildschirm, true = Palette-Bildschirm.</summary>
        public bool PaletteScreen { get; private set; }
        /// <summary>Pinsel: Index in <see cref="Palette"/>, −1 = Farbe entfernen.</summary>
        public int Brush { get; private set; }
        public bool Used { get; private set; }
        bool _shift;
        DateTime _testUntil;

        public ApcColorMode(Engine e) { _e = e; }

        public static string BrushName(int brush) => brush < 0 || brush >= Palette.Length ? L.T("ohne Farbe") : Palette[brush].Name;

        public static int IndexOfHex(string hex)
        {
            if (string.IsNullOrEmpty(hex)) return -1;
            for (int i = 0; i < Palette.Length; i++) if (string.Equals(Palette[i].Hex, hex, StringComparison.OrdinalIgnoreCase)) return i;
            return -2; // eigene Farbe, nicht in der Palette
        }

        /// <summary>Name einer beliebigen Farbe: Palettenname oder die nächstliegende Palettenfarbe.</summary>
        public static string NameOf(string hex)
        {
            int i = IndexOfHex(hex);
            if (i >= 0) return Palette[i].Name;
            if (i == -1) return L.T("ohne Farbe");
            return Palette[NearestIndex(hex)].Name;
        }

        public static int NearestIndex(string hex)
        {
            hex = CartSlot.SafeColor(hex);
            if (hex == "") return 3;
            int r = Convert.ToInt32(hex.Substring(1, 2), 16), g = Convert.ToInt32(hex.Substring(3, 2), 16), b = Convert.ToInt32(hex.Substring(5, 2), 16);
            int best = 0; double bd = double.MaxValue;
            for (int i = 0; i < Palette.Length; i++)
            {
                var p = Palette[i].Hex;
                int pr = Convert.ToInt32(p.Substring(1, 2), 16), pg = Convert.ToInt32(p.Substring(3, 2), 16), pb = Convert.ToInt32(p.Substring(5, 2), 16);
                double d = (pr - r) * (pr - r) + (pg - g) * (pg - g) + (pb - b) * (pb - b);
                if (d < bd) { bd = d; best = i; }
            }
            return best;
        }

        public void Set(bool on)
        {
            if (on == Active) return;
            Active = on; PaletteScreen = false; _shift = false;
            if (on)
            {
                Used = true;
                _e.Say("info", L.F("APC-Farbmodus an. Pinsel: {0}. Cart-Taste drücken färbt sie. Untere Tasten: 1 Farbe wählen, 2 Farbe entfernen, 3 Seite zurück, 4 Seite vor, 5 Pinsel ansagen, 8 Beenden.", BrushName(Brush)));
            }
            else _e.Say("info", L.T("APC-Farbmodus aus. Die Tasten steuern wieder die Sendung."));
            _e.Changed();
        }

        public void Toggle() => Set(!Active);

        /// <summary>LED-Test: zeigt etwa 5 Sekunden lang alle Palettenfarben auf dem Grid.</summary>
        public void StartTest()
        {
            _testUntil = DateTime.Now.AddSeconds(5); Used = true;
            _e.Say("info", L.T("LED-Test: Das Grid zeigt jetzt fünf Sekunden lang alle Farben der Palette."));
            _e.Changed();
        }

        /// <summary>
        /// Eingehende MIDI-Nachricht. true = vom Farbmodus verbraucht (dann nichts an die Belegung weitergeben).
        /// Aufruf unter <c>Engine.Sync</c>.
        /// </summary>
        public bool Handle(int status, int d1, int d2, bool mk2)
        {
            int kind = status & 0xF0;
            bool noteOn = kind == 0x90 && d2 > 0, noteOff = kind == 0x80 || (kind == 0x90 && d2 == 0);
            if (kind != 0x90 && kind != 0x80) return false; // Fader (Regler) bleiben immer aktiv
            int shiftNote = ApcMini.ShiftButton(mk2);
            var tb = ApcMini.TrackButtons(mk2); var sb = ApcMini.SceneButtons(mk2);
            if (d1 == shiftNote) { _shift = noteOn; return Active; }
            // Einstieg: Shift + Taste rechts 8 (auch bei ausgeschaltetem Farbmodus)
            if (noteOn && _shift && d1 == sb[7]) { Toggle(); return true; }
            if (!Active) return false;
            if (noteOff) return true;
            if (!noteOn) return true;

            int tbi = Array.IndexOf(tb, d1), sbi = Array.IndexOf(sb, d1);
            if (tbi >= 0)
            {
                switch (tbi)
                {
                    case 0:
                        PaletteScreen = !PaletteScreen;
                        _e.Say("info", PaletteScreen ? L.T("Farbe wählen: Das Grid zeigt die Farben. Pad drücken wählt den Pinsel.") : L.F("Zurück zu den Carts. Pinsel: {0}.", BrushName(Brush)));
                        break;
                    case 1: Brush = -1; PaletteScreen = false; _e.Say("info", L.T("Pinsel: Farbe entfernen. Cart-Tasten setzen die Farbe zurück.")); break;
                    case 2: _e.ExecuteNow("CARTWALL PAGE PREV"); _e.Say("info", L.F("Cart-Seite {0}.", _e.Carts.CurrentPage + 1)); break;
                    case 3: _e.ExecuteNow("CARTWALL PAGE NEXT"); _e.Say("info", L.F("Cart-Seite {0}.", _e.Carts.CurrentPage + 1)); break;
                    case 4: _e.Say("info", L.F("Pinsel: {0}. Cart-Seite {1}.{2}", BrushName(Brush), _e.Carts.CurrentPage + 1, PaletteScreen ? L.T(" Palette ist offen.") : "")); break;
                    case 7: Set(false); return true;
                    default: _e.Say("info", L.T("Diese Taste hat im Farbmodus keine Funktion.")); break;
                }
                _e.Changed();
                return true;
            }
            if (sbi >= 0)
            {
                // Taste rechts 1–8: schnelle Pinselfarben (Rot, Orange, Gelb, Grün, Türkis, Blau, Lila, Pink) – ohne die Palette zu öffnen
                int[] quick = { 0, 1, 2, 3, 5, 6, 7, 9 };
                Brush = quick[sbi]; PaletteScreen = false;
                _e.Say("info", L.F("Pinsel: {0}.", BrushName(Brush)));
                _e.Changed();
                return true;
            }
            if (d1 >= 0 && d1 < 64)
            {
                int cart = ApcMini.NoteCart(d1);
                if (PaletteScreen)
                {
                    int p = cart - 1;
                    if (p >= 0 && p < Palette.Length) { Brush = p; PaletteScreen = false; _e.Say("info", L.F("Pinsel: {0}.", BrushName(Brush))); }
                    else _e.Say("info", L.T("Kein Farbfeld."));
                    _e.Changed();
                    return true;
                }
                Paint(cart);
                return true;
            }
            return true;
        }

        void Paint(int cart)
        {
            int page = _e.Carts.CurrentPage, idx = cart - 1;
            var slot = _e.Carts.Slot(page, idx);
            if (slot == null || slot.IsEmpty) { _e.Say("info", L.F("Cart {0} ist leer.", cart)); return; }
            slot.Color = CartSlot.SafeColor(Brush < 0 ? "" : Palette[Brush].Hex);
            _e.Changed();
            var name = string.IsNullOrWhiteSpace(slot.Title) ? "" : ", " + slot.Title;
            _e.Say("info", L.F("Cart {0}{1}: {2}.", cart, name, BrushName(Brush)));
        }

        static int Mk1Velocity(string hex)
        {
            hex = CartSlot.SafeColor(hex);
            if (hex == "") return 0;
            int r = Convert.ToInt32(hex.Substring(1, 2), 16), g = Convert.ToInt32(hex.Substring(3, 2), 16), b = Convert.ToInt32(hex.Substring(5, 2), 16);
            int max = Math.Max(r, Math.Max(g, b));
            if (max - Math.Min(r, Math.Min(g, b)) < 30) return 5; // Grau → gelb (hell)
            if (r >= g * 1.4 && r >= b) return 3;        // rot
            if (g >= r * 1.2 || b > r) return 1;          // grün (auch Türkis/Blau/Lila → grün als Näherung)
            return 5;                                       // gelb/orange
        }

        static int Pad(bool mk2, int note, string hex, bool blink = false)
        {
            if (string.IsNullOrEmpty(CartSlot.SafeColor(hex))) return 0x90 | (note << 8);
            if (!mk2) return 0x90 | (note << 8) | ((Mk1Velocity(hex) + (blink ? 1 : 0)) << 16);
            int vel = ApcMini.NearestColor(hex);
            return (blink ? 0x9D : 0x96) | (note << 8) | (vel << 16);
        }

        /// <summary>LED-Zustand für den Farbmodus bzw. LED-Test; null = normaler Betrieb.</summary>
        public Dictionary<int, int> Leds(bool mk2)
        {
            bool test = DateTime.Now < _testUntil;
            if (!Active && !test) return null;
            var d = new Dictionary<int, int>();
            for (int n = 0; n < 64; n++) d[n] = 0x90 | (n << 8);
            foreach (var n in ApcMini.TrackButtons(mk2).Concat(ApcMini.SceneButtons(mk2))) d[n] = ApcMini.ButtonMessage(n, ApcMini.Led.Off);
            if (test && !Active)
            {
                for (int p = 0; p < Palette.Length && p < 64; p++) d[ApcMini.CartNote(p + 1)] = Pad(mk2, ApcMini.CartNote(p + 1), Palette[p].Hex);
                return d;
            }
            var tb = ApcMini.TrackButtons(mk2); var sb = ApcMini.SceneButtons(mk2);
            if (PaletteScreen)
            {
                for (int p = 0; p < Palette.Length; p++) d[ApcMini.CartNote(p + 1)] = Pad(mk2, ApcMini.CartNote(p + 1), Palette[p].Hex, blink: p == Brush);
            }
            else
            {
                int page = _e.Carts.CurrentPage;
                for (int c = 1; c <= 64; c++)
                {
                    var slot = _e.Carts.Slot(page, c - 1);
                    if (slot == null || slot.IsEmpty) continue;
                    var hex = CartSlot.SafeColor(slot.Color);
                    d[ApcMini.CartNote(c)] = hex == "" ? (mk2 ? (0x92 | (ApcMini.CartNote(c) << 8) | (3 << 16)) : (0x90 | (ApcMini.CartNote(c) << 8) | (5 << 16))) : Pad(mk2, ApcMini.CartNote(c), hex);
                }
            }
            d[tb[0]] = ApcMini.ButtonMessage(tb[0], PaletteScreen ? ApcMini.Led.Blink : ApcMini.Led.On);
            d[tb[1]] = ApcMini.ButtonMessage(tb[1], Brush < 0 ? ApcMini.Led.Blink : ApcMini.Led.On);
            d[tb[2]] = ApcMini.ButtonMessage(tb[2], ApcMini.Led.On);
            d[tb[3]] = ApcMini.ButtonMessage(tb[3], ApcMini.Led.On);
            d[tb[4]] = ApcMini.ButtonMessage(tb[4], ApcMini.Led.On);
            d[tb[7]] = ApcMini.ButtonMessage(tb[7], ApcMini.Led.Blink);
            for (int i = 0; i < 8; i++) d[sb[i]] = ApcMini.ButtonMessage(sb[i], new[] { 0, 1, 2, 3, 5, 6, 7, 9 }[i] == Brush ? ApcMini.Led.Blink : ApcMini.Led.On);
            return d;
        }
    }

    public sealed partial class Engine
    {
        public ApcColorMode ApcColor => _apcColor ?? (_apcColor = new ApcColorMode(this));
        ApcColorMode _apcColor;

        /// <summary>Gemeinsamer Eingang für MIDI-Nachrichten der Oberflächen: true = der Farbmodus hat sie verbraucht.</summary>
        public bool MidiIntercept(int status, int d1, int d2, bool mk2)
        {
            lock (Sync) return ApcColor.Handle(status, d1, d2, mk2);
        }
    }
}
