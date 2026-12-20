using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Lilt {
    internal static partial class Glass {
        // Battery Saver disables the DWM backdrop on some Windows 11 builds.
        // A transparent magnifier behind the widget supplies only its footprint.
        // Reduce the frame in the callback. Never retain the desktop image.
        sealed class LocalBlur : IDisposable {
            [StructLayout(LayoutKind.Sequential)]
            struct Header {
                public int Width,Height;
                public Guid Format;
                public int Stride,Offset;
                public UIntPtr Bytes;
            }
            delegate bool FrameCallback(IntPtr window,IntPtr source,Header input,IntPtr output,Header dest,
                RectPixels sourceRect,RectPixels targetRect,IntPtr dirty);
            [DllImport("Magnification.dll")] static extern bool MagInitialize();
            [DllImport("Magnification.dll")] static extern bool MagUninitialize();
            [DllImport("Magnification.dll")] static extern bool MagSetWindowSource(IntPtr window,RectPixels rect);
            [DllImport("Magnification.dll")] static extern bool MagSetImageScalingCallback(IntPtr window,FrameCallback callback);
            [DllImport("Magnification.dll")] static extern bool MagSetWindowFilterList(IntPtr window,int mode,int count,IntPtr[] list);
            [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr window,int key,byte alpha,int mode);

            readonly IntPtr widget;
            readonly Border surface;
            readonly FrameCallback receive;
            readonly IntPtr[] exclude;
            readonly DispatcherTimer timer;
            IntPtr parent,magnifier;
            bool initialized,reading,received;
            RectPixels bounds;
            int cols,rows;
            int[] samples,buffer;
            WriteableBitmap bitmap;

            LocalBlur(IntPtr widget,Border surface) {
                this.widget=widget;
                this.surface=surface;
                exclude=new[]{widget};
                receive=Reduce;
                timer=new DispatcherTimer(DispatcherPriority.Background,surface.Dispatcher) { Interval=TimeSpan.FromMilliseconds(250) };
                timer.Tick+=delegate { Refresh(); };
            }
            public static LocalBlur Create(IntPtr widget,Border surface) {
                var blur=new LocalBlur(widget,surface);
                try {
                    if(blur.Initialize()) return blur;
                } catch(Exception e) { System.Diagnostics.Trace.WriteLine(e); }
                blur.Dispose();
                return null;
            }
            bool Initialize() {
                if(!Environment.Is64BitProcess || !(initialized=MagInitialize())) return false;
                const int noActivate=0x08000000,tool=0x80,transparent=0x20,layered=0x80000;
                parent=CreateWindowEx(noActivate|tool|transparent|layered,"Static","",0x80000000,
                    0,0,1,1,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
                if(parent==IntPtr.Zero || !SetLayeredWindowAttributes(parent,0,0,2)) return false;
                magnifier=CreateWindowEx(0,"Magnifier","",0x50000000,0,0,1,1,parent,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
                return magnifier!=IntPtr.Zero && MagSetImageScalingCallback(magnifier,receive);
            }
            public void Sync() {
                RectPixels rect;
                if(!IsWindowVisible(widget) || IsIconic(widget) || !GetWindowRect(widget,out rect)) {
                    timer.Stop();
                    ShowWindow(parent,0);
                    surface.Background=null;
                    return;
                }
                int w=rect.Right-rect.Left,h=rect.Bottom-rect.Top;
                if(w<=0 || h<=0) return;
                bool moved=!timer.IsEnabled || !bounds.Equals(rect);
                bounds=rect;
                const int noActivate=0x10,show=0x40,noZOrder=4;
                SetWindowPos(parent,widget,rect.Left,rect.Top,w,h,noActivate|show);
                if(!moved) return;
                SetWindowPos(magnifier,IntPtr.Zero,0,0,w,h,noActivate|noZOrder);
                surface.Background=null;
                timer.Start();
            }
            void Refresh() {
                if(reading || !timer.IsEnabled) return;
                reading=true;
                received=false;
                try {
                    // Set the exclusion after the window is visible, including after a tray restore.
                    if(!MagSetWindowFilterList(magnifier,0,exclude.Length,exclude) ||
                       !MagSetWindowSource(magnifier,bounds) || !received) {
                        surface.Background=null;
                        return;
                    }
                    for(int n=0;n<2;n++) {
                        Smooth(samples,buffer,cols,rows,1,cols);
                        Smooth(buffer,samples,rows,cols,cols,1);
                    }
                    if(bitmap==null || bitmap.PixelWidth!=cols || bitmap.PixelHeight!=rows)
                        bitmap=new WriteableBitmap(cols,rows,96,96,PixelFormats.Bgr32,null);
                    bitmap.WritePixels(new Int32Rect(0,0,cols,rows),samples,4*cols,0);
                    if(surface.Background==null || ((ImageBrush)surface.Background).ImageSource!=bitmap)
                        surface.Background=new ImageBrush(bitmap) { Stretch=Stretch.Fill };
                } catch(Exception e) { surface.Background=null; System.Diagnostics.Trace.WriteLine(e); }
                finally { reading=false; }
            }
            bool Reduce(IntPtr window,IntPtr source,Header input,IntPtr output,Header dest,RectPixels sourceRect,RectPixels targetRect,IntPtr dirty) {
                if(!reading || source==IntPtr.Zero || !surface.Dispatcher.CheckAccess()) return false;
                int w=input.Width,h=input.Height;
                if(w<=0 || h<=0 || w>16384 || h>16384 || input.Stride<w*4 || input.Offset<0 ||
                   (long)input.Stride*h+input.Offset>Math.Min((long)input.Bytes.ToUInt64(),int.MaxValue)) return false;
                int step=Math.Max(8,(int)GetDpiForWindow(widget)/12);
                cols=Math.Max(1,w/step); rows=Math.Max(1,h/step);
                if(samples==null || samples.Length!=rows*cols) {
                    samples=new int[rows*cols]; buffer=new int[rows*cols];
                }
                // Four samples per cell from the 32-bit Windows bitmap.
                for(int y=0;y<rows;y++) for(int x=0;x<cols;x++) {
                    int r=0,g=0,b=0;
                    for(int j=1;j<=3;j+=2) for(int i=1;i<=3;i+=2) {
                        int px=(4*x+i)*w/(4*cols),py=(4*y+j)*h/(4*rows);
                        int p=Marshal.ReadInt32(source,input.Offset+py*input.Stride+px*4);
                        r+=(p>>16)&255; g+=(p>>8)&255; b+=p&255;
                    }
                    samples[y*cols+x]=(r/4<<16)|(g/4<<8)|(b/4);
                }
                received=true;
                return false; // The magnifier itself never paints.
            }
            // Two small separable box passes on a grid of roughly 40 x 50 pixels.
            static void Smooth(int[] from,int[] to,int length,int lines,int step,int stride) {
                for(int line=0;line<lines;line++) for(int x=0;x<length;x++) {
                    int r=0,g=0,b=0;
                    for(int dx=-2;dx<=2;dx++) {
                        int p=from[line*stride+Math.Min(length-1,Math.Max(0,x+dx))*step];
                        r+=p>>16; g+=(p>>8)&255; b+=p&255;
                    }
                    to[line*stride+x]=(r/5<<16)|(g/5<<8)|(b/5);
                }
            }
            public void Dispose() {
                timer.Stop();
                surface.Background=null;
                if(parent!=IntPtr.Zero) DestroyWindow(parent);
                if(initialized) MagUninitialize();
                GC.KeepAlive(receive);
            }
        }
    }
}
