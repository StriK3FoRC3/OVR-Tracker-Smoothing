using System;
using System.Windows;
using System.Windows.Media;
namespace SmoothTracking;
// Soft glass icons: stroked outline shapes in a 24-unit box (stroke 2, round caps and joins, no fill). Ported from Space Control GlassIcons.
internal static class GlassIcons {
 static Geometry Group(params Geometry[] parts){var g=new GeometryGroup();foreach(var part in parts)g.Children.Add(part);g.Freeze();return g;}
 static Geometry P(string text){var g=Geometry.Parse(text);g.Freeze();return g;}
 static Geometry Circle(double x,double y,double r){var g=new EllipseGeometry(new Point(x,y),r,r);g.Freeze();return g;}
 static Geometry Rounded(double x,double y,double w,double h,double r){var g=new RectangleGeometry(new Rect(x,y,w,h),r,r);g.Freeze();return g;}
 static Geometry Curve(Point[] pts,double tension){
  var figure=new PathFigure{StartPoint=pts[0]};
  for(int i=0;i<pts.Length-1;i++){
   var p0=pts[Math.Max(i-1,0)];var p1=pts[i];var p2=pts[i+1];var p3=pts[Math.Min(i+2,pts.Length-1)];
   figure.Segments.Add(new BezierSegment(new Point(p1.X+tension*(p2.X-p0.X)/3,p1.Y+tension*(p2.Y-p0.Y)/3),new Point(p2.X-tension*(p3.X-p1.X)/3,p2.Y-tension*(p3.Y-p1.Y)/3),p2,true));
  }
  var g=new PathGeometry();g.Figures.Add(figure);g.Freeze();return g;
 }
 public static Geometry Controller{get;}=Group(Rounded(3,7,18,11,5),P("M8 10v5M5.5 12.5h5"),Circle(16,11.5,1.1),Circle(18,14,1.1));
 public static Geometry List{get;}=P("M9 6h12M9 12h12M9 18h12M3.5 6h1M3.5 12h1M3.5 18h1");
 public static Geometry Gear{get;}=Group(Circle(12,12,3),P("M12 2.5v3M12 18.5v3M2.5 12h3M18.5 12h3M5.3 5.3l2.1 2.1M16.6 16.6l2.1 2.1M5.3 18.7l2.1-2.1M16.6 7.4l2.1-2.1"));
 public static Geometry ChevronLeft{get;}=P("M15 5l-7 7 7 7");
 public static Geometry ChevronRight{get;}=P("M9 5l7 7-7 7");
 public static Geometry Check{get;}=P("M5 12.5l4.5 4.5L19 7.5");
 public static Geometry Palette{get;}=Group(Circle(12,12,9),P("M8 10v.2M12 7.5v.2M16 10v.2M8.5 15v.2"));
 public static Geometry Trash{get;}=P("M4 7h16M9 7V4h6v3M6 7l1 13h10l1-13M10 11v5M14 11v5");
 public static Geometry Headset{get;}=Group(Rounded(2,7,20,10,4),P("M12 7v4M9 17l1.5-3h3l1.5 3"));
 public static Geometry Wave{get;}=Curve([new Point(2,12),new Point(5,5),new Point(8,12),new Point(11,19),new Point(14,12),new Point(17,5),new Point(20,12),new Point(22,15)],.5);
 public static Geometry Window{get;}=Group(Rounded(3,4,18,16,3),P("M3 9h18M6.5 6.5h.2"));
 public static Geometry Plus{get;}=P("M12 5v14M5 12h14");
}
