using System;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
namespace SmoothTracking;
public partial class AccentColorPicker:UserControl,INotifyPropertyChanged {
 double hue=277.4,saturation=1,brightness=1;
 int drag;
 string current=AccentTheme.Default;
 public bool IsDragging=>drag!=0;
 public event Action<string>? ColorChanged;
 public event PropertyChangedEventHandler? PropertyChanged;
 public Brush HueBrush=>new SolidColorBrush(Hsv(hue,1,1));
 public double CursorX=>saturation*SvArea.ActualWidth-6;
 public double CursorY=>(1-brightness)*SvArea.ActualHeight-6;
 public double HueCursor=>hue/360*HueArea.ActualWidth-2;
 public AccentColorPicker(){InitializeComponent();SetColor(AccentTheme.Default);HexInput.Text=current;MouseMove+=MouseMoved;MouseLeftButtonUp+=MouseReleased;}
 internal static Color Hsv(double h,double s,double v){h=(h%360+360)%360;double c=v*s,x=c*(1-Math.Abs(h/60%2-1)),m=v-c;var rgb=h switch{<60=>(c,x,0d),<120=>(x,c,0d),<180=>(0d,c,x),<240=>(0d,x,c),<300=>(x,0d,c),_=>(c,0d,x)};return Color.FromRgb((byte)Math.Round((rgb.Item1+m)*255),(byte)Math.Round((rgb.Item2+m)*255),(byte)Math.Round((rgb.Item3+m)*255));}
 public void SetColor(string text){if(!AccentTheme.TryNormalize(text,out var hex)||hex==current&&HexInput.Text.Length>0)return;current=hex;uint rgb=uint.Parse(hex.AsSpan(1),NumberStyles.HexNumber);double r=((rgb>>16)&255)/255d,g=((rgb>>8)&255)/255d,b=(rgb&255)/255d,max=Math.Max(r,Math.Max(g,b)),min=Math.Min(r,Math.Min(g,b)),delta=max-min;brightness=max;saturation=max==0?0:delta/max;if(delta>0)hue=max==r?60*((g-b)/delta%6):max==g?60*((b-r)/delta+2):60*((r-g)/delta+4);hue=(hue+360)%360;HexInput.Text=current;Refresh();}
 void Refresh(){foreach(var name in new[]{nameof(HueBrush),nameof(CursorX),nameof(CursorY),nameof(HueCursor)})PropertyChanged?.Invoke(this,new(name));}
 void Commit(){var color=Hsv(hue,saturation,brightness);current=$"#{color.R:X2}{color.G:X2}{color.B:X2}";HexInput.Text=current;Hint.Text="Pick a color or enter #RRGGBB. Changes save automatically.";Refresh();ColorChanged?.Invoke(current);}
 void Pick(string value){if(!AccentTheme.TryNormalize(value,out var hex)){Hint.Text="Enter six hex digits, for example #7200D3.";return;}SetColor(hex);ColorChanged?.Invoke(hex);}
 void PresetColor(object sender,RoutedEventArgs e)=>Pick((string)((Button)sender).Tag);
 void DefaultColor(object s,RoutedEventArgs e)=>Pick(AccentTheme.Default);
 void ApplyHex(object s,RoutedEventArgs e)=>Pick(HexInput.Text);
 void HexKeyDown(object s,KeyEventArgs e){if(e.Key==Key.Enter){Pick(HexInput.Text);e.Handled=true;}}
 void AreaResized(object s,SizeChangedEventArgs e)=>Refresh();
 void SvDown(object s,MouseButtonEventArgs e){drag=1;CaptureMouse();Update(e.GetPosition(this));e.Handled=true;}
 void HueDown(object s,MouseButtonEventArgs e){drag=2;CaptureMouse();Update(e.GetPosition(this));e.Handled=true;}
 void MouseMoved(object s,MouseEventArgs e){if(drag!=0&&e.LeftButton==MouseButtonState.Pressed)Update(e.GetPosition(this));}
 void MouseReleased(object s,MouseButtonEventArgs e){if(drag==0)return;Update(e.GetPosition(this));drag=0;ReleaseMouseCapture();e.Handled=true;}
 void CaptureLost(object s,MouseEventArgs e){drag=0;}
 void Update(Point point){if(drag==1){var p=TranslatePoint(point,SvArea);saturation=Math.Clamp(p.X/Math.Max(1,SvArea.ActualWidth),0,1);brightness=1-Math.Clamp(p.Y/Math.Max(1,SvArea.ActualHeight),0,1);}else if(drag==2){var p=TranslatePoint(point,HueArea);hue=Math.Clamp(p.X/Math.Max(1,HueArea.ActualWidth),0,1)*359.999;}Commit();}
 internal bool VrPointer(Point point,uint kind,uint button){if(kind==301&&(button&1)!=0){var sv=SvArea.TranslatePoint(new Point(),this);var h=HueArea.TranslatePoint(new Point(),this);if(new Rect(sv,SvArea.RenderSize).Contains(point))drag=1;else if(new Rect(h,HueArea.RenderSize).Contains(point))drag=2;}if(drag==0)return false;if(kind is 300 or 301 or 302)Update(point);if(kind==302&&(button&1)!=0)drag=0;return true;}
 internal void CancelPointer()=>drag=0;
}
