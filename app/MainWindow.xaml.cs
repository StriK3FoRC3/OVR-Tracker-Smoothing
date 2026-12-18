using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
namespace SmoothTracking;
public sealed class UiText:Observable {string text="";public string Text {get=>text;set{if(text==value)return;text=value;Notify();}}public void Clear()=>Text="";}
public sealed class UiFlag:Observable {bool on=true;public bool IsEnabled {get=>on;set{if(on==value)return;on=value;Notify();}}}
public partial class MainWindow:Window,INotifyPropertyChanged {
 public event PropertyChangedEventHandler? PropertyChanged;
 void Notify([CallerMemberName]string? name=null)=>PropertyChanged?.Invoke(this,new(name));
 Preferences preferences=Storage.Load();
 ProfileWorkspace workspace=null!;
 readonly HashSet<string> connectedDevices=new();
 bool driverOnline;
 internal Profile Current=>preferences.Profiles.First(p=>p.Name==preferences.ActiveProfile);
 public ObservableCollection<DeviceRow> Devices {get;}=new();
 public ObservableCollection<DeviceRow> Categories {get;}=new();
 public ObservableCollection<string> ProfileNames {get;}=new();
 public UiText ConnectionLabel {get;}=new(){Text="SteamVR offline"};
 public UiText Footer {get;}=new(){Text="Changes apply live. Click Save to keep profile edits."};
 public UiText IntegrationLabel {get;}=new();
 public UiText DashboardStatus {get;}=new();
 public UiText NewProfileName {get;}=new();
 public UiFlag InstallButton {get;}=new();
 public DashboardView? DesktopView {get;private set;}
 public string ConnectionStatus=>ConnectionLabel.Text;
 readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(100)};
 readonly DispatcherTimer windowSaveTimer=new(){Interval=TimeSpan.FromMilliseconds(350)};
 readonly DispatcherTimer themeSaveTimer=new(){Interval=TimeSpan.FromMilliseconds(250)};
 public string AccentColor {get=>preferences.AccentColor;set{if(!AccentTheme.TryNormalize(value,out var hex)||hex==preferences.AccentColor)return;preferences.AccentColor=hex;ApplyAccent();}}
 public string Accent2Color {get=>preferences.Accent2Color;set{if(!AccentTheme.TryNormalize(value,out var hex)||hex==preferences.Accent2Color)return;preferences.Accent2Color=hex;ApplyAccent();}}
 void ApplyAccent([System.Runtime.CompilerServices.CallerMemberName]string? name=null){AccentTheme.Apply(preferences.AccentColor,preferences.Accent2Color);Icon=AccentTheme.CreateWindowIcon();Notify(name);if(ready){themeSaveTimer.Stop();themeSaveTimer.Start();}}
 public void OpenLogs(){try{System.IO.Directory.CreateDirectory(CrashDiagnostics.Folder);Process.Start(new ProcessStartInfo(CrashDiagnostics.Folder){UseShellExecute=true});}catch(Exception ex){Storage.Log(ex);}}
 readonly DispatcherTimer saveTimer=new(){Interval=TimeSpan.FromMilliseconds(300)};
 readonly DispatcherTimer animationTimer=new(){Interval=TimeSpan.FromMilliseconds(10)};
 readonly Dictionary<string,DateTime> motionUntil=new();
 DeviceRow? selectedRow;
 public DeviceRow? SelectedRow {get=>selectedRow;set{if(selectedRow==value)return;if(selectedRow!=null)selectedRow.IsSelected=false;selectedRow=value;if(value!=null)value.IsSelected=true;Notify();}}
 bool enabled,ready,busy,pending,demo,autostartBusy,shuttingDown,driverLost;
 int revision;
 string lastConnectionStatus="";
 public bool Enabled {get=>enabled;set{if(enabled==value)return;enabled=value;preferences.SmoothingEnabled=value;Notify();Changed();FlushSettings();}}
 public byte AdaptiveSensitivity {
  get=>preferences.AdaptiveSensitivity;
  set{
   if(value is <10 or >200||value==preferences.AdaptiveSensitivity)return;
   preferences.AdaptiveSensitivity=value;
   Notify();
   Changed();
   FlushSettings();
  }
 }
 public bool AdaptiveSmoothing {
  get=>preferences.AdaptiveSmoothing;
  set{
   if(preferences.AdaptiveSmoothing==value)return;
   preferences.AdaptiveSmoothing=value;
   Notify();
   Changed();
   FlushSettings();
  }
 }
 public bool HasUnsavedChanges=>workspace!=null&&workspace.IsDirty(Current);
 public bool CanSaveProfile=>Devices.All(d=>d.IsValid);
 public string ProfileLabel=>SelectedProfile+(HasUnsavedChanges?" *":"");
 void NotifyProfileState(){Notify(nameof(HasUnsavedChanges));Notify(nameof(CanSaveProfile));Notify(nameof(ProfileLabel));}
 public bool AutoSaveProfiles {get=>preferences.AutoSaveProfiles;set{if(value==preferences.AutoSaveProfiles)return;preferences.AutoSaveProfiles=value;Notify();FlushSettings();}}
 public bool StartWithSteamVr {get=>preferences.StartWithSteamVr;set{if(value!=preferences.StartWithSteamVr)_=ChangeAutostart(value);}}
 public bool CloseToTray {
  get=>preferences.CloseToTray;
  set{
   if(value==preferences.CloseToTray)return;
   preferences.CloseToTray=value;
   Notify();
   FlushSettings();
  }
 }
 public bool StartMinimized {
  get=>preferences.StartMinimized;
  set{
   if(value==preferences.StartMinimized)return;
   preferences.StartMinimized=value;
   Notify();
   FlushSettings();
  }
 }
 public bool AllowHeadsetSmoothing {get=>preferences.AllowHeadsetSmoothing;set{if(value==preferences.AllowHeadsetSmoothing)return;preferences.AllowHeadsetSmoothing=value;if(value)foreach(var device in Current.Devices.Where(d=>d.IsHeadset))device.Enabled=true;RebuildRows();Notify();Changed();FlushSettings();}}
 public bool AllowHandSmoothing {get=>preferences.AllowHandSmoothing;set{if(value==preferences.AllowHandSmoothing)return;preferences.AllowHandSmoothing=value;RebuildRows();Notify();Changed();FlushSettings();}}
 public double AdjustmentStep {get=>preferences.AdjustmentStep;set{if(value is not (1 or 5 or 10 or 50)||value==preferences.AdjustmentStep)return;preferences.AdjustmentStep=value;Notify();if(ready)FlushSettings();}}
 public string SelectedProfile {get=>preferences.ActiveProfile;set{if(string.IsNullOrEmpty(value)||value==preferences.ActiveProfile||!preferences.Profiles.Any(p=>p.Name==value))return;if(AutoSaveProfiles)FlushSettings();preferences.ActiveProfile=value;RebuildRows();Notify();NotifyProfileState();Changed();FlushSettings();}}
 [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
 [StructLayout(LayoutKind.Sequential)]struct NativeRect {public int Left,Top,Right,Bottom;}
 [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr hwnd,out NativeRect rect);
 [DllImport("user32.dll")]static extern bool GetClientRect(IntPtr hwnd,out NativeRect rect);
 [DllImport("user32.dll")]static extern uint GetDpiForWindow(IntPtr hwnd);
 // Default content area (same as the OVR Space Control window); the frame is added on top once the real window exists.
 const double DefaultClientWidth=822,DefaultClientHeight=567;
 bool useDefaultSize;
 void FitDefaultClientSize(){
  if(!useDefaultSize||WindowState!=WindowState.Normal)return;useDefaultSize=false;
  var handle=new WindowInteropHelper(this).Handle;
  if(handle==IntPtr.Zero||!GetWindowRect(handle,out var outer)||!GetClientRect(handle,out var inner))return;
  uint windowDpi=GetDpiForWindow(handle);double scale=windowDpi>0?windowDpi/96d:System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX;
  double frameWidth=((outer.Right-outer.Left)-(inner.Right-inner.Left))/scale,frameHeight=((outer.Bottom-outer.Top)-(inner.Bottom-inner.Top))/scale;
  if(!double.IsFinite(frameWidth)||!double.IsFinite(frameHeight)||frameWidth<0||frameHeight<0)return;
  var area=SystemParameters.WorkArea;
  Width=Math.Min(DefaultClientWidth+frameWidth,area.Width);Height=Math.Min(DefaultClientHeight+frameHeight,area.Height);
  if(WindowStartupLocation==WindowStartupLocation.CenterScreen){Left=area.Left+(area.Width-Width)/2;Top=area.Top+(area.Height-Height)/2;}
 }
 public MainWindow(){InitializeComponent();MinWidth=Preferences.MinWindowWidth;MinHeight=Preferences.MinWindowHeight;DataContext=this;SourceInitialized+=(_,__)=>{FitDefaultClientSize();if(PresentationSource.FromVisual(this) is HwndSource source&&source.CompositionTarget!=null){source.CompositionTarget.RenderMode=RenderMode.SoftwareOnly;CrashDiagnostics.Log("Desktop WPF surface: SoftwareOnly; rendering tier="+(System.Windows.Media.RenderCapability.Tier>>16));}int dark=1;DwmSetWindowAttribute(new WindowInteropHelper(this).Handle,20,ref dark,4);};SizeChanged+=(_,__)=>RememberWindowSize();StateChanged+=(_,__)=>{FitDefaultClientSize();RememberWindowSize();UpdatePollRate();};IsVisibleChanged+=(_,__)=>UpdatePollRate();LocationChanged+=(_,__)=>RememberWindowSize();Closing+=OnDesktopClosing;}
 bool dashboardVisible;
 public void SetDashboardVisible(bool visible){dashboardVisible=visible;UpdatePollRate();}
 bool ShowingLive=>dashboardVisible||(IsVisible&&WindowState!=WindowState.Minimized);
 void UpdatePollRate(){if(demo||!ready)return;var wanted=TimeSpan.FromMilliseconds(ShowingLive?100:1000);if(timer.Interval==wanted)return;timer.Interval=wanted;if(ShowingLive)_ = Poll();}
 public void Initialize(bool useDemo){
  demo=useDemo;
  if(demo)preferences=new(){ActiveProfile="Preview",Profiles=new(){new Profile{Name="Preview",Devices=new(){
   new(){Serial="DEMO-CONTROLLER-L",Name="Left controller",Kind=2,Enabled=true,PositionMs=35,RotationMs=35,SplitChannels=false},
   new(){Serial="DEMO-CONTROLLER-R",Name="Right controller",Kind=2,Enabled=true,PositionMs=35,RotationMs=35,SplitChannels=false},
   new(){Serial="DEMO-TRACKER-WAIST",Name="Waist tracker",Kind=3,Enabled=true,PositionMs=40,RotationMs=40,SplitChannels=false},
   new(){Serial="DEMO-TRACKER-LEFT",Name="Left foot tracker",Kind=3,Enabled=true,PositionMs=40,RotationMs=20,SplitChannels=true},
   new(){Serial="DEMO-TRACKER-RIGHT",Name="Right foot tracker",Kind=3,Enabled=true,PositionMs=40,RotationMs=40,SplitChannels=false},
   new(){Serial="DEMO-TRACKER-CALIBRATION",Name="Space Calibrator tracker",Kind=3,Enabled=false,PositionMs=0,RotationMs=0,SplitChannels=false},
   new(){Serial="DEMO-HMD",Name="Quest Pro · Headset",Kind=1,Enabled=false},new(){Serial="DEMO-HAND",Name="Hand Left",Kind=2,HandTracked=true,Enabled=true},new(){Serial="DEMO-HAND-R",Name="Hand Right",Kind=2,HandTracked=true,Enabled=true}
  }}}};
  RestoreWindowSize();
  windowSaveTimer.Tick+=(_,__)=>{windowSaveTimer.Stop();FlushSettings();};
  workspace=new ProfileWorkspace(preferences);
  if(demo)foreach(var device in Current.Devices)connectedDevices.Add(device.Serial);
  AccentTheme.Apply(preferences.AccentColor,preferences.Accent2Color);Icon=AccentTheme.CreateWindowIcon();
  themeSaveTimer.Tick+=(_,__)=>{themeSaveTimer.Stop();FlushSettings();};
  enabled=preferences.SmoothingEnabled;foreach(var p in preferences.Profiles)ProfileNames.Add(p.Name);RebuildRows();
  IntegrationLabel.Text=preferences.IntegrationInstalled?"Driver registered.":"Install the SteamVR driver to get started.";
  DesktopView=new DashboardView(this);DesktopSurface.Child=DesktopView;
  saveTimer.Tick+=(_,__)=>{saveTimer.Stop();FlushSettings();_ = Poll();};timer.Tick+=async(_,__)=>await Poll();
  animationTimer.Tick+=(_,__)=>AdvanceHighlights(DateTime.UtcNow);
  ready=true;
  if(demo){ConnectionLabel.Text="UI preview";InstallButton.IsEnabled=false;foreach(var row in Devices)row.Status="Tracking";}else{UpdatePollRate();timer.Start();Changed();_ = Poll();}
  if(Storage.LoadWarning!=null)Footer.Text=Storage.LoadWarning;
 }
 internal void ShowAtStartup(bool background){
  if(background)return;
  if(StartMinimized)WindowState=WindowState.Minimized;
  Show();
  if(!StartMinimized)Activate();
 }
 void OnDesktopClosing(object? sender,CancelEventArgs e){
  var app=(App)System.Windows.Application.Current;
  if(app.Quitting)return;
  RememberWindowSize();
  e.Cancel=true;
  if(CloseToTray){Hide();FlushSettings();}
  else Dispatcher.BeginInvoke(new Action(app.Quit));
 }
 void RestoreWindowSize(){
  var area=SystemParameters.WorkArea;
  // The window has a fixed size: start near it; FitDefaultClientSize() sets the exact size once the window frame exists.
  useDefaultSize=true;
  Width=DefaultClientWidth+16;
  Height=DefaultClientHeight+39;
  if(preferences.DesktopWindowLeft is double left&&preferences.DesktopWindowTop is double top&&
     double.IsFinite(left)&&double.IsFinite(top)){
   var desktop=new Rect(SystemParameters.VirtualScreenLeft,SystemParameters.VirtualScreenTop,
                        SystemParameters.VirtualScreenWidth,SystemParameters.VirtualScreenHeight);
   var titleArea=new Rect(left,top,Math.Min(Width,160),32);
   var visible=Rect.Intersect(desktop,titleArea);
   if(!visible.IsEmpty&&visible.Width>=64&&visible.Height>=24){
    WindowStartupLocation=WindowStartupLocation.Manual;
    Left=left;
    Top=top;
   }
  }
 }
 void RememberWindowSize(){
  if(!ready||demo||WindowState==WindowState.Minimized)return;
  preferences.DesktopWindowMaximized=WindowState==WindowState.Maximized;
  var bounds=WindowState==WindowState.Maximized?RestoreBounds:new Rect(Left,Top,ActualWidth,ActualHeight);
  if(!bounds.IsEmpty&&double.IsFinite(bounds.Left)&&double.IsFinite(bounds.Top)){
   preferences.DesktopWindowLeft=bounds.Left;
   preferences.DesktopWindowTop=bounds.Top;
  }
  if(!bounds.IsEmpty&&double.IsFinite(bounds.Width)&&bounds.Width>=MinWidth)preferences.DesktopWindowWidth=bounds.Width;
  if(!bounds.IsEmpty&&double.IsFinite(bounds.Height)&&bounds.Height>=MinHeight)preferences.DesktopWindowHeight=bounds.Height;
  if(!shuttingDown){windowSaveTimer.Stop();windowSaveTimer.Start();}
 }
 DeviceRow CreateRow(DeviceSetting setting,IReadOnlyList<DeviceSetting>? members=null,string? name=null,string? key=null)=>new(setting,SettingsChanged,!preferences.CollapsedDevices.Contains(key??setting.Serial),row=>{if(row.IsExpanded)preferences.CollapsedDevices.Remove(row.Serial);else preferences.CollapsedDevices.Add(row.Serial);FlushSettings();},members,false,name,key);
 internal bool UpdateConnectedDevices(IEnumerable<LiveDevice> devices){
  var connected=devices.Where(d=>d.Connected).Select(d=>d.Serial).ToHashSet();
  if(connectedDevices.SetEquals(connected))return false;
  connectedDevices.Clear();
  connectedDevices.UnionWith(connected);
  return true;
 }
 void RebuildRows(){
  string? selectedKey=SelectedRow?.Serial;Devices.Clear();Categories.Clear();
  foreach(var setting in Current.Devices.Where(d=>(!driverOnline||connectedDevices.Contains(d.Serial))&&(AllowHeadsetSmoothing||!d.IsHeadset)&&(AllowHandSmoothing||!d.IsHand)))Devices.Add(CreateRow(setting));
  string Category(DeviceSetting d)=>d.IsHand?"Hands":d.IsHeadset?"Headset":d.IsController?"Controllers":d.IsTracker?"Trackers":"Other devices";
  foreach(var group in Devices.GroupBy(d=>Category(d.Setting))){var visible=group.ToArray();if(group.Key=="Headset"&&visible.Length==1){Categories.Add(visible[0]);continue;}var members=visible.Select(r=>r.Setting).ToArray();var category=CreateRow(members[0],members,members.Length>1||group.Key is "Controllers" or "Trackers"?group.Key+" (Combined)":group.Key,"category:"+group.Key);foreach(var child in visible)category.Children.Add(child);Categories.Add(category);}
  SelectedRow=Categories.Concat(Devices).FirstOrDefault(r=>r.Serial==selectedKey)??Categories.FirstOrDefault();NotifyProfileState();UpdateActivity();
 }
 void SettingsChanged(){foreach(var row in Categories.Concat(Devices))row.RefreshValues();Notify(nameof(SelectedRow));NotifyProfileState();Changed();}
 public void SetDashboardStatus(string value)=>DashboardStatus.Text=value;
 public void OpenDashboard()=>((App)System.Windows.Application.Current).Dashboard?.ShowDashboard();
 public List<DeviceSetting> EffectiveSettings()=>Current.Devices.Select(d=>{var copy=d.Copy();if((copy.PositionMs==0&&copy.RotationMs==0)||(copy.IsHeadset&&!AllowHeadsetSmoothing)||(copy.IsHand&&!AllowHandSmoothing))copy.Enabled=false;return copy;}).ToList();
 void Changed(){if(!ready||shuttingDown)return;pending=true;revision++;saveTimer.Stop();saveTimer.Start();NotifyProfileState();Footer.Text=Devices.Any(d=>!d.IsValid)?"Enter a valid value. The last valid settings remain active.":HasUnsavedChanges?(AutoSaveProfiles?"Saving profile…":"Unsaved profile changes · click Save"):"Profile saved · "+Current.Name;}
 public void SaveCurrentProfile(){if(!CanSaveProfile){Footer.Text="Fix invalid values before saving the profile.";return;}FlushSettings(true);}
 public void FlushSettings(bool saveProfile=false){if(workspace==null)return;try{bool commit=(saveProfile||AutoSaveProfiles)&&CanSaveProfile;var snapshot=workspace.Snapshot(preferences,commit);if(!demo)Storage.Save(snapshot);workspace.Accept(snapshot);NotifyProfileState();Footer.Text=HasUnsavedChanges?"Unsaved profile changes · click Save":"Saved · "+Current.Name;}catch(Exception e){Footer.Text="Could not save: "+e.Message;Storage.Log(e);}}
 public void PrepareShutdown(){RememberWindowSize();shuttingDown=true;windowSaveTimer.Stop();timer.Stop();saveTimer.Stop();themeSaveTimer.Stop();animationTimer.Stop();FlushSettings();DesktopView?.Dispose();}
 public void DuplicateProfileForVr(){int number=1;string name;do{name="Profile "+number++;}while(preferences.Profiles.Any(p=>p.Name.Equals(name,StringComparison.OrdinalIgnoreCase)));AddProfile(Current.Copy(name));}
 void AddProfile(Profile profile){workspace.Register(profile);preferences.Profiles.Add(profile);ProfileNames.Add(profile.Name);SelectedProfile=profile.Name;FlushSettings();}
 public void CreateNewProfile(){string name=NewProfileName.Text.Trim();if(name.Length==0){int number=1;do{name="Profile "+number++;}while(preferences.Profiles.Any(p=>p.Name.Equals(name,StringComparison.OrdinalIgnoreCase)));}if(name.Length>80||preferences.Profiles.Any(p=>p.Name.Equals(name,StringComparison.OrdinalIgnoreCase))){Footer.Text="Enter a unique profile name of up to 80 characters.";return;}var profile=Current.Copy(name);foreach(var device in profile.Devices){device.PositionMs=device.RotationMs=0;device.Enabled=true;device.SplitChannels=false;}AddProfile(profile);NewProfileName.Clear();}
 public void RenameCurrentProfile(){
  var profile=Current;string old=profile.Name;
  var error=workspace.Rename(preferences,profile,NewProfileName.Text);
  if(error!=null){Footer.Text=error;return;}
  int index=ProfileNames.IndexOf(old);if(index>=0)ProfileNames[index]=profile.Name;
  NewProfileName.Clear();Notify(nameof(SelectedProfile));NotifyProfileState();FlushSettings();
 }
 public void BypassAll(){Enabled=false;saveTimer.Stop();FlushSettings();_ = Poll();}
 public void IdentifyMotion(string serial){motionUntil[serial]=DateTime.UtcNow.AddMilliseconds(150);UpdateActivity();}
 void UpdateActivity(){var now=DateTime.UtcNow;foreach(var row in Categories.Concat(Devices)){var moving=row.Members.Where(d=>motionUntil.TryGetValue(d.Serial,out var until)&&until>now).ToArray();row.SetHighlight(moving.Length>0,now);if(row.IsCategory)row.Status=row.Children.Any(d=>d.Status=="Tracking")?"Tracking":"Disconnected";}AdvanceHighlights(now);}
 public void AdvanceHighlights(DateTime now){foreach(var row in Categories.Concat(Devices)){if(row.IsHighlighted&&!row.Members.Any(d=>motionUntil.TryGetValue(d.Serial,out var until)&&until>now)){row.SetHighlight(false,now);}}var rows=Categories.Concat(Devices).ToArray();foreach(var row in rows)row.AdvanceHighlight(now);bool animate=rows.Any(r=>r.IsAnimating);if(animate)animationTimer.Start();else animationTimer.Stop();}
 async Task Poll(){
  if(demo||busy||shuttingDown)return;busy=true;int sent=revision;bool applying=pending;
  bool hadAdaptiveSupport=DriverClient.SensitivityAvailable;
  try{var status=await DriverClient.ExchangeAsync(applying?enabled:null,enabled,EffectiveSettings(),AdaptiveSmoothing,AdaptiveSensitivity);if(shuttingDown)return;if(applying&&sent==revision)pending=false;
   if(!pending&&enabled!=status.Enabled){enabled=status.Enabled;Notify(nameof(Enabled));}
   // A restarted driver reloads its saved driver.bin, so live edits that were never saved must be sent again once.
   bool reconnected=driverLost&&!applying;driverLost=false;
   if(!applying&&!hadAdaptiveSupport&&DriverClient.SensitivityAvailable)Changed();
   if(reconnected)pending=true; // only schedule the re-send for the next poll: Changed() would also replace the footer text and trigger a save
   ConnectionLabel.Text=status.Hooked?(DriverClient.SensitivityAvailable?"SteamVR connected":"SteamVR connected · restart needed"):"Driver hook unavailable";
   bool discovered=Discover(status.Devices);
   bool wasOnline=driverOnline;
   driverOnline=status.Hooked;
   bool connectionsChanged=UpdateConnectedDevices(status.Devices);
   if(discovered||connectionsChanged||wasOnline!=driverOnline)RebuildRows();foreach(var row in Devices){var live=status.Devices.FirstOrDefault(d=>d.Serial==row.Serial);row.Status=live==null||!live.Connected?"Disconnected":live.Valid?"Tracking":"Tracking unavailable";}UpdateActivity();if(discovered)Changed();else if(applying&&!pending)Footer.Text=HasUnsavedChanges?"Applied live · unsaved profile changes":"Applied to SteamVR · "+Current.Name;
  }catch(Exception e)when(e is TimeoutException||e is OperationCanceledException||e is IOException){ConnectionLabel.Text="SteamVR offline";driverLost=true;bool wasOnline=driverOnline;driverOnline=false;if(UpdateConnectedDevices(Array.Empty<LiveDevice>())||wasOnline)RebuildRows();}
  catch(Exception e){Footer.Text=e.Message;Storage.Log(e);}finally{busy=false;if(ConnectionStatus!=lastConnectionStatus){lastConnectionStatus=ConnectionStatus;Notify(nameof(ConnectionStatus));}}
 }
 internal static bool IsHandDevice(LiveDevice d)=>d.IsHand&&d.Kind!=3;
 // Returns whether a device was added or its kind changed. Discovery is not a user edit, so the saved baseline follows.
 internal bool Discover(IReadOnlyList<LiveDevice> devices){bool discovered=false;foreach(var live in devices){if(!DeviceSetting.ValidSerial(live.Serial))continue;var setting=Current.Devices.FirstOrDefault(d=>d.Serial==live.Serial);bool hand=IsHandDevice(live);if(setting==null){if(Current.Devices.Count>=256)continue;setting=new(){Serial=live.Serial,Name=Label(live),Kind=live.Kind,HandTracked=hand,SplitChannels=false};Current.Devices.Add(setting);workspace.Discovered(Current,setting);discovered=true;}
  if(setting.Kind!=live.Kind||setting.HandTracked!=hand){setting.Kind=live.Kind;setting.HandTracked=hand;workspace.Discovered(Current,setting);discovered=true;}if(live.Shaking&&live.Connected&&live.Valid&&ShowingLive)motionUntil[live.Serial]=DateTime.UtcNow.AddMilliseconds(150);}
  return discovered;}
 static string Label(LiveDevice d){string kind=d.Kind switch{1=>"Headset",2=>"Controller",3=>"Tracker",4=>"Base station",_=>"Tracked device"};return string.IsNullOrWhiteSpace(d.Name)?kind:d.Name+" · "+kind;}
 async Task ChangeAutostart(bool value){if(autostartBusy)return;autostartBusy=true;try{if(preferences.IntegrationInstalled&&!demo)await Task.Run(()=>Integration.SetAutostart(value));preferences.StartWithSteamVr=value;FlushSettings();}catch(Exception e){Footer.Text=e.Message;Storage.Log(e);}finally{autostartBusy=false;Notify(nameof(StartWithSteamVr));}}
 public void DeleteProfileNamed(string name){
  if(preferences.Profiles.Count==1){Footer.Text="Keep at least one profile.";return;}
  var profile=preferences.Profiles.FirstOrDefault(p=>p.Name==name);if(profile==null){Footer.Text="Profile no longer exists.";return;}
  preferences.Profiles.Remove(profile);ProfileNames.Remove(name);workspace.Remove(name);
  if(preferences.ActiveProfile==name){preferences.ActiveProfile=preferences.Profiles[0].Name;RebuildRows();Notify(nameof(SelectedProfile));}
  NotifyProfileState();Changed();FlushSettings();
 }
 public void ExportProfile(object sender,RoutedEventArgs e){
  var dialog=new SaveFileDialog{Filter="OVR Tracker Smoothing profile (*.json)|*.json",FileName="OVRTrackerSmoothing-profile.json"};
  if(dialog.ShowDialog()!=true)return;
  try{File.WriteAllText(dialog.FileName,JsonSerializer.Serialize(Current,Storage.Json));Footer.Text="Profile exported.";}catch(Exception ex){Footer.Text=ex.Message;}
 }
 public void ImportProfile(object sender,RoutedEventArgs e){
  var dialog=new OpenFileDialog{Filter="OVR Tracker Smoothing profile (*.json)|*.json"};
  if(dialog.ShowDialog()!=true)return;
  try{
   if(new FileInfo(dialog.FileName).Length>1024*1024)throw new InvalidDataException("Profile is too large.");
   var profile=JsonSerializer.Deserialize<Profile>(File.ReadAllText(dialog.FileName))??throw new InvalidDataException("Empty profile");
   if(string.IsNullOrWhiteSpace(profile.Name)||profile.Name.Length>80||profile.Devices==null||profile.Devices.Count>256||
    profile.Devices.Any(d=>d==null||!d.Valid())||profile.Devices.Select(d=>d.Serial).Distinct().Count()!=profile.Devices.Count)
     throw new InvalidDataException("Invalid profile");
   string name=profile.Name;int n=2;while(preferences.Profiles.Any(p=>p.Name.Equals(profile.Name,StringComparison.OrdinalIgnoreCase)))profile.Name=name+" ("+n+++")";
   AddProfile(profile);Footer.Text="Profile imported.";
  }catch(Exception ex){Footer.Text="Could not import: "+ex.Message;}
 }
 public async void Install(object sender,RoutedEventArgs e){
  if(demo)return;InstallButton.IsEnabled=false;
  try{
   preferences.IntegrationDeclined=false;
   await Integration.RegisterDriver(true);preferences.RegisteredDriverFolder=Integration.DriverFolder;preferences.IntegrationInstalled=true;preferences.IntegrationSetupPending=false;FlushSettings();
   await Task.Run(()=>Integration.SetAutostart(preferences.StartWithSteamVr));
   preferences.RegisteredManifest=Integration.Manifest;FlushSettings();
   IntegrationLabel.Text="Driver installed. Restart SteamVR to load it.";Footer.Text="Installed · restart SteamVR";
  }catch(Exception ex){IntegrationLabel.Text=ex.Message;Storage.Log(ex);}
  finally{InstallButton.IsEnabled=true;}
 }
 public async void Uninstall(object sender,RoutedEventArgs e){
  if(demo)return;
  try{
   preferences.IntegrationDeclined=true;preferences.IntegrationSetupPending=false;
   await Integration.RegisterDriver(false);preferences.RegisteredDriverFolder=null;
   try{await Task.Run(()=>Integration.SetAutostart(false,true));preferences.RegisteredManifest=null;}catch(Exception ex){Storage.Log(ex);Footer.Text="Driver removed. Startup cleanup: "+ex.Message;}
   preferences.IntegrationInstalled=false;FlushSettings();
   IntegrationLabel.Text="Driver removed. Restart SteamVR to unload it.";
  }catch(Exception ex){FlushSettings();IntegrationLabel.Text=ex.Message;Storage.Log(ex);}
 }
 // Background install/repair on a normal start. Never blocks the UI; failures are logged and retried on the next start.
 // First start = no settings.json existed. That is remembered in IntegrationSetupPending until the driver registered once, so a failed
 // first install is retried; Uninstall sets IntegrationDeclined (persisted), which blocks every later automatic install.
 public async Task AutoInstall(bool firstStart){
  if(demo)return;
  try{
   bool loadWarning=Storage.LoadWarning!=null;
   if(loadWarning){
    // Unreadable settings: the declined/installed history is unknown. Never install on a guess; only keep an existing registration repaired.
    bool registered=await Task.Run(Integration.DriverRegistered);
    if(registered!=preferences.IntegrationInstalled){preferences.IntegrationInstalled=registered;FlushSettings();}
   }
   string? registeredManifest=preferences.RegisteredManifest;bool autostart=preferences.StartWithSteamVr;
   bool current=await Task.Run(()=>Integration.ManifestCurrent(registeredManifest)&&Integration.DriverRegistered());
   var plan=Integration.Decide(loadWarning,firstStart,preferences.IntegrationDeclined,preferences.IntegrationSetupPending,preferences.IntegrationInstalled,current);
   if(plan.SetPending){preferences.IntegrationSetupPending=true;FlushSettings();}
   if(!plan.Install)return;
   string? registeredDriver=preferences.RegisteredDriverFolder;
   var result=await Task.Run(()=>Integration.Repair(registeredManifest,autostart,CrashDiagnostics.Log,registeredDriver));
   if(preferences.IntegrationDeclined){
    // The user pressed Remove driver while this install was running: their choice wins, undo what Repair just added.
    try{if(result.DriverOk)await Integration.RegisterDriver(false);if(result.ManifestOk)await Task.Run(()=>Integration.SetAutostart(false,true));}catch(Exception ex){Storage.Log(ex);}
    preferences.IntegrationInstalled=false;preferences.IntegrationSetupPending=false;preferences.RegisteredManifest=null;preferences.RegisteredDriverFolder=null;FlushSettings();return;
   }
   if(result.DriverOk){preferences.RegisteredDriverFolder=Integration.DriverFolder;preferences.IntegrationInstalled=true;preferences.IntegrationSetupPending=false;}
   if(result.ManifestOk)preferences.RegisteredManifest=Integration.Manifest;
   if(result.DriverOk||result.ManifestOk)FlushSettings();
   IntegrationLabel.Text=result.DriverOk&&result.ManifestOk?"Driver registered.":result.DriverOk?"Driver registered. SteamVR app entry will be retried on next start.":"Install the SteamVR driver to get started.";
   if(result.DriverListChanged&&SteamVrLifetime.IsRunning())Footer.Text="Driver registered — restart SteamVR to load it.";
  }catch(Exception ex){Storage.Log(ex);}
 }
}
