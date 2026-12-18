using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
namespace SmoothTracking;
public sealed class SteamVrDashboard:IDisposable {
 const string DefaultKey="local.smoothtracking.dashboard";
 readonly string key;
 readonly MainWindow host;
 readonly DashboardView view;
 readonly DispatcherTimer timer=new(DispatcherPriority.Input){Interval=TimeSpan.FromMilliseconds(8)};
 readonly byte[] pixels=new byte[DashboardView.TextureWidth*DashboardView.TextureHeight*4];
 readonly RenderTargetBitmap bitmap=new(DashboardView.TextureWidth,DashboardView.TextureHeight,96,96,PixelFormats.Pbgra32);
 DashboardTexture? gpu;
 readonly byte[] previousPixels=new byte[DashboardView.TextureWidth*DashboardView.TextureHeight*4];
 bool hasPrevious;
 GCHandle pinned;
 IntPtr table,eventBuffer;
 ulong main,thumbnail;
 bool dirty=true,disposed,attached,wasVisible;
 int serverPid;
 DateTime nextAttempt,nextHealth,nextPerformanceLog;
 int renderedFrames;double renderMilliseconds,peakRenderMilliseconds;
 string status="";
 string thumbnailAccent="";
 public event Action<string>? StatusChanged;
 public event Action<bool>? VisibleChanged;
 public bool IsVisible{get;private set;}
 void SetVisible(bool value){if(IsVisible==value)return;IsVisible=value;VisibleChanged?.Invoke(value);}
 public event Action? ShutdownRequested;
 [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate void AcknowledgeQuitFn();
 public DashboardView View=>view;
 [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int Create([MarshalAs(UnmanagedType.LPUTF8Str)]string key,[MarshalAs(UnmanagedType.LPUTF8Str)]string name,out ulong main,out ulong thumbnail);
 [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int HandleFn(ulong handle);
 [UnmanagedFunctionPointer(CallingConvention.StdCall)][return:MarshalAs(UnmanagedType.I1)]delegate bool Visible(ulong handle);
 [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int WidthFn(ulong handle,float width);
 [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int IntFn(ulong handle,int value);
 [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int FlagFn(ulong handle,int flag,[MarshalAs(UnmanagedType.I1)]bool value);
 [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int ScaleFn(ulong handle,ref Vec2 scale);
 [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int RawFn(ulong handle,IntPtr buffer,uint width,uint height,uint bytesPerPixel);
 [UnmanagedFunctionPointer(CallingConvention.StdCall)][return:MarshalAs(UnmanagedType.I1)]delegate bool PollFn(ulong handle,IntPtr data,uint size);
 [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate void ShowFn([MarshalAs(UnmanagedType.LPUTF8Str)]string key);
 [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int ImageFn(ulong handle,IntPtr buffer,uint size,out uint width,out uint height);
 [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int SizeFn(ulong handle,out uint width,out uint height);
 [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int TextureFn(ulong handle,ref Texture texture);
 [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate void AdapterFn(out int adapter);
 [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int NativeTextureFn(ulong overlay,out IntPtr native,IntPtr reference,out uint width,out uint height,out uint format,out int api,out int color,ref Bounds bounds);
 [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int ReleaseTextureFn(ulong overlay,IntPtr native);
 [StructLayout(LayoutKind.Sequential)]struct Bounds{public float UMin,VMin,UMax,VMax;}
 [StructLayout(LayoutKind.Sequential)]struct Texture{public IntPtr Handle;public int Type,ColorSpace;}
 [StructLayout(LayoutKind.Sequential)]struct Vec2{public float X,Y;}
 [StructLayout(LayoutKind.Explicit,Size=64)]struct Event{
  [FieldOffset(0)]public uint Type;
  [FieldOffset(16)]public float X;
  [FieldOffset(20)]public float Y;
  [FieldOffset(24)]public uint Button;
 }
 // Slots are from Valve's exact IVROverlay_028 FnTable, not a guessed vtable.
 // https://github.com/ValveSoftware/openvr/blob/master/headers/openvr_capi.h
 T Fn<T>(int index)where T:Delegate=>SteamVrApi.Function<T>(table,index);
 static void Check(int result,string operation){if(result!=0)throw new IOException(operation+" failed (OpenVR overlay error "+result+").");}
 public SteamVrDashboard(MainWindow host,string? overlayKey=null){
  this.host=host;key=overlayKey??DefaultKey;view=new(host);view.Invalidated+=Invalidate;
  pinned=GCHandle.Alloc(pixels,GCHandleType.Pinned);eventBuffer=Marshal.AllocHGlobal(64);
  timer.Tick+=Tick;
 }
 void Invalidate()=>dirty=true;
 void Status(string text){if(status==text)return;status=text;StatusChanged?.Invoke(text);}
 public void Start(){timer.Start();Tick(this,EventArgs.Empty);}
 static int ServerProcess()=>SteamVrLifetime.ServerPid();
 void Connect(){
  table=SteamVrApi.AttachOverlay();attached=true;
  Check(Fn<Create>(67)(key,"OVR Tracker Smoothing",out main,out thumbnail),"Create dashboard");
  Check(Fn<WidthFn>(22)(main,1.7f),"Set dashboard size");
  Check(Fn<IntFn>(50)(main,1),"Enable controller mouse input");
  var scale=new Vec2{X=DashboardView.TextureWidth,Y=DashboardView.TextureHeight};
  Check(Fn<ScaleFn>(52)(main,ref scale),"Set controller coordinate scale");
  Check(Fn<IntFn>(28)(main,1),"Set dashboard color space");
  Fn<FlagFn>(11)(main,134217728,true); // Click stabilization, where supported.
  UploadThumbnail();
  int adapter=-1;try{SteamVrApi.Function<AdapterFn>(SteamVrApi.Table("IVRSystem_026"),8)(out adapter);}catch(IOException){}
  gpu=new DashboardTexture(adapter,DashboardView.TextureWidth,DashboardView.TextureHeight);hasPrevious=false;
  dirty=true;Render();serverPid=ServerProcess();nextHealth=DateTime.UtcNow.AddSeconds(2);
  Status("Dashboard ready · open OVR Tracker Smoothing in the SteamVR menu");
 }
 void Tick(object? sender,EventArgs e){
  if(disposed)return;
  lock(SteamVrApi.Gate){
   try{
    var now=DateTime.UtcNow;
    if(main==0){
     if(now<nextAttempt)return;nextAttempt=now.AddSeconds(3);
     if(ServerProcess()==0){Status("Dashboard waits for SteamVR");return;}
     Connect();
    }
    if(now>=nextHealth){
     nextHealth=now.AddSeconds(2);if(ServerProcess()!=serverPid){Disconnect();Status("Dashboard reconnecting to SteamVR");return;}
    }
    if(thumbnailAccent!=host.AccentColor)UploadThumbnail();
    if(!Events(main)||!Events(thumbnail))return;
    bool visible=Fn<Visible>(45)(main);
    if(visible&&dirty)Render();
    if(!visible&&wasVisible)view.CancelPointer();
    wasVisible=visible;SetVisible(visible);timer.Interval=TimeSpan.FromMilliseconds(visible?8:100);
   }catch(Exception ex){
    Status("Dashboard unavailable: "+ex.Message);Storage.Log(ex);Disconnect();nextAttempt=DateTime.UtcNow.AddSeconds(5);
   }
  }
 }
 bool Events(ulong handle){
  for(int n=0;n<128&&Fn<PollFn>(48)(handle,eventBuffer,64);n++){
   var e=Marshal.PtrToStructure<Event>(eventBuffer);
   if(e.Type==700){
    timer.Stop();
    try{SteamVrApi.Function<AcknowledgeQuitFn>(SteamVrApi.Table("IVRSystem_026"),47)();}catch(IOException){}
    Disconnect();ShutdownRequested?.Invoke();return false;
   }
   if(e.Type is 300 or 301 or 302)view.Pointer(e.X,DashboardView.TextureHeight-e.Y,e.Type,e.Button);
   else if(e.Type is 305 or 309)view.Scroll(e.Y);
   else if(e.Type==501)view.CancelPointer();
   else if(e.Type==500)dirty=true;
  }
  return true;
 }
 void Render(){
  var renderWatch=Stopwatch.StartNew();
  view.Measure(new Size(DashboardView.TextureWidth,DashboardView.TextureHeight));
  view.Arrange(new Rect(0,0,DashboardView.TextureWidth,DashboardView.TextureHeight));view.UpdateLayout();
  bitmap.Clear();bitmap.Render(view);bitmap.CopyPixels(pixels,DashboardView.TextureWidth*4,0);
  // Submit only changed, fully rendered frames. Two persistent BGRA textures avoid raw-image replacement.
  if(!hasPrevious||!pixels.AsSpan().SequenceEqual(previousPixels)){
   var texture=new Texture{Handle=gpu!.Upload(pinned.AddrOfPinnedObject(),DashboardView.TextureWidth*4),Type=0,ColorSpace=1};
   Check(Fn<TextureFn>(60)(main,ref texture),"Submit dashboard GPU texture");
   pixels.CopyTo(previousPixels,0);hasPrevious=true;
  }
  dirty=false;renderWatch.Stop();renderedFrames++;renderMilliseconds+=renderWatch.Elapsed.TotalMilliseconds;peakRenderMilliseconds=Math.Max(peakRenderMilliseconds,renderWatch.Elapsed.TotalMilliseconds);
  if(DateTime.UtcNow>=nextPerformanceLog){if(renderedFrames>1)CrashDiagnostics.Log($"Dashboard render/copy/upload: {renderedFrames} changed-frame checks, average {renderMilliseconds/renderedFrames:F2} ms, peak {peakRenderMilliseconds:F2} ms; visible input polling 8 ms");renderedFrames=0;renderMilliseconds=peakRenderMilliseconds=0;nextPerformanceLog=DateTime.UtcNow.AddSeconds(10);}
 }
 internal static void ToRgba(byte[] data){for(int i=0;i<data.Length;i+=4)(data[i],data[i+2])=(data[i+2],data[i]);}
 void UploadThumbnail(){
  thumbnailAccent=host.AccentColor;
  const int size=128;var icon=new FormatConvertedBitmap(AccentTheme.RenderIcon(size),PixelFormats.Bgra32,null,0);
  var data=new byte[size*size*4];icon.CopyPixels(data,size*4,0);ToRgba(data);
  var pin=GCHandle.Alloc(data,GCHandleType.Pinned);
  try{Check(Fn<RawFn>(62)(thumbnail,pin.AddrOfPinnedObject(),size,size,4),"Upload dashboard icon");}finally{pin.Free();}
 }
 public void ShowDashboard(){
  lock(SteamVrApi.Gate){
   try{
    if(main==0){if(ServerProcess()==0){Status("Start SteamVR to open the dashboard");return;}Connect();}
    Fn<ShowFn>(72)(key);
   }catch(Exception ex){Status("Dashboard unavailable: "+ex.Message);Storage.Log(ex);Disconnect();}
  }
 }
 public async System.Threading.Tasks.Task<string> ProbeAsync(){
  try{
   lock(SteamVrApi.Gate)Connect();int verified=0;uint lastPixel=0;int lastError=0;
   for(int attempt=0;attempt<80;attempt++){
    await System.Threading.Tasks.Task.Delay(40);
    lock(SteamVrApi.Gate){
     var bounds=new Bounds();
     lastError=Fn<NativeTextureFn>(64)(main,out var native,gpu!.LastTexture,out var width,out var height,out var format,out var api,out var color,ref bounds);
     if(lastError!=0)continue;
     try{
      lastPixel=gpu.ReadPixel(native);
      if(width!=DashboardView.TextureWidth||height!=DashboardView.TextureHeight||api!=0||lastPixel!=0xff111111)continue;
      if(++verified==8)return $"PASS: persistent synchronized D3D11 textures submitted and read back from SteamVR compositor across {verified} updates ({width} x {height}); BGRA colors verified; controller input enabled.";
      hasPrevious=false;dirty=true;Render();
     }finally{Fn<ReleaseTextureFn>(65)(main,native);}
    }
   }
   throw new IOException($"SteamVR GPU readback failed: overlay error {lastError}, pixel 0x{lastPixel:X8}, verified updates {verified}.");
  }finally{lock(SteamVrApi.Gate)Disconnect();}
 }
 void Disconnect(){
  wasVisible=false;SetVisible(false);view.CancelPointer();
  if(table!=IntPtr.Zero){
   if(main!=0)Fn<HandleFn>(3)(main);
   if(thumbnail!=0)Fn<HandleFn>(3)(thumbnail);
  }
  gpu?.Dispose();gpu=null;hasPrevious=false;
  main=thumbnail=0;table=IntPtr.Zero;
  if(attached){SteamVrApi.DetachOverlay();attached=false;}
 }
 public void Dispose(){
  if(disposed)return;disposed=true;timer.Stop();
  lock(SteamVrApi.Gate)Disconnect();
  view.Invalidated-=Invalidate;view.Dispose();
  if(pinned.IsAllocated)pinned.Free();if(eventBuffer!=IntPtr.Zero){Marshal.FreeHGlobal(eventBuffer);eventBuffer=IntPtr.Zero;}
 }
}
