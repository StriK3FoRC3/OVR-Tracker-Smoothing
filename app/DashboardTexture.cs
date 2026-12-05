using System;
using System.IO;
using System.Runtime.InteropServices;
namespace SmoothTracking;
internal sealed class DashboardTexture:IDisposable {
 IntPtr handle;
 public IntPtr LastTexture {get;private set;}
 [DllImport("OVR Tracker Smoothing.Graphics.dll",CallingConvention=CallingConvention.Cdecl)]static extern int ST_ReadPixel(IntPtr handle,IntPtr view,out uint pixel);
 public uint ReadPixel(IntPtr view){if(ST_ReadPixel(handle,view,out var pixel)==0)throw new IOException("Compositor GPU readback failed.");return pixel;}
 [DllImport("OVR Tracker Smoothing.Graphics.dll",CallingConvention=CallingConvention.Cdecl)]static extern IntPtr ST_Create(int adapter,uint width,uint height);
 [DllImport("OVR Tracker Smoothing.Graphics.dll",CallingConvention=CallingConvention.Cdecl)]static extern IntPtr ST_Upload(IntPtr handle,IntPtr pixels,uint stride);
 [DllImport("OVR Tracker Smoothing.Graphics.dll",CallingConvention=CallingConvention.Cdecl)]static extern void ST_Destroy(IntPtr handle);
 public DashboardTexture(int adapter,int width,int height){handle=ST_Create(adapter,(uint)width,(uint)height);if(handle==IntPtr.Zero)throw new IOException("Could not create dashboard GPU textures.");}
 public IntPtr Upload(IntPtr pixels,int stride){var texture=ST_Upload(handle,pixels,(uint)stride);if(texture==IntPtr.Zero)throw new IOException("Dashboard GPU upload failed or timed out.");LastTexture=texture;return texture;}
 public void Dispose(){if(handle!=IntPtr.Zero){ST_Destroy(handle);handle=IntPtr.Zero;}}
}
