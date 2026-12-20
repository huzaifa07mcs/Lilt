using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Xml;
using System.Xml.Linq;

namespace Lilt {
    [DataContract]
    internal sealed class UnisonReply {
        [DataMember] public bool success { get; set; }
        [DataMember] public UnisonSong data { get; set; }
    }
    [DataContract]
    internal sealed class UnisonAuthor {
        [DataMember] public string displayName { get; set; }
        [DataMember] public string keyId { get; set; }
    }
    [DataContract]
    internal sealed class UnisonSong {
        [DataMember] public string song { get; set; }
        [DataMember] public string artist { get; set; }
        [DataMember] public string album { get; set; }
        [DataMember] public string format { get; set; }
        [DataMember] public string lyrics { get; set; }
        [DataMember] public string videoId { get; set; }
        [DataMember] public string syncType { get; set; }
        [DataMember] public UnisonAuthor submitter { get; set; }

        static bool Time(string text,out double seconds) {
            seconds=0;
            if(string.IsNullOrWhiteSpace(text)) return false;
            var n=NumberStyles.AllowDecimalPoint;
            var culture=CultureInfo.InvariantCulture;
            if(text.EndsWith("ms",StringComparison.Ordinal) && double.TryParse(text.Substring(0,text.Length-2),n,culture,out seconds)) {
                seconds/=1000; return true;
            }
            var parts=text.TrimEnd('s').Split(':');
            if(parts.Length>3) return false;
            for(int i=0;i<parts.Length;i++) {
                double value;
                if(!double.TryParse(parts[i],i==parts.Length-1 ? n : NumberStyles.None,culture,out value) ||
                    (i>0 && value>=60) || double.IsInfinity(value)) return false;
                seconds=seconds*60+value;
            }
            return !double.IsInfinity(seconds);
        }

        static List<Cue> Ttml(string input,out double duration) {
            duration=0;
            var lines=new List<Cue>();
            var settings=new XmlReaderSettings { DtdProcessing=DtdProcessing.Prohibit, XmlResolver=null, MaxCharactersInDocument=2*1024*1024 };
            XElement root;
            using(var reader=XmlReader.Create(new StringReader(input),settings)) root=XElement.Load(reader,LoadOptions.PreserveWhitespace);
            XNamespace ns=root.Name.Namespace;
            var body=root.Element(ns+"body");
            if(root.Name.LocalName!="tt" || body==null) return lines;
            Time((string)body.Attribute("dur"),out duration);
            foreach(var line in body.Descendants(ns+"p")) {
                double start;
                var begin=(string)line.Attribute("begin") ?? line.Descendants(ns+"span").Select(s=>(string)s.Attribute("begin")).FirstOrDefault(v=>v!=null);
                if(!Time(begin,out start)) continue;
                foreach(var extra in line.Descendants(ns+"span").Where(e=>e.Attributes().Any(a=>a.Name.LocalName=="role" &&
                    (a.Value=="x-translation" || a.Value=="x-roman" || a.Value=="x-romanization"))).ToList()) extra.Remove();
                foreach(var br in line.Descendants(ns+"br").ToList()) br.ReplaceWith(new XText("\n"));
                string words=line.Value.Trim();
                if(words.Length>0) lines.Add(new Cue { Seconds=start,Words=words });
            }
            return lines.OrderBy(l=>l.Seconds).GroupBy(l=>l.Seconds).Select(g=>new Cue {
                Seconds=g.Key, Words=string.Join("\n",g.Select(c=>c.Words).Distinct()) }).ToList();
        }

        internal OnlineResult Match(Track track,int seconds) {
            if(OnlineLyrics.Normal(song)!=OnlineLyrics.Normal(track.Title) || string.IsNullOrWhiteSpace(artist)) return null;
            var wanted=OnlineLyrics.Normal(track.Artist);
            if(OnlineLyrics.Normal(artist)!=wanted && OnlineLyrics.Normal(artist.Split(',')[0])!=wanted) return null;
            if(string.IsNullOrWhiteSpace(lyrics) || submitter==null ||
                string.IsNullOrWhiteSpace(submitter.displayName) || string.IsNullOrWhiteSpace(submitter.keyId) || string.IsNullOrWhiteSpace(videoId)) return null;
            bool albumMatch=!string.IsNullOrWhiteSpace(track.Album) && OnlineLyrics.Normal(track.Album)==OnlineLyrics.Normal(album);
            if(format=="plain" && albumMatch) return new OnlineResult { Plain=lyrics.Trim(),Source="Unison",VideoId=videoId,Submitter=submitter };
            double duration=0;
            List<Cue> lines;
            if(format=="lrc") lines=Lyrics.Parse(lyrics);
            else if(format=="ttml") lines=Ttml(lyrics,out duration);
            else return null;
            if(duration>0 && seconds>0) {
                if(Math.Abs(duration-seconds)>2) return null;
            } else if(!albumMatch) return null;
            if(!lines.Any(c=>!string.IsNullOrWhiteSpace(c.Words)) || (seconds>0 && lines.Last().Seconds>seconds+2)) return null;
            return new OnlineResult { Lines=lines, Source="Unison", VideoId=videoId, Submitter=submitter };
        }
    }
}
