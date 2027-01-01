using System;
using System.Collections.Generic;
using System.Linq;

namespace Radiofrog.Core
{
    public sealed class RotationAssessment
    {
        public string Warning = "", Note = "";
        public bool Conflict => Warning.Length > 0;
    }
    public static class RotationPlan
    {
        public static Dictionary<string, RotationAssessment> Evaluate(IEnumerable<PlaylistItem> items, IEnumerable<RotationPlay> history, DateTimeOffset start,DateTimeOffset? historyAt=null)
        {
            var recent=history.ToList();
            var rows=recent.OrderBy(p=>p.At).ToList();
            var result=new Dictionary<string,RotationAssessment>();
            var at=start;
            foreach(var it in items)
            {
                if(it.Track==null || (it.State!=ItemState.Pending && it.State!=ItemState.Loaded)) continue;
                rows.RemoveAll(p=>p.At<=at.AddHours(-3));
                var findings=RotationRules.Details(it.Track,rows,at);
                // Stable finding codes keep warning classification independent of translation wording.
                var recentRepeat=RotationRules.Details(it.Track,recent,historyAt??start).Where(x=>x.Code=="repeat");
                findings=findings.Concat(recentRepeat).GroupBy(x=>x.Code+"|"+x.Text).Select(g=>g.First()).ToList();
                if(rows.Any(p=>p.At>=start&&p.At<=at&&RotationRules.SameArtist(p.Artist,it.Track.Artist)&&RotationRules.TitleKey(p.Title)==RotationRules.TitleKey(it.Track.Title)))
                    foreach(var finding in findings.Where(x=>x.Code=="repeat"))finding.Text=L.T("Dieser Titel ist zuvor bereits in der Playlist geplant (3-Stunden-Fenster).");
                result[it.Id]=new RotationAssessment {
                    Warning=string.Join(" ",findings.Where(x=>x.Conflict).Select(x=>x.Text).Distinct()),
                    Note=string.Join(" ",findings.Where(x=>!x.Conflict).Select(x=>x.Text).Distinct()) };
                if(it.Track.Type=="music") rows.Add(new RotationPlay {Artist=it.Track.Artist,Title=it.Track.Title,Album=it.Track.Album,At=at});
                double seconds=it.Track.AirLength;
                if(!double.IsNaN(seconds)&&!double.IsInfinity(seconds)) at=at.AddSeconds(Math.Max(0,Math.Min(seconds,86400)));
            }
            return result;
        }
    }
    public sealed partial class Engine
    {
        int _rotationCheckedRevision=-1, _rotationCheckedHistory=-1;
        DateTime _rotationCheckedAt=DateTime.MinValue;
        /// <summary>Runs on the engine queue, never performs network I/O. Colors refresh on edit/history change and while time advances.</summary>
        public void UpdateRotationWarnings(bool force=false)
        {
            var now=DateTime.UtcNow;int historyRevision=Rotation.Revision;
            if(!force && _rotationCheckedRevision==Revision && _rotationCheckedHistory==historyRevision && now-_rotationCheckedAt<TimeSpan.FromSeconds(15)) return;
            var at=DateTimeOffset.UtcNow;
            double remaining=Players.Where(p=>p.IsOnAir&&p.Track!=null).Select(p=>Math.Max(0,p.Track.EffectiveStartNext-p.Position)).DefaultIfEmpty(0).Max();
            at=at.AddSeconds(remaining);
            var plan=(!LautfmIntegration.Active(Settings)||Rotation.Station.Length==0) ? new Dictionary<string,RotationAssessment>() : RotationPlan.Evaluate(Playlist,Rotation.Snapshot(),at,DateTimeOffset.UtcNow);
            bool changed=false;
            foreach(var it in Playlist)
            {
                plan.TryGetValue(it.Id,out var assessment);
                string warning=assessment?.Warning??"",note=assessment?.Note??"";
                if(it.RotationWarning!=warning || it.RotationNote!=note) {it.RotationWarning=warning;it.RotationNote=note;changed=true;}
            }
            if(changed)Changed();
            _rotationCheckedRevision=Revision;_rotationCheckedHistory=historyRevision;_rotationCheckedAt=now;
        }
    }
}
