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
 internal static void ResetProtocol(){protocol=Protocol.Percentage;retryExtended=default;}
 // The pipe closed before the reply's first field (the Magic) arrived: what an older driver does with a request it does not know. A reply cut off later was understood and must not be re-sent at a lower level.
 sealed class DriverClosedException:IOException{public DriverClosedException(Exception inner):base("The driver closed the connection without replying",inner){}}
 public static async Task<DriverStatus> ExchangeAsync(bool? enabled=null,bool startup=false,List<DeviceSetting>? settings=null,bool adaptiveSmoothing=true,byte adaptiveSensitivity=100){
  if(DateTime.UtcNow>=retryExtended)protocol=Protocol.Percentage;
  // A closed pipe only means "older driver" once a lower level actually works; otherwise the level from before this call is restored.
  var entry=protocol;var pipeName=PipeNameOverride??("SmoothTracking-v1-"+UserSid);using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(2));
  while(true){
   try{var status=await ExchangeCore(enabled,startup,settings,adaptiveSmoothing,adaptiveSensitivity,protocol,pipeName,timeout.Token);if(protocol<entry)retryExtended=DateTime.UtcNow.AddSeconds(5);return status;}
   catch(DriverClosedException)when(protocol>Protocol.Legacy){protocol--;}
   catch{protocol=entry;throw;}
  }
 }
 static async Task<DriverStatus> ExchangeCore(bool? enabled,bool startup,List<DeviceSetting>? settings,bool adaptiveSmoothing,byte adaptiveSensitivity,Protocol version,string pipeName,CancellationToken token){
  bool extended=version>=Protocol.Motion;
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
  using var pipe=new NamedPipeClientStream(".",pipeName,
   PipeDirection.InOut,PipeOptions.Asynchronous);
  await pipe.ConnectAsync(token).ConfigureAwait(false);
  await pipe.WriteAsync(payload.ToArray(),token).ConfigureAwait(false);
  await pipe.FlushAsync(token).ConfigureAwait(false);
  var reader=new BufferedStream(pipe,8192); // not disposed on purpose: its Dispose flushes, and on a closed pipe that throws IOException over the EndOfStreamException the caller relies on
  async Task<byte[]> Bytes(int n){var b=new byte[n];await reader.ReadExactlyAsync(b,token).ConfigureAwait(false);return b;}
  async Task<uint> U32()=>BitConverter.ToUInt32(await Bytes(4).ConfigureAwait(false));
  async Task<bool> Bool()=>(await Bytes(1).ConfigureAwait(false))[0]!=0;
  async Task<string> Text(){uint n=await U32().ConfigureAwait(false);if(n>4096)throw new InvalidDataException("Driver text exceeds protocol limit");return Encoding.UTF8.GetString(await Bytes((int)n).ConfigureAwait(false));}
  uint magic;try{magic=await U32().ConfigureAwait(false);}catch(EndOfStreamException e){throw new DriverClosedException(e);}if(magic!=Magic)throw new InvalidDataException("Unsupported driver response");
  bool hooked=await Bool().ConfigureAwait(false),active=await Bool().ConfigureAwait(false);uint count=await U32().ConfigureAwait(false);
  if(count>64)throw new InvalidDataException("Too many devices");
  var devices=new List<LiveDevice>();
  for(uint i=0;i<count;i++){var serial=await Text().ConfigureAwait(false);var name=await Text().ConfigureAwait(false);int kind=unchecked((int)await U32().ConfigureAwait(false));bool connected=await Bool().ConfigureAwait(false),valid=await Bool().ConfigureAwait(false);ulong samples=BitConverter.ToUInt64(await Bytes(8).ConfigureAwait(false));bool hand=extended&&await Bool().ConfigureAwait(false),shake=extended&&await Bool().ConfigureAwait(false);devices.Add(new(serial,name,kind,connected,valid,samples,hand,shake));}
  return new(hooked,active,devices);
 }
 static void WriteText(BinaryWriter w,string value){var b=Encoding.UTF8.GetBytes(value);w.Write((uint)b.Length);w.Write(b);}
}
