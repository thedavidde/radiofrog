using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Radiofrog.Core
{
    public static class Hotkeys
    {
        public static string Normalize(string value)
        {
            if(string.IsNullOrWhiteSpace(value))return null;
            var raw=Regex.Replace(value.Trim(),@"\s+","");string key;string prefix;
            if(raw.EndsWith("+")){key="+";prefix=raw.TrimEnd('+');}else{int split=raw.LastIndexOf('+');key=raw.Substring(split+1);prefix=split<0?"":raw.Substring(0,split);}
            bool ctrl=false,alt=false,shift=false,win=false;
            foreach(var part in prefix.Split(new[]{'+'},StringSplitOptions.RemoveEmptyEntries))switch(part.ToLowerInvariant()){
                case "ctrl":case "control":case "strg":ctrl=true;break;
                case "alt":alt=true;break;case "shift":case "umschalt":shift=true;break;
                case "win":case "windows":case "meta":case "super":win=true;break;default:return null;
            }
            string lower=key.ToLowerInvariant();
            switch(lower){case "leertaste":case "spacebar":case "space":key="Space";break;case "esc":case "escape":key="Escape";break;case "return":case "eingabe":case "enter":key="Enter";break;case "entf":case "delete":key="Delete";break;case "left":case "arrowleft":key="ArrowLeft";break;case "right":case "arrowright":key="ArrowRight";break;case "up":case "arrowup":key="ArrowUp";break;case "down":case "arrowdown":key="ArrowDown";break;default:if(key.Length==1)key=key.ToUpperInvariant();else if(Regex.IsMatch(key,@"^[fF]([1-9]|1[0-9]|2[0-4])$"))key=key.ToUpperInvariant();else if(!Regex.IsMatch(key,@"^[A-Za-z][A-Za-z0-9]*$"))return null;break;}
            if(new[]{"ctrl","control","alt","shift","win","windows","strg"}.Contains(key.ToLowerInvariant()))return null;
            return (ctrl?"Ctrl+":"")+(alt?"Alt+":"")+(shift?"Shift+":"")+(win?"Win+":"")+key;
        }
        public static bool TryGet(IDictionary<string,string> keys,string combo,out string command)
        {
            command=null;var target=Normalize(combo);if(target==null||keys==null)return false;
            if(keys.TryGetValue(target,out var exact)&&!string.IsNullOrWhiteSpace(exact)){command=exact;return true;}
            foreach(var pair in keys)if(string.Equals(Normalize(pair.Key),target,StringComparison.OrdinalIgnoreCase)&&!string.IsNullOrWhiteSpace(pair.Value)){command=pair.Value;return true;}
            return false;
        }

        /// <summary>Add a suggested layout without replacing any existing user assignment.</summary>
        public static List<string> AddMissing(IDictionary<string, string> keys, IEnumerable<KeyValuePair<string, string>> suggestions)
        {
            var conflicts = new List<string>();
            foreach (var pair in suggestions)
            {
                string combo = Normalize(pair.Key);
                if (combo == null) throw new ArgumentException("Invalid preset shortcut");
                var occupied = keys.Where(p => string.Equals(Normalize(p.Key), combo, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (occupied.Length > 0) { if (occupied.Any(p => !string.Equals((p.Value ?? "").Trim(), pair.Value.Trim(), StringComparison.OrdinalIgnoreCase))) conflicts.Add(combo); }
                else keys[combo] = pair.Value;
            }
            return conflicts;
        }
        public static IEnumerable<KeyValuePair<string, string>> CartPreset(int firstCart, bool shift)
        {
            if (firstCart < 1 || firstCart + 11 > 64) throw new ArgumentOutOfRangeException(nameof(firstCart));
            return Enumerable.Range(0, 12).Select(i => new KeyValuePair<string, string>((shift ? "Alt+Shift+F" : "Alt+F") + (i + 1), "CARTWALL " + (firstCart + i) + " START/STOP"));
        }
    }
    public static class StatusOutput
    {
        public static bool Speech(string mode)=>mode!="braille";
        public static bool Braille(string mode)=>mode=="both"||mode=="braille";
    }
}
