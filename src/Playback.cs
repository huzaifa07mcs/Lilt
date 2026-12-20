using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;
using Windows.Storage.Streams;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Manager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;

namespace Lilt {
    internal sealed class Track {
        public string Title = "", Artist = "", Album = "";
        public BitmapSource Art;
    }
    internal sealed class Timeline {
        readonly Stopwatch elapsed = new Stopwatch();
        double anchor, rate;
        DateTimeOffset stamp;
        double rawPosition;
        bool initialized;
        public bool Playing { get; private set; }
        public double Duration { get; private set; }
        public double Position {
            get {
                double value = Math.Max(0, anchor + elapsed.Elapsed.TotalSeconds * rate);
                return Duration > 0 ? Math.Min(Duration, value) : value;
            }
        }
        public void Update(double position, double duration, DateTimeOffset updated, bool playing, double speed) {
            if (initialized && updated.Year>1970 && updated<stamp) return;
            bool newSample = !initialized || stamp != updated || rawPosition != position;
            double next = Position;
            if (newSample) {
                var age = Math.Max(0, (DateTimeOffset.UtcNow - updated).TotalSeconds);
                next = position + (playing && updated.Year > 1970 ? age * speed : 0);
            }
            Duration = Math.Max(0, duration);
            anchor = Math.Max(0, next);
            stamp = updated; rawPosition = position; initialized = true;
            rate = speed; Playing = playing;
            elapsed.Reset();
            if (playing) elapsed.Start();
        }
    }
    internal sealed class Playback : IDisposable {
        readonly Dispatcher ui;
        readonly Func<string, bool> accepts;
        Manager manager;
        Session session;
        bool disposed, connecting, metadataRunning, metadataPending, checkingPause;
        int commandVersion;
        readonly DispatcherTimer retry;
        public Track Track = new Track();
        public Timeline Clock = new Timeline();
        public bool HasSession { get { return session != null; } }
        public bool CanToggle, CanNext, CanPrevious, CanSeek;
        public double MinSeek, MaxSeek;
        public string Status = "Waiting for Spotify";
        public event Action Changed = delegate {};
        internal static bool IsSpotify(string id) {
            if (string.IsNullOrEmpty(id)) return false;
            return id.Equals("Spotify.exe", StringComparison.OrdinalIgnoreCase) ||
                id.Equals("Spotify", StringComparison.OrdinalIgnoreCase) ||
                id.StartsWith("SpotifyAB.SpotifyMusic_", StringComparison.OrdinalIgnoreCase) ||
                id.EndsWith(@"\Spotify.exe", StringComparison.OrdinalIgnoreCase) ||
                id.EndsWith(@"/Spotify.exe", StringComparison.OrdinalIgnoreCase);
        }
        public Playback(Dispatcher dispatcher, Func<string,bool> filter) {
            ui = dispatcher; accepts = filter;
            retry = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromSeconds(8) };
            retry.Tick += delegate { if (manager == null) Connect(); else { Select(); if (session != null) { Timing(); if (Track.Title == "") Metadata(); } } };
        }
        public void Start() { retry.Start(); Connect(); }
        async void Connect() {
            if (connecting || disposed) return;
            connecting = true;
            try {
                var m = await Manager.RequestAsync();
                if (disposed) return;
                manager = m;
                manager.SessionsChanged += SessionsChanged;
                manager.CurrentSessionChanged += CurrentChanged;
                Status = "Waiting for Spotify"; Select(); Changed();
            } catch (Exception e) { Status = "Windows media access unavailable"; Trace.WriteLine(e); Changed(); }
            finally { connecting = false; }
        }
        void Post(Action a) { if (!disposed && !ui.HasShutdownStarted) ui.BeginInvoke(new Action(delegate { if (!disposed) a(); })); }
        void SessionsChanged(Manager m, SessionsChangedEventArgs a) { Post(Select); }
        void CurrentChanged(Manager m, CurrentSessionChangedEventArgs a) { Post(Select); }
        void Select() {
            try {
                var sessions = manager.GetSessions().Where(s => accepts(s.SourceAppUserModelId)).ToList();
                var next = sessions.FirstOrDefault(s => s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                    ?? sessions.FirstOrDefault(s => s == session) ?? sessions.FirstOrDefault();
                if (next == session) return;
                Detach();
                session = next; Track = new Track(); Clock = new Timeline();
                CanToggle = CanNext = CanPrevious = CanSeek = false;
                if (session != null) {
                    Status = "Reading Spotify";
                    session.MediaPropertiesChanged += MediaChanged;
                    session.TimelinePropertiesChanged += TimelineChanged;
                    session.PlaybackInfoChanged += InfoChanged;
                    Timing(); Metadata();
                } else Status = "Waiting for Spotify";
                Changed();
            } catch (Exception e) { Trace.WriteLine(e); }
        }
        void Detach() {
            if (session == null) return;
            session.MediaPropertiesChanged -= MediaChanged;
            session.TimelinePropertiesChanged -= TimelineChanged;
            session.PlaybackInfoChanged -= InfoChanged;
        }
        void MediaChanged(Session s, MediaPropertiesChangedEventArgs a) { Post(delegate { if (s == session) Metadata(); }); }
        void TimelineChanged(Session s, TimelinePropertiesChangedEventArgs a) { Post(delegate { if (s == session) Timing(); }); }
        void InfoChanged(Session s, PlaybackInfoChangedEventArgs a) { Post(delegate { if (s == session) Timing(); }); }
        void Timing(Session snapshot=null) {
            if (session == null) return;
            try {
                var source=snapshot ?? session;
                var info = source.GetPlaybackInfo(); var time = source.GetTimelineProperties();
                var c = info.Controls;
                CanToggle = c.IsPlayPauseToggleEnabled || (info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing ? c.IsPauseEnabled : c.IsPlayEnabled);
                CanNext = c.IsNextEnabled; CanPrevious = c.IsPreviousEnabled; CanSeek = c.IsPlaybackPositionEnabled;
                MinSeek = time.MinSeekTime.TotalSeconds; MaxSeek = time.MaxSeekTime.TotalSeconds;
                Clock.Update(time.Position.TotalSeconds, time.EndTime.TotalSeconds, time.LastUpdatedTime,
                    info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing, info.PlaybackRate ?? 1);
                Changed();
            } catch (Exception e) { Trace.WriteLine(e); }
        }
        async void Metadata() {
            if (metadataRunning) { metadataPending = true; return; }
            metadataRunning = true;
            try {
                do {
                    metadataPending = false;
                    var s = session;
                    if (s == null || disposed) return;
                    var p = await s.TryGetMediaPropertiesAsync();
                    if (disposed || s != session || metadataPending || p == null) continue;
                    var next = new Track { Title = p.Title ?? "", Artist = p.Artist ?? "", Album = p.AlbumTitle ?? "" };
                    if (Track.Title != next.Title || Track.Artist != next.Artist) Clock = new Timeline();
                    Track = next; Status = next.Title.Length == 0 ? "Waiting for track details" : ""; Timing(); Changed();
                    if (p.Thumbnail != null) {
                        using (var source = await p.Thumbnail.OpenReadAsync())
                        using (var reader = new DataReader(source.GetInputStreamAt(0))) {
                            if (source.Size <= 16 * 1024 * 1024) {
                                uint length = await reader.LoadAsync((uint)source.Size);
                                byte[] bytes = new byte[length]; reader.ReadBytes(bytes);
                                var bmp = new BitmapImage(); bmp.BeginInit(); bmp.CacheOption = BitmapCacheOption.OnLoad;
                                using (var stream = new MemoryStream(bytes)) {
                                    bmp.DecodePixelWidth = 192; bmp.StreamSource = stream; bmp.EndInit(); bmp.Freeze();
                                }
                                if (!disposed && s == session && !metadataPending) { next.Art = bmp; Changed(); }
                            }
                        }
                    }
                } while (metadataPending);
            } catch (Exception e) { Trace.WriteLine(e); }
            finally {
                metadataRunning = false;
                if (metadataPending && !disposed) { metadataPending = false; Metadata(); }
            }
        }
        // Spotify may change the paused position without notifying the old session.
        // Read a fresh snapshot and discard it if the track or command has changed.
        async Task<Session> Snapshot(Session source, Timeline clock, int version) {
            var snapshot=await Manager.RequestAsync();
            if(disposed || version!=commandVersion || source!=session || clock!=Clock) return null;
            return snapshot.GetSessions().FirstOrDefault(s=>s.SourceAppUserModelId==source.SourceAppUserModelId);
        }
        internal async void CheckPausedPosition() {
            if(disposed || checkingPause || session==null || Clock.Playing || !CanSeek) return;
            checkingPause=true;
            try {
                var fresh=await Snapshot(session,Clock,commandVersion);
                if(fresh==null || Clock.Playing) return;
                // Don't wake the renderer when there is no movement.
                if(Math.Abs(fresh.GetTimelineProperties().Position.TotalSeconds-Clock.Position)>.001 ||
                   fresh.GetPlaybackInfo().PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                    Timing(fresh);
            } catch(Exception e) { Trace.WriteLine(e); }
            finally { checkingPause=false; }
        }
        async Task ConfirmCommand(Session source,int version,string name,double seconds,Timeline clock,bool wasPlaying) {
            foreach(int delay in new[]{150,350,700}) {
                await Task.Delay(delay);
                if(disposed || version!=commandVersion || source!=session || clock!=Clock) return;
                var fresh=await Snapshot(source,clock,version);
                if(fresh==null) return;
                Timing(fresh);
                if(name=="toggle" ? Clock.Playing!=wasPlaying :
                    Math.Abs(Clock.Position-seconds)<1.5 && (name!="line" || Clock.Playing)) return;
            }
        }
        public async Task<bool> Command(string name, double value) {
            var s = session;
            if (s == null) return false;
            int version=++commandVersion;
            var clock=Clock;
            bool wasPlaying=clock.Playing;
            try {
                bool ok;
                switch (name) {
                    case "previous": ok = await s.TrySkipPreviousAsync(); break;
                    case "next": ok = await s.TrySkipNextAsync(); break;
                    case "line":
                    case "seek":
                        double end = MaxSeek > MinSeek ? MaxSeek : Clock.Duration;
                        value=Math.Max(MinSeek,Math.Min(end,value));
                        ok = await s.TryChangePlaybackPositionAsync(TimeSpan.FromSeconds(value).Ticks);
                        if(name=="line" && ok && s==session && clock==Clock && version==commandVersion && !Clock.Playing) {
                            var info=s.GetPlaybackInfo();
                            ok=await s.TryPlayAsync();
                            if(!ok && info.Controls.IsPlayPauseToggleEnabled && !Clock.Playing && version==commandVersion)
                                ok=await s.TryTogglePlayPauseAsync();
                        }
                        break;
                    default:
                        if (s.GetPlaybackInfo().Controls.IsPlayPauseToggleEnabled) ok = await s.TryTogglePlayPauseAsync();
                        else if (Clock.Playing) ok = await s.TryPauseAsync(); else ok = await s.TryPlayAsync();
                        break;
                }
                if (s == session && version==commandVersion) {
                    if(ok && (name=="line" || name=="seek" || name=="toggle"))
                        await ConfirmCommand(s,version,name,value,clock,wasPlaying);
                    else Timing();
                }
                return ok;
            } catch (Exception e) { Trace.WriteLine(e); return false; }
        }
        public void Dispose() {
            disposed = true; retry.Stop(); Detach();
            if (manager != null) { manager.SessionsChanged -= SessionsChanged; manager.CurrentSessionChanged -= CurrentChanged; }
        }
    }
}
