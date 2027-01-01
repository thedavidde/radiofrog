using System.Linq;
using System;
using System.IO;
using Newtonsoft.Json.Linq;
using Radiofrog.Core;
static partial class T {
 static void LanguageRegressions() {
  string template=Path.Combine(Dir,"language.json");
  var cols=PlaylistColumnIds.Parse("");Check(cols.SequenceEqual(PlaylistColumnIds.Default),"Playlist columns: empty setting gives the default");
  Check(string.Join(",",PlaylistColumnIds.Parse("type, title,bogus,type,len"))=="type,title,len","Playlist columns: unknown and duplicate ids dropped, order kept");
  Check(PlaylistColumnIds.Clean("  ")==""&&PlaylistColumnIds.Clean("len,title")=="len,title","Playlist columns: Clean");
  try {
   L.Configure("en");Check(L.T("Speichern")=="Save","English resource loads and translates");
   var at=DateTimeOffset.UtcNow;
   var track=new TrackInfo{Artist="Artist",Title="Song",Album="Album",Type="music"};
   var item=new PlaylistItem{Track=track};
   var history=new[]{new RotationPlay{Artist="Artist",Title="Song",Album="Album",At=at.AddMinutes(-5)}};
   Check(RotationPlan.Evaluate(new[]{item},history,at)[item.Id].Conflict,"English repeat warning remains a playlist conflict");
   L.ExportTemplate(template);var json=JObject.Parse(File.ReadAllText(template));
   Check(((JObject)json["strings"]).Count>1300,"Complete translation template exported");
   Check(L.ValidateFile(template)=="My translation","Exported template validates");
   bool rejected=false;try{L.ValidateFormat("Title {0}","Title {1}");}catch(InvalidDataException){rejected=true;}
   Check(rejected,"Changed placeholder rejected");
   L.ValidateFormat("{0} and {1}","{1} then {0}");Check(true,"Reordered placeholders accepted");
   json["strings"]=new JObject{["Speichern"]="Guardar"};json["name"]="Custom test";
   File.WriteAllText(template,json.ToString());L.Configure("custom",template);
   Check(L.T("Speichern")=="Guardar"&&L.T("Einstellungen")=="Settings","Custom language with English fallback");
   Check(L.T("My Song Title")=="My Song Title","User content preserved");
   json["strings"]=new JObject{["unknown-machine-command"]="invalid"};File.WriteAllText(template,json.ToString());
   rejected=false;try{L.ValidateFile(template);}catch(InvalidDataException){rejected=true;}Check(rejected,"Unknown translation keys rejected");
  }finally{L.Configure("de");}
  Check(L.T("Speichern")=="Speichern","German restored");
 }
}
