using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Lilt {
    [DataContract]
    internal sealed class LrcRecord {
        [DataMember] public string trackName { get; set; }
        [DataMember] public string artistName { get; set; }
        [DataMember] public string albumName { get; set; }
        [DataMember] public string syncedLyrics { get; set; }
        [DataMember] public string plainLyrics { get; set; }
        [DataMember] public double? duration { get; set; }
        [DataMember] public bool instrumental { get; set; }
    }

    internal sealed class OnlineResult {
        public List<Cue> Lines = new List<Cue>();
        public string Message = "";
        public string Plain;
        public bool Temporary;
        public bool Instrumental;
        public string Source;
        public string VideoId;
        public UnisonAuthor Submitter;
    }
    [DataContract]
    internal sealed class PlainReply { [DataMember] public string lyrics { get; set; } }

    internal sealed class OnlineLyrics {
        static readonly HttpClient sharedClient = CreateClient();
        readonly HttpClient client;
        public OnlineLyrics(HttpClient http=null) { client=http ?? sharedClient; }
        readonly Dictionary<string, CacheEntry> recent = new Dictionary<string, CacheEntry>();
        readonly Dictionary<string,DateTimeOffset> rateLimits=new Dictionary<string,DateTimeOffset>();
        sealed class CacheEntry { public OnlineResult Result; public DateTimeOffset Expires; }

        internal static HttpClient CreateClient(HttpMessageHandler handler=null) {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var http = new HttpClient(handler ?? new HttpClientHandler { AutomaticDecompression=DecompressionMethods.GZip | DecompressionMethods.Deflate });
            http.BaseAddress=new Uri("https://lrclib.net/api/");
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Lilt-Spotify-Widget/1.2 (personal Windows desktop widget)");
            http.Timeout=TimeSpan.FromSeconds(10);
            http.MaxResponseContentBufferSize=2*1024*1024;
            return http;
        }
        internal static string Key(Track t,int duration) {
            return string.Join("\0",new[]{t.Artist,t.Title,t.Album,duration.ToString(CultureInfo.InvariantCulture)});
        }
        internal static string Normal(string value) {
            return string.Join(" ",(value ?? "").Normalize(NormalizationForm.FormC).Trim().Split((char[])null,StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
        }
        static readonly Regex tags=new Regex(@"\s*[\[(]\s*(?:from\b|official\s+(?:audio|video)|(?:\d{4}\s+)?remaster(?:ed)?\b|feat\.?\s|ft\.?\s)[^\])]*[\])]|
            \s+[-–—]\s*(?:from\b|official\s+(?:audio|video)|(?:\d{4}\s+)?remaster(?:ed)?\b).*$
            |\s+(?:feat\.|ft\.|featuring)\s+.*$",RegexOptions.IgnoreCase|RegexOptions.IgnorePatternWhitespace|RegexOptions.Compiled);
        internal static string Clean(string value) {
            string original=(value??"").Trim(),clean=tags.Replace(original,"").Trim();
            return clean.Length==0 ? original : clean;
        }
        static string Fold(string value) { return Regex.Replace(Normal(Clean(value)),@"[^\p{L}\p{M}\p{N}]+"," ").Trim(); }
        static bool Similar(string a,string b) {
            if(a==b) return a.Length>0;
            if(a.Length<6 || b.Length<6 || Math.Abs(a.Length-b.Length)>1 || Math.Max(a.Length,b.Length)>160) return false;
            // Permit one spelling error in a long title. Keep artist and runtime checks independent.
            int i=0,j=0,edits=0;
            while(i<a.Length && j<b.Length) {
                if(a[i]==b[j]) { i++; j++; continue; }
                if(++edits>1) return false;
                if(a.Length>=b.Length) i++;
                if(b.Length>=a.Length) j++;
            }
            return edits+(a.Length-i)+(b.Length-j)<=1;
        }
        internal static OnlineResult Match(IEnumerable<LrcRecord> rows,Track song,int seconds) {
            var artist=Fold(song.Artist); var title=Fold(song.Title); var album=Normal(song.Album);
            var eligible=rows.Where(r=>r!=null && (Fold(r.artistName)==artist ||
                (r.artistName??"").Split(',',';','/').Any(name=>Fold(name)==artist)) &&
                Similar(Fold(r.trackName),title) && (seconds>0 ? r.duration>0 && Math.Abs(r.duration.Value-seconds)<=4 : album!="" && Normal(r.albumName)==album))
                .OrderBy(r=>Math.Abs(r.duration.GetValueOrDefault()-seconds)).ThenByDescending(r=>Fold(r.trackName)==title)
                .ThenByDescending(r=>album!="" && Normal(r.albumName)==album).ToList();
            foreach(var record in eligible) {
                if(string.IsNullOrWhiteSpace(record.syncedLyrics) || record.instrumental) continue;
                var lines=Lyrics.Parse(record.syncedLyrics);
                if(lines.Any(l=>!string.IsNullOrWhiteSpace(l.Words)))
                    return new OnlineResult { Lines=lines, Source="LRCLIB" };
            }
            var plain=eligible.FirstOrDefault(r=>!r.instrumental && !string.IsNullOrWhiteSpace(r.plainLyrics));
            if(plain!=null) return new OnlineResult { Plain=plain.plainLyrics.Trim(), Source="LRCLIB" };
            if(eligible.Count>0 && eligible.All(r=>r.instrumental))
                return new OnlineResult { Instrumental=true };
            return new OnlineResult();
        }
        async Task<T> Read<T>(string route,CancellationToken token) where T:class {
            var uri=new Uri(client.BaseAddress,route);
            DateTimeOffset until;
            if(rateLimits.TryGetValue(uri.Host,out until) && until>DateTimeOffset.UtcNow) throw new HttpRequestException("Rate limit reached.");
            using(var response=await client.GetAsync(uri,token)) {
                if(response.StatusCode==HttpStatusCode.NotFound) return null;
                if((int)response.StatusCode==429) {
                    var delay=response.Headers.RetryAfter;
                    rateLimits[uri.Host]=delay!=null && delay.Date.HasValue ? delay.Date.Value :
                        DateTimeOffset.UtcNow.Add(delay!=null && delay.Delta.HasValue ? delay.Delta.Value : TimeSpan.FromMinutes(1));
                    throw new HttpRequestException("Rate limit reached.");
                }
                response.EnsureSuccessStatusCode();
                using(var stream=await response.Content.ReadAsStreamAsync()) {
                    token.ThrowIfCancellationRequested();
                    return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(stream);
                }
            }
        }
        async Task<T> TryRead<T>(string route,CancellationToken token,Action failed) where T:class {
            try { return await Read<T>(route,token); }
            catch(OperationCanceledException) { token.ThrowIfCancellationRequested(); }
            catch(HttpRequestException) { }
            catch(SerializationException) { }
            catch(System.Xml.XmlException) { }
            failed(); return null;
        }
        public async Task<OnlineResult> Find(Track original,int seconds,CancellationToken token) {
            string key=Key(original,seconds);
            CacheEntry cached;
            if(recent.TryGetValue(key,out cached) && cached.Expires>DateTimeOffset.UtcNow) return cached.Result;
            var track=new Track { Title=Clean(original.Title),Artist=Clean(original.Artist),Album=original.Album };
            string artist=Uri.EscapeDataString(track.Artist), title=Uri.EscapeDataString(track.Title);
            string fields="artist_name="+artist+"&track_name="+title;
            bool transient=false;
            Action failed=delegate { transient=true; };
            var result=new OnlineResult();
            if(seconds>0 && !string.IsNullOrWhiteSpace(track.Album)) {
                var record=await TryRead<LrcRecord>("get?"+fields+"&album_name="+Uri.EscapeDataString(track.Album)+
                    "&duration="+seconds.ToString(CultureInfo.InvariantCulture),token,failed);
                if(record!=null) result=Match(new[]{record},track,seconds);
            }
            if(result.Lines.Count==0) {
                var rows=await TryRead<LrcRecord[]>("search?q="+Uri.EscapeDataString(track.Title+" "+track.Artist),token,failed);
                var match=Match(rows??new LrcRecord[0],track,seconds);
                if(match.Lines.Count>0 || (result.Plain==null && (!result.Instrumental || match.Plain!=null))) result=match;
            }
            if(result.Lines.Count==0) {
                var reply=await TryRead<UnisonReply>("https://unison.betterlyrics.org/lyrics?song="+title+"&artist="+artist,token,failed);
                try {
                    var match=reply!=null && reply.success && reply.data!=null ? reply.data.Match(track,seconds) : null;
                    if(match!=null && (match.Lines.Count>0 || result.Plain==null)) result=match;
                } catch(System.Xml.XmlException) { failed(); }
            }
            if(result.Lines.Count==0 && string.IsNullOrWhiteSpace(result.Plain) && !result.Instrumental) {
                var plain=await TryRead<PlainReply>("https://api.lyrics.ovh/v1/"+artist+"/"+title,token,failed);
                if(plain!=null && !string.IsNullOrWhiteSpace(plain.lyrics)) result=new OnlineResult { Source="Lyrics.ovh",Plain=plain.lyrics.Trim() };
            }
            token.ThrowIfCancellationRequested();
            result.Temporary=transient && result.Lines.Count==0;
            if(!result.Temporary) {
                if(recent.Count>=48) recent.Remove(recent.OrderBy(pair=>pair.Value.Expires).First().Key);
                recent[key]=new CacheEntry { Result=result,Expires=DateTimeOffset.UtcNow.AddMinutes(result.Lines.Count==0 ? 5 : 60) };
            }
            return result;
        }
    }
}
