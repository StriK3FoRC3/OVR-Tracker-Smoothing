using System;
using System.Linq;
using System.Diagnostics;
using System.Security.Principal;
using System.Threading;
using System.Windows;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;

namespace SmoothTracking;
public partial class App:System.Windows.Application {
 Mutex? singleton;
 EventWaitHandle? showEvent,quitEvent,restartEvent;
 RegisteredWaitHandle? quitWait,restartWait;
 bool restartRequested;
 RegisteredWaitHandle? wait;
 Forms.NotifyIcon? tray;
 Drawing.Icon? ownedTrayIcon;
 readonly SteamVrLifetime steamVrLifetime=new();
 System.Windows.Threading.DispatcherTimer? steamVrMonitor;
 public SteamVrDashboard? Dashboard {get;private set;}
 public bool Quitting {get;private set;}
 public App(){
  // Self-test writes settings; keep it away from the real profile before Storage reads the data dir override.
  if(Environment.GetCommandLineArgs().Contains("--self-test")&&string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Storage.DataDirVariable)))Environment.SetEnvironmentVariable(Storage.DataDirVariable,System.IO.Path.Combine(System.IO.Path.GetTempPath(),"SmoothTracking-selftest"));
  CrashDiagnostics.Install();DispatcherUnhandledException+=(_,args)=>{CrashDiagnostics.LogException("WPF dispatcher exception (handled)",args.Exception);System.Windows.MessageBox.Show(args.Exception.Message,"OVR Tracker Smoothing");args.Handled=true;};}
 static void ExportIcon(string path){
  int[] sizes={16,20,24,32,48,64,256};var blobs=new System.Collections.Generic.List<byte[]>();
  foreach(var size in sizes){var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(AccentTheme.RenderIcon(size)));using var png=new System.IO.MemoryStream();encoder.Save(png);blobs.Add(png.ToArray());}
  using var file=new System.IO.BinaryWriter(System.IO.File.Create(path));
  file.Write((ushort)0);file.Write((ushort)1);file.Write((ushort)sizes.Length);int offset=6+16*sizes.Length;
  for(int n=0;n<sizes.Length;n++){file.Write((byte)(sizes[n]>=256?0:sizes[n]));file.Write((byte)(sizes[n]>=256?0:sizes[n]));file.Write((byte)0);file.Write((byte)0);file.Write((ushort)1);file.Write((ushort)32);file.Write((uint)blobs[n].Length);file.Write((uint)offset);offset+=blobs[n].Length;}
  foreach(var blob in blobs)file.Write(blob);
 }
 protected override async void OnStartup(StartupEventArgs e){
  base.OnStartup(e);
  // OnExplicitShutdown: an unhandled startup error would otherwise leave an invisible process holding the single-instance mutex.
  try{await StartApp(e);}catch(Exception ex){try{CrashDiagnostics.LogException("Startup failed",ex,true);System.Windows.MessageBox.Show(ex.Message,"OVR Tracker Smoothing");}finally{Shutdown(1);}}
 }
 async System.Threading.Tasks.Task StartApp(StartupEventArgs e){
  if(e.Args.Contains("--diagnostics-test")&&Environment.GetEnvironmentVariable("SMOOTHTRACKING_DIAGNOSTICS_TEST")=="1"){await CrashDiagnostics.RunProbeAsync(e.Args.Contains("--abrupt"));Shutdown(0);return;}
  if(e.Args.Contains("--export-icon")){try{int at=Array.IndexOf(e.Args,"--export-icon");ExportIcon(e.Args[at+1]);Shutdown(0);}catch(Exception ex){Storage.Log(ex);Shutdown(1);}return;}
  if(e.Args.Contains("--self-test")){try{await SelfTest.Run();Shutdown(0);}catch(Exception ex){System.IO.File.WriteAllText(System.IO.Path.Combine(AppContext.BaseDirectory,"self-test-results.txt"),ex.ToString());Shutdown(1);}return;}
  bool firstStart=false;
  if(!e.Args.Contains("--quit")){
   if(!Storage.IsWritable(Storage.DirectoryPath)){
    var folder=Storage.DirectoryPath;
    CrashDiagnostics.Log("Data folder is not writable: "+folder);
    System.Windows.MessageBox.Show("OVR Tracker Smoothing cannot write to its folder:\n"+folder+"\n\nSettings and logs are stored next to the program. Please move the folder somewhere writable (for example Documents or Desktop) and start it again.","OVR Tracker Smoothing");
    Shutdown(1);return;
   }
   try{if(Storage.Migrate(Storage.LegacyDirectory,Storage.DirectoryPath))CrashDiagnostics.Log("Migrated settings from "+Storage.LegacyDirectory);}catch(Exception ex){Storage.Log(ex);}
   firstStart=!System.IO.File.Exists(Storage.FilePath);
  }
  if(e.Args.Contains("--refresh-app-registration")){try{var refresh=Storage.Load();if(Storage.SettingsUnreadable)throw new System.IO.IOException(Storage.LoadWarning);if(!refresh.IntegrationDeclined)Integration.SetAutostart(refresh.StartWithSteamVr);Shutdown(0);}catch(Exception ex){Storage.Log(ex);Shutdown(1);}return;}
  if(e.Args.Contains("--install")){try{string sid;using(var who=WindowsIdentity.GetCurrent())sid=who.User!.Value;using var guard=new Mutex(true,@"Local\SmoothTracking-UI-"+sid,out bool available);if(!available)throw new InvalidOperationException("Quit OVR Tracker Smoothing before running --install.");await Integration.RegisterDriver(true);var p=Storage.Load();p.RegisteredDriverFolder=Integration.DriverFolder;p.IntegrationInstalled=true;p.IntegrationDeclined=false;p.IntegrationSetupPending=false;Storage.Save(p);Integration.SetAutostart(p.StartWithSteamVr);Shutdown(0);}catch(Exception ex){Storage.Log(ex);System.IO.File.WriteAllText(System.IO.Path.Combine(AppContext.BaseDirectory,"install-results.txt"),ex.ToString());Shutdown(1);}return;}
  if(e.Args.Contains("--dashboard-probe")){try{var test=new MainWindow();test.Initialize(true);using var dashboard=new SteamVrDashboard(test,"local.smoothtracking.dashboard.probe");System.IO.File.WriteAllText(System.IO.Path.Combine(AppContext.BaseDirectory,"dashboard-probe.txt"),await dashboard.ProbeAsync());Shutdown(0);}catch(Exception ex){System.IO.File.WriteAllText(System.IO.Path.Combine(AppContext.BaseDirectory,"dashboard-probe.txt"),ex.ToString());Shutdown(1);}return;}
  string id;using(var identity=WindowsIdentity.GetCurrent())id=identity.User!.Value;
  if(e.Args.Contains("--reset-current-profile")){
   try{
    using var guard=new Mutex(true,@"Local\SmoothTracking-UI-"+id,out bool available);
    if(!available)throw new InvalidOperationException("Quit OVR Tracker Smoothing before resetting the profile.");
    var settings=Storage.Load();if(Storage.LoadWarning!=null)throw new InvalidOperationException(Storage.LoadWarning);
    var active=settings.Profiles.Single(p=>p.Name==settings.ActiveProfile);
    foreach(var device in active.Devices){device.Enabled=true;device.PositionMs=0;device.RotationMs=0;device.SplitChannels=false;}
    Storage.Save(settings);Shutdown(0);
   }catch(Exception ex){Storage.Log(ex);Shutdown(1);}return;
  }
  bool Signal(string name){try{using var signal=EventWaitHandle.OpenExisting(name+id);signal.Set();return true;}catch(WaitHandleCannotBeOpenedException){return false;}}
  if(e.Args.Contains("--quit")){Signal(@"Local\SmoothTracking-Quit-");Shutdown();return;}
  if(e.Args.Contains("--restart")&&Signal(@"Local\SmoothTracking-Restart-")){Shutdown();return;}
  singleton=new Mutex(true,@"Local\SmoothTracking-UI-"+id,out bool created);
  showEvent=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\SmoothTracking-Show-"+id);
  if(!created){if(!e.Args.Contains("--background"))showEvent.Set();Shutdown();return;}
  CrashDiagnostics.StartSession();
  CrashDiagnostics.Log("Startup mode="+(e.Args.Contains("--background")?"SteamVR/background":"desktop"));
  quitEvent=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\SmoothTracking-Quit-"+id);
  restartEvent=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\SmoothTracking-Restart-"+id);
  quitWait=ThreadPool.RegisterWaitForSingleObject(quitEvent,(_,__)=>Dispatcher.BeginInvoke(()=>QuitWithReason("Quit command received")),null,Timeout.Infinite,false);
  restartWait=ThreadPool.RegisterWaitForSingleObject(restartEvent,(_,__)=>Dispatcher.BeginInvoke(Restart),null,Timeout.Infinite,false);
  var window=new MainWindow();MainWindow=window;
  SessionEnding+=(_,__)=>{CrashDiagnostics.RequestExit("Windows session ending");Quitting=true;RemoveTray();window.PrepareShutdown();};
  wait=ThreadPool.RegisterWaitForSingleObject(showEvent,(_,__)=>Dispatcher.BeginInvoke(()=>ShowWindow()),null,Timeout.Infinite,false);
  tray=new Forms.NotifyIcon {Text="OVR Tracker Smoothing",Icon=Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!)??Drawing.SystemIcons.Application,Visible=true};
  AccentTheme.Changed+=UpdateTrayIcon;UpdateTrayIcon();
  var menu=new Forms.ContextMenuStrip{
   BackColor=Drawing.Color.FromArgb(0x1A,0x1C,0x24),ForeColor=Drawing.Color.FromArgb(0xE8,0xEA,0xF2),
   ShowImageMargin=false,Padding=new Forms.Padding(5),
   Renderer=new Forms.ToolStripProfessionalRenderer(new TrayMenuColors()){RoundedEdges=false}
  };
  Forms.ToolStripMenuItem AddTrayItem(string label,Action action){
   var item=new Forms.ToolStripMenuItem(label){Padding=new Forms.Padding(10,5,10,5)};
   item.Click+=(_,__)=>Dispatcher.Invoke(action);
   menu.Items.Add(item);
   return item;
  }
  AddTrayItem("Open Tracker Smoothing",ShowWindow);
  var smoothingItem=AddTrayItem("Disable smoothing",()=>{
   if(window.Enabled)window.BypassAll();
   else window.Enabled=true;
  });
  menu.Opening+=(_,__)=>smoothingItem.Text=window.Enabled?"Disable smoothing":"Enable smoothing";
  menu.Items.Add(new Forms.ToolStripSeparator());
  AddTrayItem("Restart Tracker Smoothing",Restart);
  AddTrayItem("Quit Tracker Smoothing",Quit);
  tray.ContextMenuStrip=menu;tray.DoubleClick+=(_,__)=>Dispatcher.Invoke(ShowWindow);
  window.Initialize(e.Args.Contains("--demo"));
  if(!e.Args.Contains("--demo")){Dashboard=new SteamVrDashboard(window);Dashboard.StatusChanged+=window.SetDashboardStatus;Dashboard.VisibleChanged+=window.SetDashboardVisible;Dashboard.ShutdownRequested+=()=>SteamVrClosed("SteamVR quit notification");Dashboard.Start();
   steamVrMonitor=new(){Interval=TimeSpan.FromMilliseconds(500)};
   steamVrMonitor.Tick+=(_,__)=>{if(steamVrLifetime.Observe(SteamVrLifetime.IsRunning()))SteamVrClosed("SteamVR process exited");};
   steamVrLifetime.Observe(SteamVrLifetime.IsRunning());steamVrMonitor.Start();}
  window.ShowAtStartup(e.Args.Contains("--background"));
  if(!e.Args.Contains("--demo"))_=window.AutoInstall(firstStart);
 }
 sealed class TrayMenuColors:Forms.ProfessionalColorTable {
  public override Drawing.Color ToolStripDropDownBackground=>Drawing.Color.FromArgb(0x1A,0x1C,0x24);
  public override Drawing.Color MenuBorder=>Drawing.Color.FromArgb(0x42,0x3D,0x48);
  public override Drawing.Color MenuItemBorder=>MenuItemSelected;
  public override Drawing.Color MenuItemSelected=>Drawing.Color.FromArgb(AccentTheme.AccentDim.R,AccentTheme.AccentDim.G,AccentTheme.AccentDim.B);
  public override Drawing.Color SeparatorDark=>MenuBorder;
  public override Drawing.Color SeparatorLight=>ToolStripDropDownBackground;
 }
 void SteamVrClosed(string reason){steamVrMonitor?.Stop();Dispatcher.BeginInvoke(()=>QuitWithReason(reason));}
 void ShowWindow(){MainWindow.Show();if(MainWindow.WindowState==WindowState.Minimized)MainWindow.WindowState=WindowState.Normal;MainWindow.Activate();}
 public void Restart(){if(Quitting)return;restartRequested=true;QuitWithReason("Settings app restart");}
 void UpdateTrayIcon(){if(tray==null)return;try{var icon=AccentTheme.CreateTrayIcon();tray.Icon=icon;ownedTrayIcon?.Dispose();ownedTrayIcon=icon;}catch(Exception ex){Storage.Log(ex);}}
 void RemoveTray(){if(tray==null)return;try{tray.Visible=false;var menu=tray.ContextMenuStrip;tray.Dispose();menu?.Dispose();}catch(Exception ex){Storage.Log(ex);}finally{tray=null;ownedTrayIcon?.Dispose();ownedTrayIcon=null;}}
 public void Quit()=>QuitWithReason("Manual quit");
 void QuitWithReason(string reason){if(Quitting)return;CrashDiagnostics.RequestExit(reason);Quitting=true;steamVrMonitor?.Stop();RemoveTray();if(MainWindow is MainWindow window)window.PrepareShutdown();Shutdown();}
 protected override void OnExit(ExitEventArgs e){
  Quitting=true;steamVrMonitor?.Stop();RemoveTray();
  try{if(MainWindow is MainWindow window)window.PrepareShutdown();Dashboard?.Dispose();}catch(Exception ex){Storage.Log(ex);}
  finally{AccentTheme.Changed-=UpdateTrayIcon;wait?.Unregister(null);quitWait?.Unregister(null);restartWait?.Unregister(null);showEvent?.Dispose();quitEvent?.Dispose();restartEvent?.Dispose();singleton?.Dispose();CrashDiagnostics.Complete(e.ApplicationExitCode);base.OnExit(e);}
  if(restartRequested){try{Process.Start(new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,WorkingDirectory=AppContext.BaseDirectory});}catch(Exception ex){Storage.Log(ex);}}
 }
}
