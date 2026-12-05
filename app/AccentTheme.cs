using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using Drawing=System.Drawing;
namespace SmoothTracking;
internal static class AccentTheme {
 internal const string Default="#7200D3";
 internal static Color Color {get;private set;}=System.Windows.Media.Color.FromRgb(114,0,211);
 internal static Brush Brush=>new SolidColorBrush(Color);
 internal static event Action? Changed;
 internal static bool TryNormalize(string? value,out string normalized){normalized=Default;if(value==null)return false;string hex=value.Trim().TrimStart('#');if(hex.Length!=6||!uint.TryParse(hex,NumberStyles.HexNumber,CultureInfo.InvariantCulture,out uint rgb))return false;normalized="#"+rgb.ToString("X6");return true;}
 internal static void Apply(string value){if(!TryNormalize(value,out var hex))return;uint rgb=uint.Parse(hex.AsSpan(1),NumberStyles.HexNumber);Color=System.Windows.Media.Color.FromRgb((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb);var app=System.Windows.Application.Current;if(app!=null){app.Resources["Accent"]=new SolidColorBrush(Color);app.Resources["AccentHover"]=new SolidColorBrush(Mix(Color,Colors.White,.22));app.Resources["AccentCursor"]=new SolidColorBrush(Color.FromArgb(68,Color.R,Color.G,Color.B));var logo=new DrawingImage(CreateIconDrawing(false));logo.Freeze();app.Resources["AppLogo"]=logo;}Changed?.Invoke();}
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
