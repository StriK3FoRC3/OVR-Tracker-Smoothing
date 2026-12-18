using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SmoothTracking;
public static class Integration {
 public static string Root=>AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
 public static string Manifest=>Path.Combine(Root,"smoothtracking.vrmanifest");
 public static string DriverFolder=>Path.Combine(Root,"driver");
 public static string DriverDll=>Path.Combine(DriverFolder,"bin","win64","driver_OVR Tracker Smoothing.dll");
 static string VrPathsFile=>Path.Combine(Storage.LocalData,"openvr","openvrpaths.vrpath");
 public static string SteamVrPath(){
  var paths=VrPathsFile;
  if(File.Exists(paths)){
   try{
    using var doc=JsonDocument.Parse(File.ReadAllText(paths));
    if(doc.RootElement.TryGetProperty("runtime",out var runtimes))
     foreach(var entry in runtimes.EnumerateArray()){
      var p=entry.GetString();if(p!=null&&File.Exists(Path.Combine(p,"bin","win64","vrpathreg.exe")))return p;
     }
   }catch(Exception e)when(e is JsonException||e is InvalidOperationException){}
  }
  string steam=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath",null) as string??@"C:\Program Files (x86)\Steam";
  string fallback=Path.Combine(steam,"steamapps","common","SteamVR");
  if(File.Exists(Path.Combine(fallback,"bin","win64","vrpathreg.exe")))return fallback;
  throw new FileNotFoundException("SteamVR was not found. Install and run SteamVR once.");
 }
 public static async Task RegisterDriver(bool install){
  string driver=DriverFolder;
  if(install&&!File.Exists(DriverDll))
   throw new FileNotFoundException("The driver is missing. Run build.ps1 or use the complete build folder.");
  await RunVrPathReg(Path.Combine(SteamVrPath(),"bin","win64","vrpathreg.exe"),install?"adddriver":"removedriver",driver);
 }
 static async Task RunVrPathReg(string exe,string verb,string folder){
  var start=new ProcessStartInfo(exe){
   UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true
  };
  start.ArgumentList.Add(verb);start.ArgumentList.Add(folder);
  using var process=Process.Start(start)??throw new IOException("Unable to run vrpathreg");
  var output=process.StandardOutput.ReadToEndAsync();var error=process.StandardError.ReadToEndAsync();
  await process.WaitForExitAsync();
  if(process.ExitCode!=0)throw new IOException("SteamVR registration failed: "+await output+" "+await error);
 }
 static string Normalize(string path){try{return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);}catch{return path;}}
 public static List<string> ReadExternalDrivers(){
  var list=new List<string>();
  if(!File.Exists(VrPathsFile))return list;
  try{
   using var doc=JsonDocument.Parse(File.ReadAllText(VrPathsFile));
   if(doc.RootElement.TryGetProperty("external_drivers",out var drivers)&&drivers.ValueKind==JsonValueKind.Array)
    foreach(var entry in drivers.EnumerateArray())if(entry.ValueKind==JsonValueKind.String&&entry.GetString() is {Length:>0} p)list.Add(p);
  }catch(Exception e)when(e is JsonException||e is InvalidOperationException||e is IOException){}
  return list;
 }
 internal static bool IsOurDriverFolder(string folder,string? remembered=null){
  // Exactly the folder this app registered earlier counts once it no longer exists (moved or renamed); a path shape alone never does.
  // While the folder still exists its manifest decides, so a tampered settings.json cannot unregister another product's driver.
  if(!string.IsNullOrWhiteSpace(remembered)&&!Directory.Exists(folder)&&string.Equals(Normalize(folder),Normalize(remembered),StringComparison.OrdinalIgnoreCase))return true;
  // Pre-"app" layout: the driver sat at <root>\driver (possibly already deleted by a rebuild).
  if(string.Equals(Normalize(folder),Normalize(Path.Combine(Storage.LauncherFolder,"driver")),StringComparison.OrdinalIgnoreCase))return true;
  try{using var doc=JsonDocument.Parse(File.ReadAllText(Path.Combine(folder,"driver.vrdrivermanifest")));return doc.RootElement.TryGetProperty("name",out var n)&&n.GetString() is "OVR Tracker Smoothing" or "smoothtracking";}catch{return false;}
 }
 // Pure: what must change in SteamVR's external_drivers so exactly this folder is registered.
 public static (bool Add,List<string> RemoveStale) PlanDriver(IEnumerable<string> listed,string driver,Func<string,bool> isOurs){
  var list=listed.ToList();string current=Normalize(driver);
  if(list.Any(p=>string.Equals(Normalize(p),current,StringComparison.OrdinalIgnoreCase)))return (false,new());
  return (true,list.Where(isOurs).ToList());
 }
 // Pure: auto-install/repair runs on the first start (or while the first install is still pending), or when it was installed and the registration no longer matches. Declined (user uninstalled) always wins.
 public static bool ShouldAutoInstall(bool declined,bool firstStart,bool installed,bool registrationCurrent)=>!declined&&(firstStart||(installed&&!registrationCurrent));
 // Full start-up decision. A corrupt settings.json never counts as first start; a first start stays pending (and is retried) until the driver registered once.
 public static (bool SetPending,bool Install) Decide(bool loadWarning,bool firstStart,bool declined,bool pending,bool installed,bool registrationCurrent){
  if(loadWarning)firstStart=false;
  bool setPending=firstStart&&!declined&&!pending;
  return(setPending,ShouldAutoInstall(declined,firstStart||pending,installed,registrationCurrent));
 }
 public static bool ManifestCurrent(string? registered)=>string.Equals(registered,Manifest,StringComparison.OrdinalIgnoreCase);
 public static bool DriverRegistered()=>!PlanDriver(ReadExternalDrivers(),DriverFolder,_=>false).Add;
 public sealed record RepairResult(bool DriverOk,bool ManifestOk,bool DriverListChanged);
 // Registers this folder's driver and app manifest. Throws nothing; failures are logged and leave state retryable.
 public static async Task<RepairResult> Repair(string? registeredManifest,bool autostart,Action<string> log,string? registeredDriver=null){
  bool driverOk=false,manifestOk=false,changed=false;
  try{
   if(!File.Exists(DriverDll))log("Auto-install skipped: driver DLL missing at "+DriverDll);
   else{
    var plan=PlanDriver(ReadExternalDrivers(),DriverFolder,p=>IsOurDriverFolder(p,registeredDriver));
    if(plan.Add){
     string exe=Path.Combine(SteamVrPath(),"bin","win64","vrpathreg.exe");
     foreach(var stale in plan.RemoveStale){log("Removing stale driver registration: "+stale);await RunVrPathReg(exe,"removedriver",stale);changed=true;}
     await RunVrPathReg(exe,"adddriver",DriverFolder);changed=true;
    }
    driverOk=true;
   }
  }catch(Exception e){log("Auto-install driver step failed: "+e.Message);}
  try{
   if(!ManifestCurrent(registeredManifest)){await Task.Run(()=>ReplaceManifest(registeredManifest,autostart));}
   manifestOk=true;
  }catch(Exception e){log("Auto-install app manifest step failed (will retry next start): "+e.Message);}
  return new(driverOk,manifestOk,changed);
 }
 public static void WriteManifest(){
  var manifest=new {source="builtin",applications=new[]{new{
   app_key="local.smoothtracking.settings",launch_type="binary",
   binary_path_windows=Path.Combine(Storage.LauncherFolder,"OVR Tracker Smoothing.exe"),arguments="--background",
   is_dashboard_overlay=true,strings=new{en_us=new{name="OVR Tracker Smoothing",description="Per-device SteamVR smoothing"}}
  }}};
  File.WriteAllText(Manifest,JsonSerializer.Serialize(manifest,Storage.Json));
 }
 [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int ManifestFn([MarshalAs(UnmanagedType.LPUTF8Str)]string file,[MarshalAs(UnmanagedType.I1)]bool temporary);
 [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int RemoveFn([MarshalAs(UnmanagedType.LPUTF8Str)]string file);
 [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int AutoFn([MarshalAs(UnmanagedType.LPUTF8Str)]string key,[MarshalAs(UnmanagedType.I1)]bool on);
 static void RemoveManifest(IntPtr table,string path,bool strict){
  SteamVrApi.Function<AutoFn>(table,17)("local.smoothtracking.settings",false);
  int result=SteamVrApi.Function<RemoveFn>(table,1)(path);
  if(result!=0&&strict)throw new IOException("Could not remove SteamVR app manifest ("+result+").");
 }
 // Removes an arbitrary manifest path from SteamVR (strict=false ignores "not registered").
 public static void RemoveManifest(string path,bool strict=true)=>SteamVrApi.Configure(table=>RemoveManifest(table,path,strict));
 static void AddManifest(IntPtr table,bool on){
  WriteManifest();
  int result=SteamVrApi.Function<ManifestFn>(table,0)(Manifest,false);
  if(result!=0)throw new IOException("Could not register SteamVR app manifest ("+result+").");
  result=SteamVrApi.Function<AutoFn>(table,17)("local.smoothtracking.settings",on);
  if(result!=0)throw new IOException("Could not change SteamVR auto-launch ("+result+").");
 }
 static void ReplaceManifest(string? old,bool on)=>SteamVrApi.Configure(table=>{
  if(!string.IsNullOrEmpty(old))RemoveManifest(table,old,false);
  AddManifest(table,on);
 });
 public static void SetAutostart(bool on,bool remove=false){
  SteamVrApi.Configure(table=>{if(remove)RemoveManifest(table,Manifest,true);else AddManifest(table,on);});
 }
}
