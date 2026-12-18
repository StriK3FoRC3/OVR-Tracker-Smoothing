using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SmoothTracking;
public class Observable : INotifyPropertyChanged {
 public event PropertyChangedEventHandler? PropertyChanged;
 protected void Notify([CallerMemberName]string? name=null)=>PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(name));
}
public sealed class DeviceSetting {
 public string Serial {get;set;}="";
  string name="";
 public string Name {get=>name;set=>name=value??"";}
 public int Kind {get;set;}
 public bool HandTracked {get;set;}
 [JsonIgnore] public bool IsHand=>HandTracked||System.Text.RegularExpressions.Regex.IsMatch(Name,@"(?i)(^|[^a-z])hands?([^a-z]|$)");
 [JsonIgnore] public bool IsController=>Kind==2||(Kind==0&&Name.EndsWith(" · Controller",StringComparison.OrdinalIgnoreCase));
 [JsonIgnore] public bool IsTracker=>Kind==3||(Kind==0&&Name.Contains("Tracker",StringComparison.OrdinalIgnoreCase));
 [JsonIgnore] public bool IsHeadset=>Kind==1||(Kind==0&&(Name.Equals("Headset",StringComparison.OrdinalIgnoreCase)||Name.EndsWith(" · Headset",StringComparison.OrdinalIgnoreCase)));
 public bool? SplitChannels {get;set;}
 public bool Enabled {get;set;}=true;
 public double PositionMs {get;set;}
 public double RotationMs {get;set;}
 public DeviceSetting Copy()=>new(){Serial=Serial,Name=Name,Kind=Kind,HandTracked=HandTracked,SplitChannels=SplitChannels,Enabled=Enabled,PositionMs=PositionMs,RotationMs=RotationMs};
 public static bool ValidSerial(string? serial)=>!string.IsNullOrWhiteSpace(serial)&&System.Text.Encoding.UTF8.GetByteCount(serial)<=1024;
 public bool Valid()=>ValidSerial(Serial)&&
  double.IsFinite(PositionMs)&&PositionMs>=0&&double.IsFinite(RotationMs)&&RotationMs>=0;
}
public sealed class Profile {
 public string Name {get;set;}="Default";
 public List<DeviceSetting> Devices {get;set;}=new();
 public Profile Copy(string name)=>new(){Name=name,Devices=Devices.ConvertAll(d=>d.Copy())};
}
public sealed class Preferences {
 public const double MinWindowWidth=640,MinWindowHeight=500;
 public int Version {get;set;}=3;
 public string ActiveProfile {get;set;}="Default";
 public bool StartWithSteamVr {get;set;}=true;
 public bool StartMinimized {get;set;}
 public bool CloseToTray {get;set;}=true;
 public double? DesktopWindowLeft {get;set;}
 public double? DesktopWindowTop {get;set;}
 [JsonPropertyName("EnableAtStartup")] public bool SmoothingEnabled {get;set;}=true;
 public bool AdaptiveSmoothing {get;set;}=true;
 public byte AdaptiveSensitivity {get;set;}=100;
 public bool AutoSaveProfiles {get;set;}=false;
 // 0 = not saved yet: the window opens at its default client size (744 x 566, same as OVR Space Control).
 public double DesktopWindowWidth {get;set;}
 public double DesktopWindowHeight {get;set;}
 public bool DesktopWindowMaximized {get;set;}
 public bool IntegrationInstalled {get;set;}
 public bool IntegrationDeclined {get;set;}
 // Set on the very first start and kept until the driver registration succeeded once, so a failed first install is retried.
 public bool IntegrationSetupPending {get;set;}
 public string? RegisteredManifest {get;set;}
 // Driver folder this app last registered; lets a later start remove that entry after the folder was moved or renamed.
 public string? RegisteredDriverFolder {get;set;}
 public bool AllowHeadsetSmoothing {get;set;}
 public bool AllowHandSmoothing {get;set;}
 public bool IndividualControllers {get;set;}
 public bool IndividualTrackers {get;set;}
 public bool SeparateChannels {get;set;}
 public double AdjustmentStep {get;set;}=5;
 public string AccentColor {get;set;}=AccentTheme.Default;
 public string Accent2Color {get;set;}=AccentTheme.Default2;
 // False in files written before two accent colors existed; Storage.Load migrates them once.
 public bool AccentColorsMigrated {get;set;}
 public HashSet<string> CollapsedDevices {get;set;}=new();
 public List<Profile> Profiles {get;set;}=new(){new Profile()};
}
// Editing a profile changes the live draft. Only an explicit save (or autosave)
// replaces the snapshot written to settings.json and the driver startup file.
internal sealed class ProfileWorkspace {
 readonly Dictionary<string,Profile> saved=new(StringComparer.OrdinalIgnoreCase);
 internal ProfileWorkspace(Preferences preferences){Accept(preferences);}
 internal void Register(Profile profile)=>saved[profile.Name]=profile.Copy(profile.Name);
 internal void Remove(string name)=>saved.Remove(name);
 // Device discovery is not a user edit: the saved baseline learns the device (with defaults) and its kind so the profile does not turn "unsaved".
 internal void Discovered(Profile profile,DeviceSetting device){if(!saved.TryGetValue(profile.Name,out var baseline))return;var known=baseline.Devices.Find(d=>d.Serial==device.Serial);if(known==null)baseline.Devices.Add(new(){Serial=device.Serial,Name=device.Name,Kind=device.Kind,HandTracked=device.HandTracked,SplitChannels=false});else{known.Kind=device.Kind;known.HandTracked=device.HandTracked;}}
 // Renames a profile in the drafts and keeps its saved baseline (so saved/unsaved state survives). Returns an error text or null.
 internal string? Rename(Preferences drafts,Profile profile,string requested){
  string name=requested.Trim();
  if(name.Length==0)return "Type the new profile name first, then click Rename.";
  if(name.Length>80||drafts.Profiles.Any(p=>!ReferenceEquals(p,profile)&&p.Name.Equals(name,StringComparison.OrdinalIgnoreCase)))return "Enter a unique profile name of up to 80 characters.";
  string old=profile.Name;if(old==name)return "The profile already has this name.";
  if(saved.Remove(old,out var baseline)){baseline.Name=name;saved[name]=baseline;}
  profile.Name=name;if(drafts.ActiveProfile==old)drafts.ActiveProfile=name;
  return null;
 }
 internal void Accept(Preferences snapshot){foreach(var profile in snapshot.Profiles)Register(profile);}
 internal bool IsDirty(Profile profile)=>!saved.TryGetValue(profile.Name,out var baseline)||JsonSerializer.Serialize(profile)!=JsonSerializer.Serialize(baseline);
 internal Preferences Snapshot(Preferences drafts,bool saveCurrent){
  var snapshot=JsonSerializer.Deserialize<Preferences>(JsonSerializer.Serialize(drafts))!;
  snapshot.Profiles=drafts.Profiles.Select(profile=>saveCurrent&&profile.Name==drafts.ActiveProfile?profile.Copy(profile.Name):saved.TryGetValue(profile.Name,out var baseline)?baseline.Copy(profile.Name):throw new InvalidOperationException("Profile has no saved snapshot: "+profile.Name)).ToList();
  return snapshot;
 }
}
public static class Storage {
 public static readonly string LocalData=Environment.GetEnvironmentVariable("LOCALAPPDATA")??Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
 public const string DataDirVariable="SMOOTHTRACKING_DATA_DIR";
 // Portable: the launcher exe, settings.json and driver.bin live in the root folder; everything else is in its "app" subfolder (AppContext.BaseDirectory). The variable is a test-only override read once here.
 public static string LauncherFolder=>Path.GetDirectoryName(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar))??AppContext.BaseDirectory;
 public static bool DataDirOverridden=>!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DataDirVariable));
 public static readonly string DirectoryPath=ResolveDirectory(Environment.GetEnvironmentVariable(DataDirVariable),LauncherFolder);
 public static readonly string FilePath=Path.Combine(DirectoryPath,"settings.json");
 public static readonly string LegacyDirectory=Path.Combine(LocalData,"SmoothTracking");
 public static string ResolveDirectory(string? overrideDir,string baseDir)=>Path.GetFullPath(string.IsNullOrWhiteSpace(overrideDir)?baseDir:overrideDir).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
 // Copies settings.json and driver.bin from the old per-user folder when the target has no settings.json. Originals stay.
 public static bool Migrate(string legacyDir,string targetDir){
  string target=Path.Combine(targetDir,"settings.json"),source=Path.Combine(legacyDir,"settings.json");
  if(File.Exists(target)||!File.Exists(source))return false;
  Directory.CreateDirectory(targetDir);
  var driverBin=Path.Combine(legacyDir,"driver.bin");
  if(File.Exists(driverBin)&&!File.Exists(Path.Combine(targetDir,"driver.bin")))File.Copy(driverBin,Path.Combine(targetDir,"driver.bin"));
  File.Copy(source,target);
  return true;
 }
 public static bool IsWritable(string dir){
  try{Directory.CreateDirectory(dir);var probe=Path.Combine(dir,".write-test-"+Environment.ProcessId);File.WriteAllText(probe,"");File.Delete(probe);return true;}catch{return false;}
 }
 public static string? LoadWarning;
 // True when settings.json exists but could not be read: Save then refuses, so the user's good file is never replaced by defaults.
 public static bool SettingsUnreadable;
 public static readonly JsonSerializerOptions Json=new(){WriteIndented=true};
 static string ReadSettings(){for(int attempt=1;;attempt++){try{return File.ReadAllText(FilePath);}catch(Exception e)when(attempt<5&&e is (IOException or UnauthorizedAccessException) and not (FileNotFoundException or DirectoryNotFoundException)){System.Threading.Thread.Sleep(100);}}}
 public static Preferences Load(){
  SettingsUnreadable=false;
  try {
   if(!File.Exists(FilePath))return new(){AccentColorsMigrated=true};
   var p=JsonSerializer.Deserialize<Preferences>(ReadSettings())??throw new InvalidDataException("Empty settings");
   if(p.Profiles==null||p.Profiles.Count==0)throw new InvalidDataException("No profiles");
   var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
   foreach(var profile in p.Profiles){
    if(profile==null||string.IsNullOrWhiteSpace(profile.Name)||!names.Add(profile.Name)||profile.Devices==null||profile.Devices.Count>256)throw new InvalidDataException("Invalid profiles");
    var serials=new HashSet<string>();
    foreach(var d in profile.Devices)if(d==null||!d.Valid()||!serials.Add(d.Serial))throw new InvalidDataException("Invalid device settings");
   }
   foreach(var profile in p.Profiles)foreach(var device in profile.Devices){device.SplitChannels??=p.SeparateChannels;if(device.Kind==3)device.HandTracked=false;}
   p.AccentColor=AccentTheme.TryNormalize(p.AccentColor,out var accent)?accent:AccentTheme.Default;
   bool hasAccent2=AccentTheme.TryNormalize(p.Accent2Color,out var accent2);
   if(!p.AccentColorsMigrated){
    // One-shot: old default pair -> new defaults; old auto Color 2 slot with a custom Color 1 -> the same automatic color as before; anything else is kept.
    if(p.AccentColor==AccentTheme.OldDefault&&(!hasAccent2||accent2==AccentTheme.Default2)){p.AccentColor=AccentTheme.Default;accent2=AccentTheme.Default2;hasAccent2=true;}
    else if(hasAccent2&&accent2==AccentTheme.Default2&&p.AccentColor!=AccentTheme.Default)accent2=AccentTheme.AutoColor2(p.AccentColor);
    p.AccentColorsMigrated=true;
   }
   p.Accent2Color=hasAccent2?accent2:AccentTheme.AutoColor2(p.AccentColor);
   p.AdaptiveSensitivity=p.AdaptiveSensitivity switch {1=>50,2=>100,3=>200,<10 or >200=>100,_=>p.AdaptiveSensitivity};
   p.CollapsedDevices??=new();
   if(!double.IsFinite(p.DesktopWindowWidth)||p.DesktopWindowWidth<Preferences.MinWindowWidth)p.DesktopWindowWidth=0;
   if(!double.IsFinite(p.DesktopWindowHeight)||p.DesktopWindowHeight<Preferences.MinWindowHeight)p.DesktopWindowHeight=0;
   if(p.AdjustmentStep is not (1 or 5 or 10 or 50))p.AdjustmentStep=5;
   if(!p.Profiles.Exists(x=>x.Name==p.ActiveProfile))p.ActiveProfile=p.Profiles[0].Name;
   if(p.Version<2){
    // Adopt the new included-by-default behavior for the fresh zero-valued active profile.
    var active=p.Profiles.Find(profile=>profile.Name==p.ActiveProfile)!;
    if(active.Devices.All(d=>d.PositionMs==0&&d.RotationMs==0))foreach(var device in active.Devices)if(!device.IsHeadset&&!device.IsHand)device.Enabled=true;
    p.Version=2;
   }
   // Version 3: the default window is smaller; sizes saved by older versions would hide the new default.
   if(p.Version<3){p.DesktopWindowWidth=p.DesktopWindowHeight=0;p.Version=3;}
   return p;
  }catch(Exception e)when(e is (IOException or UnauthorizedAccessException) and not (FileNotFoundException or DirectoryNotFoundException)){
   LoadWarning="Settings file is in use or unreadable ("+e.Message+"). Nothing will be saved in this session; close other programs using it and restart.";SettingsUnreadable=true;
   return new(){AccentColorsMigrated=true};
  }catch(Exception e){
   LoadWarning="Could not load settings: "+e.Message+". A fresh configuration is in use.";
   // Preserve the original before any automatic save.
   try{if(File.Exists(FilePath))File.Copy(FilePath,FilePath+".recovery-"+DateTime.UtcNow.ToString("yyyyMMddHHmmss"),true);}catch{}
   return new(){AccentColorsMigrated=true};
  }
 }
 public static void Save(Preferences p){
  if(SettingsUnreadable)throw new IOException("settings.json could not be read at start and is left untouched.");
  Directory.CreateDirectory(DirectoryPath);
  // Whatever this version writes already has both accent colors, so it never needs the one-shot migration.
  p.AccentColorsMigrated=true;
  var temp=FilePath+".tmp";
  using(var file=new FileStream(temp,FileMode.Create,FileAccess.Write,FileShare.None)){file.Write(new System.Text.UTF8Encoding(false).GetBytes(JsonSerializer.Serialize(p,Json)));file.Flush(true);}
  File.Move(temp,FilePath,true);
  SaveDriverConfiguration(p);
 }
 public static void SaveDriverConfiguration(Preferences preferences){
  var profile=preferences.Profiles.Find(p=>p.Name==preferences.ActiveProfile)??throw new InvalidDataException("Active profile is missing");
  string target=Path.Combine(DirectoryPath,"driver.bin"),temp=target+".ui.tmp";
  using(var file=new FileStream(temp,FileMode.Create,FileAccess.Write,FileShare.None))
  using(var w=new BinaryWriter(file,System.Text.Encoding.UTF8)){
   w.Write(0x31544D53u);w.Write(preferences.SmoothingEnabled);w.Write((uint)profile.Devices.Count);
   foreach(var d in profile.Devices){
    if(!d.Valid())throw new InvalidDataException("Device settings are invalid");
    var serial=System.Text.Encoding.UTF8.GetBytes(d.Serial);
    w.Write((uint)serial.Length);w.Write(serial);w.Write(d.PositionMs);w.Write(d.RotationMs);w.Write(d.Enabled&&(d.PositionMs>0||d.RotationMs>0)&&(!d.IsHeadset||preferences.AllowHeadsetSmoothing)&&(!d.IsHand||preferences.AllowHandSmoothing));
   }
   w.Write(preferences.AdaptiveSmoothing);
   w.Write((byte)(preferences.AdaptiveSensitivity<75?1:preferences.AdaptiveSensitivity>=150?3:2));
   w.Write(preferences.AdaptiveSensitivity);
   w.Flush();file.Flush(true);
  }
  File.Move(temp,target,true);
 }
 static readonly object logLock=new();
 static string? lastLogText;static DateTime lastLogTime;static int logRepeats;
 // Decides whether an error is written: the same text within 10 minutes of its last write is only counted. repeated = suppressed copies since the previous write.
 internal static bool ShouldLog(string text,DateTime now,out int repeated){lock(logLock){repeated=0;if(text==lastLogText&&now-lastLogTime<TimeSpan.FromMinutes(10)){logRepeats++;return false;}repeated=logRepeats;logRepeats=0;lastLogText=text;lastLogTime=now;return true;}}
 internal static void ResetLogState(){lock(logLock){lastLogText=null;lastLogTime=default;logRepeats=0;}}
 public static void Log(Exception e){
  try{
   if(!ShouldLog(e.ToString(),DateTime.UtcNow,out int repeated))return;
   CrashDiagnostics.LogException("Handled error",e);
   lock(logLock){
    Directory.CreateDirectory(CrashDiagnostics.Folder);var path=Path.Combine(CrashDiagnostics.Folder,"app.log");
    // A locked or blocked .previous must not stop logging: append to the oversized file instead.
    try{if(File.Exists(path)&&new FileInfo(path).Length>1024*1024)File.Move(path,path+".previous",true);}catch{}
    File.AppendAllText(path,(repeated>0?"(previous error repeated "+repeated+" more times)\n":"")+DateTime.UtcNow.ToString("O")+" "+e+"\n");
   }
  }catch{}
 }
}
public sealed class DeviceRow:Observable {
 public DeviceSetting Setting=>Members[0];
 public IReadOnlyList<DeviceSetting> Members {get;}
 public ObservableCollection<DeviceRow> Children {get;}=new();
 readonly Action changed;
 readonly Action<DeviceRow>? expansionChanged;
 readonly string? groupName,groupKey;
 bool expanded,selected;
 string? positionDraft,rotationDraft;
 string status="Disconnected";
 double highlightAmount,fadeFrom;
 bool highlightTarget;
 DateTime fadeStart;
 public bool IsCategory=>groupKey!=null;
 public bool CanExpand=>IsCategory&&Children.Count>0;
 public string Serial=>groupKey??Setting.Serial;
 public string DisplayName=>groupName??(string.IsNullOrWhiteSpace(Setting.Name)?"Tracked device":System.Text.RegularExpressions.Regex.Replace(Setting.Name,@"\s*·\s*(Controller|Tracker)\s*$","",System.Text.RegularExpressions.RegexOptions.IgnoreCase));
 public string DelayLabel=>IsCategory?"":Setting.PositionMs.ToString("G",CultureInfo.InvariantCulture)+"/"+Setting.RotationMs.ToString("G",CultureInfo.InvariantCulture);
 public string Identity=>IsCategory?$"{EditTargets.Count()} of {Members.Count} devices included":Setting.Serial;
 public IEnumerable<DeviceSetting> EditTargets=>IsCategory?Members.Where(d=>d.Enabled):Members;
 public bool CanEdit=>EditTargets.Any();
 public bool IsSelected {get=>selected;set{if(selected==value)return;selected=value;Notify();}}
 public bool IsExpanded {get=>expanded;set{if(expanded==value)return;expanded=value;Notify();expansionChanged?.Invoke(this);}}
 public bool Enabled {get=>IsCategory?Members.All(d=>d.Enabled):Setting.Enabled;set{if(IsCategory)return;if(Setting.Enabled==value)return;Setting.Enabled=value;RefreshValues();changed();}}
 public string DisableAction=>Enabled?"Disable this device":"Enable this device";
 public bool IsIndividual=>!IsCategory;
 public bool SeparateChannels {get=>EditTargets.Any()&&EditTargets.All(d=>d.SplitChannels==true);set{foreach(var d in EditTargets)d.SplitChannels=value;RefreshValues();changed();}}
 public bool MixedChannels=>EditTargets.Select(d=>d.SplitChannels==true).Distinct().Count()>1;
 public int ChannelColumns=>SeparateChannels||MixedChannels?2:1;
 public bool ShowRotation=>SeparateChannels||MixedChannels;
 public string ModeLabel=>MixedChannels?"Mixed modes":SeparateChannels?"Separate values":"Combined value";
 public string ChannelAction=>SeparateChannels?"Combine values":"Split values";
 public string SmoothingLabel=>ShowRotation?"POSITION · ms":"SMOOTHING · ms";
 public string PositionText {get=>Shown(false,positionDraft);set{positionDraft=value;Apply(false,value);Notify();Notify(nameof(Validation));}}
 public string RotationText {get=>Shown(true,rotationDraft);set{rotationDraft=value;Apply(true,value);Notify();Notify(nameof(Validation));}}
 // A draft stays visible while it is invalid or still equals the row's value, so "2." is not rewritten to "2" while typing.
 string Shown(bool rotation,string? draft){string canonical=Value(rotation);return draft!=null&&(!TryValue(draft,out double typed)||(double.TryParse(canonical,NumberStyles.Float,CultureInfo.InvariantCulture,out double current)&&current==typed))?draft:canonical;}
 public void NormalizeText(){if(positionDraft!=null&&TryValue(positionDraft,out _))positionDraft=null;if(rotationDraft!=null&&TryValue(rotationDraft,out _))rotationDraft=null;Notify(nameof(PositionText));Notify(nameof(RotationText));Notify(nameof(Validation));}
 public string Validation=>(positionDraft==null||TryValue(positionDraft,out _))&&(rotationDraft==null||TryValue(rotationDraft,out _))?"":"Enter a finite number of 0 or greater.";
 public bool IsValid=>Validation.Length==0;
 public string Status {get=>status;set{if(status==value)return;status=value;Notify();}}
 public bool IsHighlighted=>highlightTarget;
 public double HighlightAmount=>highlightAmount;
 public bool IsAnimating=>Math.Abs(highlightAmount-(highlightTarget?1:0))>0.0001;
 public void SetHighlight(bool on,DateTime now){if(on==highlightTarget)return;AdvanceHighlight(now);highlightTarget=on;fadeFrom=highlightAmount;fadeStart=now;Notify(nameof(IsHighlighted));}
 public void AdvanceHighlight(DateTime now){double t=Math.Clamp((now-fadeStart).TotalMilliseconds/(highlightTarget?50:120),0,1);double smooth=t*t*(3-2*t);double value=fadeFrom+((highlightTarget?1:0)-fadeFrom)*smooth;if(value==highlightAmount)return;highlightAmount=value;Notify(nameof(HighlightAmount));}
 public static bool TryValue(string s,out double value){bool ok=double.TryParse(s,NumberStyles.Float,CultureInfo.InvariantCulture,out value)||double.TryParse(s,NumberStyles.Float,CultureInfo.CurrentCulture,out value);return ok&&double.IsFinite(value)&&value>=0;}
 void Apply(bool rotation,string text){if(!TryValue(text,out double value))return;foreach(var d in EditTargets){if(d.SplitChannels!=true)d.PositionMs=d.RotationMs=value;else if(rotation)d.RotationMs=value;else d.PositionMs=value;}if(rotation)positionDraft=null;else rotationDraft=null;RefreshValues();changed();}
 public void Adjust(bool rotation,double delta){var targets=EditTargets.ToArray();if(targets.Any(d=>!double.IsFinite(Math.Max(0,(rotation?d.RotationMs:d.PositionMs)+delta))))return;foreach(var d in targets){double value=Math.Max(0,(rotation?d.RotationMs:d.PositionMs)+delta);if(d.SplitChannels!=true)d.PositionMs=d.RotationMs=value;else if(rotation)d.RotationMs=value;else d.PositionMs=value;}positionDraft=rotationDraft=null;RefreshValues();changed();}
 string Value(bool rotation){var targets=EditTargets.ToArray();if(targets.Length==0)return "0";var values=targets.Select(d=>rotation?d.RotationMs:d.PositionMs).Distinct().ToArray();if(values.Length!=1||(!ShowRotation&&targets.Any(d=>d.PositionMs!=d.RotationMs)))return "Mixed";return values[0].ToString("G",CultureInfo.InvariantCulture);}
 public void RefreshValues(){foreach(var name in new[]{nameof(PositionText),nameof(RotationText),nameof(DelayLabel),nameof(Enabled),nameof(DisableAction),nameof(Identity),nameof(CanEdit),nameof(SeparateChannels),nameof(MixedChannels),nameof(ChannelColumns),nameof(ShowRotation),nameof(ModeLabel),nameof(ChannelAction),nameof(SmoothingLabel),nameof(Validation)})Notify(name);}
 public DeviceRow(DeviceSetting setting,Action onChanged,bool isExpanded=true,Action<DeviceRow>? onExpansionChanged=null,IReadOnlyList<DeviceSetting>? members=null,bool splitChannels=false,string? name=null,string? key=null){Members=members??new[]{setting};foreach(var d in Members)d.SplitChannels??=splitChannels;changed=onChanged;expanded=isExpanded;expansionChanged=onExpansionChanged;groupName=name;groupKey=key;}
}
