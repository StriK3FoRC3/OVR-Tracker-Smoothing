using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace SmoothTracking;
// The lit look of Space Control (DESIGN.md sections 6 to 8): soft stroke glow, still bubble pattern, top highlight.
// Everything is drawn once. No timer, no animation, no clock, no effect. A palette change redraws it through AccentTheme.Changed.
static class LitPalette {
 static readonly List<WeakReference<FrameworkElement>> items=new();
 static bool hooked;
 static int prune=64;
 internal static void Register(FrameworkElement element){if(!hooked){hooked=true;AccentTheme.Changed+=Redraw;}if(items.Count>=prune){items.RemoveAll(i=>!i.TryGetTarget(out _));prune=Math.Max(64,items.Count*2);}items.Add(new(element));}
 // Redraw only the patterns that resolve to this key (a lit control was switched on again).
 internal static void RedrawPatterns(string key){for(int i=items.Count-1;i>=0;i--){if(!items[i].TryGetTarget(out var element)){items.RemoveAt(i);continue;}if(element is not LitPattern pattern)continue;if(element.Dispatcher.CheckAccess()){if(pattern.CurrentKey()==key)pattern.InvalidateVisual();}else element.Dispatcher.BeginInvoke(new Action(()=>{if(pattern.CurrentKey()==key)pattern.InvalidateVisual();}));}}
 static void Redraw(){for(int i=items.Count-1;i>=0;i--){if(!items[i].TryGetTarget(out var element)){items.RemoveAt(i);continue;}if(element.Dispatcher.CheckAccess())element.InvalidateVisual();else element.Dispatcher.BeginInvoke(new Action(element.InvalidateVisual));}}
}
// Soft neon glow from stacked rounded-rectangle strokes (DESIGN 8). Same size as the face, sits behind it, strokes reach outside. Color with alpha 0 means the accent color.
public sealed class SoftGlow:FrameworkElement {
 public static readonly DependencyProperty RadiusProperty=DependencyProperty.Register(nameof(Radius),typeof(double),typeof(SoftGlow),new FrameworkPropertyMetadata(14.0,FrameworkPropertyMetadataOptions.AffectsRender));
 public static readonly DependencyProperty ReachProperty=DependencyProperty.Register(nameof(Reach),typeof(double),typeof(SoftGlow),new FrameworkPropertyMetadata(0.0,FrameworkPropertyMetadataOptions.AffectsRender));
 public static readonly DependencyProperty PeakProperty=DependencyProperty.Register(nameof(Peak),typeof(double),typeof(SoftGlow),new FrameworkPropertyMetadata(0.0,FrameworkPropertyMetadataOptions.AffectsRender));
 public static readonly DependencyProperty ColorProperty=DependencyProperty.Register(nameof(Color),typeof(Color),typeof(SoftGlow),new FrameworkPropertyMetadata(Colors.Transparent,FrameworkPropertyMetadataOptions.AffectsRender));
 public double Radius {get=>(double)GetValue(RadiusProperty);set=>SetValue(RadiusProperty,value);}
 public double Reach {get=>(double)GetValue(ReachProperty);set=>SetValue(ReachProperty,value);}
 public double Peak {get=>(double)GetValue(PeakProperty);set=>SetValue(PeakProperty,value);}
 public Color Color {get=>(Color)GetValue(ColorProperty);set=>SetValue(ColorProperty,value);}
 const int Steps=8;
 const double Falloff=1.7;
 public SoftGlow(){IsHitTestVisible=false;LitPalette.Register(this);}
 // Share of the peak that is reached at this band; band 0 touches the edge, band 8 and beyond is clear.
 internal static double Total(int band,double peak)=>band>=Steps?0:peak*Math.Pow(1-(band+.5)/Steps,Falloff)/Math.Pow(1-.5/Steps,Falloff);
 protected override void OnRender(DrawingContext dc){
  double w=RenderSize.Width,h=RenderSize.Height,reach=Reach,peak=Math.Min(Peak,.99);
  if(w<1||h<1||reach<=0||peak<=0)return;
  var color=Color.A==0?AccentTheme.AccentLifted:Color;double radius=Math.Max(0,Math.Min(Radius,Math.Min(w,h)/2));
  // The strokes are rasterized once into a bitmap; drawing a frame is then one image draw, not eight wide strokes.
  if(picture==null||builtW!=w||builtH!=h||builtReach!=reach||builtPeak!=peak||builtRadius!=radius||builtColor!=color||builtVersion!=AccentTheme.PaletteVersion){
   picture=Bake(w,h,reach,peak,radius,color);builtW=w;builtH=h;builtReach=reach;builtPeak=peak;builtRadius=radius;builtColor=color;builtVersion=AccentTheme.PaletteVersion;
  }
  double pad=Math.Ceiling(reach);dc.DrawImage(picture,new Rect(-pad,-pad,picture.PixelWidth,picture.PixelHeight));
 }
 BitmapSource? picture;double builtW,builtH,builtReach,builtPeak,builtRadius;Color builtColor;int builtVersion=-1;
 static BitmapSource Bake(double w,double h,double reach,double peak,double radius,Color color){
  double pad=Math.Ceiling(reach);int pw=(int)Math.Ceiling(w+2*pad),ph=(int)Math.Ceiling(h+2*pad);var rect=new Rect(pad,pad,w,h);var visual=new DrawingVisual();
  using(var dc=visual.RenderOpen())
   for(int band=Steps-1;band>=0;band--){
    double stroke=1-(1-Total(band,peak))/(1-Total(band+1,peak));byte alpha=(byte)Math.Clamp((int)Math.Round(stroke*255),1,255);
    var brush=new SolidColorBrush(System.Windows.Media.Color.FromArgb(alpha,color.R,color.G,color.B));brush.Freeze();
    var pen=new Pen(brush,2*reach*(band+1)/Steps){LineJoin=PenLineJoin.Round};pen.Freeze();
    dc.DrawRoundedRectangle(null,pen,rect,radius,radius);
   }
  var target=new RenderTargetBitmap(pw,ph,96,96,PixelFormats.Pbgra32);target.Render(visual);target.Freeze();return target;
 }
}
// The bubble pattern of Space Control, still picture only (DESIGN 7). Same key and size always give the same picture.
public sealed class LitPattern:FrameworkElement {
 public static readonly DependencyProperty KeyProperty=DependencyProperty.Register(nameof(Key),typeof(string),typeof(LitPattern),new FrameworkPropertyMetadata(null,FrameworkPropertyMetadataOptions.AffectsRender));
 public static readonly DependencyProperty CornerRadiusProperty=DependencyProperty.Register(nameof(CornerRadius),typeof(CornerRadius),typeof(LitPattern),new FrameworkPropertyMetadata(new CornerRadius(0),FrameworkPropertyMetadataOptions.AffectsRender));
 public static readonly DependencyProperty DimProperty=DependencyProperty.Register(nameof(Dim),typeof(double),typeof(LitPattern),new FrameworkPropertyMetadata(0.0,FrameworkPropertyMetadataOptions.AffectsRender));
 public static readonly DependencyProperty DimColorProperty=DependencyProperty.Register(nameof(DimColor),typeof(Color),typeof(LitPattern),new FrameworkPropertyMetadata(Colors.Transparent,FrameworkPropertyMetadataOptions.AffectsRender));
 // Empty means: AutomationProperties.Name of the owning control, else its text, else its x:Name.
 public string? Key {get=>(string?)GetValue(KeyProperty);set=>SetValue(KeyProperty,value);}
 public CornerRadius CornerRadius {get=>(CornerRadius)GetValue(CornerRadiusProperty);set=>SetValue(CornerRadiusProperty,value);}
 public double Dim {get=>(double)GetValue(DimProperty);set=>SetValue(DimProperty,value);}
 public Color DimColor {get=>(Color)GetValue(DimColorProperty);set=>SetValue(DimColorProperty,value);}
 // The picture drawn last; null while collapsed, unloaded or under 1 px.
 internal BitmapSource? Bitmap {get;private set;}
 ImageBrush? brush;string? builtKey;int builtWidth,builtHeight,builtVersion=-1,builtGeneration;double builtDim;Color builtDimColor;
 // Shared by every view instance (desktop and VR): how often the control with this key was switched on again. Generation 0 is the original pattern.
 static readonly Dictionary<string,int> generations=new();
 static readonly object generationLock=new();
 // Raised after a bump so every view (also the VR copy that is not in a window) draws again.
 internal static event Action? Bumped;
 internal static int Generation(string key){lock(generationLock)return generations.TryGetValue(key,out var g)?g:0;}
 internal static void Bump(string key){lock(generationLock)generations[key]=(generations.TryGetValue(key,out var g)?g:0)+1;LitPalette.RedrawPatterns(key);Bumped?.Invoke();}
 internal string CurrentKey()=>ResolveKey();
 public LitPattern(){IsHitTestVisible=false;RenderOptions.SetBitmapScalingMode(this,BitmapScalingMode.Linear);LitPalette.Register(this);Unloaded+=(_,_)=>Hide();IsVisibleChanged+=(_,e)=>{if(e.NewValue is false)Hide();};}
 // Hidden: drop the picture; it is built again from the cached tone map when the face is drawn next.
 internal void Hide(){Release();InvalidateVisual();}
 // IsVisible is false for the whole VR copy (no window), so only the own Visibility and that of the face that holds this pattern are tested.
 // A collapsed page above is not tested: WPF still draws under it and does not draw again when the page is shown, so the picture must be ready then.
 bool Collapsed()=>Visibility!=Visibility.Visible||VisualTreeHelper.GetParent(this) is UIElement{Visibility: not Visibility.Visible};
 void Release(){Bitmap=null;brush=null;builtKey=null;builtWidth=builtHeight=0;builtVersion=-1;}
 // The owner is the control whose template holds this pattern (parts made in code do not get a TemplatedParent themselves).
 string ResolveKey(){
  if(!string.IsNullOrEmpty(Key))return Key;
  for(DependencyObject? node=this;node!=null;node=VisualTreeHelper.GetParent(node))
   if(node is FrameworkElement{TemplatedParent: FrameworkElement owner}){string name=AutomationProperties.GetName(owner);if(!string.IsNullOrEmpty(name))return name;if(owner is ContentControl{Content: string text}&&text.Length>0)return text;return owner.Name;}
  return "";
 }
 protected override void OnRender(DrawingContext dc){
  double width=RenderSize.Width,height=RenderSize.Height;int w=(int)Math.Round(width),h=(int)Math.Round(height);
  if(w<1||h<1||Collapsed()){Release();return;}
  string key=ResolveKey();int generation=Generation(key);double dim=Math.Clamp(Dim,0,1);var dimColor=DimColor.A==0?Colors.Transparent:DimColor;
  if(brush==null||Bitmap==null||builtKey!=key||builtGeneration!=generation||builtWidth!=w||builtHeight!=h||builtVersion!=AccentTheme.PaletteVersion||builtDim!=dim||builtDimColor!=dimColor){
   var picture=Picture(key,generation,w,h,dim,dimColor);var image=new ImageBrush(picture){Stretch=Stretch.Fill};image.Freeze();
   Bitmap=picture;brush=image;builtKey=key;builtGeneration=generation;builtWidth=w;builtHeight=h;builtVersion=AccentTheme.PaletteVersion;builtDim=dim;builtDimColor=dimColor;
  }
  double radius=Math.Max(0,Math.Min(CornerRadius.TopLeft,Math.Min(width,height)/2));
  dc.DrawRoundedRectangle(brush,null,new Rect(0,0,width,height),radius,radius);
 }
 static BitmapSource Picture(string key,int generation,int w,int h,double dim,Color dimColor){
  var tone=ToneMap(key,generation,w,h);var lut=Lookup(AccentTheme.LitStart,AccentTheme.LitEnd,dim,dimColor);var pixels=new byte[w*h*4];
  for(int i=0;i<tone.Length;i++){uint c=lut[tone[i]];int o=i*4;pixels[o]=(byte)c;pixels[o+1]=(byte)(c>>8);pixels[o+2]=(byte)(c>>16);pixels[o+3]=255;}
  var bitmap=BitmapSource.Create(w,h,96,96,PixelFormats.Pbgra32,null,pixels,w*4);bitmap.Freeze();return bitmap;
 }
 static byte Channel(byte a,byte b,double t)=>(byte)Math.Clamp((int)Math.Round(a+(b-a)*t),Math.Min(a,b),Math.Max(a,b));
 static uint[] Lookup(Color a,Color b,double dim,Color dimColor){
  var lut=new uint[256];
  for(int i=0;i<256;i++){
   double t=i/255.0;byte r=Channel(a.R,b.R,t),g=Channel(a.G,b.G,t),bl=Channel(a.B,b.B,t);
   if(dim>0){r=Channel(r,dimColor.R,dim);g=Channel(g,dimColor.G,dim);bl=Channel(bl,dimColor.B,dim);}
   lut[i]=(uint)(bl|(g<<8)|(r<<16));
  }
  return lut;
 }
 // FNV-1a over UTF-16 chars, two rounds per char.
 internal static uint Seed(string key){uint h=2166136261;foreach(char c in key){h=unchecked((h^(uint)(c&0xFF))*16777619);h=unchecked((h^(uint)(c>>8))*16777619);}return h;}
 // Generation 0 is exactly Seed(key); later generations are mixed (murmur finalizer) so neighbouring generations look unrelated.
 internal static uint Seed(string key,int generation){uint h=Seed(key);if(generation==0)return h;unchecked{h^=(uint)generation*0x9E3779B1u;h^=h>>16;h*=0x85EBCA6Bu;h^=h>>13;h*=0xC2B2AE35u;h^=h>>16;}return h;}
 struct Draws {
  uint state;
  public Draws(uint state){this.state=state;}
  public double Next(){state^=state<<13;state^=state>>17;state^=state<<5;return (state&0xFFFFFF)/16777216.0;}
 }
 readonly record struct Bubble(double X,double Y,double R);
 static List<Bubble> Drops(uint seed,int w,int h,out double cover){
  uint s=unchecked(seed*2654435761u+0x9E3779B9u);if(s==0)s=0x9E3779B9u;var random=new Draws(s);for(int i=0;i<4;i++)random.Next();
  bool wide=w>=h;double along=wide?w:h,across=wide?h:w,ratio=along/across;
  int count=Math.Clamp((int)Math.Round(ratio*.2),1,3)+(random.Next()<.5?0:1);cover=.42+.13*random.Next();
  int columns=Math.Clamp((int)Math.Round(Math.Sqrt(count*ratio)),1,count),rows=(count+columns-1)/columns;double size=Math.Sqrt((double)w*h);var drops=new List<Bubble>();
  for(int i=0;i<count;i++){
   int col=i%columns,row=i/columns;
   double a=(col+(row&1)*.5+.2+.6*random.Next())/(columns+(rows>1?.5:0))*along;
   double c=rows==1?across*(i%2==0?.12+.3*random.Next():.58+.3*random.Next()):(row+.2+.6*random.Next())/rows*across;
   double radius=size*(.55+.30*random.Next());
   drops.Add(wide?new Bubble(a,c,radius):new Bubble(c,a,radius));
  }
  return drops;
 }
 // One byte per pixel: 0 is LitStart, 255 is LitEnd. Cached by (seed, width, height): at most 128 maps and 8 MB, a map over 1 MB is not cached, a full cache is cleared.
 static readonly Dictionary<(uint,int,int),byte[]> cache=new();
 static long cacheBytes;
 internal static int CachedMaps=>cache.Count;
 internal static byte[] ToneMap(string key,int w,int h)=>ToneMap(key,0,w,h);
 internal static byte[] ToneMap(string key,int generation,int w,int h){
  uint seed=Seed(key,generation);if(cache.TryGetValue((seed,w,h),out var known))return known;
  var tone=ComputeTone(seed,w,h);long size=tone.Length;
  if(size<=1<<20){if(cache.Count>=128||cacheBytes+size>8<<20){cache.Clear();cacheBytes=0;}cache[(seed,w,h)]=tone;cacheBytes+=size;}
  return tone;
 }
 internal static byte[] ComputeTone(uint seed,int w,int h){
  const double KernelReach=1.9,EdgeShare=.30,EdgeFloor=.5,MinFieldMax=.001,MinThreshold=.02;const int Bins=1024;
  var drops=Drops(seed,w,h,out double cover);int n=w*h;var field=new double[n];
  foreach(var drop in drops){
   double reach=drop.R*KernelReach,reach2=reach*reach;int x0=Math.Max(0,(int)Math.Floor(drop.X-reach)),x1=Math.Min(w-1,(int)Math.Ceiling(drop.X+reach)),y0=Math.Max(0,(int)Math.Floor(drop.Y-reach)),y1=Math.Min(h-1,(int)Math.Ceiling(drop.Y+reach));
   for(int y=y0;y<=y1;y++)for(int x=x0;x<=x1;x++){double dx=x+.5-drop.X,dy=y+.5-drop.Y,q=(dx*dx+dy*dy)/reach2;if(q<1){double t=1-q;field[y*w+x]+=t*t*t;}}
  }
  double max=MinFieldMax;foreach(double v in field)if(v>max)max=v;
  var histogram=new int[Bins+1];foreach(double v in field)histogram[Math.Clamp((int)(v/max*Bins),0,Bins)]++;
  double target=cover*n;int above=0,found=0;for(int bin=Bins;bin>=0;bin--){above+=histogram[bin];if(above>=target){found=bin;break;}}
  double threshold=Math.Max((double)found/Bins*max,MinThreshold),blur=EdgeShare*Math.Sqrt((double)w*h),floor=EdgeFloor*threshold;
  var value=new double[n];double low=double.MaxValue,high=double.MinValue;
  for(int y=0;y<h;y++)for(int x=0;x<w;x++){
   double gx=(field[y*w+Math.Min(x+1,w-1)]-field[y*w+Math.Max(x-1,0)])/2,gy=(field[Math.Min(y+1,h-1)*w+x]-field[Math.Max(y-1,0)*w+x])/2;
   double half=Math.Max(Math.Sqrt(gx*gx+gy*gy)*blur,floor),v=Math.Clamp((field[y*w+x]-(threshold-half))/(2*half),0,1);
   value[y*w+x]=v;if(v<low)low=v;if(v>high)high=v;
  }
  double margin=Math.Min(.5-low,high-.5),spread=margin>=.5?1:.5/Math.Max(margin,.05);var tone=new byte[n];
  for(int i=0;i<n;i++){double t=Math.Clamp(.5+(value[i]-.5)*spread,0,1);tone[i]=(byte)Math.Round(t*t*(3-2*t)*255);}
  return tone;
 }
}
// The lit face of section 6.1, bottom to top: soft glow, diagonal LitStart to LitEnd fill, bubbles, top highlight. Content goes above it in the template.
public sealed class LitFace:Grid {
 public static readonly DependencyProperty CornerRadiusProperty=DependencyProperty.Register(nameof(CornerRadius),typeof(CornerRadius),typeof(LitFace),new PropertyMetadata(new CornerRadius(14),Changed));
 public static readonly DependencyProperty GlowReachProperty=DependencyProperty.Register(nameof(GlowReach),typeof(double),typeof(LitFace),new PropertyMetadata(0.0,Changed));
 public static readonly DependencyProperty GlowPeakProperty=DependencyProperty.Register(nameof(GlowPeak),typeof(double),typeof(LitFace),new PropertyMetadata(0.0,Changed));
 public static readonly DependencyProperty HighlightAlphaProperty=DependencyProperty.Register(nameof(HighlightAlpha),typeof(double),typeof(LitFace),new PropertyMetadata(.16,Changed));
 public CornerRadius CornerRadius {get=>(CornerRadius)GetValue(CornerRadiusProperty);set=>SetValue(CornerRadiusProperty,value);}
 public double GlowReach {get=>(double)GetValue(GlowReachProperty);set=>SetValue(GlowReachProperty,value);}
 public double GlowPeak {get=>(double)GetValue(GlowPeakProperty);set=>SetValue(GlowPeakProperty,value);}
 public double HighlightAlpha {get=>(double)GetValue(HighlightAlphaProperty);set=>SetValue(HighlightAlphaProperty,value);}
 readonly SoftGlow glow=new();readonly Border fill=new();readonly LitPattern pattern=new();readonly Border highlight=new();
 static void Changed(DependencyObject d,DependencyPropertyChangedEventArgs e)=>((LitFace)d).Sync();
 // A collapsed face holds no bubble picture, also in the VR copy that is not in a window.
 static LitFace(){VisibilityProperty.OverrideMetadata(typeof(LitFace),new UIPropertyMetadata(Visibility.Visible,(d,e)=>{var face=(LitFace)d;if((Visibility)e.NewValue!=Visibility.Visible)face.pattern.Hide();else{face.NewPattern((Visibility)e.OldValue);face.pattern.InvalidateVisual();}}));}
 // Not lit to lit again: the next bubble pattern. Not while the control is still being built (never laid out), so the first picture after start is generation 0.
 void NewPattern(Visibility old){if(old==Visibility.Visible||TemplatedParent is not FrameworkElement{ActualWidth: >0})return;LitPattern.Bump(pattern.CurrentKey());}
 public LitFace(){
  IsHitTestVisible=false;fill.SetResourceReference(Border.BackgroundProperty,"LitBrush");highlight.BorderThickness=new Thickness(1);
  Children.Add(glow);Children.Add(fill);Children.Add(pattern);Children.Add(highlight);Sync();
 }
 void Sync(){
  var radius=CornerRadius;glow.Radius=radius.TopLeft;glow.Reach=GlowReach;glow.Peak=GlowPeak;glow.Visibility=GlowReach>0&&GlowPeak>0?Visibility.Visible:Visibility.Collapsed;
  fill.CornerRadius=radius;pattern.CornerRadius=radius;highlight.CornerRadius=radius;
  // White at the top, clear after one corner radius.
  var fade=new LinearGradientBrush{MappingMode=BrushMappingMode.Absolute,StartPoint=new Point(0,0),EndPoint=new Point(0,Math.Max(1,radius.TopLeft))};
  fade.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(Math.Clamp(HighlightAlpha,0,1)*255),255,255,255),0));fade.GradientStops.Add(new GradientStop(Color.FromArgb(0,255,255,255),1));fade.Freeze();highlight.BorderBrush=fade;
 }
}
