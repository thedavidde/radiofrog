using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
namespace Radiofrog.Core
{
    /// <summary>Only explicit application messages pass through here; user titles, paths and command IDs stay untouched.</summary>
    public static class L
    {
        public const int MaxBytes=2*1024*1024;
        static readonly object Gate=new object();
        static Dictionary<string,string> _strings=new Dictionary<string,string>(StringComparer.Ordinal);
        static Dictionary<string,string> _english;
        public static string Language {get;private set;}="de";
        public static string Name {get;private set;}="Deutsch";
        public static string StartupError {get;private set;}="";
        public static string CustomPath=>Path.Combine(Settings.Dir,"translations","custom.json");
        public static string T(string source) {if(source==null)return null;lock(Gate)return _strings.TryGetValue(source,out var value)?value:source;}
        public static string F(string source,params object[] arguments)=>string.Format(CultureInfo.CurrentCulture,T(source),arguments);
        public static void Bootstrap()
        {
            string language="de";
            try {
                if(File.Exists(Settings.FilePath)&&new FileInfo(Settings.FilePath).Length<=MaxBytes)language=(string)JObject.Parse(File.ReadAllText(Settings.FilePath))["Language"]??"de";
                else language=(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="en"||SystemLocale().StartsWith("en",StringComparison.OrdinalIgnoreCase))?"en":"de";
                Configure(language);
            }catch(Exception ex){Configure("de");StartupError="Sprachdatei konnte nicht geladen werden: "+ex.Message;}
        }
        /// <summary>Linux: Sprache wie die Desktopumgebung (LC_ALL vor LC_MESSAGES vor LANG).</summary>
        static string SystemLocale()
        {
            foreach(var name in new[]{"LC_ALL","LC_MESSAGES","LANG"}){var v=Environment.GetEnvironmentVariable(name);if(!string.IsNullOrEmpty(v)&&v!="C"&&!v.StartsWith("C.")&&v!="POSIX")return v;}
            return "";
        }
        static Dictionary<string,string> English()
        {
            lock(Gate){if(_english!=null)return _english;
                using(var stream=typeof(L).Assembly.GetManifestResourceStream("i18n.en.json")) {
                    if(stream==null)throw new InvalidDataException("English language resource missing.");
                    using(var reader=new StreamReader(stream))_english=Read(reader.ReadToEnd(),false).Strings;
                }return _english;
            }
        }
        public static void Configure(string language,string customPath=null)
        {
            Dictionary<string,string> next;string name;
            if(language=="en"){next=new Dictionary<string,string>(English(),StringComparer.Ordinal);name="English";}
            else if(language=="custom") {var pack=ReadFile(customPath??CustomPath);next=pack.Base=="en"?new Dictionary<string,string>(English(),StringComparer.Ordinal):new Dictionary<string,string>(StringComparer.Ordinal);foreach(var item in pack.Strings)next[item.Key]=item.Value;name=pack.Name;}
            else{language="de";next=new Dictionary<string,string>(StringComparer.Ordinal);name="Deutsch";}
            lock(Gate){_strings=next;Language=language;Name=name;}
        }
        sealed class Pack {public string Name,Base;public Dictionary<string,string> Strings;}
        static Pack ReadFile(string path){if(!File.Exists(path)||new FileInfo(path).Length>MaxBytes)throw new InvalidDataException("Sprachdatei fehlt oder ist größer als 2 MiB.");return Read(File.ReadAllText(path),true);}
        static Pack Read(string json,bool knownKeys)
        {
            JObject root;
            using(var reader=new JsonTextReader(new StringReader(json)){MaxDepth=8,DateParseHandling=DateParseHandling.None})root=JObject.Load(reader,new JsonLoadSettings{DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error});
            if(root.Value<int?>("formatVersion")!=1||!(root["strings"] is JObject strings))throw new InvalidDataException("Ungültiges Sprachdateiformat (Version 1 und strings erforderlich).");
            string name=root.Value<string>("name"),baseLanguage=root.Value<string>("baseLanguage")??"de";
            if(string.IsNullOrWhiteSpace(name)||name.Length>80||name.Any(char.IsControl)||!(baseLanguage=="de"||baseLanguage=="en"))throw new InvalidDataException("Ungültiger Sprachname oder Basissprache.");
            if(strings.Count>10000)throw new InvalidDataException("Zu viele Spracheinträge (maximal 10000).");
            var result=new Dictionary<string,string>(StringComparer.Ordinal);var known=knownKeys?English():null;
            foreach(var property in strings.Properties()){
                if(property.Name.Length>16000||property.Value.Type!=JTokenType.String)throw new InvalidDataException("Sprachwerte müssen Texte sein.");
                string value=property.Value.Value<string>();if(string.IsNullOrWhiteSpace(value)||value.Length>20000||value.Contains("\0"))throw new InvalidDataException("Leerer oder ungültiger Übersetzungstext: "+property.Name);
                if(known!=null&&!known.ContainsKey(property.Name))throw new InvalidDataException("Unbekannter Übersetzungsschlüssel: "+property.Name);
                ValidateFormat(property.Name,value);result.Add(property.Name,value);
            }
            return new Pack{Name=name,Base=baseLanguage,Strings=result};
        }
        static string[] Placeholders(string value)
        {
            // Escaped braces are literal characters, not placeholders.
            var clean=value.Replace("{{","").Replace("}}","");return Regex.Matches(clean,@"\{([0-9]+)(?:,-?[0-9]+)?(?::[^{}]*)?\}").Cast<Match>().Select(m=>m.Groups[1].Value).OrderBy(x=>x,StringComparer.Ordinal).ToArray();
        }
        public static void ValidateFormat(string source,string translated)
        {
            var before=Placeholders(source);var after=Placeholders(translated);
            if(!before.SequenceEqual(after))throw new InvalidDataException("Platzhalter fehlen oder wurden verändert: "+source);
            if(before.Length==0)return;
            int max=before.Select(x=>int.Parse(x,CultureInfo.InvariantCulture)).Max();if(max>63)throw new InvalidDataException("Ungültiger Platzhalter.");
            try{string.Format(CultureInfo.InvariantCulture,translated,Enumerable.Repeat<object>(new Placeholder(),max+1).ToArray());}catch(FormatException){throw new InvalidDataException("Ungültige Platzhalter-Syntax: "+source);}
        }
        sealed class Placeholder:IFormattable {public string ToString(string format,IFormatProvider provider)=>"";}
        public static string ValidateFile(string source)=>ReadFile(source).Name;
        public static void Import(string source)
        {
            var pack=ReadFile(source);Directory.CreateDirectory(Path.GetDirectoryName(CustomPath));
            // One validated local pack, replaced atomically; no executable code or remote loading.
            JsonFile.Save(CustomPath,new{formatVersion=1,language="custom",name=pack.Name,baseLanguage=pack.Base,strings=pack.Strings});
        }
        public static void ExportTemplate(string target)
        {
            var template=new{formatVersion=1,language="custom",name="My translation",baseLanguage="en",strings=English()};
            ProductionProject.AtomicFile(target,path=>File.WriteAllText(path,JsonConvert.SerializeObject(template,Formatting.Indented)));
        }
    }
}
