using System;
using System.Collections.Generic;
using System.Linq;
using Radiofrog.Core;
using Newtonsoft.Json.Linq;
static partial class T
{
    static void HotkeyAndHistoryRegressions()
    {
        Console.WriteLine("Armins Hotkeys, Aufnahme und Stationsverlauf");
        Check(Hotkeys.Normalize(" Alt + f1 ")=="Alt+F1","Alt+F1 mit Leerzeichen normalisiert");
        Check(Hotkeys.Normalize("Strg + F1")=="Ctrl+F1","Strg+F1 als Ctrl+F1 erkannt");
        Check(Hotkeys.Normalize("Windows + F1")=="Win+F1","Windows+F1 als eigene Kombination erkannt");
        Check(Hotkeys.Normalize("r")=="R","Kleines r und großes R identisch");
        Check(Hotkeys.Normalize("Ctrl+Alt+Shift+Win+F24")=="Ctrl+Alt+Shift+Win+F24","Alle Modifier und F24 unterstützt");
        var bindings=new Dictionary<string,string>{{"Alt + f1","CARTWALL 1 START/STOP"},{"Strg+F1","CARTWALL 2 START/STOP"},{"r","RECORD START/STOP"}};
        Check(Hotkeys.TryGet(bindings,"Alt+F1",out var cmd)&&cmd=="CARTWALL 1 START/STOP","Alte Alt-Schreibweise ausführbar");
        Check(Hotkeys.TryGet(bindings,"Ctrl+F1",out cmd)&&cmd=="CARTWALL 2 START/STOP","Deutsche Strg-Schreibweise ausführbar");
        Check(!Hotkeys.TryGet(bindings,"Win+F1",out cmd),"Win+F1 löst nicht Alt+F1 oder F1 aus");
        Check(Enumerable.Range(1,64).All(i=>Engine.KnownCommands.Contains("CARTWALL "+i+" START/STOP")),"Alle 64 Carts stehen zur individuellen Tastenbelegung zur Auswahl");
        Check(Enumerable.Range(1,12).All(i=>Engine.KnownCommands.Contains("CARTWALL PAGE "+i)),"Alle zwölf Cart-Seiten stehen zur direkten Tastenbelegung zur Auswahl");
        var suggested=new Dictionary<string,string>{{"Alt + F1","RECORD ON/OFF"},{"Alt+F2",""}};
        var conflicts=Hotkeys.AddMissing(suggested,Hotkeys.CartPreset(1,false));
        Check(conflicts.SequenceEqual(new[]{"Alt+F1","Alt+F2"})&&suggested["Alt + F1"]=="RECORD ON/OFF"&&suggested["Alt+F2"]=="","Cart-Vorschlag überschreibt weder fremde noch leere bestehende Belegungen");
        Check(Hotkeys.TryGet(suggested,"Alt+F12",out cmd)&&cmd=="CARTWALL 12 START/STOP","F1–F12-Vorschlag erreicht auch Cart 12");
        Hotkeys.AddMissing(suggested,Hotkeys.CartPreset(13,true));
        Check(Hotkeys.TryGet(suggested,"Alt+Umschalt+F4",out cmd)&&cmd=="CARTWALL 16 START/STOP","Alt+Umschalt+F4 kann unabhängig ein weiteres Cart auslösen");
        Check(Hotkeys.AddMissing(suggested,Hotkeys.CartPreset(13,true)).Count==0,"Wiederholter Vorschlag erzeugt keine doppelten Tasten");
        Check(!StatusOutput.Speech("braille")&&StatusOutput.Braille("braille"),"Nur Braille löst keine Sprachausgabe aus");
        Check(StatusOutput.Speech("both")&&StatusOutput.Braille("both")&&!StatusOutput.Braille("speech"),"Ausgabekanäle getrennt wählbar");
        var cfg=new Settings{AutoAnalyze=false};cfg.Recorder.Folder=System.IO.Path.Combine(Dir,"record-hotkey");cfg.Recorder.Format="wav";
        using(var e=new Engine(48000,cfg,new WavDecoders(),new PcmEncoders(),false)){
            e.Log.WriteFiles=false;
            var tone=Tone("cart-page-hotkeys",48000,2,0,2,0,0);e.Carts.Pages[0].Slots[1].Path=tone;e.Carts.Pages[1].Slots[1].Path=tone;
            var notices=new List<string>();e.Notice+=(kind,text)=>notices.Add(text);
            Check(e.ExecuteNow("CARTWALL 2 START/STOP")&&e.Carts.TryGetPlaying(0,1,out _,out _),"Cart 2 startet direkt auf der aktiven ersten Seite");
            Check(e.ExecuteNow("CARTWALL PAGE 2")&&e.Carts.CurrentPage==1&&notices.Any(n=>n.Contains("2")),"Direkter Seitenwechsel wird bestätigt");
            Check(e.ExecuteNow("CARTWALL 2 START/STOP")&&e.Carts.TryGetPlaying(1,1,out _,out _)&&e.Carts.TryGetPlaying(0,1,out _,out _),"Dasselbe Kürzel startet Cart 2 der neuen Seite und stoppt die alte Seite nicht");
            e.Settings.CartPages=2;
            e.ExecuteNow("CARTWALL PAGE NEXT");Check(e.Carts.CurrentPage==0,"Seitenkürzel wechseln nur zwischen eingerichteten Seiten");
            e.ExecuteNow("CARTWALL PAGE PREV");Check(e.Carts.CurrentPage==1,"Vorige Seite umschließt nur die eingerichteten Seiten");
            Check(!e.ExecuteNow("CARTWALL PAGE 3")&&e.Carts.CurrentPage==1,"Nicht eingerichtete Seite wird abgewiesen statt unbemerkt gewählt");
            e.Carts.StopAll(true);
            foreach(var alias in new[]{"RECORD START/STOP","record/record stop","RECORD","AUFNAHME START/STOP","RECORD ON/OFF"}){
                Check(e.ExecuteNow(alias)&&e.Recorder.Running,"Aufnahme startet: "+alias);
                e.ExecuteNow(alias);Check(!e.Recorder.Running,"Aufnahme stoppt: "+alias);
            }
        }
        var now=DateTimeOffset.UtcNow;
        var plays=LautfmHistory.Parse(JArray.Parse("[{\"type\":\"live\",\"title\":\"Band - Ein Song\",\"started_at\":\""+now.AddMinutes(-5).ToString("yyyy-MM-dd HH:mm:ss zzz")+"\"},{\"type\":\"ad\",\"title\":\"Werbung\",\"started_at\":\""+now.ToString("o")+"\"}]"));
        Check(plays.Count==1&&plays[0].Artist=="Band"&&plays[0].Title=="Ein Song","Live-Metadaten erkannt, Werbung ausgeschlossen");
        Check(RotationRules.TitleKey("Ein Song [Radio Edit]")==RotationRules.TitleKey("Ein Song - Radio Edit"),"Radio-Edit-Varianten erkannt");
        Check(RotationRules.SameArtist("Band feat. Gast","Band"),"Gastinterpret verhindert Titelabgleich nicht");
        var song=new TrackInfo{Artist="Band",Title="Ein Song",Album="Album",Duration=180};
        var plan=RotationPlan.Evaluate(new[]{new PlaylistItem{Id="long",Track=new TrackInfo{Artist="Andere",Title="Lang",Album="Andere",Duration=14400}},new PlaylistItem{Id="repeat",Track=song}},plays,now);
        Check(plan["repeat"].Conflict,"Kürzlich gespielter Titel auch weit unten in langer Playlist rot markiert");
        cfg.Streams.Add(new StreamConfig{Host="https://live2.laut.fm/echte-station",Mount="/live"});
        Check(LautfmIntegration.Active(cfg)&&LautfmIntegration.Station(cfg)=="echte-station","Live-Encoder mit Station im Hostpfad erkannt");
    }
}
