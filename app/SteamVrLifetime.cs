using System;
using System.Diagnostics;
namespace SmoothTracking;
// Wait for the first SteamVR session when the app is opened manually beforehand.
// Once a session has started, normal shutdown or process loss closes the app once.
internal sealed class SteamVrLifetime {
 bool observed,closed;
 public bool Observe(bool running,bool quitNotification=false){if(closed)return false;if(running)observed=true;if(quitNotification||(observed&&!running)){closed=true;return true;}return false;}
 public static bool IsRunning(){int session;using(var current=Process.GetCurrentProcess())session=current.SessionId;var processes=Process.GetProcessesByName("vrserver");bool running=false;foreach(var process in processes){try{if(!process.HasExited&&process.SessionId==session)running=true;}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}finally{process.Dispose();}}return running;}
}
