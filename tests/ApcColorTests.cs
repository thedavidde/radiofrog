using System;
using System.Collections.Generic;
using System.Linq;
using Radiofrog.Core;

static partial class T
{
    /// <summary>APC-Farbmodus: Pinsel wählen, Carts färben, LEDs, Beenden – alles wie am Gerät per Note-On.</summary>
    static void ApcColorRegressions()
    {
        Console.WriteLine("APC-Farbmodus");
        var notices = new List<string>();
        using var e = new Engine(48000, new Settings { AutoAnalyze = false, Normalize = false, Agc = false }, new WavDecoders(), new PcmEncoders(), false);
        e.Log.WriteFiles = false; e.Notice += (k, t) => notices.Add(t);
        e.Carts.Pages[0].Slots[0] = new CartSlot { Path = Tone("apc-1", 48000, 2, 0, 1, 0, 0), Title = "Jingle Start", Color = "#e81123" };
        e.Carts.Pages[0].Slots[8] = new CartSlot { Path = Tone("apc-9", 48000, 2, 0, 1, 0, 0), Title = "Applaus" };
        foreach (var mk2 in new[] { false, true })
        {
            notices.Clear();
            var shift = ApcMini.ShiftButton(mk2); var tb = ApcMini.TrackButtons(mk2); var sb = ApcMini.SceneButtons(mk2);
            bool Press(int note) { var a = e.MidiIntercept(0x90, note, 127, mk2); e.MidiIntercept(0x80, note, 0, mk2); return a; }
            string tag = mk2 ? "mk2" : "mk1";
            Check(!e.MidiIntercept(0x90, ApcMini.CartNote(1), 127, mk2), tag + ": Ohne Farbmodus bleiben Pads unberührt (Belegung greift)");
            e.MidiIntercept(0x80, ApcMini.CartNote(1), 0, mk2);
            e.MidiIntercept(0x90, shift, 127, mk2); Press(sb[7]); e.MidiIntercept(0x80, shift, 0, mk2);
            Check(e.ApcColor.Active && notices.Any(n => n.Contains("Farbmodus an")), tag + ": Shift + Taste rechts 8 schaltet den Farbmodus ein und sagt es an");
            Check(Press(sb[5]) && e.ApcColor.Brush == 6 && notices.Any(n => n.Contains("Pinsel: Blau")), tag + ": Taste rechts 6 wählt Blau");
            Check(Press(ApcMini.CartNote(1)) && e.Carts.Slot(0, 0).Color == "#0078d4" && notices.Any(n => n.Contains("Cart 1, Jingle Start: Blau")), tag + ": Pad färbt die Cart und sagt Cart und Farbe an");
            Check(Press(ApcMini.CartNote(5)) && notices.Any(n => n.Contains("Cart 5 ist leer")), tag + ": Leere Carts werden nicht gefärbt");
            Press(tb[1]);
            Check(e.ApcColor.Brush == -1 && Press(ApcMini.CartNote(9)) && e.Carts.Slot(0, 8).Color == "", tag + ": Pinsel „Farbe entfernen“ löscht die Farbe");
            Press(tb[0]);
            Check(e.ApcColor.PaletteScreen, tag + ": Untere Taste 1 öffnet die Palette");
            var pal = e.ApcColor.Leds(mk2);
            Check(pal != null && pal.Count >= 80 && pal[ApcMini.CartNote(1)] != (0x90 | (ApcMini.CartNote(1) << 8)), tag + ": Palette zeigt Farben auf dem Grid");
            Press(ApcMini.CartNote(4));
            Check(!e.ApcColor.PaletteScreen && ApcColorMode.BrushName(e.ApcColor.Brush) == ApcColorMode.Palette[3].Name && e.MidiIntercept(0xB0, 48, 64, mk2) == false, tag + ": Palettenfeld wählt den Pinsel; Fader bleiben aktiv");
            Press(tb[7]);
            Check(!e.ApcColor.Active && notices.Any(n => n.Contains("Farbmodus aus")), tag + ": Taste unten 8 beendet den Modus");
            var back = ApcFeedback.Compute(e, mk2);
            Check(back.Count >= 80 && Enumerable.Range(0, 64).All(back.ContainsKey), tag + ": Nach dem Modus löscht Radiofrog alle Zusatz-LEDs");
        }
        e.ExecuteNow("APC COLORMODE ON"); Check(e.ApcColor.Active, "Befehl APC COLORMODE ON schaltet ein");
        e.ExecuteNow("APC COLORMODE OFF"); Check(!e.ApcColor.Active, "Befehl APC COLORMODE OFF schaltet aus");
        e.ExecuteNow("APC TEST"); Check(e.ApcColor.Leds(true) != null, "LED-Test zeigt die Palette");
        Check(ApcColorMode.NameOf("#0078d4") == ApcColorMode.Palette[6].Name && ApcColorMode.NameOf("") == "ohne Farbe", "Farbnamen: Palette und „ohne Farbe“");
    }
}
