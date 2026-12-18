using System;
using System.Diagnostics;
namespace SmoothTracking;
// Wait for the first SteamVR session when the app is opened manually beforehand.
// Once a session has started, normal shutdown or process loss closes the app once.
internal sealed class SteamVrLifetime {
 bool observed,closed;
 public bool Observe(bool running,bool quitNotification=false){if(closed)return false;if(running)observed=true;if(quitNotification||(observed&&!running)){closed=true;return true;}return false;}
 static readonly object serverLock=new();
 static Process? server;
 static DateTime nextScan;
 // Returns the vrserver pid of the current Windows session, or 0. Keeps the process object so a running server costs no enumeration.
 public static int ServerPid(){lock(serverLock){
  if(server!=null){try{if(!server.HasExited)return server.Id;}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}server.Dispose();server=null;}
  var now=DateTime.UtcNow;if(now<nextScan)return 0;
  int session;using(var current=Process.GetCurrentProcess())session=current.SessionId;
  foreach(var process in Process.GetProcessesByName("vrserver")){try{if(server==null&&!process.HasExited&&process.SessionId==session){server=process;continue;}}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}process.Dispose();}
  if(server==null){nextScan=now.AddMilliseconds(1000);return 0;}
  // Hold one handle so Windows cannot hand the pid to another process while it is cached.
  try{_=server.SafeHandle;}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
  try{return server.Id;}catch(InvalidOperationException){server.Dispose();server=null;return 0;}
 }}
 public static bool IsRunning()=>ServerPid()!=0;
}
