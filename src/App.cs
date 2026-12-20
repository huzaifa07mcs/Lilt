using System;
using System.Linq;
using System.Threading;
using System.Windows;

namespace Lilt {
    internal static class App {
        [STAThread]
        static void Main(string[] args) {
            if (Environment.OSVersion.Version.Build < 17763) {
                MessageBox.Show("Lilt requires Windows 10 version 1809 or later.","Lilt"); return;
            }
            bool first;
            using (var mutex = new Mutex(true,@"Local\Lilt.SpotifyLyrics.Widget",out first))
            using (var reveal = new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Lilt.SpotifyLyrics.Show")) {
                if(!first) { reveal.Set(); return; }
                try {
                    var app = new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
                    var window = new Widget(Preferences.Load(),args.Contains("--preview"));
                    app.MainWindow=window;
                    var listener=ThreadPool.RegisterWaitForSingleObject(reveal,delegate {
                        if (!app.Dispatcher.HasShutdownStarted) app.Dispatcher.BeginInvoke(new Action(window.Reveal));
                    },null,Timeout.Infinite,false);
                    try { window.Start(); app.Run(); } finally { listener.Unregister(null); }
                } catch (Exception e) { MessageBox.Show(e.ToString(),"Lilt could not start",MessageBoxButton.OK,MessageBoxImage.Error); }
                finally { mutex.ReleaseMutex(); }
            }
        }
    }
}
