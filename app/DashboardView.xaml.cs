using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
namespace SmoothTracking;
public partial class DashboardView:UserControl,INotifyPropertyChanged {
 public const int TextureWidth=1100,TextureHeight=760;
 public MainWindow Host {get;}
 readonly List<DeviceRow> observed=new();
 ButtonBase? hover,pressed;
 string? pendingDeleteProfile;
 public string DeleteProfileMessage=>"Delete “"+pendingDeleteProfile+"”? This cannot be undone.";
 bool disposed;
 public event Action? Invalidated;
 public event PropertyChangedEventHandler? PropertyChanged;
 public static readonly DependencyProperty PointerOverProperty=DependencyProperty.RegisterAttached("PointerOver",typeof(bool),typeof(DashboardView),new PropertyMetadata(false));
 public static readonly DependencyProperty ButtonRadiusProperty=DependencyProperty.RegisterAttached("ButtonRadius",typeof(CornerRadius),typeof(DashboardView),new PropertyMetadata(new CornerRadius(14)));
 public static readonly DependencyProperty SelectedProperty=DependencyProperty.RegisterAttached("Selected",typeof(bool),typeof(DashboardView),new PropertyMetadata(false));
 public static readonly DependencyProperty DestructiveProperty=DependencyProperty.RegisterAttached("Destructive",typeof(bool),typeof(DashboardView),new PropertyMetadata(false));
 public static readonly DependencyProperty LitProperty=DependencyProperty.RegisterAttached("Lit",typeof(bool),typeof(DashboardView),new PropertyMetadata(false));
 public static readonly DependencyProperty LitReachProperty=DependencyProperty.RegisterAttached("LitReach",typeof(double),typeof(DashboardView),new PropertyMetadata(18.0));
 public static readonly DependencyProperty LitPeakProperty=DependencyProperty.RegisterAttached("LitPeak",typeof(double),typeof(DashboardView),new PropertyMetadata(.45));
 public static readonly DependencyProperty IconProperty=DependencyProperty.RegisterAttached("Icon",typeof(Geometry),typeof(DashboardView),new PropertyMetadata(null));
 public static readonly DependencyProperty IconBrushProperty=DependencyProperty.RegisterAttached("IconBrush",typeof(Brush),typeof(DashboardView),new PropertyMetadata(null));
 public static readonly DependencyProperty HighlightProperty=DependencyProperty.RegisterAttached("Highlight",typeof(Brush),typeof(DashboardView),new PropertyMetadata(null));
 public static bool GetSelected(DependencyObject o)=>(bool)o.GetValue(SelectedProperty);
 public static void SetSelected(DependencyObject o,bool value)=>o.SetValue(SelectedProperty,value);
 public static bool GetDestructive(DependencyObject o)=>(bool)o.GetValue(DestructiveProperty);
 public static void SetDestructive(DependencyObject o,bool value)=>o.SetValue(DestructiveProperty,value);
 public static bool GetLit(DependencyObject o)=>(bool)o.GetValue(LitProperty);
 public static void SetLit(DependencyObject o,bool value)=>o.SetValue(LitProperty,value);
 public static double GetLitReach(DependencyObject o)=>(double)o.GetValue(LitReachProperty);
 public static void SetLitReach(DependencyObject o,double value)=>o.SetValue(LitReachProperty,value);
 public static double GetLitPeak(DependencyObject o)=>(double)o.GetValue(LitPeakProperty);
 public static void SetLitPeak(DependencyObject o,double value)=>o.SetValue(LitPeakProperty,value);
 public static Geometry? GetIcon(DependencyObject o)=>(Geometry?)o.GetValue(IconProperty);
 public static void SetIcon(DependencyObject o,Geometry? value)=>o.SetValue(IconProperty,value);
 public static Brush? GetIconBrush(DependencyObject o)=>(Brush?)o.GetValue(IconBrushProperty);
 public static void SetIconBrush(DependencyObject o,Brush? value)=>o.SetValue(IconBrushProperty,value);
 public static Brush? GetHighlight(DependencyObject o)=>(Brush?)o.GetValue(HighlightProperty);
 public static void SetHighlight(DependencyObject o,Brush? value)=>o.SetValue(HighlightProperty,value);
 public static CornerRadius GetButtonRadius(DependencyObject o)=>(CornerRadius)o.GetValue(ButtonRadiusProperty);
 public static void SetButtonRadius(DependencyObject o,CornerRadius value)=>o.SetValue(ButtonRadiusProperty,value);
 public static bool GetPointerOver(DependencyObject o)=>(bool)o.GetValue(PointerOverProperty);
 public static void SetPointerOver(DependencyObject o,bool value)=>o.SetValue(PointerOverProperty,value);
 public DeviceRow? SelectedDevice=>Host.SelectedRow;
 public bool HasDevice=>SelectedDevice?.CanEdit==true;
 public string ScopeHint=>SelectedDevice==null?"Connect devices in SteamVR.":SelectedDevice.IsCategory?"Changes apply to included devices. Disabled devices keep their own values.":SelectedDevice.Enabled?"Editing only this device.":"Smoothing is off for this device. Category edits exclude it.";
 public string StepLabel=>$"Button step: {Host.AdjustmentStep:G} ms · 0 disables smoothing";
 public DashboardView(MainWindow host){Host=host;InitializeComponent();DataContext=this;AccentPicker.SetColors(Host.AccentColor,Host.Accent2Color);AccentPicker.ColorChanged+=(index,color)=>{if(index==1)Host.Accent2Color=color;else Host.AccentColor=color;};Host.PropertyChanged+=HostChanged;Host.Categories.CollectionChanged+=RowsChanged;Host.Devices.CollectionChanged+=RowsChanged;ObserveRows();AccentTheme.Changed+=UpdateBackdrop;LitPattern.Bumped+=PatternBumped;UpdateBackdrop();Refresh();}
 void PatternBumped()=>Invalidated?.Invoke();
 // Backdrop glows: radial fills are costly in the software renderer, so they stay small and sit where the panels leave gaps.
 static readonly string[] ThemeKeys={"Accent","AccentHover","AccentCursor","AccentBright","AccentSoft","AccentTile","AccentDim","Accent2","LitStart","LitEnd","LitTrack","LitText","LitGlow","AccentOnWord","LitBrush","AppLogo"};
 ResourceDictionary? themeCopy;
 // The VR copy is not inside a window, so the application never tells it that a theme brush was replaced. Its own copy of the theme brushes is swapped on every change, which makes WPF look up the DynamicResources again.
 void SyncThemeResources(){var app=System.Windows.Application.Current;if(app==null)return;var next=new ResourceDictionary();foreach(var key in ThemeKeys)if(app.Resources[key] is {} value)next[key]=value;if(themeCopy==null)Resources.MergedDictionaries.Add(next);else Resources.MergedDictionaries[Resources.MergedDictionaries.IndexOf(themeCopy)]=next;themeCopy=next;}
 void UpdateBackdrop(){SyncThemeResources();SetGlow(BackdropGlowAccent,AccentTheme.AccentLifted);SetGlow(BackdropGlowAccent2,AccentTheme.Accent2);Invalidated?.Invoke();}
 static void SetGlow(System.Windows.Shapes.Shape glow,Color color){var brush=new RadialGradientBrush(Color.FromArgb(56,color.R,color.G,color.B),Color.FromArgb(0,color.R,color.G,color.B));brush.Freeze();glow.Fill=brush;}
 void HostChanged(object? sender,PropertyChangedEventArgs e)=>Refresh();
 void RowsChanged(object? sender,System.Collections.Specialized.NotifyCollectionChangedEventArgs e){ObserveRows();Refresh();}
 void ObserveRows(){foreach(var row in observed)row.PropertyChanged-=RowChanged;observed.Clear();observed.AddRange(Host.Categories.Concat(Host.Devices).Distinct());foreach(var row in observed)row.PropertyChanged+=RowChanged;}
 void RowChanged(object? sender,PropertyChangedEventArgs e){if(e.PropertyName==nameof(DeviceRow.HighlightAmount)){Invalidated?.Invoke();return;}Refresh();}
 void Refresh(){
  foreach(var name in new[]{nameof(SelectedDevice),nameof(HasDevice),nameof(ScopeHint),nameof(StepLabel)})PropertyChanged?.Invoke(this,new(name));
  AccentPicker.SetColors(Host.AccentColor,Host.Accent2Color);
  GlobalButton.Content=Host.Enabled?"Smoothing enabled":"Smoothing disabled";SetSelectedOutline(GlobalButton,Host.Enabled);
  RefreshNavigationOutlines();
  foreach(Button button in StepButtons.Children)
   SetSelectedOutline(button,double.Parse((string)button.Tag,CultureInfo.InvariantCulture)==Host.AdjustmentStep);
  SetToggleLabel(HeadsetToggle,"Headset smoothing",Host.AllowHeadsetSmoothing);
  SetToggleLabel(HandToggle,"Hand smoothing",Host.AllowHandSmoothing);
  SetToggleLabel(AutoSaveProfilesToggle,"Auto save profiles",Host.AutoSaveProfiles);
  SetToggleLabel(AutostartToggle,"Start with SteamVR",Host.StartWithSteamVr);
  SensitivityValue.Text=$"{Host.AdaptiveSensitivity}%";
  SensitivityDown.IsEnabled=Host.AdaptiveSensitivity>10;
  SensitivityUp.IsEnabled=Host.AdaptiveSensitivity<200;
  SetToggleLabel(CloseToTrayToggle,"Close to tray",Host.CloseToTray);
  SetToggleLabel(StartMinimizedToggle,"Start minimized",Host.StartMinimized);
  Invalidated?.Invoke();
 }
 sealed record ToggleLabel(string Label,bool IsOn) {
  public string State=>IsOn?"On":"Off";
 }
 static void SetToggleLabel(Button button,string label,bool isOn){
  if(button.Content is ToggleLabel existing&&existing.IsOn==isOn)return;
  var content=new ToggleLabel(label,isOn);
  System.Windows.Automation.AutomationProperties.SetName(button,$"{label}: {content.State}");
  button.Content=content;
 }
 static Brush Brush(string color)=>(Brush)new BrushConverter().ConvertFromString(color)!;
 void SelectSidebar(object sender,RoutedEventArgs e){if(((Button)sender).DataContext is DeviceRow row)Host.SelectedRow=row;ShowPage("devices");}
 void ExpandCategory(object sender,RoutedEventArgs e){if(((Button)sender).DataContext is DeviceRow row)row.IsExpanded=!row.IsExpanded;}
 void ToggleIndividualDevice(object sender,RoutedEventArgs e){if(SelectedDevice is {IsCategory:false} row)row.Enabled=!row.Enabled;}
 void ToggleChannels(object sender,RoutedEventArgs e){if(SelectedDevice!=null)SelectedDevice.SeparateChannels=!SelectedDevice.SeparateChannels;}
 void ToggleGlobal(object sender,RoutedEventArgs e)=>Host.Enabled=!Host.Enabled;
 void NormalizeText(object sender,System.Windows.Input.KeyboardFocusChangedEventArgs e)=>SelectedDevice?.NormalizeText();
 void PositionDown(object sender,RoutedEventArgs e)=>SelectedDevice?.Adjust(false,-Host.AdjustmentStep);
 void PositionUp(object sender,RoutedEventArgs e)=>SelectedDevice?.Adjust(false,Host.AdjustmentStep);
 void RotationDown(object sender,RoutedEventArgs e)=>SelectedDevice?.Adjust(true,-Host.AdjustmentStep);
 void RotationUp(object sender,RoutedEventArgs e)=>SelectedDevice?.Adjust(true,Host.AdjustmentStep);
 void Preset(object sender,RoutedEventArgs e){var parts=((string)((Button)sender).Tag).Split(':');if(SelectedDevice==null)return;if(parts[0]=="p")SelectedDevice.PositionText=parts[1];else SelectedDevice.RotationText=parts[1];}
 void Step(object sender,RoutedEventArgs e)=>Host.AdjustmentStep=double.Parse((string)((Button)sender).Tag,CultureInfo.InvariantCulture);
 void CycleProfile(int delta){if(Host.ProfileNames.Count==0)return;int i=Host.ProfileNames.IndexOf(Host.SelectedProfile);Host.SelectedProfile=Host.ProfileNames[(i+delta+Host.ProfileNames.Count)%Host.ProfileNames.Count];}
 void PreviousProfile(object s,RoutedEventArgs e)=>CycleProfile(-1);
 void NextProfile(object s,RoutedEventArgs e)=>CycleProfile(1);
 void CopyProfile(object s,RoutedEventArgs e)=>Host.DuplicateProfileForVr();
 void RenameProfile(object s,RoutedEventArgs e)=>Host.RenameCurrentProfile();
 void ToggleAccentPicker(object s,RoutedEventArgs e){AccentPicker.CancelPointer();AccentPickerPanel.Visibility=AccentPickerPanel.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;AccentPickerButton.Content=AccentPickerPanel.Visibility==Visibility.Visible?"Close color picker":"Change accent color";Invalidated?.Invoke();}
 static void SetSelectedOutline(Button button,bool selected){
  button.BorderBrush=selected?AccentTheme.Brush:Brushes.Transparent;
  button.BorderThickness=new Thickness(selected?2:0);
  SetSelected(button,selected);
 }
 void RefreshNavigationOutlines(){
  SetSelectedOutline(DevicesTab,ControlsPage.Visibility==Visibility.Visible);
  SetSelectedOutline(ProfilesTab,ProfilesPage.Visibility==Visibility.Visible);
  SetSelectedOutline(SettingsTab,SettingsPage.Visibility==Visibility.Visible);
 }
 void ShowPage(string page){AccentPicker.CancelPointer();AccentPickerPanel.Visibility=Visibility.Collapsed;AccentPickerButton.Content="Change accent color";ControlsPage.Visibility=page=="devices"?Visibility.Visible:Visibility.Collapsed;SettingsPage.Visibility=page=="settings"?Visibility.Visible:Visibility.Collapsed;ProfilesPage.Visibility=page=="profiles"?Visibility.Visible:Visibility.Collapsed;bool wide=page=="settings";SidebarHost.Visibility=wide?Visibility.Collapsed:Visibility.Visible;Grid.SetColumn(ContentCard,wide?0:2);Grid.SetColumnSpan(ContentCard,wide?3:1);RefreshNavigationOutlines();Invalidated?.Invoke();}
 void ShowControls(object s,RoutedEventArgs e)=>ShowPage("devices");
 void ShowSettings(object s,RoutedEventArgs e)=>ShowPage("settings");
 void ShowProfiles(object s,RoutedEventArgs e)=>ShowPage("profiles");
 void SaveProfile(object s,RoutedEventArgs e)=>Host.SaveCurrentProfile();
 void CreateNewProfile(object s,RoutedEventArgs e)=>Host.CreateNewProfile();
 void ToggleAutoSaveProfiles(object s,RoutedEventArgs e)=>Host.AutoSaveProfiles=!Host.AutoSaveProfiles;
 void ToggleHeadset(object s,RoutedEventArgs e)=>Host.AllowHeadsetSmoothing=!Host.AllowHeadsetSmoothing;
 void ToggleHands(object s,RoutedEventArgs e)=>Host.AllowHandSmoothing=!Host.AllowHandSmoothing;
 void ToggleAutostart(object s,RoutedEventArgs e)=>Host.StartWithSteamVr=!Host.StartWithSteamVr;
 void SetSensitivity(object sender,RoutedEventArgs e)=>Host.AdaptiveSensitivity=(byte)Math.Clamp(Host.AdaptiveSensitivity+int.Parse((string)((Button)sender).Tag,CultureInfo.InvariantCulture),10,200);
 void ToggleCloseToTray(object s,RoutedEventArgs e)=>Host.CloseToTray=!Host.CloseToTray;
 void ToggleStartMinimized(object s,RoutedEventArgs e)=>Host.StartMinimized=!Host.StartMinimized;
 void InstallIntegration(object s,RoutedEventArgs e)=>Host.Install(s,e);
 void RemoveIntegration(object s,RoutedEventArgs e)=>Host.Uninstall(s,e);
 void OpenDashboard(object s,RoutedEventArgs e)=>Host.OpenDashboard();
 void OpenCrashLogs(object s,RoutedEventArgs e)=>Host.OpenLogs();
 void DeleteProfile(object s,RoutedEventArgs e){if(Host.ProfileNames.Count<=1){Host.Footer.Text="Keep at least one profile.";return;}pendingDeleteProfile=Host.SelectedProfile;PropertyChanged?.Invoke(this,new(nameof(DeleteProfileMessage)));DeleteConfirmation.Visibility=Visibility.Visible;CancelDeleteProfileButton.Focus();Invalidated?.Invoke();}
 void CancelProfileDeletion(object s,RoutedEventArgs e){pendingDeleteProfile=null;DeleteConfirmation.Visibility=Visibility.Collapsed;Invalidated?.Invoke();}
 void ConfirmProfileDeletion(object s,RoutedEventArgs e){string? name=pendingDeleteProfile;CancelProfileDeletion(s,e);if(name!=null)Host.DeleteProfileNamed(name);}
 void ViewKeyDown(object s,System.Windows.Input.KeyEventArgs e){if(DeleteConfirmation.Visibility==Visibility.Visible&&e.Key==System.Windows.Input.Key.Escape){CancelProfileDeletion(s,e);e.Handled=true;}}
 void ImportProfile(object s,RoutedEventArgs e)=>Host.ImportProfile(s,e);
 void ExportProfile(object s,RoutedEventArgs e)=>Host.ExportProfile(s,e);
 public void Pointer(float x,float y,uint kind,uint button=1){
  if(!float.IsFinite(x)||!float.IsFinite(y))return;
  var point=new Point(Math.Clamp(x,0,TextureWidth-1),Math.Clamp(y,0,TextureHeight-1));
  Canvas.SetLeft(RayCursor,point.X-10);Canvas.SetTop(RayCursor,point.Y-10);RayCursor.Visibility=Visibility.Visible;
  if(AccentPicker.IsDragging){AccentPicker.VrPointer(TranslatePoint(point,AccentPicker),kind,button);Invalidated?.Invoke();return;}
  DependencyObject? hit=null;VisualTreeHelper.HitTest(this,element=>element is UIElement ui&&(!ui.IsHitTestVisible||ui.Visibility!=Visibility.Visible)?HitTestFilterBehavior.ContinueSkipSelfAndChildren:HitTestFilterBehavior.Continue,result=>{hit=result.VisualHit;return HitTestResultBehavior.Stop;},new PointHitTestParameters(point));
  while(hit!=null&&hit is not ButtonBase&&hit is not AccentColorPicker)hit=hit is Visual?VisualTreeHelper.GetParent(hit):LogicalTreeHelper.GetParent(hit);
  if(hit is AccentColorPicker picker){picker.VrPointer(TranslatePoint(point,picker),kind,button);Invalidated?.Invoke();return;}
  var target=hit as ButtonBase;if(hover!=target){if(hover!=null)SetPointerOver(hover,false);hover=target;if(hover!=null)SetPointerOver(hover,true);}
  if(kind==301&&(button&1)!=0)pressed=target;
  if(kind==302&&(button&1)!=0){
   var click=pressed;pressed=null;
   if(click!=null&&click==target&&click.IsEnabled){
    // Raising Click directly skips the native ToggleButton state change.
    if(click is ToggleButton toggle)toggle.SetCurrentValue(ToggleButton.IsCheckedProperty,toggle.IsChecked!=true);
    click.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
   }
  }
  Invalidated?.Invoke();
 }
 public void Scroll(float delta){if(DeleteConfirmation.Visibility==Visibility.Visible||!float.IsFinite(delta))return;if(SettingsPage.Visibility!=Visibility.Visible)SidebarScroll.ScrollToVerticalOffset(SidebarScroll.VerticalOffset-delta*90);Invalidated?.Invoke();}
 public void CancelPointer(){AccentPicker.CancelPointer();pressed=null;if(hover!=null)SetPointerOver(hover,false);hover=null;RayCursor.Visibility=Visibility.Collapsed;Invalidated?.Invoke();}
 public void Dispose(){if(disposed)return;disposed=true;AccentTheme.Changed-=UpdateBackdrop;LitPattern.Bumped-=PatternBumped;Host.PropertyChanged-=HostChanged;Host.Categories.CollectionChanged-=RowsChanged;Host.Devices.CollectionChanged-=RowsChanged;foreach(var row in observed)row.PropertyChanged-=RowChanged;observed.Clear();}
}
public sealed class RadiusConverter:System.Windows.Data.IValueConverter {
 public object Convert(object value,Type targetType,object parameter,CultureInfo culture){
  double grow=parameter==null?0:double.Parse((string)parameter,CultureInfo.InvariantCulture);
  double radius=Math.Max(0,((CornerRadius)value).TopLeft+grow);
  return targetType==typeof(CornerRadius)?new CornerRadius(radius):radius;
 }
 public object ConvertBack(object value,Type targetType,object parameter,CultureInfo culture)=>throw new NotSupportedException();
}
