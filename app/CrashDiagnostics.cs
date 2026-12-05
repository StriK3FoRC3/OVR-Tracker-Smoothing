using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
namespace SmoothTracking;
internal static class CrashDiagnostics {
 static readonly object gate=new();
 static string? session;
 static bool installed,completed;
 static System.Threading.Timer? heartbeat;
 static string reason="No shutdown reason recorded";
 internal static string Folder=>Path.Combine(Storage.DataDirOverridden?Storage.DirectoryPath:AppContext.BaseDirectory,"logs");
 internal static void Install(){
  if(installed)return;installed=true;
  AppDomain.CurrentDomain.UnhandledException+=(_,e)=>LogException("UNHANDLED MANAGED EXCEPTION; terminating="+e.IsTerminating,e.ExceptionObject as Exception??new Exception(e.ExceptionObject?.ToString()),true);
  TaskScheduler.UnobservedTaskException+=(_,e)=>LogException("UNOBSERVED TASK EXCEPTION",e.Exception);
  System.Windows.Forms.Application.ThreadException+=(_,e)=>{LogException("WINFORMS UI EXCEPTION",e.Exception);System.Windows.MessageBox.Show(e.Exception.Message,"OVR Tracker Smoothing error");};
 }
 internal static void StartSession(){
  try{
   Directory.CreateDirectory(Folder);
   RecoverUnfinishedSessions();
   session=Path.Combine(Folder,"session-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff")+"-"+Environment.ProcessId+".log");
   Log("SESSION START; pid="+Environment.ProcessId+"; executable="+Environment.ProcessPath+"; version="+Assembly.GetExecutingAssembly().GetName().Version+"; runtime="+Environment.Version+"; OS="+Environment.OSVersion+"; 64bit="+Environment.Is64BitProcess);
   Log("Windows job: "+DetachedProcess.JobDescription());
   heartbeat=new System.Threading.Timer(_=>{try{File.WriteAllText(session+".heartbeat",DateTimeOffset.UtcNow.ToString("O"));}catch{}},null,TimeSpan.Zero,TimeSpan.FromSeconds(5));
   foreach(var old in new DirectoryInfo(Folder).GetFiles("session-*.log").OrderByDescending(f=>f.LastWriteTimeUtc).Skip(20)){try{File.Delete(old.FullName);File.Delete(old.FullName+".complete");File.Delete(old.FullName+".watching");File.Delete(old.FullName+".heartbeat");File.Delete(old.FullName+".recovered");}catch{}}
   string watcher=Path.Combine(AppContext.BaseDirectory,"OVR Tracker Smoothing.CrashWatch.exe");
   if(!File.Exists(watcher)){Log("MONITOR UNAVAILABLE: "+watcher);return;}
   using var parent=Process.GetCurrentProcess();
   var start=new ProcessStartInfo(watcher){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,WorkingDirectory=AppContext.BaseDirectory};
   start.ArgumentList.Add(Environment.ProcessId.ToString());start.ArgumentList.Add(parent.StartTime.ToUniversalTime().ToFileTimeUtc().ToString());start.ArgumentList.Add(session);
   int child=DetachedProcess.Start(start);Log("Crash monitor launched; pid="+child);
  }catch(Exception ex){LogException("DIAGNOSTICS STARTUP ERROR",ex);}
 }
 internal static void RecoverUnfinishedSessions(){
  foreach(var previous in new DirectoryInfo(Folder).GetFiles("session-*.log").OrderBy(f=>f.LastWriteTimeUtc)){try{
   if(File.Exists(previous.FullName+".complete")||File.Exists(previous.FullName+".recovered"))continue;
   string text=File.ReadAllText(previous.FullName);if(text.Contains("[crash-monitor] UNEXPECTED EXIT")||text.Contains("[crash-monitor] NORMAL EXIT"))continue;
   if(!int.TryParse(Path.GetFileNameWithoutExtension(previous.Name).Split('-').Last(),out int pid))continue;
   try{using var process=Process.GetProcessById(pid);if(!process.HasExited)continue;}catch(ArgumentException){}
   string report=DateTimeOffset.UtcNow.ToString("O")+" RECOVERED UNFINISHED SESSION; process no longer exists; no completed shutdown or monitor result; cause unknown.\nSession: "+previous.FullName+"\n";
   if(File.Exists(previous.FullName+".heartbeat"))report+="Last heartbeat: "+File.ReadAllText(previous.FullName+".heartbeat")+"\n";
   File.AppendAllText(previous.FullName,report);File.WriteAllText(previous.FullName+".recovered",report);File.WriteAllText(Path.Combine(Folder,"last-unfinished-session.txt"),report);
  }catch{}}
 }
 internal static async Task RunProbeAsync(bool abrupt){
  StartSession();if(session==null)throw new IOException("No diagnostic session created.");
  for(int attempt=0;attempt<100&&!File.Exists(session+".watching");attempt++)await Task.Delay(25);
  if(!File.Exists(session+".watching"))throw new IOException("Crash monitor did not attach.");
  try{throw new InvalidOperationException("Expected test exception");}catch(Exception ex){LogException("Synthetic diagnostic test",ex);}
  if(abrupt){Log("TEST: exiting without WPF shutdown");Environment.Exit(23);}
  RequestExit("Diagnostic test normal exit");Complete(0);
 }
 internal static void Log(string message){try{lock(gate){Directory.CreateDirectory(Folder);string file=session??Path.Combine(Folder,"startup-errors.log");if(File.Exists(file)&&new FileInfo(file).Length>4*1024*1024){file+=".overflow";if(File.Exists(file)&&new FileInfo(file).Length>4*1024*1024)File.Delete(file);}using var output=new FileStream(file,FileMode.Append,FileAccess.Write,FileShare.ReadWrite);var bytes=Encoding.UTF8.GetBytes(DateTimeOffset.UtcNow.ToString("O")+" ["+Environment.ProcessId+"] "+message+"\n");output.Write(bytes);output.Flush(true);}}catch{}}
 internal static void LogException(string context,Exception exception,bool fatal=false){string report=context+"\n"+exception;Log(report);try{Directory.CreateDirectory(Folder);File.WriteAllText(Path.Combine(Folder,fatal?"last-managed-crash.txt":"last-error.txt"),DateTimeOffset.UtcNow.ToString("O")+"\n"+report+"\nSession: "+session);}catch{}}
 internal static void RequestExit(string value){reason=value;Log("EXIT REQUESTED: "+value);}
 internal static void Complete(int code){if(session==null||completed)return;completed=true;heartbeat?.Dispose();Log("SHUTDOWN COMPLETE; reason="+reason+"; exitCode="+code);try{File.WriteAllText(session+".complete",reason+"\nexitCode="+code);}catch{}}
}
