using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
namespace SmoothTracking;
// Ask Windows for an independent child where the enclosing job explicitly permits it.
// If that is not permitted, keep diagnostics available with an ordinary child.
internal static class DetachedProcess {
 [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct StartupInfo {
  public int Size;public string? Reserved,Desktop,Title;public int X,Y,Width,Height,XChars,YChars,Fill,Flags;public short Show,ReservedSize;public IntPtr ReservedData,Input,Output,Error;
 }
 [StructLayout(LayoutKind.Sequential)]struct ProcessInfo {public IntPtr Process,Thread;public int Pid,Tid;}
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool CreateProcessW(string application,StringBuilder command,IntPtr processAttributes,IntPtr threadAttributes,bool inherit,uint flags,IntPtr environment,string directory,ref StartupInfo startup,out ProcessInfo process);
 [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr handle);
 [DllImport("kernel32.dll",SetLastError=true)]static extern bool IsProcessInJob(IntPtr process,IntPtr job,out bool inJob);
 [DllImport("kernel32.dll",SetLastError=true)]static extern bool QueryInformationJobObject(IntPtr job,int info,IntPtr buffer,uint size,IntPtr returned);
 internal static string JobDescription(){using var process=Process.GetCurrentProcess();if(!IsProcessInJob(process.Handle,IntPtr.Zero,out bool inside))return "unknown";if(!inside)return "none";var buffer=Marshal.AllocHGlobal(144);try{return QueryInformationJobObject(IntPtr.Zero,9,buffer,144,IntPtr.Zero)?"limits=0x"+Marshal.ReadInt32(buffer,16).ToString("X"):"present; limits unavailable";}finally{Marshal.FreeHGlobal(buffer);}}
 static string Quote(string value){var result=new StringBuilder("\"");int slashes=0;foreach(char c in value){if(c=='\\'){slashes++;continue;}if(c=='\"'){result.Append('\\',slashes*2+1);result.Append(c);}else{result.Append('\\',slashes);result.Append(c);}slashes=0;}result.Append('\\',slashes*2);return result.Append('"').ToString();}
 internal static int Start(ProcessStartInfo start){
  string command=Quote(start.FileName)+" "+string.Join(" ",start.ArgumentList.Select(Quote));var startup=new StartupInfo{Size=Marshal.SizeOf<StartupInfo>()};
  bool separate=CreateProcessW(start.FileName,new StringBuilder(command),IntPtr.Zero,IntPtr.Zero,false,0x01000000|0x08000000,IntPtr.Zero,start.WorkingDirectory,ref startup,out var process);
  if(!separate){int error=Marshal.GetLastWin32Error();CrashDiagnostics.Log("Independent monitor launch unavailable; Win32 error="+error+"; using ordinary child");if(!CreateProcessW(start.FileName,new StringBuilder(command),IntPtr.Zero,IntPtr.Zero,false,0x08000000,IntPtr.Zero,start.WorkingDirectory,ref startup,out process))throw new Win32Exception(Marshal.GetLastWin32Error());}
  CloseHandle(process.Thread);CloseHandle(process.Process);CrashDiagnostics.Log("Monitor launch independence requested="+separate);return process.Pid;
 }
}
