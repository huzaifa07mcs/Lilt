using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Lilt {
    // Only the first methods through the last used COM slot are declared.
    internal static class SpotifyVolume {
        [ComImport,Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Enumerator {}
        [ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevices { void EnumAudioEndpoints(int flow,uint state,out ICollection collection); }
        [ComImport,Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ICollection { void GetCount(out int count); void Item(int index,out IDevice device); }
        [ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevice { void Activate(ref Guid id,int context,IntPtr parameters,[MarshalAs(UnmanagedType.IUnknown)] out object manager); }
        [ComImport,Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IManager { void GetAudioSessionControl(); void GetSimpleAudioVolume(); void GetSessionEnumerator(out ISessions sessions); }
        [ComImport,Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISessions { void GetCount(out int count); void GetSession(int index,[MarshalAs(UnmanagedType.IUnknown)] out object control); }
        [ComImport,Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IControl {
            void GetState(out int state); void GetDisplayName(); void SetDisplayName(); void GetIconPath(); void SetIconPath();
            void GetGroupingParam(); void SetGroupingParam(); void RegisterAudioSessionNotification(); void UnregisterAudioSessionNotification();
            void GetSessionIdentifier(); void GetSessionInstanceIdentifier(); void GetProcessId(out int pid);
        }
        [ComImport,Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IVolume { void SetMasterVolume(float volume,ref Guid context); void GetMasterVolume(out float volume); }
        static void Release(object value) { if(value!=null) Marshal.ReleaseComObject(value); }
        internal static float? Adjust(float delta) {
            var pids=new HashSet<int>();
            foreach(var process in Process.GetProcessesByName("Spotify")) using(process) pids.Add(process.Id);
            if(pids.Count==0) return null;
            var devices=(IDevices)new Enumerator(); ICollection collection=null;
            try {
                devices.EnumAudioEndpoints(0,1,out collection);
                int count; collection.GetCount(out count);
                float? result=null;
                for(int i=0;i<count;i++) {
                    IDevice device=null; object manager=null; ISessions sessions=null;
                    try {
                        collection.Item(i,out device); var id=typeof(IManager).GUID;
                        device.Activate(ref id,23,IntPtr.Zero,out manager);
                        ((IManager)manager).GetSessionEnumerator(out sessions);
                        int n; sessions.GetCount(out n);
                        for(int j=0;j<n;j++) {
                            object session=null;
                            try {
                                sessions.GetSession(j,out session); var control=(IControl)session;
                                int pid,state; control.GetProcessId(out pid); control.GetState(out state);
                                if(!pids.Contains(pid) || state==2) continue;
                                var volume=(IVolume)session; float current; volume.GetMasterVolume(out current);
                                float next=Math.Max(0,Math.Min(1,current+delta));
                                if(delta!=0) { var context=Guid.Empty; volume.SetMasterVolume(next,ref context); }
                                if(result==null || state==1) result=next;
                            } catch(COMException) { } finally { Release(session); }
                        }
                    } catch(COMException) { } finally { Release(sessions); Release(manager); Release(device); }
                }
                return result;
            } finally { Release(collection); Release(devices); }
        }
    }
}
