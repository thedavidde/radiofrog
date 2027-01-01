using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Radiofrog.Core
{
    /// <summary>Bounded background polling. No network I/O on the audio/control thread.</summary>
    public class LautfmHistory : IDisposable
    {
        readonly Engine _engine;
        readonly HttpClient _http;
        readonly string _file;
        int _busy;bool _disposed;string _station="";DateTimeOffset _last=DateTimeOffset.MinValue;
        public Func<DateTimeOffset> Clock=()=>DateTimeOffset.UtcNow;
        public LautfmHistory(Engine engine,string dataDirectory,HttpMessageHandler handler=null)
        {
            _engine=engine;_file=Path.Combine(dataDirectory,"station-history.json");
            _http=handler==null?new HttpClient():new HttpClient(handler);
            _http.Timeout=TimeSpan.FromSeconds(10);_http.MaxResponseContentBufferSize=1024*1024;
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("Radiofrog-Beta/1.0.3");
            _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            _http.DefaultRequestHeaders.CacheControl=new CacheControlHeaderValue{NoCache=true};
            _engine.NowPlaying+=Record;
        }
        void Record(TrackInfo track)
        {
            if(track.Type!="music"||!LautfmIntegration.Active(_engine.Settings)||_engine.Rotation.Station.Length==0||!_engine.Streams.Any(s=>LautfmIntegration.IsEncoder(s.Config)&&s.ConnectedSince.HasValue))return;
            _engine.Rotation.Merge(new[]{new RotationPlay{Artist=track.Artist,Title=track.Title,Album=track.Album,At=Clock()}});
        }
        public static List<RotationPlay> Parse(JToken json)
        {
            var result=new List<RotationPlay>();
            var rows=json is JArray a?a.Take(1500):new[]{json}.AsEnumerable();
            foreach(var row in rows) {
                if(row==null||row.Type!=JTokenType.Object)continue;
                string kind=(string)row["type"];if(kind!=null&&kind!="song"&&kind!="live")continue;
                var raw=Regex.Replace((string)row["started_at"]??"",@"([+-]\d{2})(\d{2})$","$1:$2");
                if(!DateTimeOffset.TryParse(raw,CultureInfo.InvariantCulture,DateTimeStyles.AllowWhiteSpaces,out var at))continue;
                var artist=row["artist"]?.Type==JTokenType.Object?(string)row["artist"]?["name"]:(string)row["artist"];
                var album=row["album"]?.Type==JTokenType.Object?(string)row["album"]?["name"]:(string)row["album"];
                string title=(string)row["title"];
                if(string.IsNullOrWhiteSpace(artist)&&kind=="live"&&!string.IsNullOrWhiteSpace(title)) {
                    var parts=Regex.Split(title,@"\s+[–—-]\s+",RegexOptions.None);if(parts.Length==2){artist=parts[0];title=parts[1];}
                }
                if(string.IsNullOrWhiteSpace(artist)||string.IsNullOrWhiteSpace(title))continue;
                result.Add(new RotationPlay{Artist=artist,Title=title,Album=album,At=at});
            }
            return result;
        }
        async Task<JToken> Fetch(string station,string section,DateTimeOffset now)
        {
            // The API redirects unknown query parameters; use its canonical HTTPS endpoint.
            var response=await _http.GetAsync("https://api.laut.fm/station/"+station+"/"+section).ConfigureAwait(false);
            using(response){response.EnsureSuccessStatusCode();return JToken.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));}
        }
        public async Task Refresh(bool force=false)
        {
            if(_disposed||Interlocked.Exchange(ref _busy,1)!=0)return;
            try {
                string station;bool active;lock(_engine.Sync){active=LautfmIntegration.Active(_engine.Settings);station=LautfmIntegration.Station(_engine.Settings);}
                if(_station!=station){_station=station;_engine.Rotation.Reset(station);_last=DateTimeOffset.MinValue;
                    try{var saved=JObject.Parse(File.ReadAllText(_file));if((string)saved["station"]==station)_engine.Rotation.Merge(saved["rows"].ToObject<List<RotationPlay>>());}catch{}
                }
                if(!active||station.Length==0){_engine.Rotation.Status=!active?global::Radiofrog.Core.L.T("laut.fm-Funktionen ausgeschaltet oder kein laut.fm-Encoder eingerichtet."):global::Radiofrog.Core.L.T("laut.fm-Encoder erkannt: bitte den Stationsnamen im Mountpoint oder in den laut.fm-Einstellungen ergänzen.");return;}
                var now=Clock();if(!force&&now-_last<TimeSpan.FromSeconds(30))return;_last=now;
                // Both endpoints matter: last_songs does not include the currently playing song.
                var recent=Fetch(station,"last_songs",now);var current=Fetch(station,"current_song",now);
                List<RotationPlay> rows=new List<RotationPlay>();var errors=new List<string>();
                foreach(var task in new[]{recent,current})try{rows.AddRange(Parse(await task.ConfigureAwait(false)));}catch(Exception ex){errors.Add(ex.Message);}
                string stillStation;lock(_engine.Sync)stillStation=LautfmIntegration.Station(_engine.Settings);
                if(stillStation!=station)return; // Ignore a response from a station selected before an edit.
                if(rows.Count==0&&errors.Count>0)throw new HttpRequestException(string.Join("; ",errors));
                _engine.Rotation.Merge(rows);
                _engine.Rotation.Partial=true;
                if(rows.Count==0)errors.Add(global::Radiofrog.Core.L.T("Die API liefert keine auswertbaren Songdaten; Stationsname oder Live-Metadaten prüfen"));
                _engine.Rotation.Status="Station "+station+": "+_engine.Rotation.Snapshot().Count+global::Radiofrog.Core.L.T(" bekannte Songs. Automatisch geprüft ")+now.ToLocalTime().ToString("HH:mm:ss")+". "+(errors.Count>0?global::Radiofrog.Core.L.T("Ein API-Abruf fehlgeschlagen; vorhandene Daten bleiben berücksichtigt. "):"")+global::Radiofrog.Core.L.T("API-Historie ist ein Ausschnitt; die 3-Stunden-Prüfung kann unvollständig sein.");
                Directory.CreateDirectory(Path.GetDirectoryName(_file));JsonFile.Save(_file,new{station,rows=_engine.Rotation.Snapshot()});
            }
            catch(Exception ex){_engine.Rotation.Status=global::Radiofrog.Core.L.T("laut.fm-Abruf fehlgeschlagen: ")+ex.Message+global::Radiofrog.Core.L.T(". Es wird nur mit gespeichertem Verlauf geprüft; keine vollständige Freigabe.");}
            finally{if(!_disposed)_engine.Post(()=>_engine.UpdateRotationWarnings());Interlocked.Exchange(ref _busy,0);}
        }
        public void Dispose(){_disposed=true;_engine.NowPlaying-=Record;_http.Dispose();}
    }
}
