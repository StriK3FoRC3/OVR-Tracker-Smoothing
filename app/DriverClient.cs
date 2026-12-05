using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SmoothTracking;
public sealed record LiveDevice(string Serial,string Name,int Kind,bool Connected,bool Valid,ulong Samples,bool IsHand=false,bool Shaking=false);
public sealed record DriverStatus(bool Hooked,bool Enabled,List<LiveDevice> Devices);
public static class DriverClient {
 internal static string? PipeNameOverride;
 static readonly string UserSid=GetSid();
 static string GetSid(){using var identity=WindowsIdentity.GetCurrent();return identity.User!.Value;}
 const uint Magic=0x31544D53;
 enum Protocol { Legacy, Motion, Adaptive, Sensitivity, Percentage }
 static Protocol protocol=Protocol.Percentage;
 static DateTime retryExtended;
 public static bool SensitivityAvailable=>protocol==Protocol.Percentage;
 public static async Task<DriverStatus> ExchangeAsync(bool? enabled=null,bool startup=false,List<DeviceSetting>? settings=null,bool adaptiveSmoothing=true,byte adaptiveSensitivity=100){
  if(DateTime.UtcNow>=retryExtended)protocol=Protocol.Percentage;
  while(true){
   try{return await ExchangeCore(enabled,startup,settings,adaptiveSmoothing,adaptiveSensitivity,protocol);}
   catch(EndOfStreamException)when(protocol>Protocol.Legacy){
    protocol--;
    retryExtended=DateTime.UtcNow.AddSeconds(5);
   }
  }
 }
 static async Task<DriverStatus> ExchangeCore(bool? enabled,bool startup,List<DeviceSetting>? settings,bool adaptiveSmoothing,byte adaptiveSensitivity,Protocol version){
  bool extended=version>=Protocol.Motion;
  using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(2));
  using var pipe=new NamedPipeClientStream(".", PipeNameOverride??("SmoothTracking-v1-"+UserSid),
   PipeDirection.InOut,PipeOptions.Asynchronous);
  await pipe.ConnectAsync(timeout.Token);
  using var payload=new MemoryStream();
  using(var w=new BinaryWriter(payload,Encoding.UTF8,true)){
   w.Write(Magic);w.Write(1u+2u*(uint)version+(enabled.HasValue?1u:0u));
   if(enabled.HasValue){
    w.Write(enabled.Value);w.Write(startup);
    if(version>=Protocol.Adaptive)w.Write(adaptiveSmoothing);
    if(version==Protocol.Sensitivity)w.Write((byte)(adaptiveSensitivity<75?1:adaptiveSensitivity>=150?3:2));
    if(version==Protocol.Percentage)w.Write(adaptiveSensitivity);
    w.Write((uint)settings!.Count);
    foreach(var d in settings){
     WriteText(w,d.Serial);w.Write(d.PositionMs);w.Write(d.RotationMs);w.Write(d.Enabled);
    }
   }
  }
  await pipe.WriteAsync(payload.ToArray(),timeout.Token);
  await pipe.FlushAsync(timeout.Token);
  async Task<byte[]> Bytes(int n){var b=new byte[n];await pipe.ReadExactlyAsync(b,timeout.Token);return b;}
  async Task<uint> U32()=>BitConverter.ToUInt32(await Bytes(4));
  async Task<bool> Bool()=>(await Bytes(1))[0]!=0;
  async Task<string> Text(){uint n=await U32();if(n>4096)throw new InvalidDataException("Driver text exceeds protocol limit");return Encoding.UTF8.GetString(await Bytes((int)n));}
  if(await U32()!=Magic)throw new InvalidDataException("Unsupported driver response");
  bool hooked=await Bool(),active=await Bool();uint count=await U32();
  if(count>64)throw new InvalidDataException("Too many devices");
  var devices=new List<LiveDevice>();
  for(uint i=0;i<count;i++){var serial=await Text();var name=await Text();int kind=unchecked((int)await U32());bool connected=await Bool(),valid=await Bool();ulong samples=BitConverter.ToUInt64(await Bytes(8));bool hand=extended&&await Bool(),shake=extended&&await Bool();devices.Add(new(serial,name,kind,connected,valid,samples,hand,shake));}
  return new(hooked,active,devices);
 }
 static void WriteText(BinaryWriter w,string value){var b=Encoding.UTF8.GetBytes(value);w.Write((uint)b.Length);w.Write(b);}
}
