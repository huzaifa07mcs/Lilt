using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Numerics;
using Windows.System.Power;
using Windows.UI.ViewManagement;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;

namespace Lilt {
    internal static partial class Glass {
        const int GwlStyle=-16, GwlExStyle=-20;
        const int WsBorder=0x800000, WsDlgFrame=0x400000, WsThickFrame=0x40000;
        const int ExFrameEdges=0x0001 | 0x0100 | 0x0200 | 0x20000;
        const int DwmwaNcRenderingPolicy=2, DwmncrpDisabled=1;
        [StructLayout(LayoutKind.Sequential)] struct RectPixels { public int Left,Top,Right,Bottom; }
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,out RectPixels rect);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd,int command);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr CreateWindowEx(int exStyle,string cls,string name,
            uint style,int x,int y,int width,int height,IntPtr owner,IntPtr menu,IntPtr instance,IntPtr param);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int width,int height,int flags);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int flags);
        [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int left,int top,int right,int bottom,int diameterX,int diameterY);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr hwnd, IntPtr rgn, bool redraw);
        public static void ConfigureFrame(IntPtr hwnd) {
            int policy=DwmncrpDisabled;
            DwmSetWindowAttribute(hwnd,DwmwaNcRenderingPolicy,ref policy,sizeof(int));
            SetWindowLong(hwnd,GwlStyle,GetWindowLong(hwnd,GwlStyle) & ~(WsBorder | WsDlgFrame | WsThickFrame));
            SetWindowLong(hwnd,GwlExStyle,GetWindowLong(hwnd,GwlExStyle) & ~ExFrameEdges);
            // Refresh the non-client area without moving, activating or reordering the widget.
            const int frameChanged=0x20, preservePlacement=0x01 | 0x02 | 0x04 | 0x10 | 0x200;
            SetWindowPos(hwnd,IntPtr.Zero,0,0,0,0,frameChanged | preservePlacement);
        }
        [StructLayout(LayoutKind.Sequential)] struct QueueOptions { public int Size,ThreadType,Apartment; }
        [DllImport("CoreMessaging.dll")] static extern int CreateDispatcherQueueController(QueueOptions options,
            [MarshalAs(UnmanagedType.IUnknown)] out object controller);
        [ComImport,Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ICompositorDesktopInterop {
            void CreateDesktopWindowTarget(IntPtr hwnd,bool topmost,out IntPtr target);
        }
        // Keep the dispatcher queue alive for the lifetime of the WPF UI thread.
        static object queueController;
        internal sealed class Backdrop : IDisposable {
            readonly IntPtr widget;
            readonly System.Windows.Threading.Dispatcher dispatcher=System.Windows.Threading.Dispatcher.CurrentDispatcher;
            UISettings settings;
            readonly System.Windows.Controls.Border frost;
            readonly Action repaint;
            LocalBlur local;
            IntPtr host;
            Compositor compositor;
            DesktopWindowTarget target;
            SpriteVisual visual;
            CompositionRoundedRectangleGeometry geometry;
            public Backdrop(IntPtr hwnd,System.Windows.Controls.Border frost,Action repaint) {
                widget=hwnd;
                this.frost=frost;
                this.repaint=repaint;
                // Earlier Windows versions use the transparent WPF card alone.
                if(Environment.OSVersion.Version.Build<22000) return;
                try {
                    // A composition target on WPF's own layered window would cover the text.
                    const int noRedirect=0x200000, noActivate=0x8000000, toolWindow=0x80, transparent=0x20, layered=0x80000;
                    host=CreateWindowEx(noRedirect | noActivate | toolWindow | transparent | layered,"Static","",0x80000000,
                        0,0,0,0,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
                    if(host==IntPtr.Zero) return;
                    ConfigureFrame(host);
                    int enable=1;
                    const int useHostBackdropBrush=17;
                    Marshal.ThrowExceptionForHR(DwmSetWindowAttribute(host,useHostBackdropBrush,ref enable,sizeof(int)));
                    InitializeComposition();
                    settings=new UISettings();
                    settings.AdvancedEffectsEnabledChanged+=EffectsChanged;
                    PowerManager.EnergySaverStatusChanged+=EffectsChanged;
                } catch(Exception e) {
                    System.Diagnostics.Trace.WriteLine(e);
                    Dispose();
                }
            }
            void InitializeComposition() {
                if(Windows.System.DispatcherQueue.GetForCurrentThread()==null) {
                    const int currentThread=2, sta=2;
                    var options=new QueueOptions { Size=Marshal.SizeOf(typeof(QueueOptions)),ThreadType=currentThread,Apartment=sta };
                    Marshal.ThrowExceptionForHR(CreateDispatcherQueueController(options,out queueController));
                }
                compositor=new Compositor();
                IntPtr raw;
                ((ICompositorDesktopInterop)(object)compositor).CreateDesktopWindowTarget(host,false,out raw);
                try { target=(DesktopWindowTarget)Marshal.GetObjectForIUnknown(raw); }
                finally { Marshal.Release(raw); }
                // The compositor can blur pixels outside an HWND's region. Clip the brush as well.
                geometry=compositor.CreateRoundedRectangleGeometry();
                visual=compositor.CreateSpriteVisual();
                visual.IsVisible=false;
                visual.Clip=compositor.CreateGeometricClip(geometry);
                visual.Brush=compositor.CreateHostBackdropBrush();
                target.Root=visual;
            }
            public void Sync() {
                if(visual==null) return;
                if(local!=null) local.Sync();
                RectPixels rect;
                if(!visual.IsVisible || !IsWindowVisible(widget) || IsIconic(widget) || !GetWindowRect(widget,out rect)) {
                    ShowWindow(host,0);
                    return;
                }
                const int noActivate=0x10,show=0x40;
                SetWindowPos(host,widget,rect.Left,rect.Top,rect.Right-rect.Left,rect.Bottom-rect.Top,noActivate | show);
            }
            public bool Round(double radius) {
                RectPixels rect;
                if(!GetWindowRect(widget,out rect)) return false;
                int width=rect.Right-rect.Left, height=rect.Bottom-rect.Top;
                int diameter=(int)Math.Round(2*radius*GetDpiForWindow(widget)/96.0);
                if(width<=0 || height<=0 || diameter<=0) return false;
                if(!ClipWindow(widget,width,height,diameter)) return false;
                if(visual==null) return true;
                if(!ClipWindow(host,width,height,diameter)) return false;
                visual.Size=geometry.Size=new Vector2(width,height);
                geometry.CornerRadius=new Vector2(diameter/2f,diameter/2f);
                return true;
            }
            void EffectsChanged(object sender,object args) {
                if(!dispatcher.HasShutdownStarted) dispatcher.BeginInvoke(new Action(delegate { if(settings!=null) repaint(); }));
            }
            public string Apply(double tint) {
                if(visual==null) return "Tint only";
                bool enabled=tint>0 && tint<100 && !SystemParameters.HighContrast && settings.AdvancedEffectsEnabled;
                // The Windows host brush can return solid black in Battery Saver.
                bool useLocal=enabled && PowerManager.EnergySaverStatus==EnergySaverStatus.On;
                visual.IsVisible=enabled && !useLocal;
                if(!useLocal && local!=null) { local.Dispose(); local=null; }
                if(useLocal && local==null) local=LocalBlur.Create(widget,frost);
                Sync();
                return visual.IsVisible ? "Windows blur" : local!=null ? "Local blur" : "Tint only";
            }
            public void Dispose() {
                if(local!=null) { local.Dispose(); local=null; }
                if(settings!=null) {
                    settings.AdvancedEffectsEnabledChanged-=EffectsChanged;
                    PowerManager.EnergySaverStatusChanged-=EffectsChanged;
                    settings=null;
                }
                if(target!=null) target.Dispose();
                if(compositor!=null) compositor.Dispose();
                if(host!=IntPtr.Zero) DestroyWindow(host);
                host=IntPtr.Zero;
                visual=null; target=null; compositor=null;
            }
        }
        static bool ClipWindow(IntPtr handle,int width,int height,int diameter) {
            // GDI excludes the lower and right edges of a rounded region.
            var region=CreateRoundRectRgn(0,0,width+1,height+1,diameter,diameter);
            if (region==IntPtr.Zero) return false;
            if (SetWindowRgn(handle,region,true)!=0) return true; // Windows owns the region.
            DeleteObject(region);
            return false;
        }
        public static void PassThrough(IntPtr handle, bool enable) {
            if (handle == IntPtr.Zero) return;
            int style = GetWindowLong(handle, GwlExStyle);
            SetWindowLong(handle, GwlExStyle, enable ? style | 0x20 : style & ~0x20);
        }
    }
}
