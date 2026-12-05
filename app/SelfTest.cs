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
 static void Layout(FrameworkElement view){view.Measure(new Size(DashboardView.TextureWidth,DashboardView.TextureHeight));view.Arrange(new Rect(0,0,DashboardView.TextureWidth,DashboardView.TextureHeight));view.UpdateLayout();}
 static byte[] Render(FrameworkElement view,string filename){Layout(view);var image=new RenderTargetBitmap(DashboardView.TextureWidth,DashboardView.TextureHeight,96,96,PixelFormats.Pbgra32);image.Render(view);var pixels=new byte[DashboardView.TextureWidth*DashboardView.TextureHeight*4];image.CopyPixels(pixels,DashboardView.TextureWidth*4,0);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));using(var output=File.Create(Path.Combine(AppContext.BaseDirectory,filename)))png.Save(output);return pixels;}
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
  var saved=new Preferences{ActiveProfile="Modes",Profiles=new(){new Profile{Name="Modes",Devices=devices}}};saved.AccentColor="#4776E6";Storage.Save(saved);var loaded=Storage.Load();Check(loaded.AccentColor=="#4776E6","custom accent persists in preferences");Check(loaded.Profiles[0].Devices[0].SplitChannels==false&&loaded.Profiles[0].Devices[1].SplitChannels==true&&!loaded.Profiles[0].Devices[2].Enabled,"per-device modes and exclusions persist");
  var copied=loaded.Profiles[0].Copy("Copy");copied.Devices[0].PositionMs=9;Check(loaded.Profiles[0].Devices[0].PositionMs==0,"profiles copy independently");
  saved.Profiles[0].Devices.Add(new(){Serial="HMD",Name="Headset",Kind=1,Enabled=true});saved.Profiles[0].Devices.Add(new(){Serial="HAND",Name="Hand Left",Kind=2,HandTracked=true,Enabled=true});Storage.Save(saved);
  saved.AdaptiveSmoothing=false;Storage.Save(saved);Check(!Storage.Load().AdaptiveSmoothing,"fixed smoothing preference persists");
  using(var r=new BinaryReader(File.OpenRead(Path.Combine(Storage.DirectoryPath,"driver.bin")))){r.ReadUInt32();r.ReadBoolean();uint count=r.ReadUInt32();for(int i=0;i<count;i++){int len=(int)r.ReadUInt32();var serial=Encoding.UTF8.GetString(r.ReadBytes(len));r.ReadDouble();r.ReadDouble();bool on=r.ReadBoolean();if(serial is "HMD" or "HAND" or "C")Check(!on,"headset, hands and excluded tracker disabled in startup binary");}Check(!r.ReadBoolean(),"fixed smoothing persisted for driver startup");}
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
  }
  DriverClient.PipeNameOverride=null;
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
  var outline=(Border)adaptiveSwitch.Template.FindName("Outline",adaptiveSwitch);
  bool globalWasEnabled=window.Enabled;
  Check(window.AdaptiveSmoothing&&adaptiveSwitch.IsChecked==true&&outline.BorderThickness.Left==2&&outline.BorderBrush is SolidColorBrush ob&&ob.Color==AccentTheme.Color,"adaptive switch shows default state");
  Click(adaptiveSwitch);
  var desktopAdaptive=(ToggleButton)window.DesktopView!.FindName("AdaptiveSwitch");
  Check(!window.AdaptiveSmoothing&&window.Enabled==globalWasEnabled&&adaptiveSwitch.IsChecked==false&&desktopAdaptive.IsChecked==false&&outline.BorderThickness.Left==0,"VR adaptive switch enables fixed mode in both views");
  var desktopToggleProvider=(System.Windows.Automation.Provider.IToggleProvider)new System.Windows.Automation.Peers.ToggleButtonAutomationPeer(desktopAdaptive);
  desktopToggleProvider.Toggle();
  Check(window.AdaptiveSmoothing&&window.Enabled==globalWasEnabled&&adaptiveSwitch.IsChecked==true&&desktopAdaptive.IsChecked==true,"desktop switch restores adaptive mode in both views");
  Click(Buttons(dashboard).First(b=>Equals(b.Content,"Settings")));
  var startMinimized=(Button)dashboard.FindName("StartMinimizedToggle");
  var settingsPage=(FrameworkElement)dashboard.FindName("SettingsPage");
  Check(!Buttons(dashboard).Any(b=>Equals(b.Content,"Restart settings app")),"restart settings app button removed");
  {
   var page=(FrameworkElement)dashboard.FindName("SettingsPage");var leftColumn=(FrameworkElement)dashboard.FindName("SettingsLeftColumn");var rightColumn=(FrameworkElement)dashboard.FindName("SettingsRightColumn");
   var origin=page.TranslatePoint(new Point(),dashboard);var panel=(FrameworkElement)VisualTreeHelper.GetParent(page);
   Check(Math.Abs(page.ActualWidth-panel.ActualWidth)<1&&Math.Abs(page.ActualHeight-panel.ActualHeight)<1,"settings use the whole settings page area (page "+page.ActualWidth+" x "+page.ActualHeight+", panel "+panel.ActualWidth+" x "+panel.ActualHeight+", content "+((FrameworkElement)((Viewbox)page).Child).ActualHeight+")");
   Check(Math.Abs(rightColumn.TranslatePoint(new Point(rightColumn.ActualWidth,0),dashboard).X-(origin.X+page.ActualWidth))<1,"settings columns reach the right edge");
   var lastButton=Buttons(dashboard).Single(b=>Equals(b.Content,"Open crash logs"));Check(Math.Abs(lastButton.TranslatePoint(new Point(0,lastButton.ActualHeight),dashboard).Y-(origin.Y+page.ActualHeight))<1.5,"settings reach the bottom edge");
   foreach(var name in new[]{"SensitivityDown","SensitivityUp"}){var b=(Button)dashboard.FindName(name);Check(Math.Abs(b.ActualWidth-b.ActualHeight)<.01&&DashboardView.GetButtonRadius(b).TopLeft==9,"settings +/- button is square with a small radius: "+name);}
  }
  var lastSettingsButton=Buttons(dashboard).Single(b=>Equals(b.Content,"Open crash logs"));
  Check(lastSettingsButton.TranslatePoint(new Point(0,lastSettingsButton.ActualHeight),dashboard).Y
        <=settingsPage.TranslatePoint(new Point(0,settingsPage.ActualHeight),dashboard).Y+.01,"settings tools fit in the VR panel");
  Click((Button)dashboard.FindName("SensitivityUp"));
  Check(window.AdaptiveSensitivity==110,"VR sensitivity control increases by ten percentage points");
  var green=Color.FromRgb(0x4D,0xFF,0x4D);
  T FindVisual<T>(DependencyObject parent) where T:DependencyObject {
   for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){
    var child=VisualTreeHelper.GetChild(parent,i);
    if(child is T match)return match;
    var nested=FindVisual<T>(child);
    if(nested!=null)return nested;
   }
   return null!;
  }
  System.Windows.Documents.Run StateRun(Button button)=>(System.Windows.Documents.Run)FindVisual<TextBlock>(button).Inlines.LastInline;
  Check(StateRun(startMinimized).Text=="Off"&&((SolidColorBrush)StateRun(startMinimized).Foreground).Color!=green,"off setting uses neutral text");
  Click(startMinimized);
  Check(window.StartMinimized&&StateRun(startMinimized).Text=="On"&&((SolidColorBrush)StateRun(startMinimized).Foreground).Color==green&&!window.IsVisible,"on setting uses green and applies on next launch");
  Check(((SolidColorBrush)FindVisual<TextBlock>(startMinimized).Inlines.FirstInline.Foreground).Color!=green,"setting name uses neutral text");
  var steamVrStatus=(TextBlock)dashboard.FindName("SteamVrConnectionStatus");
  foreach(var connectedText in new[]{"SteamVR connected","SteamVR connected · restart needed"}){
   window.ConnectionLabel.Text=connectedText;
   Check(steamVrStatus.Text==connectedText&&((SolidColorBrush)steamVrStatus.Foreground).Color==green,"connected SteamVR status uses green");
  }
  window.ConnectionLabel.Text="SteamVR offline";
  Check(((SolidColorBrush)steamVrStatus.Foreground).Color!=green,"offline SteamVR status uses neutral text");
  window.ShowAtStartup(background:true);
  Check(!window.IsVisible,"SteamVR autostart stays in the tray");
  window.ShowAtStartup(background:false);
  Check(window.IsVisible&&window.WindowState==WindowState.Minimized,"desktop startup minimizes to the taskbar");
  window.Hide();
  var picker=(AccentColorPicker)dashboard.FindName("AccentPicker");
  var pickerPanel=(Border)dashboard.FindName("AccentPickerPanel");Check(pickerPanel.Visibility==Visibility.Collapsed,"color picker hidden by default");
  Render(dashboard,"settings-compact-preview.png");
  Click((Button)dashboard.FindName("AccentPickerButton"));Check(pickerPanel.Visibility==Visibility.Visible,"button opens color picker");Layout(dashboard);
  {var page=(Viewbox)dashboard.FindName("SettingsPage");var content=(FrameworkElement)page.Child;var pageOrigin=page.TranslatePoint(new Point(),dashboard);var pickerOrigin=pickerPanel.TranslatePoint(new Point(),dashboard);
   Check(content.ActualHeight<=page.ActualHeight+1&&content.ActualWidth<=page.ActualWidth+1,"open color picker does not shrink the settings page (content "+content.ActualWidth+" x "+content.ActualHeight+", page "+page.ActualWidth+" x "+page.ActualHeight+")");
   Check(Math.Abs(pickerOrigin.X+pickerPanel.ActualWidth-(pageOrigin.X+page.ActualWidth))<1.5&&pickerOrigin.Y+pickerPanel.ActualHeight<=pageOrigin.Y+page.ActualHeight+1,"color picker fills the settings page width and stays inside it");}
  Click(Buttons(dashboard).First(b=>Equals(b.Tag,"#00BFA5")));Check(window.AccentColor=="#00BFA5"&&((SolidColorBrush)System.Windows.Application.Current.Resources["Accent"]).Color==Color.FromRgb(0,191,165),"VR color preset updates shared theme");
  var hueArea=(FrameworkElement)picker.FindName("HueArea");hueArea.BringIntoView();Layout(dashboard);var huePoint=hueArea.TranslatePoint(new Point(hueArea.ActualWidth/3,hueArea.ActualHeight/2),dashboard);
  dashboard.Pointer((float)huePoint.X,(float)huePoint.Y,301);dashboard.Pointer((float)huePoint.X,(float)huePoint.Y,302);dashboard.CancelPointer();Check(window.AccentColor!="#00BFA5"&&AccentTheme.TryNormalize(window.AccentColor,out _),"VR hue picker pointer input");
  Click(Buttons(dashboard).First(b=>Equals(b.Content,"Default")));Check(window.AccentColor==AccentTheme.Default,"default accent reset");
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
  var devicePanel=(Border)dashboard.FindName("DevicesPanel");var navigation=(FrameworkElement)dashboard.FindName("MainNavigation");Check(!devicePanel.IsAncestorOf(navigation)&&navigation.TranslatePoint(new Point(),dashboard).Y>=devicePanel.TranslatePoint(new Point(0,devicePanel.ActualHeight),dashboard).Y,"navigation sits below and outside devices panel");var footerStatus=(FrameworkElement)dashboard.FindName("FooterStatus");Check(ReferenceEquals(VisualTreeHelper.GetParent(navigation),VisualTreeHelper.GetParent(VisualTreeHelper.GetParent(footerStatus)))&&footerStatus.TranslatePoint(new Point(),dashboard).X>=navigation.TranslatePoint(new Point(navigation.ActualWidth,0),dashboard).X,"navigation and right-aligned status share bottom footer row");
  Button Sidebar(DeviceRow target)=>Buttons(dashboard).First(b=>ReferenceEquals(b.DataContext,target)&&Equals(b.Content,target.DisplayName));
  var trackers=window.Categories.First(c=>c.DisplayName=="Trackers (Combined)");Click(Sidebar(trackers));Check(window.SelectedRow==trackers,"VR category selection controls group");
  var calibration=trackers.Children.Single(d=>d.Serial.Contains("CALIBRATION"));var before=calibration.Setting.Copy();Click((Button)dashboard.FindName("PositionPlusButton"));Check(calibration.Setting.PositionMs==before.PositionMs&&!calibration.Enabled,"VR category edit excludes disabled calibration device");
  Check(((Button)dashboard.FindName("DeviceDisableButton")).Visibility==Visibility.Collapsed,"disable button hidden for combined category");
  var left=window.Categories.First().Children.First();left.PositionText="0";Check(left.Enabled&&!window.EffectiveSettings().First(d=>d.Serial==left.Serial).Enabled,"zero values do not activate driver smoothing");left.PositionText="25";Check(window.EffectiveSettings().First(d=>d.Serial==left.Serial).Enabled,"positive values activate included device");Click(Sidebar(left));Check(window.SelectedRow==left,"VR child selection edits individual");bool oldEnabled=left.Enabled;Click((Button)dashboard.FindName("DeviceDisableButton"));Check(left.Enabled!=oldEnabled,"individual controls disable device");Check(!window.EffectiveSettings().First(d=>d.Serial==left.Serial).Enabled,"disabled device remains inactive at positive values");
  Layout(dashboard);Check(((Grid)VisualTreeHelper.GetParent(Sidebar(left))).Opacity==0.45,"disabled sidebar entry grayed out");Render(dashboard,"individual-preview.png");
  foreach(var b in Buttons(dashboard).Where(b=>b.Content is "+" or "−"&&b.Visibility==Visibility.Visible&&b.ActualWidth>0&&!Equals(b.Name,"SensitivityUp")&&!Equals(b.Name,"SensitivityDown")))Check(Math.Abs(b.ActualWidth-b.ActualHeight)<.01&&b.ActualWidth>=60&&DashboardView.GetButtonRadius(b).TopLeft==9,"device +/- button is square with a small radius");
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
  Click(Buttons(dashboard).First(b=>Equals(b.Content,"Profiles")));window.NewProfileName.Text="Fresh test";Click((Button)dashboard.FindName("NewProfileButton"));Check(window.SelectedProfile=="Fresh test"&&window.Devices.All(d=>d.Setting.PositionMs==0&&d.Setting.RotationMs==0&&d.Enabled&&!d.SeparateChannels)&&!window.HasUnsavedChanges,"New profile starts with saved zero smoothing values");Render(dashboard,"profiles-preview.png");
  var nameInput=(TextBox)dashboard.FindName("ProfileNameInput");nameInput.ApplyTemplate();Check(((Border)nameInput.Template.FindName("ProfileNameBorder",nameInput)).CornerRadius.TopLeft==6,"profile name field has slightly rounded corners");
  int profileCount=window.ProfileNames.Count;var deleteButton=Buttons(dashboard).First(b=>Equals(b.Content,"Delete current profile"));Click(deleteButton);Check(((Grid)dashboard.FindName("DeleteConfirmation")).Visibility==Visibility.Visible&&window.ProfileNames.Count==profileCount,"delete requires confirmation");Render(dashboard,"delete-confirmation-preview.png");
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
  File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"self-test-results.txt"),"PASS: adaptive smoothing switch, saved mode, manual profile Save, preference-save isolation, autosave default-off/toggle/persistence, zero-valued New profile, single-headset direct selection, external navigation, category navigation, individual selection, excluded-device protection, mixed per-device channel modes, JSON/profile persistence, data dir override, legacy migration, auto-install decision, masked startup settings, 50 ms outline attack / 120 ms release, short shake expiry, button hover, button-opened color picker, no automatic shake selection, controller hit testing, shared desktop/VR pixels, named pipe, persistent GPU textures, clean shutdown, headset enable after legacy reset, accent validation/persistence, HSV mapping, VR color selection.\n");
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
 }
}
