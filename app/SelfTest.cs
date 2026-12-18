using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace SmoothTracking;
public static class SelfTest {
 static void Check(bool value,string name){if(!value)throw new Exception("FAILED: "+name);}
 static IEnumerable<Button> Buttons(DependencyObject parent){for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){var child=VisualTreeHelper.GetChild(parent,i);if(child is Button button)yield return button;foreach(var nested in Buttons(child))yield return nested;}}
 static TextBlock? FindText(DependencyObject parent,string text){for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){var child=VisualTreeHelper.GetChild(parent,i);if(child is TextBlock block&&block.Text==text)return block;var nested=FindText(child,text);if(nested!=null)return nested;}return null;}
 static readonly double[] TypeScale={14,16,18,20,22,28,30,32};
 static IEnumerable<(string Name,double Size)> TypeSizes(DependencyObject parent){for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){var child=VisualTreeHelper.GetChild(parent,i);if(child is UIElement{Visibility: not Visibility.Visible})continue;if(child is TextBlock block&&block.Text.Trim().Length>0)yield return ("text \""+block.Text+"\"",block.FontSize);else if(child is TextBox box)yield return ("text box \""+box.Text+"\"",box.FontSize);foreach(var nested in TypeSizes(child))yield return nested;}}
 static void CheckTypeScale(DependencyObject root,string where){var bad=TypeSizes(root).Where(t=>!TypeScale.Contains(t.Size)).Select(t=>t.Name+" has font size "+t.Size).Distinct().ToList();Check(bad.Count==0,"type scale ("+where+"): "+string.Join("; ",bad));}
 static void Layout(FrameworkElement view){view.Measure(new Size(DashboardView.TextureWidth,DashboardView.TextureHeight));view.Arrange(new Rect(0,0,DashboardView.TextureWidth,DashboardView.TextureHeight));view.UpdateLayout();}
 static byte[] Render(FrameworkElement view,string filename){Layout(view);var image=new RenderTargetBitmap(DashboardView.TextureWidth,DashboardView.TextureHeight,96,96,PixelFormats.Pbgra32);image.Render(view);var pixels=new byte[DashboardView.TextureWidth*DashboardView.TextureHeight*4];image.CopyPixels(pixels,DashboardView.TextureWidth*4,0);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));using(var output=File.Create(Path.Combine(AppContext.BaseDirectory,filename)))png.Save(output);return pixels;}
 // Types one key at a time into a TextBox bound like the dashboard's smoothing box.
 static (DeviceRow Row,TextBox Box) Typed(string culture,params string[] keys){var old=System.Globalization.CultureInfo.CurrentCulture;try{System.Globalization.CultureInfo.CurrentCulture=new System.Globalization.CultureInfo(culture);var row=new DeviceRow(new DeviceSetting{Serial="TYPED",Name="Typed tracker",Kind=3},()=>{});var box=new TextBox();box.SetBinding(TextBox.TextProperty,new System.Windows.Data.Binding("PositionText"){Source=row,Mode=System.Windows.Data.BindingMode.TwoWay,UpdateSourceTrigger=System.Windows.Data.UpdateSourceTrigger.PropertyChanged});box.SelectAll();foreach(var key in keys){box.SelectedText=key;box.CaretIndex=box.Text.Length;}return(row,box);}finally{System.Globalization.CultureInfo.CurrentCulture=old;}}
 static byte[] Pixels(FrameworkElement view){Layout(view);var image=new RenderTargetBitmap(DashboardView.TextureWidth,DashboardView.TextureHeight,96,96,PixelFormats.Pbgra32);image.Render(view);var pixels=new byte[DashboardView.TextureWidth*DashboardView.TextureHeight*4];image.CopyPixels(pixels,DashboardView.TextureWidth*4,0);return pixels;}
 // Fake driver: records each request's header flags and answers with an empty device list unless reply(protocol level) is false (then it disconnects without a reply, as the real driver does).
 static async Task Serve(string name,List<uint> seen,Func<uint,bool> reply,System.Threading.CancellationToken stop){while(!stop.IsCancellationRequested){using var s=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous);try{await s.WaitForConnectionAsync(stop);var buf=new byte[8192];if(await s.ReadAsync(buf,stop)<8)continue;uint flags=BitConverter.ToUInt32(buf,4);lock(seen)seen.Add(flags);if(!reply((flags-1)>>1)){s.Disconnect();continue;}using var m=new MemoryStream();using(var w=new BinaryWriter(m)){w.Write(0x31544D53u);w.Write(true);w.Write(true);w.Write(0u);}await s.WriteAsync(m.ToArray(),stop);await s.FlushAsync(stop);s.WaitForPipeDrain();}catch(OperationCanceledException){return;}catch(IOException){}}}
 // Answers with fixed bytes and closes. Default: the 4 Magic bytes plus one more byte, a current driver cut off in the middle of a reply.
 static async Task ServeTruncated(string name,List<uint> seen,System.Threading.CancellationToken stop,byte[]? reply=null){while(!stop.IsCancellationRequested){using var s=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous);try{await s.WaitForConnectionAsync(stop);var buf=new byte[8192];if(await s.ReadAsync(buf,stop)<8)continue;lock(seen)seen.Add(BitConverter.ToUInt32(buf,4));await s.WriteAsync(reply??new byte[]{0x53,0x4D,0x54,0x31,1},stop);await s.FlushAsync(stop);s.WaitForPipeDrain();s.Disconnect();}catch(OperationCanceledException){return;}catch(IOException){}}}
 static async Task Until(Func<bool> done,string what){for(int i=0;i<600&&!done();i++)await Task.Delay(50);Check(done(),what);}
 static async Task DriverFallbackChecks(){
  var devs=new List<DeviceSetting>{new(){Serial="FALLBACK",Enabled=true,PositionMs=5,RotationMs=5}};
  // Windows of earlier checks may still have a poll waiting on a pipe that is gone. It ends at the client's 2 s deadline and then writes the shared protocol level, so let it finish first.
  await Task.Delay(2500);DriverClient.ResetProtocol();
  try{
   string name="SmoothTracking-selftest-closed-"+Environment.ProcessId;DriverClient.PipeNameOverride=name;var seen=new List<uint>();using var stop=new System.Threading.CancellationTokenSource();var server=Task.Run(()=>Serve(name,seen,_=>false,stop.Token));bool threw=false;
   try{await DriverClient.ExchangeAsync(true,true,devs);}catch(IOException){threw=true;}
   stop.Cancel();await server;Check(threw&&seen.Count==5,"a driver that closes every connection makes the exchange fail after trying every protocol level");Check(DriverClient.SensitivityAvailable,"closed pipes do not leave the client on a lower protocol level");
   name="SmoothTracking-selftest-old-"+Environment.ProcessId;DriverClient.PipeNameOverride=name;seen=new List<uint>();using var stopOld=new System.Threading.CancellationTokenSource();server=Task.Run(()=>Serve(name,seen,v=>v<=1,stopOld.Token));
   var status=await DriverClient.ExchangeAsync(true,true,devs);stopOld.Cancel();await server;Check(status.Hooked&&status.Enabled&&status.Devices.Count==0&&seen.Count==4,"an older driver is still reached by stepping the protocol down");Check(!DriverClient.SensitivityAvailable,"a successful lower level is kept for a while");
   DriverClient.ResetProtocol();name="SmoothTracking-selftest-cut-"+Environment.ProcessId;DriverClient.PipeNameOverride=name;seen=new List<uint>();using var stopCut=new System.Threading.CancellationTokenSource();server=Task.Run(()=>ServeTruncated(name,seen,stopCut.Token));threw=false;
   try{await DriverClient.ExchangeAsync(true,true,devs);}catch(EndOfStreamException){threw=true;}
   stopCut.Cancel();await server;Check(threw&&seen.Count==1,"a reply cut off after the first bytes is not retried at an older protocol level");Check(DriverClient.SensitivityAvailable,"a cut-off reply does not lower the protocol level");name="SmoothTracking-selftest-magic-"+Environment.ProcessId;DriverClient.PipeNameOverride=name;seen=new List<uint>();using var stopMagic=new System.Threading.CancellationTokenSource();server=Task.Run(()=>ServeTruncated(name,seen,stopMagic.Token,new byte[]{0,0,0,0,1,1,0,0,0,0}));threw=false;try{await DriverClient.ExchangeAsync(true,true,devs);}catch(InvalidDataException){threw=true;}stopMagic.Cancel();await server;Check(threw&&seen.Count==1,"a complete reply with the wrong magic number is rejected");Check(DriverClient.SensitivityAvailable,"a rejected reply does not lower the protocol level");
  }finally{DriverClient.PipeNameOverride=null;DriverClient.ResetProtocol();}
 }
 // Unsaved live edits are sent once more when the driver comes back (it reloads its saved driver.bin after a SteamVR restart).
 static async Task ReconnectCheck(){
  string name="SmoothTracking-selftest-reconnect-"+Environment.ProcessId;DriverClient.PipeNameOverride=name;var seen=new List<uint>();int Applies(){lock(seen)return seen.Count(f=>(f&1)==0);}MainWindow? window=null;var stops=new List<System.Threading.CancellationTokenSource>();
  try{
   Storage.Save(new Preferences());var first=new System.Threading.CancellationTokenSource();stops.Add(first);var server=Task.Run(()=>Serve(name,seen,_=>true,first.Token));
   window=new MainWindow();window.Initialize(false);await Until(()=>Applies()==1,"first connection applies the settings");await Task.Delay(2500);Check(Applies()==1,"a healthy connection sends no further settings");
   first.Cancel();await server;await Until(()=>window.ConnectionLabel.Text=="SteamVR offline","lost driver is noticed");
   var second=new System.Threading.CancellationTokenSource();stops.Add(second);server=Task.Run(()=>Serve(name,seen,_=>true,second.Token));await Until(()=>Applies()>=2,"settings are sent again after the driver returns");await Task.Delay(2500);Check(Applies()==2,"settings are re-sent only once per reconnect");
   second.Cancel();await server;
  }finally{foreach(var s in stops)s.Cancel();window?.PrepareShutdown();DriverClient.PipeNameOverride=null;DriverClient.ResetProtocol();Storage.Save(new Preferences());}
 }
 public static async Task Run(){
  Directory.CreateDirectory(CrashDiagnostics.Folder);string abandoned=Path.Combine(CrashDiagnostics.Folder,"session-recovery-test-"+Guid.NewGuid()+"-2147483647.log");File.WriteAllText(abandoned,"Synthetic unfinished session\n");File.WriteAllText(abandoned+".heartbeat","Synthetic last heartbeat");CrashDiagnostics.RecoverUnfinishedSessions();Check(File.Exists(abandoned+".recovered")&&File.ReadAllText(abandoned).Contains("cause unknown"),"unfinished sessions recovered without inventing a crash cause");File.Delete(abandoned);File.Delete(abandoned+".heartbeat");File.Delete(abandoned+".recovered");
  var lifecycle=new SteamVrLifetime();Check(!lifecycle.Observe(false),"manual startup waits for SteamVR");Check(!lifecycle.Observe(true),"running SteamVR keeps app alive");Check(lifecycle.Observe(false),"SteamVR process exit closes app");Check(!lifecycle.Observe(false),"shutdown requested only once");
  var normalQuit=new SteamVrLifetime();Check(normalQuit.Observe(true,true),"SteamVR quit event closes app before server exits");
  var labeledTracker=new DeviceRow(new DeviceSetting{Serial="LABEL",Name="VIVE Ultimate Tracker 2 · Tracker",Kind=3,PositionMs=100,RotationMs=50,SplitChannels=true},()=>{});Check(labeledTracker.DisplayName=="VIVE Ultimate Tracker 2"&&labeledTracker.DelayLabel=="100/50","redundant device suffix replaced with position/rotation delay");labeledTracker.RotationText="25";Check(labeledTracker.DelayLabel=="100/25","sidebar delay updates after edits");
  var windowPreferences=new Preferences{DesktopWindowWidth=1280,DesktopWindowHeight=900,DesktopWindowMaximized=true,DesktopWindowLeft=-140,DesktopWindowTop=80,CloseToTray=false};Storage.Save(windowPreferences);var restoredWindow=Storage.Load();Check(restoredWindow.DesktopWindowWidth==1280&&restoredWindow.DesktopWindowHeight==900&&restoredWindow.DesktopWindowMaximized&&restoredWindow.DesktopWindowLeft==-140&&restoredWindow.DesktopWindowTop==80&&!restoredWindow.CloseToTray,"desktop window size, position and close behavior persist");windowPreferences.DesktopWindowWidth=1;windowPreferences.DesktopWindowHeight=-20;Storage.Save(windowPreferences);restoredWindow=Storage.Load();Check(restoredWindow.DesktopWindowWidth==0&&restoredWindow.DesktopWindowHeight==0,"invalid window dimensions fall back to the default size");Check(new Preferences().DesktopWindowWidth==0&&new Preferences().DesktopWindowHeight==0,"no saved window size by default");windowPreferences.Version=2;windowPreferences.DesktopWindowWidth=1121;windowPreferences.DesktopWindowHeight=805;Storage.Save(windowPreferences);restoredWindow=Storage.Load();Check(restoredWindow.Version==3&&restoredWindow.DesktopWindowWidth==0&&restoredWindow.DesktopWindowHeight==0,"window size saved by older versions does not override the new default");
  foreach(int iconSize in new[]{16,64,256}){var icon=AccentTheme.RenderIcon(iconSize);var iconPixels=new byte[iconSize*iconSize*4];icon.CopyPixels(iconPixels,iconSize*4,0);bool solid=false;for(int n=3;n<iconPixels.Length;n+=4)if(iconPixels[n]>200){solid=true;break;}Check(icon.PixelWidth==iconSize&&icon.PixelHeight==iconSize&&iconPixels[3]==0&&solid,"icon renders ribbon on transparent background");}
  Check(!new Preferences().AutoSaveProfiles,"profile autosave defaults off");
  Check(!new Preferences().StartMinimized,"start minimized defaults off");
  Storage.Save(new Preferences{StartMinimized=true});
  Check(Storage.Load().StartMinimized,"start minimized persists");
  Check(System.Text.Json.JsonSerializer.Deserialize<Preferences>("{}")!.AdaptiveSmoothing,"older preferences default to adaptive smoothing");
  var drafts=new Preferences{Profiles=new(){new Profile{Devices=new(){new(){Serial="DRAFT",Kind=3,PositionMs=10,RotationMs=10,SplitChannels=false}}}}};var draftStore=new ProfileWorkspace(drafts);drafts.Profiles[0].Devices[0].PositionMs=75;drafts.AccentColor="#4776E6";var preferenceSnapshot=draftStore.Snapshot(drafts,false);Storage.Save(preferenceSnapshot);var disk=Storage.Load();Check(disk.AccentColor=="#4776E6"&&disk.Profiles[0].Devices[0].PositionMs==10,"saving preferences does not commit unsaved profile values");Check(draftStore.IsDirty(drafts.Profiles[0]),"edited profile marked unsaved");var explicitSnapshot=draftStore.Snapshot(drafts,true);Storage.Save(explicitSnapshot);draftStore.Accept(explicitSnapshot);Check(Storage.Load().Profiles[0].Devices[0].PositionMs==75&&!draftStore.IsDirty(drafts.Profiles[0]),"explicit profile save persists edits and clears dirty state");
  drafts.AutoSaveProfiles=true;drafts.Profiles[0].Devices[0].PositionMs=80;var automaticSnapshot=draftStore.Snapshot(drafts,drafts.AutoSaveProfiles);Storage.Save(automaticSnapshot);Check(Storage.Load().AutoSaveProfiles&&Storage.Load().Profiles[0].Devices[0].PositionMs==80,"profile autosave preference and values persist");
  Check(new DeviceSetting().Enabled,"new devices included by default");
  var legacy=new Preferences{Version=1,ActiveProfile="Fresh",Profiles=new(){new Profile{Name="Fresh",Devices=new(){new(){Serial="NEW",Kind=3,Enabled=false}}},new Profile{Name="Other",Devices=new(){new(){Serial="EXCLUDED",Kind=3,Enabled=false}}}}};Storage.Save(legacy);var migrated=Storage.Load();
  Check(migrated.Profiles[0].Devices[0].Enabled&&!migrated.Profiles[1].Devices[0].Enabled,"fresh current profile adopts included defaults without changing other profiles");
  var devices=new List<DeviceSetting>{new(){Serial="A",Name="Tracker A",Kind=3,Enabled=true,PositionMs=10,RotationMs=10,SplitChannels=false},new(){Serial="B",Name="Tracker B",Kind=3,Enabled=true,PositionMs=20,RotationMs=30,SplitChannels=true},new(){Serial="C",Name="Calibration tracker",Kind=3,Enabled=false,PositionMs=77,RotationMs=88,SplitChannels=false},new(){Serial="D",Name="Tracker D",Kind=3,Enabled=true,SplitChannels=false}};
  var category=new DeviceRow(devices[0],()=>{},members:devices,name:"Trackers",key:"category:Trackers");
  category.PositionText="100";Check(devices[0].PositionMs==100&&devices[0].RotationMs==100&&devices[1].PositionMs==100&&devices[1].RotationMs==30,"category edits respect individual channel modes");
  Check(!devices[2].Enabled&&devices[2].PositionMs==77&&devices[2].RotationMs==88,"disabled calibration tracker excluded from category edits");
  category.Adjust(false,5);Check(devices[2].PositionMs==77&&devices[0].PositionMs==105,"category increments preserve exclusion");
  category.SeparateChannels=true;Check(devices.Where(d=>d.Enabled).All(d=>d.SplitChannels==true)&&devices[2].SplitChannels==false,"group mode changes skip disabled devices");
  var individual=new DeviceRow(devices[0],()=>{});individual.SeparateChannels=false;Check(devices[1].SplitChannels==true&&devices[0].SplitChannels==false,"individual channel mode independent");
  individual.PositionText="1e12";Check(devices[0].PositionMs==1e12&&devices[0].RotationMs==1e12,"uncapped linked channels");individual.PositionText="NaN";Check(!individual.IsValid&&devices[0].PositionMs==1e12,"invalid value rejected");individual.PositionText="0";
  Check(AccentTheme.TryNormalize("4776e6",out var normalizedAccent)&&normalizedAccent=="#4776E6"&&!AccentTheme.TryNormalize("invalid",out _),"accent hex validation");
  Check(AccentColorPicker.Hsv(0,1,1)==Colors.Red&&AccentColorPicker.Hsv(120,1,1)==Colors.Lime&&AccentColorPicker.Hsv(240,1,1)==Colors.Blue,"HSV picker color mapping");
  var saved=new Preferences{ActiveProfile="Modes",Profiles=new(){new Profile{Name="Modes",Devices=devices}}};saved.AccentColor="#4776E6";saved.Accent2Color="#00BFA5";Storage.Save(saved);var loaded=Storage.Load();Check(loaded.AccentColor=="#4776E6","custom accent persists in preferences");Check(loaded.Accent2Color=="#00BFA5","custom Color 2 persists in preferences");
  Preferences MigrationCase(string color1,string color2,bool migrated){var file=new Preferences{AccentColor=color1,Accent2Color=color2,AccentColorsMigrated=migrated};File.WriteAllText(Storage.FilePath,System.Text.Json.JsonSerializer.Serialize(file,Storage.Json));return Storage.Load();}
  {var m=MigrationCase("#7200D3","",false);Check(m.AccentColor=="#6000FF"&&m.Accent2Color=="#CC00FF"&&m.AccentColorsMigrated,"migration: old default with empty Color 2 becomes the new defaults");
   m=MigrationCase("#7200D3","#CC00FF",false);Check(m.AccentColor=="#6000FF"&&m.Accent2Color=="#CC00FF","migration: old default with Color 2 #CC00FF becomes the new defaults");
   m=MigrationCase("#4776E6","#CC00FF",false);Check(m.AccentColor=="#4776E6"&&m.Accent2Color==AccentTheme.AutoColor2("#4776E6")&&m.Accent2Color!="#CC00FF","migration: custom Color 1 is kept and Color 2 becomes the automatic color");
   Check(AccentTheme.AutoColor2("#6000FF")=="#B500FF","automatic Color 2 of the default Color 1 is #B500FF");
   m=MigrationCase("#4776E6","#00BFA5",false);Check(m.AccentColor=="#4776E6"&&m.Accent2Color=="#00BFA5","migration: custom pair is unchanged");
   m=MigrationCase("#7200D3","#00BFA5",false);Check(m.AccentColor=="#7200D3"&&m.Accent2Color=="#00BFA5","migration: old default with a custom Color 2 is unchanged");
   m=MigrationCase("#7200D3","#CC00FF",true);Check(m.AccentColor=="#7200D3"&&m.Accent2Color=="#CC00FF","migration runs only once: a later own choice of #7200D3 is kept");
   m=MigrationCase("#4776E6","not a color",true);Check(m.AccentColor=="#4776E6"&&m.Accent2Color==AccentTheme.AutoColor2("#4776E6"),"invalid stored Color 2 is filled with the automatic color");
   m=MigrationCase("#4776E6","#CC00FF",true);Check(m.Accent2Color=="#CC00FF","migrated file keeps an explicit Color 2 #CC00FF");
   Storage.Save(saved);Check(Storage.Load().Accent2Color=="#00BFA5"&&new Preferences().AccentColor=="#6000FF"&&new Preferences().Accent2Color=="#CC00FF","new preferences default to the new color pair");}Check(loaded.Profiles[0].Devices[0].SplitChannels==false&&loaded.Profiles[0].Devices[1].SplitChannels==true&&!loaded.Profiles[0].Devices[2].Enabled,"per-device modes and exclusions persist");
  var copied=loaded.Profiles[0].Copy("Copy");copied.Devices[0].PositionMs=9;Check(loaded.Profiles[0].Devices[0].PositionMs==0,"profiles copy independently");
  saved.Profiles[0].Devices.Add(new(){Serial="HMD",Name="Headset",Kind=1,Enabled=true,PositionMs=50,RotationMs=50});saved.Profiles[0].Devices.Add(new(){Serial="HAND",Name="Hand Left",Kind=2,HandTracked=true,Enabled=true,PositionMs=50,RotationMs=50});Storage.Save(saved);
  saved.AdaptiveSmoothing=false;Storage.Save(saved);Check(!Storage.Load().AdaptiveSmoothing,"fixed smoothing preference persists");
  using(var r=new BinaryReader(File.OpenRead(Path.Combine(Storage.DirectoryPath,"driver.bin")))){r.ReadUInt32();r.ReadBoolean();uint count=r.ReadUInt32();var seenOn=new List<(string Serial,bool On)>();for(int i=0;i<count;i++){int len=(int)r.ReadUInt32();var serial=Encoding.UTF8.GetString(r.ReadBytes(len));r.ReadDouble();r.ReadDouble();seenOn.Add((serial,r.ReadBoolean()));}bool Gate(string serial,bool on)=>seenOn.Count(x=>x.Serial==serial)==1&&seenOn.First(x=>x.Serial==serial).On==on;Check(Gate("HMD",false)&&Gate("HAND",false)&&Gate("C",false),"headset, hands and excluded tracker disabled in startup binary");Check(Gate("B",true),"smoothed tracker enabled in startup binary");Check(!r.ReadBoolean(),"fixed smoothing persisted for driver startup");}
  var moment=DateTime.UtcNow;individual.SetHighlight(true,moment);individual.AdvanceHighlight(moment.AddMilliseconds(25));Check(individual.HighlightAmount>0&&individual.HighlightAmount<1,"highlight fades at 25 ms");individual.AdvanceHighlight(moment.AddMilliseconds(50));Check(individual.HighlightAmount==1,"highlight reaches full intensity at 50 ms");individual.SetHighlight(false,moment.AddMilliseconds(50));individual.AdvanceHighlight(moment.AddMilliseconds(110));Check(individual.HighlightAmount>0&&individual.HighlightAmount<1,"outline fades gently at 60 ms");individual.AdvanceHighlight(moment.AddMilliseconds(170));Check(individual.HighlightAmount==0,"outline fade-out completes in 120 ms");
  var row=new DeviceRow(new DeviceSetting{Serial="LHR-TEST",Enabled=true,PositionMs=0,RotationMs=25.5,SplitChannels=true},()=>{});var profile=new Profile{Name="Pipe",Devices=new(){row.Setting}};
  // Exercise the actual asynchronous client against a real named-pipe server.
  string pipeName="SmoothTracking-selftest-"+Environment.ProcessId;
  DriverClient.PipeNameOverride=pipeName;
  using(var server=new NamedPipeServerStream(pipeName,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous)){
   var serverTask=Task.Run(async()=>{
    await server.WaitForConnectionAsync();
    using var r=new BinaryReader(server,Encoding.UTF8,true);
    Check(r.ReadUInt32()==0x31544D53&&r.ReadUInt32()==10,"client request version");
    Check(r.ReadBoolean()&&r.ReadBoolean()&&!r.ReadBoolean()&&r.ReadByte()==110&&r.ReadUInt32()==1,"client apply header includes fixed mode");
    int n=(int)r.ReadUInt32();Check(Encoding.UTF8.GetString(r.ReadBytes(n))=="LHR-TEST","client device key");
    Check(r.ReadDouble()==0&&r.ReadDouble()==25.5&&r.ReadBoolean(),"client device values");
    using var w=new BinaryWriter(server,Encoding.UTF8,true);
    void Text(string s){var b=Encoding.UTF8.GetBytes(s);w.Write((uint)b.Length);w.Write(b);}
    w.Write(0x31544D53u);w.Write(true);w.Write(true);w.Write(1u);
    Text("LHR-TEST");Text("Test tracker");w.Write(3);w.Write(true);w.Write(true);w.Write(42ul);w.Write(false);w.Write(true);w.Flush();
   });
   var status=await DriverClient.ExchangeAsync(true,true,profile.Devices,adaptiveSmoothing:false,adaptiveSensitivity:110);
   await serverTask;Check(status.Hooked&&status.Enabled&&status.Devices[0].Samples==42&&status.Devices[0].Shaking,"client response decoded");
  }
  {
   Check(new Preferences().SmoothingEnabled&&System.Text.Json.JsonSerializer.Deserialize<Preferences>("{\"EnableAtStartup\":false}")!.SmoothingEnabled==false,"legacy EnableAtStartup key maps to remembered smoothing state");
   Storage.Save(new Preferences());
   var remember=new MainWindow();remember.Initialize(false);Check(remember.Enabled,"smoothing defaults on");remember.Enabled=false;remember.PrepareShutdown();
   Check(System.Text.Json.JsonDocument.Parse(File.ReadAllText(Storage.FilePath)).RootElement.GetProperty("EnableAtStartup").GetBoolean()==false,"smoothing off persists in settings.json");
   Check(File.ReadAllBytes(Path.Combine(Storage.DirectoryPath,"driver.bin"))[4]==0,"smoothing off persists in driver.bin startup byte");
   var restored=new MainWindow();restored.Initialize(false);Check(!restored.Enabled,"reload restores smoothing off");restored.Enabled=true;restored.PrepareShutdown();
   Check(Storage.Load().SmoothingEnabled&&File.ReadAllBytes(Path.Combine(Storage.DirectoryPath,"driver.bin"))[4]==1,"smoothing on persists again");
   Storage.Save(new Preferences());
    void TypedCase(string culture,double model,string text,string name,params string[] keys){var typed=Typed(culture,keys);Check(typed.Row.Setting.PositionMs==model&&typed.Box.Text==text,name+" (model "+typed.Row.Setting.PositionMs+", box "+typed.Box.Text+")");}
    TypedCase("en-US",15,"15","typing 15 keeps 15","1","5");TypedCase("en-US",2.5,"2.5","typing 2.5 keeps the dot","2",".","5");TypedCase("en-US",0.5,"0.5","typing 0.5 keeps the dot","0",".","5");TypedCase("en-US",12.25,"12.25","typing 12.25 keeps the dot","1","2",".","2","5");TypedCase("de-DE",2.5,"2,5","typing 2,5 keeps the comma","2",",","5");
    var halfTyped=Typed("en-US","2",".");Check(halfTyped.Row.Setting.PositionMs==2&&halfTyped.Box.Text=="2.","trailing dot stays while typing");halfTyped.Row.NormalizeText();Check(halfTyped.Box.Text=="2","leaving the box normalises the text");
    var steppedTyped=Typed("en-US","2",".");steppedTyped.Row.Adjust(false,5);Check(steppedTyped.Box.Text=="7","stepper shows the canonical text after typing a dot");
    var mixedA=new DeviceSetting{Serial="MIX-A",Kind=3,PositionMs=5,RotationMs=5,SplitChannels=false};var mixedB=new DeviceSetting{Serial="MIX-B",Kind=3,PositionMs=10,RotationMs=10,SplitChannels=false};var mixedRow=new DeviceRow(mixedA,()=>{},true,null,new[]{mixedA,mixedB},false,"Trackers (Combined)","category:Trackers");Check(mixedRow.PositionText=="Mixed","category with different values shows Mixed");mixedRow.PositionText="8";Check(mixedA.PositionMs==8&&mixedB.PositionMs==8&&mixedRow.PositionText=="8","typing into a Mixed box sets every included device");
    Check(!MainWindow.IsHandDevice(new LiveDevice("H3","Held tracker",3,true,true,0,true))&&MainWindow.IsHandDevice(new LiveDevice("H2","Hand",2,true,true,0,true)),"held-in-hand tracker is not a hand");
    Storage.Save(new Preferences{Profiles=new(){new Profile{Devices=new(){new(){Serial="HELD",Name="Held tracker",Kind=3,HandTracked=true},new(){Serial="HANDC",Name="Hand Left",Kind=2,HandTracked=true}}}}});var healed=Storage.Load().Profiles[0].Devices;Check(!healed[0].HandTracked&&healed[1].HandTracked,"saved tracker flagged as hand is healed on load");
    Check(DeviceSetting.ValidSerial("OK")&&!DeviceSetting.ValidSerial("")&&!DeviceSetting.ValidSerial("  ")&&!DeviceSetting.ValidSerial(null)&&!DeviceSetting.ValidSerial(new string('x',2000)),"serial validation");
    Storage.Save(new Preferences());var discoverer=new MainWindow();discoverer.Initialize(false);
    Check(!discoverer.Discover(new List<LiveDevice>{new("","Blank",3,true,true,1),new(new string('x',2000),"Long",3,true,true,1)})&&discoverer.Current.Devices.Count==0,"blank and over-long serials are not discovered");
    Check(discoverer.Discover(new List<LiveDevice>{new("NEW-TRACKER","Vive",3,true,true,1,true)})&&discoverer.Current.Devices.Count==1&&!discoverer.Current.Devices[0].HandTracked&&!discoverer.HasUnsavedChanges,"discovered device keeps the profile saved");
    Check(discoverer.Discover(new List<LiveDevice>{new("NEW-TRACKER","Vive",2,true,true,1)})&&discoverer.Current.Devices[0].Kind==2&&!discoverer.HasUnsavedChanges,"discovered kind change keeps the profile saved");Check(!discoverer.Discover(new List<LiveDevice>{new("NEW-TRACKER","Vive",2,true,true,1)}),"known device is not rediscovered");
    new DeviceRow(discoverer.Current.Devices[0],()=>{}).PositionText="10";Check(discoverer.HasUnsavedChanges,"editing a discovered device marks the profile unsaved");
    discoverer.PrepareShutdown();Storage.Save(new Preferences());
  }
  DriverClient.PipeNameOverride=null;await DriverFallbackChecks();await ReconnectCheck();
  var pixels=new byte[64*64*4];var pin=System.Runtime.InteropServices.GCHandle.Alloc(pixels,System.Runtime.InteropServices.GCHandleType.Pinned);try{using var gpu=new DashboardTexture(-1,64,64);var first=gpu.Upload(pin.AddrOfPinnedObject(),256);var second=gpu.Upload(pin.AddrOfPinnedObject(),256);var third=gpu.Upload(pin.AddrOfPinnedObject(),256);Check(first!=second&&third==first,"persistent GPU buffers reused");}finally{pin.Free();}
  var window=new MainWindow();window.Initialize(true);var dashboard=new DashboardView(window);Layout(dashboard);
  Check(window.Categories.Count==2&&window.Devices.Count==6,"category tree hides hands and headset");
  void Click(ButtonBase button){button.BringIntoView();Layout(dashboard);var point=button.TranslatePoint(new Point(button.ActualWidth/2,button.ActualHeight/2),dashboard);dashboard.Pointer((float)point.X,(float)point.Y,301);dashboard.Pointer((float)point.X,(float)point.Y,302);dashboard.CancelPointer();Layout(dashboard);}
  {
   var logo=(FrameworkElement)dashboard.FindName("AppLogo");var title=FindText(dashboard,"OVR Tracker Smoothing");
   Check(logo!=null&&title!=null&&logo.TranslatePoint(new Point(logo.ActualWidth,0),dashboard).X<=title.TranslatePoint(new Point(),dashboard).X+.5,"logo sits left of the app name");
   double logoMid=logo!.TranslatePoint(new Point(0,logo.ActualHeight/2),dashboard).Y;var titleBlock=(FrameworkElement)dashboard.FindName("AppTitleBlock");double blockMid=titleBlock.TranslatePoint(new Point(0,titleBlock.ActualHeight/2),dashboard).Y;Check(Math.Abs(logoMid-blockMid)<1,"logo is vertically centered with the title block");
   var versionLabel=(TextBlock)dashboard.FindName("AppVersionLabel");var titleText=(TextBlock)dashboard.FindName("AppTitle");var prevProfile=(FrameworkElement)dashboard.FindName("PreviousProfileButton");var saveProfile=(FrameworkElement)dashboard.FindName("SaveProfileButton");var adaptive=(FrameworkElement)dashboard.FindName("AdaptiveSwitch");
   Check(versionLabel!=null&&versionLabel.Text==AppVersion.Display&&System.Text.RegularExpressions.Regex.IsMatch(versionLabel.Text,@"^V\d+\.\d+\.\d+(-dev V\d+)?$"),"version label shows the app version");
   Check(versionLabel!.TranslatePoint(new Point(0,versionLabel.ActualHeight),dashboard).Y<=titleText.TranslatePoint(new Point(),dashboard).Y+.5,"version label sits above the title");
   Check(Math.Abs(versionLabel.TranslatePoint(new Point(versionLabel.ActualWidth/2,0),dashboard).X-titleText.TranslatePoint(new Point(titleText.ActualWidth/2,0),dashboard).X)<1,"version label is centered over the title");
   Check(titleText.FontSize>=32&&titleText.FontWeight==FontWeights.Bold,"app title is large and bold");
   Check(logo.ActualWidth>=60&&logo.ActualHeight>=60,"app logo is at least 60 x 60");
   Check(versionLabel.TranslatePoint(new Point(),dashboard).Y<=12,"version label sits close to the top of the view");
   var navRow=(FrameworkElement)dashboard.FindName("MainNavigation");var devPanel=(FrameworkElement)dashboard.FindName("DevicesPanel");
   Check(navRow.TranslatePoint(new Point(),dashboard).Y-devPanel.TranslatePoint(new Point(0,devPanel.ActualHeight),dashboard).Y>=8&&new[]{"DevicesTab","ProfilesTab","SettingsTab"}.All(n=>{var b=(Button)dashboard.FindName(n);return Math.Abs(b.ActualHeight-48)<.5&&b.FontSize==20;}),"navigation buttons are 48 high with font size 20");
   var nextProfile=(FrameworkElement)dashboard.FindName("NextProfileButton");var globalBtn=(FrameworkElement)dashboard.FindName("GlobalButton");
   Check(new[]{globalBtn,adaptive,saveProfile,prevProfile,nextProfile}.All(b=>Math.Abs(b.ActualHeight-48)<.5),"header buttons are 48 high");
   var adaptiveText=FindText(dashboard,"Adaptive");Check(adaptiveText!=null&&adaptiveText.Text=="Adaptive"&&FindText(dashboard,"Adaptive smoothing")==null,"adaptive button text is just Adaptive");
   {
    var gb=(Button)globalBtn;string gbText=(string)gb.Content;gb.Content="Smoothing enabled";Layout(dashboard);double w1=gb.ActualWidth;gb.Content="Smoothing disabled";Layout(dashboard);double w2=gb.ActualWidth;gb.Content=gbText;Layout(dashboard);
    Check(Math.Abs(w1-w2)<.5,"global button keeps one width for enabled and disabled text");
    var label=FindText(dashboard,window.ProfileLabel);
    if(label!=null){label.SetCurrentValue(TextBlock.TextProperty,new string('W',30)+" *");Layout(dashboard);
     Check(saveProfile.TranslatePoint(new Point(saveProfile.ActualWidth,0),dashboard).X<=adaptive.TranslatePoint(new Point(),dashboard).X&&globalBtn.TranslatePoint(new Point(globalBtn.ActualWidth,0),dashboard).X<=dashboard.ActualWidth&&saveProfile.ActualWidth>=saveProfile.DesiredSize.Width-12.5,"long profile name is trimmed without clipping Save or the header buttons (save right "+saveProfile.TranslatePoint(new Point(saveProfile.ActualWidth,0),dashboard).X+", adaptive left "+adaptive.TranslatePoint(new Point(),dashboard).X+", global right "+globalBtn.TranslatePoint(new Point(globalBtn.ActualWidth,0),dashboard).X+", dash "+dashboard.ActualWidth+", save w "+saveProfile.ActualWidth+"/"+saveProfile.DesiredSize.Width+")");
     System.Windows.Data.BindingOperations.GetBindingExpression(label,TextBlock.TextProperty)?.UpdateTarget();Layout(dashboard);}
    else Check(false,"profile label found for the long-name check");
   }
   Check(titleBlock.TranslatePoint(new Point(titleBlock.ActualWidth,0),dashboard).X<=prevProfile.TranslatePoint(new Point(),dashboard).X&&titleText.ActualWidth>=titleText.DesiredSize.Width-.5&&titleBlock.ActualHeight<=80,"header title is not clipped");
   Check(saveProfile.TranslatePoint(new Point(saveProfile.ActualWidth,0),dashboard).X+12<=adaptive.TranslatePoint(new Point(),dashboard).X,"profile switcher keeps a gap of at least 12 to the toggles (gap "+(adaptive.TranslatePoint(new Point(),dashboard).X-saveProfile.TranslatePoint(new Point(saveProfile.ActualWidth,0),dashboard).X)+")");
   {
    var vrStatus=(TextBlock)dashboard.FindName("SteamVrConnectionStatus");var footerText=(TextBlock)dashboard.FindName("FooterStatus");var devicesTab=(FrameworkElement)dashboard.FindName("DevicesTab");var settingsTab=(FrameworkElement)dashboard.FindName("SettingsTab");
    double MidY(FrameworkElement e)=>e.TranslatePoint(new Point(0,e.ActualHeight/2),dashboard).Y;double LeftX(FrameworkElement e)=>e.TranslatePoint(new Point(),dashboard).X;double RightX(FrameworkElement e)=>e.TranslatePoint(new Point(e.ActualWidth,0),dashboard).X;
    Check(vrStatus.TranslatePoint(new Point(),dashboard).Y>=devPanel.TranslatePoint(new Point(0,devPanel.ActualHeight),dashboard).Y&&LeftX(vrStatus)>=RightX(settingsTab)&&Math.Abs(MidY(vrStatus)-MidY(devicesTab))<=1.5,"SteamVR status sits in the bottom row right of the nav buttons, centered on them (mid "+MidY(vrStatus)+" vs "+MidY(devicesTab)+", left "+LeftX(vrStatus)+", settings right "+RightX(settingsTab)+")");
    Check(!titleBlock.IsAncestorOf(vrStatus),"SteamVR status is no longer inside the title block");
    var longStatus="SteamVR connected · restart needed";vrStatus.SetCurrentValue(TextBlock.TextProperty,longStatus);footerText.SetCurrentValue(TextBlock.TextProperty,new string('W',120));Layout(dashboard);
    Check(LeftX(footerText)>=RightX(vrStatus)+16-.5&&RightX(footerText)<=dashboard.ActualWidth&&RightX(vrStatus)<=LeftX(footerText)+.5,"long status texts do not overlap and stay inside the view (status right "+RightX(vrStatus)+", footer left "+LeftX(footerText)+", footer right "+RightX(footerText)+")");
    System.Windows.Data.BindingOperations.GetBindingExpression(vrStatus,TextBlock.TextProperty)?.UpdateTarget();System.Windows.Data.BindingOperations.GetBindingExpression(footerText,TextBlock.TextProperty)?.UpdateTarget();Layout(dashboard);
    Check(LeftX(footerText)>=RightX(vrStatus)+16-.5,"footer status keeps a gap of 16 to the SteamVR status (gap "+(LeftX(footerText)-RightX(vrStatus))+")");
    double tMid=MidY(titleText),lMid=MidY(logo),gMid=MidY(globalBtn);
    Check(Math.Abs(tMid-lMid)<=1.5&&Math.Abs(tMid-gMid)<=1.5&&Math.Abs(lMid-gMid)<=1.5&&titleBlock.ActualHeight<=80&&versionLabel.TranslatePoint(new Point(),dashboard).Y<=8,"title, logo and global button share one midline (title "+tMid+", logo "+lMid+", global "+gMid+", version label height "+versionLabel.ActualHeight+", top "+versionLabel.TranslatePoint(new Point(),dashboard).Y+", block height "+titleBlock.ActualHeight+")");
    Check(new[]{"DevicesTab","ProfilesTab","SettingsTab"}.All(n=>{var b=(FrameworkElement)dashboard.FindName(n);return Math.Abs(b.ActualHeight-48)<.5&&Math.Abs(760-24-(b.TranslatePoint(new Point(0,b.ActualHeight),dashboard).Y))<=.5;}),"nav buttons are 48 high and end 24 above the view bottom (bottom "+(devicesTab.TranslatePoint(new Point(0,devicesTab.ActualHeight),dashboard).Y)+")");
   }
   var logoDrawing=((dashboard.FindName("AppLogo") as System.Windows.Controls.Image)?.Source as DrawingImage)?.Drawing as DrawingGroup;bool logoAccent=false;if(logoDrawing!=null)foreach(var part in logoDrawing.Children)if(part is GeometryDrawing{Pen.Brush: LinearGradientBrush lb}&&lb.GradientStops[^1].Color==AccentTheme.Color)logoAccent=true;Check(logoAccent,"logo follows the accent color");
  }
  {
   var sizeWindow=new MainWindow();sizeWindow.Initialize(true);sizeWindow.Show();sizeWindow.UpdateLayout();var surface=(FrameworkElement)VisualTreeHelper.GetParent((FrameworkElement)sizeWindow.Content);
   Check(Math.Abs(surface.ActualWidth-822)<1.5&&Math.Abs(surface.ActualHeight-567)<1.5,"desktop window opens with a 822 x 567 content area (got "+surface.ActualWidth+" x "+surface.ActualHeight+")");
   Check(sizeWindow.MinWidth<sizeWindow.ActualWidth&&sizeWindow.MinHeight<sizeWindow.ActualHeight,"minimum window size is below the default");
   sizeWindow.Hide();sizeWindow.PrepareShutdown();
  }
  var adaptiveSwitch=(ToggleButton)dashboard.FindName("AdaptiveSwitch");
  var globalButton=(Button)dashboard.FindName("GlobalButton");
  Check(adaptiveSwitch.TranslatePoint(new Point(adaptiveSwitch.ActualWidth,0),dashboard).X<globalButton.TranslatePoint(new Point(),dashboard).X,"adaptive switch is left of global smoothing");
  var adaptiveLit=(LitFace)adaptiveSwitch.Template.FindName("LitFace",adaptiveSwitch);
  bool globalWasEnabled=window.Enabled;
  Check(window.AdaptiveSmoothing&&adaptiveSwitch.IsChecked==true&&adaptiveLit.Visibility==Visibility.Visible&&adaptiveLit.GlowReach==18&&adaptiveLit.GlowPeak==.45&&((SolidColorBrush)((TextBlock)adaptiveSwitch.Template.FindName("Label",adaptiveSwitch)).Foreground).Color==AccentTheme.LitText,"adaptive switch shows the lit face with lit text when on");
  Click(adaptiveSwitch);
  var desktopAdaptive=(ToggleButton)window.DesktopView!.FindName("AdaptiveSwitch");
  Check(!window.AdaptiveSmoothing&&window.Enabled==globalWasEnabled&&adaptiveSwitch.IsChecked==false&&desktopAdaptive.IsChecked==false&&adaptiveLit.Visibility==Visibility.Collapsed,"VR adaptive switch enables fixed mode in both views");
  var desktopToggleProvider=(System.Windows.Automation.Provider.IToggleProvider)new System.Windows.Automation.Peers.ToggleButtonAutomationPeer(desktopAdaptive);
  desktopToggleProvider.Toggle();
  Check(window.AdaptiveSmoothing&&window.Enabled==globalWasEnabled&&adaptiveSwitch.IsChecked==true&&desktopAdaptive.IsChecked==true,"desktop switch restores adaptive mode in both views");
  Click(Buttons(dashboard).First(b=>Equals(b.Content,"Settings")));
  var startMinimized=(Button)dashboard.FindName("StartMinimizedToggle");
  var settingsPage=(FrameworkElement)dashboard.FindName("SettingsPage");
  Check(!Buttons(dashboard).Any(b=>Equals(b.Content,"Restart settings app")),"restart settings app button removed");
  {
   var page=(Viewbox)dashboard.FindName("SettingsPage");var child=(FrameworkElement)page.Child;var origin=page.TranslatePoint(new Point(),dashboard);var panel=(FrameworkElement)VisualTreeHelper.GetParent(page);var sidebarHost=(FrameworkElement)dashboard.FindName("SidebarHost");var contentCard=(FrameworkElement)dashboard.FindName("ContentCard");var settingsGrid=(FrameworkElement)dashboard.FindName("SettingsGrid");
   double CardX()=>contentCard.TranslatePoint(new Point(),dashboard).X;
   Check(sidebarHost.Visibility==Visibility.Collapsed&&Math.Abs(CardX()-24)<=1&&Math.Abs(contentCard.ActualWidth-1052)<=1,"settings page spans the whole middle area (sidebar "+sidebarHost.Visibility+", card x "+CardX()+", card width "+contentCard.ActualWidth+")");
   Check(Math.Abs(child.ActualWidth-1004)<.01&&child.ActualHeight<=page.ActualHeight+.5,"settings content is 1004 wide and not scaled (content "+child.ActualWidth+" x "+child.ActualHeight+", page "+page.ActualWidth+" x "+page.ActualHeight+")");
   Check(Math.Abs(page.ActualWidth-panel.ActualWidth)<1&&Math.Abs(page.ActualHeight-panel.ActualHeight)<1,"settings use the whole settings page area (page "+page.ActualWidth+" x "+page.ActualHeight+", panel "+panel.ActualWidth+" x "+panel.ActualHeight+", content "+child.ActualHeight+")");
   double Top(string n){var e=(FrameworkElement)dashboard.FindName(n);return e.TranslatePoint(new Point(),dashboard).Y;}
   double Bottom(string n){var e=(FrameworkElement)dashboard.FindName(n);return e.TranslatePoint(new Point(0,e.ActualHeight),dashboard).Y;}
   var topBand=new[]{"SettingsVisibilityGroup","SettingsStartupGroup","SettingsDriverGroup"};var bottomBand=new[]{"SettingsAdaptiveGroup","SettingsProfilesGroup","SettingsToolsGroup"};
   Check(topBand.Max(n=>Top(n))-topBand.Min(n=>Top(n))<=.5,"top band groups start at one height ("+string.Join(", ",topBand.Select(n=>n+" "+Top(n)))+")");
   Check(bottomBand.Max(n=>Top(n))-bottomBand.Min(n=>Top(n))<=.5,"bottom band groups start at one height ("+string.Join(", ",bottomBand.Select(n=>n+" "+Top(n)))+")");
   var tools=(FrameworkElement)dashboard.FindName("SettingsToolsGroup");double toolsRight=tools.TranslatePoint(new Point(tools.ActualWidth,0),dashboard).X;
   Check(Math.Abs(toolsRight-(origin.X+page.ActualWidth))<=1,"settings columns reach the right edge (tools right "+toolsRight+", page right "+(origin.X+page.ActualWidth)+")");
   double pageBottom=origin.Y+page.ActualHeight;
   double bandGap=bottomBand.Min(n=>Top(n))-topBand.Max(n=>Bottom(n));
   Check(Math.Abs(bandGap-40)<=.5&&bottomBand.All(n=>Bottom(n)<=pageBottom+.01),"settings bands sit 40 apart and stay inside the page (gap "+bandGap+", lowest group bottom "+bottomBand.Max(n=>Bottom(n))+", page bottom "+pageBottom+")");
   var crashLogs=Buttons(dashboard).Single(b=>Equals(b.Content,"Open crash logs"));Check(crashLogs.TranslatePoint(new Point(0,crashLogs.ActualHeight),dashboard).Y<=pageBottom+.01,"open crash logs button stays inside the page");
   foreach(var name in new[]{"SensitivityDown","SensitivityUp"}){var b=(Button)dashboard.FindName(name);Check(Math.Abs(b.ActualWidth-b.ActualHeight)<.01&&Math.Abs(DashboardView.GetButtonRadius(b).TopLeft-b.ActualWidth/2)<.01,"settings +/- button is round: "+name);}
   var sizedButtons=Buttons(settingsGrid).Where(b=>b.Name is not ("SensitivityDown" or "SensitivityUp")).Append((Button)dashboard.FindName("AccentPickerButton")).ToList();
   var badButtons=sizedButtons.Where(b=>b.ActualHeight<47.5||b.FontSize!=18).Select(b=>(b.Name.Length>0?b.Name:b.Content?.ToString())+" "+b.ActualHeight+" high, font "+b.FontSize).ToList();
   Check(sizedButtons.Count==11&&badButtons.Count==0,"settings buttons are at least 48 high with font size 18 ("+sizedButtons.Count+" buttons; "+string.Join("; ",badButtons)+")");
   var integrationLabel=window.IntegrationLabel;string integrationText=integrationLabel.Text;integrationLabel.Text=new string('W',400);Layout(dashboard);
   Check(Math.Abs(child.ActualWidth-1004)<.01&&child.ActualHeight<=page.ActualHeight+.5&&Math.Abs(page.ActualHeight-panel.ActualHeight)<1&&crashLogs.TranslatePoint(new Point(0,crashLogs.ActualHeight),dashboard).Y<=pageBottom+.5,"a very long driver status does not push controls or shrink the page (content "+child.ActualWidth+" x "+child.ActualHeight+", page "+page.ActualHeight+", crash logs bottom "+crashLogs.TranslatePoint(new Point(0,crashLogs.ActualHeight),dashboard).Y+", page bottom "+pageBottom+")");
   integrationLabel.Text=integrationText;Layout(dashboard);
   CheckTypeScale(dashboard,"Settings page");
  }
  var lastSettingsButton=Buttons(dashboard).Single(b=>Equals(b.Content,"Open crash logs"));
  Check(lastSettingsButton.TranslatePoint(new Point(0,lastSettingsButton.ActualHeight),dashboard).Y
        <=settingsPage.TranslatePoint(new Point(0,settingsPage.ActualHeight),dashboard).Y+.01,"settings tools fit in the VR panel");
  Click((Button)dashboard.FindName("SensitivityUp"));
  Check(window.AdaptiveSensitivity==110,"VR sensitivity control increases by ten percentage points");
  var muted=Color.FromRgb(0xA6,0xAB,0xBE);var okText=Color.FromRgb(0x74,0xE8,0xAC);
  T FindVisual<T>(DependencyObject parent) where T:DependencyObject {
   for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){
    var child=VisualTreeHelper.GetChild(parent,i);
    if(child is T match)return match;
    var nested=FindVisual<T>(child);
    if(nested!=null)return nested;
   }
   return null!;
  }
  TextBlock StateRun(Button button){button.ApplyTemplate();return (TextBlock)button.Template.FindName("State",button);}
  Check(StateRun(startMinimized).Text=="Off"&&((SolidColorBrush)StateRun(startMinimized).Foreground).Color==muted,"off setting uses muted text");
  Click(startMinimized);
  Check(window.StartMinimized&&StateRun(startMinimized).Text=="On"&&((SolidColorBrush)StateRun(startMinimized).Foreground).Color==AccentTheme.LitText&&!window.IsVisible,"on setting word uses the lit text color and applies on next launch");
  Check(((SolidColorBrush)FindVisual<TextBlock>(startMinimized).Foreground).Color==AccentTheme.LitText,"setting name on a lit row uses the lit text color");
  Layout(dashboard);
  {
   var rowPattern=FindVisual<LitPattern>(startMinimized);var rowFace=FindVisual<LitFace>(startMinimized);var rowTrack=(Border)startMinimized.Template.FindName("Track",startMinimized);
   Check(rowFace.Visibility==Visibility.Visible&&rowFace.GlowReach==0&&rowFace.HighlightAlpha==.07&&rowPattern.Bitmap!=null,"an ON settings toggle is a lit row with bubbles, no glow and a faint highlight");
   var rowPixels=new byte[rowPattern.Bitmap!.PixelWidth*rowPattern.Bitmap.PixelHeight*4];rowPattern.Bitmap.CopyPixels(rowPixels,rowPattern.Bitmap.PixelWidth*4,0);bool varied=false;for(int n=4;n<rowPixels.Length&&!varied;n+=4)varied=rowPixels[n]!=rowPixels[0]||rowPixels[n+1]!=rowPixels[1]||rowPixels[n+2]!=rowPixels[2];
   Check(varied&&rowPattern.Bitmap.PixelWidth==(int)Math.Round(rowPattern.ActualWidth)&&rowPattern.Bitmap.PixelHeight==(int)Math.Round(rowPattern.ActualHeight),"the ON row bubble bitmap is not one flat color and matches the face size");
   Check(((SolidColorBrush)rowTrack.Background).Color==AccentTheme.LitTrack&&((SolidColorBrush)((System.Windows.Shapes.Ellipse)startMinimized.Template.FindName("Knob",startMinimized)).Fill).Color==Colors.White,"an ON row switch track is the dark LitTrack color with a white knob");
   var offToggle=(Button)dashboard.FindName("AutoSaveProfilesToggle");Check(!window.AutoSaveProfiles&&FindVisual<LitFace>(offToggle).Visibility==Visibility.Collapsed&&FindVisual<LitPattern>(offToggle).Bitmap==null&&((SolidColorBrush)StateRun(offToggle).Foreground).Color==muted,"an OFF settings toggle has no lit face and no bubble bitmap");
   var selectedTab=(Button)dashboard.FindName("SettingsTab");var idleTab=(Button)dashboard.FindName("DevicesTab");var tabGlow=FindVisual<SoftGlow>(selectedTab);
   Check(FindVisual<LitFace>(selectedTab).Visibility==Visibility.Visible&&tabGlow.Reach==18&&tabGlow.Peak==.45&&FindVisual<LitPattern>(selectedTab).Bitmap!=null,"the selected nav tab has a glow and bubbles");
   Check(FindVisual<LitFace>(idleTab).Visibility==Visibility.Collapsed&&FindVisual<LitPattern>(idleTab).Bitmap==null,"an unselected nav tab has no glow and no bubble bitmap");
   var chip=Buttons(dashboard).First(b=>Equals(b.Content,"1 ms")||Equals(b.Content,"5 ms")||Equals(b.Content,"10 ms")||Equals(b.Content,"50 ms"));Check(chip.Style==dashboard.FindResource("StepChipButton")&&DashboardView.GetLitReach(chip)==13&&DashboardView.GetLitPeak(chip)==.35,"step chips use the smaller glow");
   byte[] toneA=LitPattern.ToneMap("Start minimized: On",300,48),toneB=LitPattern.ComputeTone(LitPattern.Seed("Start minimized: On"),300,48),toneC=LitPattern.ToneMap("Auto save profiles: On",300,48);
   Check(toneA.SequenceEqual(toneB)&&toneA.SequenceEqual(LitPattern.ToneMap("Start minimized: On",300,48))&&ReferenceEquals(toneA,LitPattern.ToneMap("Start minimized: On",300,48)),"same key and size give byte-identical bubble tone maps (cached)");
   Check(!toneA.SequenceEqual(toneC)&&toneA.Min()<toneA.Max()&&LitPattern.Seed("a")!=LitPattern.Seed("b")&&LitPattern.Seed("Devices")==LitPattern.Seed("Devices"),"a different key gives a different tone map");
   Check(toneA.Length==300*48&&LitPattern.ToneMap("Start minimized: On",301,48).Length==301*48,"tone maps of other sizes are separate");
   // DESIGN 8 reference list: Total(band)/Peak for band 0 to 7, and nothing from band 8 on.
   double[] glowShare={1.000,.784,.590,.420,.274,.154,.065,.010};
   Check(glowShare.Select((share,band)=>Math.Round(SoftGlow.Total(band,1),3)==share).All(ok=>ok)&&SoftGlow.Total(8,1)==0&&Math.Abs(SoftGlow.Total(3,.45)-.45*.420)<.001,"soft glow band opacities match DESIGN 8");
   // A pattern that is switched off or unselected gives its picture back, and gets it again when lit.
   var autoToggle=(Button)dashboard.FindName("AutoSaveProfilesToggle");var autoPattern=FindVisual<LitPattern>(autoToggle);
   Click(autoToggle);Layout(dashboard);Check(window.AutoSaveProfiles&&autoPattern.Bitmap!=null,"turning a settings toggle on builds its bubble picture");
   Click(autoToggle);Layout(dashboard);Layout(dashboard);Check(!window.AutoSaveProfiles&&autoPattern.Bitmap==null,"turning a settings toggle off frees its bubble picture, also after more layout passes");
   var settingsTabPattern=FindVisual<LitPattern>(selectedTab);Click(Buttons(dashboard).First(b=>Equals(b.Content,"Devices")));Layout(dashboard);Layout(dashboard);Check(settingsTabPattern.Bitmap==null&&FindVisual<LitPattern>(idleTab).Bitmap!=null,"a deselected nav tab frees its bubble picture and the selected one keeps its own");
   Click(selectedTab);Layout(dashboard);Check(settingsTabPattern.Bitmap!=null,"selecting a nav tab again builds its bubble picture");
   // The bubble pattern changes every time a lit control is switched on again; the generation is shared by all view instances.
   static byte[] Bits(BitmapSource bitmap){var data=new byte[bitmap.PixelWidth*bitmap.PixelHeight*4];bitmap.CopyPixels(data,bitmap.PixelWidth*4,0);return data;}
   Click(autoToggle);Layout(dashboard);var onFirst=Bits(autoPattern.Bitmap!);Click(autoToggle);Layout(dashboard);Click(autoToggle);Layout(dashboard);var onSecond=Bits(autoPattern.Bitmap!);
   Click(autoToggle);Layout(dashboard);Click(autoToggle);Layout(dashboard);var onThird=Bits(autoPattern.Bitmap!);
   Check(onFirst.Length==onSecond.Length&&!onFirst.SequenceEqual(onSecond),"turning a settings toggle off and on again gives a different bubble pattern");
   Check(onThird.Length==onSecond.Length&&!onThird.SequenceEqual(onSecond)&&!onThird.SequenceEqual(onFirst),"turning it off and on a second time gives a third different bubble pattern");
   Check(window.AutoSaveProfiles,"the toggle is on after the third switch");
   {string autoKey=autoPattern.CurrentKey();int autoGeneration=LitPattern.Generation(autoKey);var autoTone=LitPattern.ToneMap(autoKey,autoGeneration,300,48).ToArray();var beforePalette=Bits(autoPattern.Bitmap!);
    AccentTheme.Apply(window.AccentColor,"#00BFA5");Layout(dashboard);AccentTheme.Apply(window.AccentColor,window.Accent2Color);Layout(dashboard);
    Check(LitPattern.Generation(autoKey)==autoGeneration&&LitPattern.ToneMap(autoKey,autoGeneration,300,48).SequenceEqual(autoTone)&&Bits(autoPattern.Bitmap!).SequenceEqual(beforePalette),"a palette change alone keeps the bubble pattern shape (same generation)");}
   Click(autoToggle);Layout(dashboard);Check(!window.AutoSaveProfiles&&autoPattern.Bitmap==null,"the settings toggle is switched back off for the next checks");
   var tabBefore=Bits(settingsTabPattern.Bitmap!);Click(Buttons(dashboard).First(b=>Equals(b.Content,"Devices")));Layout(dashboard);Click(selectedTab);Layout(dashboard);
   Check(settingsTabPattern.Bitmap!=null&&!tabBefore.SequenceEqual(Bits(settingsTabPattern.Bitmap)),"selecting another nav tab and coming back changes that tab's bubble pattern");
  }
  var steamVrStatus=(TextBlock)dashboard.FindName("SteamVrConnectionStatus");
  foreach(var connectedText in new[]{"SteamVR connected","SteamVR connected · restart needed"}){
   window.ConnectionLabel.Text=connectedText;
   Check(steamVrStatus.Text==connectedText&&((SolidColorBrush)steamVrStatus.Foreground).Color==okText,"connected SteamVR status uses green");
  }
  window.ConnectionLabel.Text="SteamVR offline";
  Check(((SolidColorBrush)steamVrStatus.Foreground).Color!=okText,"offline SteamVR status uses neutral text");
  window.ShowAtStartup(background:true);
  Check(!window.IsVisible,"SteamVR autostart stays in the tray");
  window.ShowAtStartup(background:false);
  Check(window.IsVisible&&window.WindowState==WindowState.Minimized,"desktop startup minimizes to the taskbar");
  window.Hide();
  var picker=(AccentColorPicker)dashboard.FindName("AccentPicker");
  var pickerPanel=(Border)dashboard.FindName("AccentPickerPanel");Check(pickerPanel.Visibility==Visibility.Collapsed,"color picker hidden by default");
  Render(dashboard,"settings-compact-preview.png");
  Click((Button)dashboard.FindName("AccentPickerButton"));Check(pickerPanel.Visibility==Visibility.Visible,"button opens color picker");Layout(dashboard);CheckTypeScale(dashboard,"Settings page with the color picker open");
  {var page=(Viewbox)dashboard.FindName("SettingsPage");var content=(FrameworkElement)page.Child;var pageOrigin=page.TranslatePoint(new Point(),dashboard);var pickerOrigin=pickerPanel.TranslatePoint(new Point(),dashboard);
   Check(content.ActualHeight<=page.ActualHeight+1&&content.ActualWidth<=page.ActualWidth+1,"open color picker does not shrink the settings page (content "+content.ActualWidth+" x "+content.ActualHeight+", page "+page.ActualWidth+" x "+page.ActualHeight+")");
   var inner=(FrameworkElement)pickerPanel.Child;var innerOrigin=inner.TranslatePoint(new Point(),dashboard);double innerMid=innerOrigin.X+inner.ActualWidth/2,pageMid=pageOrigin.X+page.ActualWidth/2;
   Check(Math.Abs(innerMid-pageMid)<=1.5&&innerOrigin.X>=pageOrigin.X-.5&&innerOrigin.X+inner.ActualWidth<=pageOrigin.X+page.ActualWidth+.5&&innerOrigin.Y>=pageOrigin.Y-.5&&innerOrigin.Y+inner.ActualHeight<=pageOrigin.Y+page.ActualHeight+1,"color picker panel is centered in the settings page and stays inside it (panel mid "+innerMid+", page mid "+pageMid+", panel "+inner.ActualWidth+" x "+inner.ActualHeight+")");}
  Click(Buttons(dashboard).First(b=>Equals(b.Tag,"#00BFA5")));Check(window.AccentColor=="#00BFA5"&&((SolidColorBrush)System.Windows.Application.Current.Resources["Accent"]).Color==Color.FromRgb(0,191,165),"VR color preset updates shared theme");
  var hueArea=(FrameworkElement)picker.FindName("HueArea");hueArea.BringIntoView();Layout(dashboard);var huePoint=hueArea.TranslatePoint(new Point(hueArea.ActualWidth/3,hueArea.ActualHeight/2),dashboard);
  dashboard.Pointer((float)huePoint.X,(float)huePoint.Y,301);dashboard.Pointer((float)huePoint.X,(float)huePoint.Y,302);dashboard.CancelPointer();Check(window.AccentColor!="#00BFA5"&&AccentTheme.TryNormalize(window.AccentColor,out _),"VR hue picker pointer input");
  {var segment1=(Button)picker.FindName("Color1Segment");var segment2=(Button)picker.FindName("Color2Segment");var hexBox=(TextBox)picker.FindName("HexInput");var hint=(TextBlock)picker.FindName("Hint");string color1Before=window.AccentColor,color2Before=window.Accent2Color;
   Check(segment1.Content.Equals("Color 1")&&segment2.Content.Equals("Color 2")&&DashboardView.GetSelected(segment1)&&!DashboardView.GetSelected(segment2)&&DashboardView.GetLit(segment1)&&DashboardView.GetLit(segment2),"picker starts on Color 1 with lit segmented items");
   Check(hexBox.Text==window.AccentColor,"hex box shows Color 1 first");
   Click(segment2);Check(DashboardView.GetSelected(segment2)&&!DashboardView.GetSelected(segment1)&&hexBox.Text==window.Accent2Color,"Color 2 segment selects Color 2 for editing");
   Click(Buttons(picker).First(b=>Equals(b.Tag,"#4776E6")));Check(window.Accent2Color=="#4776E6"&&window.AccentColor==color1Before,"choosing Color 2 in the picker changes Accent2Color and not AccentColor");
   Check(((SolidColorBrush)System.Windows.Application.Current.Resources["Accent2"]).Color==Color.FromRgb(0x47,0x76,0xE6)&&AccentTheme.Color2==Color.FromRgb(0x47,0x76,0xE6),"Color 2 reaches the shared theme");
   hexBox.Text="zzz";Click(Buttons(picker).First(b=>Equals(b.Content,"Apply")));Check(window.Accent2Color=="#4776E6"&&window.AccentColor==color1Before&&hint.Text.Contains("six hex digits"),"invalid Color 2 text is rejected like Color 1");
   hexBox.Text="#112233";Click(Buttons(picker).First(b=>Equals(b.Content,"Apply")));Check(window.Accent2Color=="#112233"&&window.AccentColor==color1Before,"valid Color 2 hex is applied");
   {var h=(FrameworkElement)picker.FindName("HueArea");Layout(dashboard);var p=h.TranslatePoint(new Point(h.ActualWidth*.7,h.ActualHeight/2),dashboard);dashboard.Pointer((float)p.X,(float)p.Y,301);dashboard.Pointer((float)p.X,(float)p.Y,302);dashboard.CancelPointer();Check(window.Accent2Color!="#112233"&&window.AccentColor==color1Before&&!picker.IsDragging,"VR hue pointer edits Color 2 only");}
   string color2Edited=window.Accent2Color;Click(segment1);Check(DashboardView.GetSelected(segment1)&&hexBox.Text==window.AccentColor,"Color 1 segment selects Color 1 for editing");
   Click(Buttons(picker).First(b=>Equals(b.Tag,"#FF8A3D")));Check(window.AccentColor=="#FF8A3D"&&window.Accent2Color==color2Edited,"picking a preset for Color 1 never changes Color 2");
   hexBox.Text="nope";Click(Buttons(picker).First(b=>Equals(b.Content,"Apply")));Check(window.AccentColor=="#FF8A3D"&&hint.Text.Contains("six hex digits"),"invalid Color 1 text is rejected");}
  Click(Buttons(dashboard).First(b=>Equals(b.Content,"Default")));Check(window.AccentColor==AccentTheme.Default&&window.Accent2Color==AccentTheme.Default2&&window.AccentColor=="#6000FF"&&window.Accent2Color=="#CC00FF","default accent reset restores both colors");
  {int version=AccentTheme.PaletteVersion;Check(AccentTheme.LitStart==Color.FromRgb(0x70,0x1A,0xFF)&&AccentTheme.LitEnd==Color.FromRgb(0xB8,0x00,0xE6)&&AccentTheme.AccentSoft==Color.FromRgb(0xC3,0x9E,0xFF)&&AccentTheme.LitTrack==Color.FromRgb(0x3B,0x05,0x61)&&AccentTheme.LitMid==Color.FromRgb(0x94,0x0D,0xF2)&&AccentTheme.AccentBright==Color.FromRgb(0x98,0x59,0xFF)&&AccentTheme.LitText==Color.FromRgb(0xF4,0xF5,0xFA),"default palette: LitStart #701AFF, LitEnd #B800E6, AccentSoft #C39EFF, LitTrack #3B0561");
   var resources=System.Windows.Application.Current.Resources;Check(((SolidColorBrush)resources["LitTrack"]).Color==Color.FromRgb(0x3B,0x05,0x61)&&((SolidColorBrush)resources["Accent2"]).Color==Color.FromRgb(0xCC,0x00,0xFF)&&((LinearGradientBrush)resources["LitBrush"]).GradientStops[0].Color==Color.FromRgb(0x70,0x1A,0xFF)&&((LinearGradientBrush)resources["LitBrush"]).GradientStops[1].Color==Color.FromRgb(0xB8,0x00,0xE6),"default palette reaches the theme resources");
   AccentTheme.Apply("#6000FF","#CC00FF");Check(AccentTheme.PaletteVersion==version+1,"palette version increases on every apply");
   {var tab=(Button)dashboard.FindName("SettingsTab");Layout(dashboard);var tabOrigin=tab.TranslatePoint(new Point(),dashboard);int rx=(int)tabOrigin.X+10,ry=(int)tabOrigin.Y+6,rw=(int)tab.ActualWidth-20,rh=(int)tab.ActualHeight-12;var tabPattern=FindVisual<LitPattern>(tab);var firstBitmap=tabPattern.Bitmap;var first=Pixels(dashboard);
    AccentTheme.Apply(window.AccentColor,"#00BFA5");var second=Pixels(dashboard);bool differs=false;for(int y=ry;y<ry+rh&&!differs;y++)for(int x=rx;x<rx+rw&&!differs;x++){int o=(y*DashboardView.TextureWidth+x)*4;differs=first[o]!=second[o]||first[o+1]!=second[o+1]||first[o+2]!=second[o+2];}
    Check(firstBitmap!=null&&differs&&!ReferenceEquals(firstBitmap,tabPattern.Bitmap),"changing Color 2 changes the rendered pixels of a lit face");
    AccentTheme.Apply(window.AccentColor,window.Accent2Color);}
   AccentTheme.Apply("#FFE040","#FFB000");Check(AccentTheme.LitText==Color.FromRgb(0x10,0x11,0x16),"light accents switch the lit label to dark");
   AccentTheme.Apply("#6000FF","#FFE040");Check(AccentTheme.LitText==Color.FromRgb(0x10,0x11,0x16),"a light Color 2 alone also switches the lit label to dark");
   AccentTheme.Apply("#101010","#CC00FF");Check(AccentTheme.AccentLifted.R>0x10,"very dark Color 1 is lifted");
   AccentTheme.Apply(window.AccentColor,window.Accent2Color);Check(AccentTheme.LitStart==Color.FromRgb(0x70,0x1A,0xFF),"theme restored to the default palette");}
  Render(dashboard,"settings-color-preview.png");
  Click(Buttons(dashboard).First(b=>Equals(b.Content,"Done")));Check(pickerPanel.Visibility==Visibility.Collapsed&&!picker.IsDragging,"Done closes color picker");
  Click((Button)dashboard.FindName("HeadsetToggle"));
  var headset=window.Devices.Single(d=>d.Setting.IsHeadset);
  Check(window.AllowHeadsetSmoothing&&headset.Enabled&&window.Categories.Single(c=>c.Setting.IsHeadset).CanEdit,"headset toggle reveals and enables previously disabled headset");
  var headsetRow=window.Categories.Single(c=>c.Setting.IsHeadset);Check(!headsetRow.CanExpand&&headsetRow.Children.Count==0&&!headsetRow.IsCategory,"single headset is a direct device without dropdown");
  Check(!Buttons(dashboard).Any(b=>ReferenceEquals(b.DataContext,headsetRow)&&System.Windows.Automation.AutomationProperties.GetName(b)=="Expand or collapse category"&&b.Visibility==Visibility.Visible),"single headset has no visible expand button");
  headset.PositionText="20";Check(window.EffectiveSettings().Single(d=>d.IsHeadset).Enabled,"headset smoothing can activate above zero");
  headset.PositionText="0";Check(!window.EffectiveSettings().Single(d=>d.IsHeadset).Enabled,"enabled headset still passes through at zero");
  Click((Button)dashboard.FindName("HeadsetToggle"));Check(!window.AllowHeadsetSmoothing&&!window.Devices.Any(d=>d.Setting.IsHeadset)&&!window.EffectiveSettings().Single(d=>d.IsHeadset).Enabled,"headset toggle off hides and bypasses headset");
  Click((Button)dashboard.FindName("HandToggle"));Check(window.Categories.Single(c=>c.Setting.IsHand).DisplayName=="Hands (Combined)"&&window.Categories.Single(c=>c.Setting.IsHand).Children.Count==2,"multi-device hands category marked Combined");Render(dashboard,"combined-hands-preview.png");Click((Button)dashboard.FindName("HandToggle"));
  Click(Buttons(dashboard).First(b=>Equals(b.Content,"Devices")));
  {var sidebarHost=(FrameworkElement)dashboard.FindName("SidebarHost");var contentCard=(FrameworkElement)dashboard.FindName("ContentCard");double cardX=contentCard.TranslatePoint(new Point(),dashboard).X;Check(sidebarHost.Visibility==Visibility.Visible&&Math.Abs(cardX-430)<=1&&Math.Abs(contentCard.ActualWidth-646)<=1,"devices page restores the sidebar and the narrow card (sidebar "+sidebarHost.Visibility+", card x "+cardX+", card width "+contentCard.ActualWidth+")");}
  var devicePanel=(Border)dashboard.FindName("DevicesPanel");var navigation=(FrameworkElement)dashboard.FindName("MainNavigation");Check(!devicePanel.IsAncestorOf(navigation)&&navigation.TranslatePoint(new Point(),dashboard).Y>=devicePanel.TranslatePoint(new Point(0,devicePanel.ActualHeight),dashboard).Y,"navigation sits below and outside devices panel");var footerStatus=(FrameworkElement)dashboard.FindName("FooterStatus");Check(ReferenceEquals(VisualTreeHelper.GetParent(navigation),VisualTreeHelper.GetParent(VisualTreeHelper.GetParent(footerStatus)))&&footerStatus.TranslatePoint(new Point(),dashboard).X>=navigation.TranslatePoint(new Point(navigation.ActualWidth,0),dashboard).X,"navigation and right-aligned status share bottom footer row");
  Button Sidebar(DeviceRow target)=>Buttons(dashboard).First(b=>ReferenceEquals(b.DataContext,target)&&Equals(b.Content,target.DisplayName));
  var trackers=window.Categories.First(c=>c.DisplayName=="Trackers (Combined)");Click(Sidebar(trackers));Check(window.SelectedRow==trackers,"VR category selection controls group");
  var calibration=trackers.Children.Single(d=>d.Serial.Contains("CALIBRATION"));var before=calibration.Setting.Copy();Click((Button)dashboard.FindName("PositionPlusButton"));Check(calibration.Setting.PositionMs==before.PositionMs&&!calibration.Enabled,"VR category edit excludes disabled calibration device");
  Check(((Button)dashboard.FindName("DeviceDisableButton")).Visibility==Visibility.Collapsed,"disable button hidden for combined category");
  var left=window.Categories.First().Children.First();left.PositionText="0";Check(left.Enabled&&!window.EffectiveSettings().First(d=>d.Serial==left.Serial).Enabled,"zero values do not activate driver smoothing");left.PositionText="25";Check(window.EffectiveSettings().First(d=>d.Serial==left.Serial).Enabled,"positive values activate included device");Click(Sidebar(left));Check(window.SelectedRow==left,"VR child selection edits individual");bool oldEnabled=left.Enabled;Click((Button)dashboard.FindName("DeviceDisableButton"));Check(left.Enabled!=oldEnabled,"individual controls disable device");Check(!window.EffectiveSettings().First(d=>d.Serial==left.Serial).Enabled,"disabled device remains inactive at positive values");
  Layout(dashboard);Check(((Grid)VisualTreeHelper.GetParent(Sidebar(left))).Opacity==0.45,"disabled sidebar entry grayed out");Render(dashboard,"individual-preview.png");CheckTypeScale(dashboard,"Devices page");
  foreach(var b in Buttons(dashboard).Where(b=>b.Content is "+" or "−"&&b.Visibility==Visibility.Visible&&b.ActualWidth>0&&!Equals(b.Name,"SensitivityUp")&&!Equals(b.Name,"SensitivityDown")))Check(Math.Abs(b.ActualWidth-b.ActualHeight)<.01&&b.ActualWidth>=60&&Math.Abs(DashboardView.GetButtonRadius(b).TopLeft-b.ActualWidth/2)<.01,"device +/- button is round");
  Check(Buttons(dashboard).Count(b=>b.Content is "+" or "−"&&b.ActualWidth>0)>=2,"stepper buttons found");
  var hoverButton=(Button)dashboard.FindName("PositionPlusButton");var hoverFace=(Border)hoverButton.Template.FindName("HoverFace",hoverButton);
  Check(hoverButton.Template.Triggers.OfType<Trigger>().Any(t=>t.Property==UIElement.IsMouseOverProperty),"desktop mouse hover trigger present");
  var hoverPoint=hoverButton.TranslatePoint(new Point(hoverButton.ActualWidth/2,hoverButton.ActualHeight/2),dashboard);dashboard.Pointer((float)hoverPoint.X,(float)hoverPoint.Y,300);Layout(dashboard);Check(hoverFace.Opacity==1,"controller hover highlights button");dashboard.CancelPointer();Layout(dashboard);Check(hoverFace.Opacity==0,"hover clears when pointer leaves");
  var selection=window.SelectedRow;window.IdentifyMotion(trackers.Children[0].Serial);window.AdvanceHighlights(DateTime.UtcNow.AddMilliseconds(60));Check(window.SelectedRow==selection&&trackers.Children[0].HighlightAmount==1,"shake highlights without changing selection");
  Render(dashboard,"shake-outline-preview.png");
  window.AdvanceHighlights(DateTime.UtcNow.AddMilliseconds(170));window.AdvanceHighlights(DateTime.UtcNow.AddMilliseconds(300));Check(trackers.Children[0].HighlightAmount==0&&!trackers.Children[0].IsHighlighted,"shake outline clears quickly after motion stops");
  Click((Button)dashboard.FindName("SplitChannelsButton"));Check(window.SelectedRow!.SeparateChannels&&window.Devices.First(d=>d.Serial==left.Serial).SeparateChannels,"channel mode shared across desktop and VR");
  Check(window.HasUnsavedChanges&&window.ProfileLabel.EndsWith(" *"),"manual profile edits show unsaved indicator");Click((Button)dashboard.FindName("SaveProfileButton"));Check(!window.HasUnsavedChanges,"header Save commits current profile");
  var childMode=left.Setting.SplitChannels;window.DuplicateProfileForVr();Check(window.Devices.First(d=>d.Serial==left.Serial).Setting.SplitChannels==childMode,"profile copy retains per-device mode");
  window.SelectedProfile="Preview";trackers=window.Categories.First(c=>c.DisplayName=="Trackers (Combined)");window.SelectedRow=trackers;window.AdvanceHighlights(DateTime.UtcNow.AddSeconds(5));
  var desktopImage=Render(window.DesktopView!,"desktop-preview.png");var vrImage=Render(dashboard,"dashboard-preview.png");Check(desktopImage.SequenceEqual(vrImage),"desktop and dashboard render exactly the same pixels");
  {bool enabledBefore=window.Enabled;var globalPattern=FindVisual<LitPattern>((Button)dashboard.FindName("GlobalButton"));window.Enabled=true;Layout(dashboard);Layout(window.DesktopView!);int globalGeneration=LitPattern.Generation("Smoothing enabled");
   window.Enabled=false;Layout(dashboard);Layout(window.DesktopView!);window.Enabled=true;Layout(dashboard);Layout(window.DesktopView!);
   Check(LitPattern.Generation("Smoothing enabled")>globalGeneration&&globalPattern.CurrentKey()=="Smoothing enabled","switching the lit global button on again raises its bubble generation");
   Check(Pixels(window.DesktopView!).SequenceEqual(Pixels(dashboard)),"desktop and dashboard render exactly the same pixels after a lit control was switched off and on");
   window.Enabled=enabledBefore;Layout(dashboard);Layout(window.DesktopView!);}
  Click(Buttons(dashboard).First(b=>Equals(b.Content,"Profiles")));window.NewProfileName.Text="Fresh test";Click((Button)dashboard.FindName("NewProfileButton"));Check(window.SelectedProfile=="Fresh test"&&window.Devices.All(d=>d.Setting.PositionMs==0&&d.Setting.RotationMs==0&&d.Enabled&&!d.SeparateChannels)&&!window.HasUnsavedChanges,"New profile starts with saved zero smoothing values");Render(dashboard,"profiles-preview.png");CheckTypeScale(dashboard,"Profiles page");
  var nameInput=(TextBox)dashboard.FindName("ProfileNameInput");nameInput.ApplyTemplate();Check(((Border)nameInput.Template.FindName("ProfileNameBorder",nameInput)).CornerRadius.TopLeft==12,"profile name field has chip corners");
  int profileCount=window.ProfileNames.Count;var deleteButton=Buttons(dashboard).First(b=>Equals(b.Content,"Delete current profile"));Click(deleteButton);Check(((Grid)dashboard.FindName("DeleteConfirmation")).Visibility==Visibility.Visible&&window.ProfileNames.Count==profileCount,"delete requires confirmation");Render(dashboard,"delete-confirmation-preview.png");CheckTypeScale(dashboard,"delete confirmation open");
  bool globalBefore=window.Enabled;Click((Button)dashboard.FindName("GlobalButton"));Check(window.Enabled==globalBefore,"delete prompt blocks background clicks");Click((Button)dashboard.FindName("CancelDeleteProfileButton"));Check(window.ProfileNames.Count==profileCount&&window.ProfileNames.Contains("Fresh test"),"cancel keeps profile");
  Click(deleteButton);window.SelectedProfile="Preview";Click((Button)dashboard.FindName("ConfirmDeleteProfileButton"));Check(!window.ProfileNames.Contains("Fresh test")&&window.ProfileNames.Contains("Preview")&&window.SelectedProfile=="Preview","confirmation deletes captured profile without deleting a newly selected profile");
  window.NewProfileName.Text="Fresh test";Click((Button)dashboard.FindName("NewProfileButton"));
  {
   var renameButton=(Button)dashboard.FindName("RenameProfileButton");int namesBefore=window.ProfileNames.Count;
   window.NewProfileName.Text="";Click(renameButton);Check(window.SelectedProfile=="Fresh test","rename needs a name");
   window.NewProfileName.Text="   ";Click(renameButton);Check(window.SelectedProfile=="Fresh test","blank rename rejected");
   window.NewProfileName.Text=" preview ";Click(renameButton);Check(window.SelectedProfile=="Fresh test"&&window.ProfileNames.Contains("Preview"),"rename rejects another profile's name ignoring case");
   window.NewProfileName.Text=new string('x',81);Click(renameButton);Check(window.SelectedProfile=="Fresh test","rename rejects names over 80 characters");
   window.NewProfileName.Text="Fresh test";Click(renameButton);Check(window.SelectedProfile=="Fresh test","rename to the identical name is a no-op");
   window.NewProfileName.Text=new string('y',80);Click(renameButton);Check(window.SelectedProfile==new string('y',80),"rename accepts 80 characters");window.NewProfileName.Text="Fresh test";Click(renameButton);
   window.Devices.First().PositionText="12";Check(window.HasUnsavedChanges,"edit before rename is unsaved");
   window.NewProfileName.Text="  Renamed profile ";Click(renameButton);
   Check(window.SelectedProfile=="Renamed profile"&&window.ProfileNames.Contains("Renamed profile")&&!window.ProfileNames.Contains("Fresh test")&&window.ProfileNames.Count==namesBefore&&window.NewProfileName.Text.Length==0,"rename trims, updates list and active profile");
   Check(window.HasUnsavedChanges&&window.Devices.First().Setting.PositionMs==12&&window.ProfileLabel=="Renamed profile *","rename keeps devices and unsaved draft state");
   window.Devices.First().PositionText="0";Check(!window.HasUnsavedChanges,"rename keeps the saved baseline");
   window.NewProfileName.Text="RENAMED PROFILE";Click(renameButton);Check(window.SelectedProfile=="RENAMED PROFILE"&&window.ProfileNames.Count==namesBefore,"rename may change only the letter case");
   window.NewProfileName.Text="Fresh test";Click(renameButton);Check(window.SelectedProfile=="Fresh test"&&!window.HasUnsavedChanges&&window.ProfileNames.Contains("Fresh test"),"rename back works");
   var renamePrefs=new Preferences{ActiveProfile="A",Profiles=new(){new Profile{Name="A",Devices=new(){new(){Serial="S",PositionMs=1,RotationMs=1}}},new Profile{Name="B"}}};var renameStore=new ProfileWorkspace(renamePrefs);renamePrefs.Profiles[0].Devices[0].PositionMs=9;
   Check(renameStore.Rename(renamePrefs,renamePrefs.Profiles[0],"b")!=null&&renameStore.Rename(renamePrefs,renamePrefs.Profiles[0],"")!=null&&renamePrefs.Profiles[0].Name=="A","rename validation leaves the profile untouched");
   Check(renameStore.Rename(renamePrefs,renamePrefs.Profiles[0]," C ")==null&&renamePrefs.ActiveProfile=="C"&&renameStore.IsDirty(renamePrefs.Profiles[0]),"workspace rename follows the active profile and keeps the draft dirty");
   var renamedSnapshot=renameStore.Snapshot(renamePrefs,false);Storage.Save(renamedSnapshot);var renamedDisk=Storage.Load();Check(renamedDisk.ActiveProfile=="C"&&renamedDisk.Profiles[0].Name=="C"&&renamedDisk.Profiles[0].Devices[0].PositionMs==1&&renamedDisk.Profiles.Count==2,"renamed profile persists with its saved values");
   Storage.Save(new Preferences());
  }

  window.SelectedProfile="Preview";Click(Buttons(dashboard).First(b=>Equals(b.Content,"Settings")));Check(!window.AutoSaveProfiles,"autosave initially off in UI");Click((Button)dashboard.FindName("AutoSaveProfilesToggle"));Check(window.AutoSaveProfiles,"autosave toggle enables");window.Devices.First().PositionText="15";window.FlushSettings();Check(!window.HasUnsavedChanges,"autosave commits live edits");Click((Button)dashboard.FindName("AutoSaveProfilesToggle"));Check(!window.AutoSaveProfiles,"autosave toggle disables");window.Devices.First().PositionText="30";window.AdjustmentStep=10;window.FlushSettings();Check(window.HasUnsavedChanges,"preference writes and shutdown flushes do not commit manual profile edits");window.SelectedProfile="Fresh test";window.SelectedProfile="Preview";Check(window.Devices.First().Setting.PositionMs==30&&window.HasUnsavedChanges,"switching retains in-memory drafts without saving them");Click(Buttons(dashboard).First(b=>Equals(b.Content,"Devices")));
  trackers=window.Categories.First(c=>c.DisplayName=="Trackers (Combined)");trackers.IsExpanded=false;Check(!trackers.IsExpanded,"category dropdown collapses");trackers.IsExpanded=true;
  Check(!Buttons(dashboard).Any(b=>Equals(b.Content,"On")||Equals(b.Content,"Off")),"sidebar switches removed");
  Check(!Buttons(dashboard).Any(b=>Equals(b.Content,"Disable smoothing")),"redundant bottom button removed");
  // Measure changed-frame WPF rasterization, copy, and synchronized GPU upload together.
  var frame=new RenderTargetBitmap(DashboardView.TextureWidth,DashboardView.TextureHeight,96,96,PixelFormats.Pbgra32);var framePixels=new byte[DashboardView.TextureWidth*DashboardView.TextureHeight*4];var framePin=System.Runtime.InteropServices.GCHandle.Alloc(framePixels,System.Runtime.InteropServices.GCHandleType.Pinned);var timings=new List<double>();
  try{using var frameGpu=new DashboardTexture(-1,DashboardView.TextureWidth,DashboardView.TextureHeight);for(int i=0;i<100;i++){var watch=System.Diagnostics.Stopwatch.StartNew();dashboard.Pointer(450+i*3,360+(i%20),300);Layout(dashboard);frame.Clear();frame.Render(dashboard);frame.CopyPixels(framePixels,DashboardView.TextureWidth*4,0);frameGpu.Upload(framePin.AddrOfPinnedObject(),DashboardView.TextureWidth*4);watch.Stop();if(i>=10)timings.Add(watch.Elapsed.TotalMilliseconds);}}finally{framePin.Free();dashboard.CancelPointer();}
  timings.Sort();File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"dashboard-performance.txt"),$"Changed-frame render/copy/GPU-upload benchmark (90 frames, 10 warmup): median {timings[timings.Count/2]:F2} ms; p95 {timings[(int)(timings.Count*.95)]:F2} ms. Dashboard polling is 8 ms while visible; unchanged frames are not submitted. This benchmark does not measure the headset compositor frame rate.\n");
  dashboard.Dispose();window.PrepareShutdown();
  PortableChecks();
  File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"self-test-results.txt"),"PASS: adaptive smoothing switch, saved mode, manual profile Save, preference-save isolation, autosave default-off/toggle/persistence, zero-valued New profile, single-headset direct selection, external navigation, category navigation, individual selection, excluded-device protection, mixed per-device channel modes, JSON/profile persistence, data dir override, legacy migration, auto-install decision, masked startup settings, 50 ms outline attack / 120 ms release, short shake expiry, button hover, button-opened color picker, no automatic shake selection, controller hit testing, shared desktop/VR pixels, named pipe, persistent GPU textures, clean shutdown, headset enable after legacy reset, accent validation/persistence, HSV mapping, VR color selection, decimal typing, held-in-hand tracker role, discovery keeps profile saved, serial validation, remembered driver folder, log repeat suppression and size cap, unreadable settings protected.\n");
 }
 static void PortableChecks(){
  string env=Environment.GetEnvironmentVariable(Storage.DataDirVariable)??"";
  Check(env.Length>0&&string.Equals(Storage.DirectoryPath,Storage.ResolveDirectory(env,AppContext.BaseDirectory),StringComparison.OrdinalIgnoreCase),"data dir override is used");
  Check(Storage.ResolveDirectory(null,AppContext.BaseDirectory)==Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar),"data dir defaults to the exe folder");
  Check(CrashDiagnostics.Folder==Path.Combine(Storage.DataDirOverridden?Storage.DirectoryPath:AppContext.BaseDirectory,"logs"),"logs live under the data dir override or the app folder");
  Check(string.Equals(Path.GetFullPath(Storage.LauncherFolder),Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"..")).TrimEnd(Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase),"default config folder is the parent of the app folder");
  string root=Path.Combine(Path.GetTempPath(),"SmoothTracking-migrate-"+Guid.NewGuid());
  try{
   string legacy=Path.Combine(root,"legacy"),target=Path.Combine(root,"target");Directory.CreateDirectory(legacy);Directory.CreateDirectory(Path.Combine(legacy,"logs"));
   File.WriteAllText(Path.Combine(legacy,"settings.json"),"{\"a\":1}");File.WriteAllBytes(Path.Combine(legacy,"driver.bin"),new byte[]{1,2,3});File.WriteAllText(Path.Combine(legacy,"logs","x.log"),"x");
   Check(Storage.Migrate(legacy,target),"migration runs when the target has no settings.json");
   Check(File.ReadAllText(Path.Combine(target,"settings.json"))=="{\"a\":1}"&&File.ReadAllBytes(Path.Combine(target,"driver.bin")).Length==3,"migration copies settings.json and driver.bin");
   Check(!Directory.Exists(Path.Combine(target,"logs"))&&File.Exists(Path.Combine(legacy,"settings.json")),"migration skips logs and keeps originals");
   File.WriteAllText(Path.Combine(target,"settings.json"),"kept");
   Check(!Storage.Migrate(legacy,target)&&File.ReadAllText(Path.Combine(target,"settings.json"))=="kept","migration never overwrites existing settings");
   Check(!Storage.Migrate(Path.Combine(root,"missing"),Path.Combine(root,"other")),"migration is a no-op without legacy settings");
   Check(Storage.IsWritable(target),"writable folder detected");
  }finally{try{Directory.Delete(root,true);}catch{}}
  Check(!Integration.ShouldAutoInstall(true,true,true,false),"declined skips auto-install on first start");
  Check(!Integration.ShouldAutoInstall(true,false,true,false),"declined skips auto-repair");
  Check(Integration.ShouldAutoInstall(false,true,false,false),"first start installs");
  Check(Integration.ShouldAutoInstall(false,false,true,false),"installed with wrong paths repairs");
  Check(!Integration.ShouldAutoInstall(false,false,true,true),"installed with right paths does nothing");
  Check(!Integration.ShouldAutoInstall(false,false,false,false),"existing uninstalled settings do not auto-install");
  Check(Integration.ShouldAutoInstall(false,true,false,true),"pending first install is retried after a failed first start");
  Check(!Integration.ShouldAutoInstall(true,true,false,false),"uninstall (declined) beats a pending first install");
  Check(!Integration.ShouldAutoInstall(true,false,false,false)&&!Integration.ShouldAutoInstall(true,false,true,true),"declined never auto-installs after relaunch");
  {
   // Declined and pending flags survive a save/load cycle, so an uninstall is remembered after relaunch.
   Storage.Save(new Preferences{IntegrationDeclined=true,IntegrationInstalled=false,IntegrationSetupPending=false});var afterUninstall=Storage.Load();
   Check(afterUninstall.IntegrationDeclined&&!afterUninstall.IntegrationInstalled&&!afterUninstall.IntegrationSetupPending&&!Integration.ShouldAutoInstall(afterUninstall.IntegrationDeclined,afterUninstall.IntegrationSetupPending,afterUninstall.IntegrationInstalled,false),"uninstall persists and blocks relaunch install");
   Storage.Save(new Preferences{IntegrationSetupPending=true});var afterFailedFirst=Storage.Load();
   Check(afterFailedFirst.IntegrationSetupPending&&Integration.ShouldAutoInstall(afterFailedFirst.IntegrationDeclined,afterFailedFirst.IntegrationSetupPending,afterFailedFirst.IntegrationInstalled,false),"failed first install stays pending and retries");
   {
    // Decide(loadWarning,firstStart,declined,pending,installed,registrationCurrent) -> (SetPending,Install)
    var d=Integration.Decide(false,true,false,false,false,false);Check(d.SetPending&&d.Install,"decide: first start installs and marks setup pending");
    d=Integration.Decide(false,false,false,true,false,false);Check(!d.SetPending&&d.Install,"decide: pending setup retries after a failed first install");
    d=Integration.Decide(false,false,true,false,false,false);Check(!d.SetPending&&!d.Install,"decide: relaunch after uninstall does not install");
    d=Integration.Decide(false,true,true,false,false,false);Check(!d.SetPending&&!d.Install,"decide: uninstall beats a first start (settings.json reset keeps declined)");
    d=Integration.Decide(false,false,true,true,false,false);Check(!d.Install,"decide: declined beats pending");
    d=Integration.Decide(true,true,false,false,false,false);Check(!d.SetPending&&!d.Install,"decide: corrupt settings never install on a guess");
    d=Integration.Decide(true,false,false,false,true,false);Check(d.Install,"decide: corrupt settings still repair an existing registration");
    d=Integration.Decide(false,false,false,false,true,true);Check(!d.Install&&!d.SetPending,"decide: current registration does nothing");
   }
   Storage.Save(new Preferences());
  }
  string drv=Path.Combine(root,"app","driver");
  var plan=Integration.PlanDriver(new[]{drv.ToUpperInvariant()+"\\",@"C:\old\driver"},drv,_=>true);
  Check(!plan.Add&&plan.RemoveStale.Count==0,"already registered folder compares case-insensitively");
  plan=Integration.PlanDriver(new[]{@"C:\old\driver",@"C:\other\driver"},drv,p=>p.Contains("old"));
  Check(plan.Add&&plan.RemoveStale.SequenceEqual(new[]{@"C:\old\driver"}),"stale copies are removed and this folder added");
  {
   // A driver folder this app registered before it was moved is ours although it is gone; an unrelated missing ...\app\driver is not.
   string gone=Path.Combine(Path.GetTempPath(),"SmoothTracking-gone-"+Guid.NewGuid(),"app","driver"),other=Path.Combine(Path.GetTempPath(),"SmoothTracking-other-"+Guid.NewGuid(),"app","driver");
   Check(!Directory.Exists(gone)&&Integration.IsOurDriverFolder(gone.ToUpperInvariant()+"\\",gone)&&!Integration.IsOurDriverFolder(gone)&&!Integration.IsOurDriverFolder(other,gone),"remembered driver folder is ours even when gone");
   var moved=Integration.PlanDriver(new[]{gone,other},drv,p=>Integration.IsOurDriverFolder(p,gone));
   Check(moved.Add&&moved.RemoveStale.SequenceEqual(new[]{gone}),"moved folder: only the remembered entry is removed");
   // A remembered folder that still exists is judged by its manifest: another product's driver is never ours.
   string foreign=Path.Combine(Path.GetTempPath(),"SmoothTracking-foreign-"+Guid.NewGuid());Directory.CreateDirectory(foreign);
   try{File.WriteAllText(Path.Combine(foreign,"driver.vrdrivermanifest"),"{\"name\":\"someone_else\"}");Check(!Integration.IsOurDriverFolder(foreign,foreign),"existing remembered folder with a foreign manifest is not ours");}finally{Directory.Delete(foreign,true);}
  }
  {
   var t0=new DateTime(2030,1,1,0,0,0,DateTimeKind.Utc);Storage.ResetLogState();
   Check(Storage.ShouldLog("a",t0,out _)&&!Storage.ShouldLog("a",t0.AddSeconds(5),out _)&&Storage.ShouldLog("a",t0.AddMinutes(11),out int repeated)&&repeated==1&&Storage.ShouldLog("b",t0.AddMinutes(11),out _),"log repeat suppression");
   if(Storage.DataDirOverridden){
    Storage.ResetLogState();string logPath=Path.Combine(CrashDiagnostics.Folder,"app.log");Directory.CreateDirectory(CrashDiagnostics.Folder);
    File.WriteAllBytes(logPath,new byte[1024*1024+1]);File.Delete(logPath+".previous");
    Storage.Log(new Exception("self-test log cap "+Guid.NewGuid()));
    Check(File.Exists(logPath+".previous")&&new FileInfo(logPath+".previous").Length>1024*1024&&new FileInfo(logPath).Length<10000,"log size cap");
    File.Delete(logPath+".previous");Storage.ResetLogState();
   }
  }
  {
   // settings.json that exists but cannot be read (sync/backup tool holds it) must never be replaced by defaults.
   Storage.Save(new Preferences{StartMinimized=true});byte[] before=File.ReadAllBytes(Storage.FilePath);string? warning=Storage.LoadWarning;
   try{
    using(new FileStream(Storage.FilePath,FileMode.Open,FileAccess.Read,FileShare.None)){Storage.Load();Check(Storage.SettingsUnreadable&&Storage.LoadWarning!=null,"unreadable settings set the warning and the flag");}
    bool refused=false;try{Storage.Save(new Preferences());}catch(IOException){refused=true;}
    Check(refused&&File.ReadAllBytes(Storage.FilePath).SequenceEqual(before),"unreadable settings are never overwritten");
    Check(Storage.Load().StartMinimized&&!Storage.SettingsUnreadable,"a later successful load clears the unreadable flag");
   }finally{Storage.LoadWarning=warning;Storage.SettingsUnreadable=false;Storage.Save(new Preferences());}
  }
 }
}
