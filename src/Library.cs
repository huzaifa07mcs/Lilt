using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Serialization;

namespace Lilt {
    public enum LayoutMode { Expanded, Compact, Lyrics }
    public class Preferences {
        public const double DefaultWidth=340;
        public double Left = double.NaN, Top = double.NaN, Width = DefaultWidth, Height = 420;
        public double CompactHeight = 68, LyricsHeight = 270, Tint = 40;
        public bool LockPosition, AutoCompact;
        public int GlassVersion, ShapeVersion;
        public bool Pinned = true, AutoHide = true;
        public bool AutoHideControls;
        public bool FetchLyrics = true;
        public bool RomanHindi = true;
        public LayoutMode Mode = LayoutMode.Expanded;
        public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lilt Widget");
        public static string Library { get { return Path.Combine(Folder, "Lyrics"); } }
        static string FileName { get { return Path.Combine(Folder, "settings.xml"); } }
        public static Preferences Load() {
            try { using (var f = File.OpenRead(FileName)) {
                var settings=(Preferences)new XmlSerializer(typeof(Preferences)).Deserialize(f);
                if(settings.ShapeVersion<2) {
                    if((settings.Width==390 || settings.Width==510) && settings.Height==395) { settings.Width=DefaultWidth; settings.Height=420; }
                    settings.CompactHeight=68;
                    if(settings.Tint==22 || settings.Tint==42) settings.Tint=40;
                }
                return settings;
            } }
            catch (Exception) { return new Preferences(); }
        }
        public void Save() {
            GlassVersion=1;
            ShapeVersion=2;
            Directory.CreateDirectory(Folder);
            string tmp = FileName + ".tmp";
            using (var f = File.Create(tmp)) new XmlSerializer(typeof(Preferences)).Serialize(f, this);
            if (File.Exists(FileName)) File.Replace(tmp, FileName, null); else File.Move(tmp, FileName);
        }
        public double ModeHeight {
            get { return Mode == LayoutMode.Expanded ? Height : Mode == LayoutMode.Compact ? CompactHeight : LyricsHeight; }
            set { if (Mode == LayoutMode.Expanded) Height = value; else if (Mode == LayoutMode.Compact) CompactHeight = value; else LyricsHeight = value; }
        }
    }
    internal sealed class Cue {
        public double Seconds;
        public string Words;
    }
    internal static class Lyrics {
        static readonly Regex Stamp = new Regex(@"\[(\d{1,4}):([0-5]\d)(?:[.:](\d{1,3}))?\]", RegexOptions.Compiled);
        static readonly Regex Offset = new Regex(@"\[offset:\s*([+-]?\d+)\s*\]", RegexOptions.IgnoreCase);
        internal static List<Cue> Parse(string input) {
            var rows = new List<Cue>();
            var offset = Offset.Match(input);
            double shift;
            if (!double.TryParse(offset.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out shift)) shift = 0;
            foreach (var line in input.Split('\n')) {
                var stamps = Stamp.Matches(line);
                if (stamps.Count == 0) continue;
                var words = Stamp.Replace(line, "").Trim();
                foreach (Match stamp in stamps) {
                    var seconds = 60 * int.Parse(stamp.Groups[1].Value) + int.Parse(stamp.Groups[2].Value);
                    var ms = int.Parse(stamp.Groups[3].Value.PadRight(3, '0'));
                    rows.Add(new Cue { Seconds = Math.Max(0, seconds + (ms - shift) / 1000.0), Words = words });
                }
            }
            return rows.OrderBy(x => x.Seconds).GroupBy(x => x.Seconds).Select(g => new Cue {
                Seconds = g.Key, Words = string.Join("\n", g.Select(c => c.Words).Where(s => s.Length > 0).Distinct())
            }).ToList();
        }
        internal static int At(IList<Cue> cues, double seconds) {
            int low = 0, high = cues.Count;
            while (low < high) {
                int mid = low + (high - low) / 2;
                if (cues[mid].Seconds <= seconds) low = mid + 1; else high = mid;
            }
            return low - 1;
        }
        static string Key(string artist, string title) {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes((artist + "\0" + title).Normalize().ToUpperInvariant()))).Replace("-", "");
        }
        internal static string ImportedPath(string artist, string title) {
            return Path.Combine(Preferences.Library, Key(artist, title) + ".lrc");
        }
        internal static string Find(string artist, string title) {
            var path = ImportedPath(artist, title);
            if (File.Exists(path)) return path;
            var name = artist + " - " + title;
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            if (name.Length > 190) return null;
            path = Path.Combine(Preferences.Library, name + ".lrc");
            return File.Exists(path) ? path : null;
        }
        internal static string Read(string path) {
            if (new FileInfo(path).Length > 4 * 1024 * 1024) throw new InvalidDataException("Choose an LRC file smaller than 4 MB.");
            using (var file = new StreamReader(path, new UTF8Encoding(false, true), true)) return file.ReadToEnd();
        }
        internal static void Import(string source, string artist, string title) {
            string contents = Read(source);
            if (Parse(contents).Count == 0) throw new InvalidDataException("This file contains no timestamped LRC lines.");
            Directory.CreateDirectory(Preferences.Library);
            var dest = ImportedPath(artist, title);
            var temp = dest + ".tmp";
            File.WriteAllText(temp, contents, new UTF8Encoding(false));
            if (File.Exists(dest)) File.Replace(temp, dest, null); else File.Move(temp, dest);
        }
        internal static bool RightToLeft(string words) {
            foreach (char c in words) {
                if (!char.IsLetter(c)) continue;
                return (c >= 0x0590 && c <= 0x08ff) || (c >= 0xfb1d && c <= 0xfefc);
            }
            return false;
        }
    }
}
