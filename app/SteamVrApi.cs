using System;
using System.IO;
using System.Runtime.InteropServices;
namespace SmoothTracking;
// OpenVR has one client context per process. The dashboard and configuration operations
// must share it; shutting down a temporary Utility context must never invalidate a live overlay.
internal static class SteamVrApi {
 internal static readonly object Gate=new();
 static IntPtr library;
 static bool initialized,overlaySession;
 [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate uint Init(ref int error,int type,IntPtr startup);
 [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate IntPtr Get([MarshalAs(UnmanagedType.LPStr)]string name,ref int error);
 [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate void Shutdown();
 static void Load(){if(library==IntPtr.Zero)library=NativeLibrary.Load(Path.Combine(Integration.SteamVrPath(),"bin","win64","openvr_api.dll"));}
 static T Export<T>(string name)where T:Delegate=>Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(library,name));
 static void Initialize(int kind){
  Load();int error=0;Export<Init>("VR_InitInternal2")(ref error,kind,IntPtr.Zero);
  if(error!=0)throw new IOException("OpenVR initialization failed ("+error+").");
  initialized=true;
 }
 internal static IntPtr Table(string name){
  int error=0;var table=Export<Get>("VR_GetGenericInterface")("FnTable:"+name,ref error);
  if(table==IntPtr.Zero)throw new IOException("SteamVR interface "+name+" is unavailable ("+error+").");
  return table;
 }
 internal static T Function<T>(IntPtr table,int index)where T:Delegate=>Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(table,index*IntPtr.Size));
 internal static IntPtr AttachOverlay(){
  lock(Gate){
   bool fresh=!initialized;if(fresh)Initialize(2);
   try{var table=Table("IVROverlay_028");overlaySession=true;return table;}
   catch{if(fresh){Export<Shutdown>("VR_ShutdownInternal")();initialized=false;}overlaySession=false;throw;}
  }
 }
 internal static void DetachOverlay(){
  lock(Gate){if(overlaySession&&initialized){Export<Shutdown>("VR_ShutdownInternal")();initialized=false;}overlaySession=false;}
 }
 internal static void Configure(Action<IntPtr> action){
  lock(Gate){
   bool temporary=!initialized;
   if(temporary)Initialize(4);
   try{
    IntPtr table;
    try{table=Table("IVRApplications_008");}catch(IOException){table=Table("IVRApplications_007");}
    action(table);
   }finally{if(temporary){Export<Shutdown>("VR_ShutdownInternal")();initialized=false;}}
  }
 }
}
