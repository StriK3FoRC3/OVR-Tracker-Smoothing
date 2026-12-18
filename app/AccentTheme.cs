using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using Drawing=System.Drawing;
namespace SmoothTracking;
internal static class AccentTheme {
 internal const string Default="#6000FF";
 internal const string Default2="#CC00FF";
 // The default of the first versions; only the one-shot settings migration looks at it.
 internal const string OldDefault="#7200D3";
 // Chosen Color 1 and Color 2 exactly as picked (before the lift of very dark picks).
 internal static Color Color {get;private set;}=System.Windows.Media.Color.FromRgb(0x60,0x00,0xFF);
 internal static Color Color2 {get;private set;}=System.Windows.Media.Color.FromRgb(0xCC,0x00,0xFF);
 // Raised on every Apply. Anything drawn once from the palette (still images, thumbnails) redraws when it changes.
 internal static int PaletteVersion {get;private set;}
 internal static Brush Brush=>new SolidColorBrush(Color);
 internal static event Action? Changed;
 internal static bool TryNormalize(string? value,out string normalized){normalized=Default;if(value==null)return false;string hex=value.Trim().TrimStart('#');if(hex.Length!=6||!uint.TryParse(hex,NumberStyles.HexNumber,CultureInfo.InvariantCulture,out uint rgb))return false;normalized="#"+rgb.ToString("X6");return true;}
 internal static Color AccentLifted{get;private set;}
 internal static Color AccentBright{get;private set;}
 internal static Color AccentSoft{get;private set;}
 internal static Color AccentTile{get;private set;}
 internal static Color AccentDim{get;private set;}
 internal static Color Accent2{get;private set;}
 internal static Color LitStart{get;private set;}
 internal static Color LitEnd{get;private set;}
 internal static Color LitMid{get;private set;}
 internal static Color LitTrack{get;private set;}
 internal static Color LitText{get;private set;}
 internal static Color LitGlow{get;private set;}
 internal static Color AccentOnWord{get;private set;}
 static readonly Color Pill=System.Windows.Media.Color.FromRgb(0x32,0x36,0x48),Tile=System.Windows.Media.Color.FromRgb(0x25,0x28,0x33),CardColor=System.Windows.Media.Color.FromRgb(0x1A,0x1C,0x24),LabelLight=System.Windows.Media.Color.FromRgb(0xF4,0xF5,0xFA),LabelDark=System.Windows.Media.Color.FromRgb(0x10,0x11,0x16);
 static AccentTheme()=>Derive(Color,Color2);
 static Color Parse(string hex){uint rgb=uint.Parse(hex.AsSpan(1),NumberStyles.HexNumber);return System.Windows.Media.Color.FromRgb((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb);}
 // Color 2 is chosen by hand; this is the old automatic one (hue +20 of the lifted Color 1), used to fill a missing Color 2 and by the settings migration.
 internal static string AutoColor2(string color1){var c=RotateHue(Lifted(TryNormalize(color1,out var hex)?Parse(hex):Parse(Default)),20);return $"#{c.R:X2}{c.G:X2}{c.B:X2}";}
 internal static void Apply(string value,string value2){if(!TryNormalize(value,out var hex))return;if(!TryNormalize(value2,out var hex2))hex2=AutoColor2(hex);Color=Parse(hex);Color2=Parse(hex2);Derive(Color,Color2);PaletteVersion++;var app=System.Windows.Application.Current;if(app!=null){
  static SolidColorBrush Solid(Color c){var b=new SolidColorBrush(c);b.Freeze();return b;}
  app.Resources["Accent"]=Solid(AccentLifted);app.Resources["AccentHover"]=Solid(AccentBright);app.Resources["AccentCursor"]=Solid(System.Windows.Media.Color.FromArgb(68,AccentLifted.R,AccentLifted.G,AccentLifted.B));
  app.Resources["AccentBright"]=Solid(AccentBright);app.Resources["AccentSoft"]=Solid(AccentSoft);app.Resources["AccentTile"]=Solid(AccentTile);app.Resources["AccentDim"]=Solid(AccentDim);app.Resources["Accent2"]=Solid(Accent2);
  app.Resources["LitStart"]=Solid(LitStart);app.Resources["LitEnd"]=Solid(LitEnd);app.Resources["LitTrack"]=Solid(LitTrack);app.Resources["LitText"]=Solid(LitText);app.Resources["LitGlow"]=Solid(LitGlow);app.Resources["AccentOnWord"]=Solid(AccentOnWord);
  var lit=new LinearGradientBrush(LitStart,LitEnd,new Point(0,0),new Point(1,1));lit.Freeze();app.Resources["LitBrush"]=lit;
  var logo=new DrawingImage(CreateIconDrawing(false));logo.Freeze();app.Resources["AppLogo"]=logo;}Changed?.Invoke();}
 // Accent-derived colors, ported from Space Control InterfaceStyle (luma lift, Blend, RotateHue, SoftOf, LitColors from both accent colors).
 static void Derive(Color chosen,Color chosen2){
  var accent=Lifted(chosen);var accent2=Lifted(chosen2);AccentLifted=accent;
  AccentBright=Blend(accent,Colors.White,.35);
  var soft=Blend(accent,Colors.White,.62);for(double amount=.64;amount<=1&&ContrastRatio(soft,Pill)<4.5;amount+=.02)soft=Blend(accent,Colors.White,amount);AccentSoft=soft;
  AccentTile=Blend(Tile,accent,.22);AccentDim=Blend(CardColor,accent,.30);Accent2=accent2;
  (LitStart,LitEnd,LitText)=LitColors(accent,accent2);LitMid=Blend(LitStart,LitEnd,.5);LitTrack=Blend(LitMid,Colors.Black,.6);
  LitGlow=System.Windows.Media.Color.FromArgb(97,accent.R,accent.G,accent.B);AccentOnWord=Blend(accent,Colors.White,.8);
 }
 // Very dark picks are pushed toward white (at most 50 %) until the quick luma reaches 0.16.
 static Color Lifted(Color chosen){var lifted=chosen;for(int step=1;step<=10&&Luma(lifted)<.16;step++)lifted=Blend(chosen,Colors.White,step*.05);return lifted;}
 static double Luma(Color c)=>(.299*c.R+.587*c.G+.114*c.B)/255;
 static Color Blend(Color a,Color b,double t)=>System.Windows.Media.Color.FromRgb((byte)Math.Round(a.R+(b.R-a.R)*t),(byte)Math.Round(a.G+(b.G-a.G)*t),(byte)Math.Round(a.B+(b.B-a.B)*t));
 static double Linear(int v){double s=v/255.0;return s<=.03928?s/12.92:Math.Pow((s+.055)/1.055,2.4);}
 static double Relative(Color c)=>.2126*Linear(c.R)+.7152*Linear(c.G)+.0722*Linear(c.B);
 internal static double ContrastRatio(Color a,Color b){double l1=Relative(a),l2=Relative(b);return (Math.Max(l1,l2)+.05)/(Math.Min(l1,l2)+.05);}
 static Color RotateHue(Color c,double degrees){
  double r=c.R/255.0,g=c.G/255.0,b=c.B/255.0,max=Math.Max(r,Math.Max(g,b)),min=Math.Min(r,Math.Min(g,b)),l=(max+min)/2,d=max-min,h=0,s=0;
  if(d>0){s=l<.5?d/(max+min):d/(2-max-min);h=max==r?((g-b)/d+(g<b?6:0)):max==g?(b-r)/d+2:(r-g)/d+4;h*=60;}
  h=(((h+degrees)%360)+360)%360/360;
  double q=l<.5?l*(1+s):l+s-l*s,p=2*l-q;
  byte Channel(double t){t=(t%1+1)%1;double v=t<1.0/6?p+(q-p)*6*t:t<.5?q:t<2.0/3?p+(q-p)*(2.0/3-t)*6:p;return (byte)Math.Clamp((int)Math.Round(v*255),0,255);}
  return System.Windows.Media.Color.FromRgb(Channel(h+1.0/3),Channel(h),Channel(h-1.0/3));
 }
 static (Color Start,Color End,Color Label) LitColors(Color accent,Color accent2){
  bool light=ContrastRatio(LabelLight,accent)>=3.0&&ContrastRatio(LabelLight,accent2)>=3.0;var label=light?LabelLight:LabelDark;var toward=light?Colors.Black:Colors.White;Color start=default,end=default;
  for(int step=0;step<=50;step++){
   double amount=Math.Min(1,step*.02);var fill=Blend(accent,toward,amount);start=Blend(fill,Colors.White,.10);end=Blend(Blend(accent2,toward,amount),Colors.Black,.10);
   double worst=double.MaxValue;for(int point=0;point<=8;point++)worst=Math.Min(worst,ContrastRatio(label,Blend(start,end,point/8.0)));
   if(worst>=4.5)break;
  }
  return (start,end,label);
 }
 static Color Mix(Color a,Color b,double amount)=>System.Windows.Media.Color.FromRgb((byte)(a.R+(b.R-a.R)*amount),(byte)(a.G+(b.G-a.G)*amount),(byte)(a.B+(b.B-a.B)*amount));
 [DllImport("user32.dll")]static extern bool DestroyIcon(IntPtr handle);
 internal static ImageSource CreateWindowIcon()=>RenderIcon(64);
 internal static System.Windows.Media.Imaging.BitmapSource RenderIcon(int size){
  var visual=new DrawingVisual();
  using(var draw=visual.RenderOpen()){draw.PushTransform(new ScaleTransform(size/64.0,size/64.0));draw.DrawDrawing(CreateIconDrawing(size<40));draw.Pop();}
  var icon=new System.Windows.Media.Imaging.RenderTargetBitmap(size,size,96,96,PixelFormats.Pbgra32);icon.Render(visual);icon.Freeze();return icon;
 }
 internal static DrawingGroup CreateIconDrawing(bool small){
  var a=Color;var glow=Mix(a,Colors.White,.20);var light=Mix(a,Colors.White,.60);var mid=Mix(a,Colors.White,.18);
  var ribbon=new LinearGradientBrush{MappingMode=BrushMappingMode.Absolute,StartPoint=new Point(4,0),EndPoint=new Point(60,0)};ribbon.GradientStops.Add(new GradientStop(light,0));ribbon.GradientStops.Add(new GradientStop(mid,.5));ribbon.GradientStops.Add(new GradientStop(a,1));
  static Pen Round(Brush brush,double thickness)=>new Pen(brush,thickness){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
  static Brush Glow(Color c,byte alpha)=>new SolidColorBrush(System.Windows.Media.Color.FromArgb(alpha,c.R,c.G,c.B));
  var group=new DrawingGroup();void Line(Pen pen,Geometry geometry)=>group.Children.Add(new GeometryDrawing(null,pen,geometry));
  // The frame and clip pin the large drawing to exactly 64 x 48 (4:3), so the in-app logo lays out at a fixed size.
  if(!small){var frame=new RectangleGeometry(new Rect(0,8,64,48));group.ClipGeometry=frame;group.Children.Add(new GeometryDrawing(Brushes.Transparent,null,frame));var main=Geometry.Parse("M 8,38 C 15,10 25,10 32,32 C 39,54 49,54 56,26");Line(Round(Glow(glow,36),16),main);Line(Round(Glow(glow,56),12),main);Line(Round(ribbon,8),main);Line(Round(Glow(Colors.White,140),1.8),Geometry.Parse("M 9,36 C 15,11 24,10 31,29"));}
  else{var tall=Geometry.Parse("M 9,42 C 16,2 25,2 32,32 C 39,62 48,62 55,22");Line(Round(Glow(glow,80),15),tall);Line(Round(ribbon,10.5),tall);}
  group.Freeze();return group;
 }
 internal static Drawing.Icon CreateTrayIcon(){using var bitmap=new Drawing.Bitmap(32,32,Drawing.Imaging.PixelFormat.Format32bppPArgb);var source=RenderIcon(32);var bits=bitmap.LockBits(new Drawing.Rectangle(0,0,32,32),Drawing.Imaging.ImageLockMode.WriteOnly,Drawing.Imaging.PixelFormat.Format32bppPArgb);try{source.CopyPixels(Int32Rect.Empty,bits.Scan0,bits.Stride*32,bits.Stride);}finally{bitmap.UnlockBits(bits);}IntPtr handle=bitmap.GetHicon();try{using var native=Drawing.Icon.FromHandle(handle);return (Drawing.Icon)native.Clone();}finally{DestroyIcon(handle);}}
}
