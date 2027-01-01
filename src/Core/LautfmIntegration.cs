using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Radiofrog.Core
{
    public static class LautfmIntegration
    {
        public static string NormalizeStation(string value)
        {
            value=(value??"").Trim().ToLowerInvariant();
            if(value.Length==0)return "";
            if(value.Contains("laut.fm/")) {
                if(!Uri.TryCreate(value.Contains("://")?value:"https://"+value,UriKind.Absolute,out var uri))return "";
                if(uri.Host!="laut.fm"&&uri.Host!="www.laut.fm"&& !uri.Host.EndsWith(".stream.laut.fm"))return "";
                value=uri.AbsolutePath.Trim('/').Split('/')[0];
            }
            return Regex.IsMatch(value,@"^[a-z0-9][a-z0-9-]{0,99}$")?value:"";
        }
        public static string Host(StreamConfig stream)
        {
            string host=(stream?.Host??"").Trim();
            return Uri.TryCreate(host.Contains("://")?host:"http://"+host,UriKind.Absolute,out var uri)?uri.Host.ToLowerInvariant():"";
        }
        public static bool IsEncoder(StreamConfig stream)
        {
            if(stream==null||!stream.Enabled)return false;
            var host=Host(stream);
            return stream.Provider=="lautfm" || (stream.Provider!="generic" && (host=="stream.laut.fm"||host.EndsWith(".stream.laut.fm",StringComparison.Ordinal)||Regex.IsMatch(host,@"^(?:live|source|stream)\d*\.laut\.fm$")));
        }
        public static bool HasEncoder(Settings settings)=>settings?.Streams?.Any(IsEncoder)==true;
        public static bool Active(Settings settings)=>settings!=null&&settings.LautfmFeaturesEnabled&&HasEncoder(settings);
        public static string Station(Settings settings)
        {
            if(!Active(settings))return "";
            foreach(var stream in settings.Streams.Where(IsEncoder)) {
                var host=Host(stream);var m=Regex.Match(host,@"^([a-z0-9-]+)\.stream\.laut\.fm$");
                if(m.Success&&!new[]{"live","stream","source","www"}.Contains(m.Groups[1].Value))return m.Groups[1].Value;
                if(Uri.TryCreate((stream.Host??"").Contains("://")?stream.Host:"http://"+stream.Host,UriKind.Absolute,out var streamUrl)&&streamUrl.AbsolutePath.Trim('/').Length>0) {
                    var fromUrl=NormalizeStation(streamUrl.AbsolutePath.Trim('/').Split('/')[0]);if(fromUrl.Length>0&&fromUrl!="live"&&fromUrl!="stream")return fromUrl;
                }
                var mount=NormalizeStation((stream.Mount??"").Trim('/').Split('?')[0]);
                if(mount.Length>0&&mount!="live"&&mount!="stream")return mount;
            }
            return NormalizeStation(settings.LautfmStation);
        }
    }
}
