#include <windows.h>
#include <sddl.h>
#include <openvr_driver.h>
#include <MinHook.h>
#include "Filter.h"
#include <array>
#include <atomic>
#include <chrono>
#include <filesystem>
#include <fstream>
#include <mutex>
#include <string>
#include <thread>
#include <vector>
#include <cstring>
#include <cctype>

namespace {
constexpr uint32_t Magic=0x31544D53, MaxEntries=256;
double Now(){return std::chrono::duration<double>(std::chrono::steady_clock::now().time_since_epoch()).count();}
struct Setting {std::string serial;double position=0,rotation=0;bool enabled=false;};
struct Device {
 std::string serial,name;int32_t kind=0;
 bool connected=false,valid=false,hand=false;double seen=0,motionUntil=0,motionSample=0;uint64_t samples=0;
 std::array<double,3> previousVelocity{},previousAngular{};
 Setting setting;smooth::Filter filter;
};
std::mutex stateMutex;
std::array<Device,vr::k_unMaxTrackedDeviceCount> devices;
std::vector<Setting> settings;
bool enabled=false,adaptiveSmoothing=true;
uint8_t adaptiveSensitivity=100;
std::atomic<bool> stopping=false;
std::atomic<uint32_t> hookCount=0;
std::filesystem::path configPath;
std::wstring pipeName;
std::thread worker;
PSECURITY_DESCRIPTOR securityDescriptor=nullptr;

std::wstring UserSid(){
 HANDLE token=nullptr;
 if(!OpenProcessToken(GetCurrentProcess(),TOKEN_QUERY,&token))return {};
 DWORD n=0;GetTokenInformation(token,TokenUser,nullptr,0,&n);
 std::vector<char> buffer(n);
 if(!GetTokenInformation(token,TokenUser,buffer.data(),n,&n)){CloseHandle(token);return {};}
 LPWSTR text=nullptr;
 ConvertSidToStringSidW(reinterpret_cast<TOKEN_USER*>(buffer.data())->User.Sid,&text);
 std::wstring result=text?text:L"";if(text)LocalFree(text);CloseHandle(token);return result;
}
bool Transfer(HANDLE h,void* data,DWORD size,bool write){
 auto p=static_cast<char*>(data);
 while(size&&!stopping){DWORD n=0;BOOL ok=write?WriteFile(h,p,size,&n,nullptr):ReadFile(h,p,size,&n,nullptr);if(!ok||!n)return false;p+=n;size-=n;}
 return size==0;
}
template<typename T> bool Read(HANDLE h,T& v){return Transfer(h,&v,sizeof(v),false);}
template<typename T> bool Write(HANDLE h,T v){return Transfer(h,&v,sizeof(v),true);}
bool ReadString(HANDLE h,std::string& s){uint32_t n;if(!Read(h,n)||n>1024)return false;s.resize(n);return !n||Transfer(h,s.data(),n,false);}
bool WriteString(HANDLE h,const std::string& s){return Write(h,static_cast<uint32_t>(s.size()))&&(s.empty()||Transfer(h,const_cast<char*>(s.data()),static_cast<DWORD>(s.size()),true));}
void ResolveSettings(){
 for(auto& d:devices){
  Setting next;next.serial=d.serial;
  for(const auto& s:settings)if(s.serial==d.serial){next=s;break;}
  if(next.enabled!=d.setting.enabled||next.position!=d.setting.position||next.rotation!=d.setting.rotation)d.filter.Reset();
  d.setting=next;
 }
}
void LoadConfig(){
 try{
  std::ifstream file(configPath,std::ios::binary);if(!file)return;
  auto get=[&](auto& v){return static_cast<bool>(file.read(reinterpret_cast<char*>(&v),sizeof(v)));};
  uint32_t magic=0,count=0;uint8_t startup=0;
  if(!get(magic)||magic!=Magic||!get(startup)||!get(count)||count>MaxEntries)return;
  std::vector<Setting> loaded;
  for(uint32_t i=0;i<count;i++){
   Setting s;uint32_t n=0;uint8_t on=0;
   if(!get(n)||n==0||n>1024)return;s.serial.resize(n);
   if(!file.read(s.serial.data(),n)||!get(s.position)||!get(s.rotation)||!get(on))return;
   if(!std::isfinite(s.position)||!std::isfinite(s.rotation)||s.position<0||s.rotation<0)return;
   s.enabled=on!=0;loaded.push_back(s);
  }
  // Older desktop builds wrote no mode byte. They can still read the shared prefix.
  uint8_t adaptive=1;
  if(get(adaptive)&&adaptive>1)return;
  uint8_t sensitivity=2;
  if(get(sensitivity)&&(sensitivity<1||sensitivity>3))return;
  uint8_t percentage=0;
  if(get(percentage)&&(percentage<10||percentage>200))return;
  adaptiveSensitivity=percentage?percentage:(sensitivity==1?50:sensitivity==3?200:100);
  settings=std::move(loaded);enabled=startup!=0;
  adaptiveSmoothing=adaptive!=0;
 }catch(...){}
}
void Respond(HANDLE pipe,bool extended=false){
 std::array<Device,vr::k_unMaxTrackedDeviceCount> snapshot;bool active;
 {std::lock_guard lock(stateMutex);snapshot=devices;active=enabled;}
 uint32_t count=0;for(auto& d:snapshot)if(!d.serial.empty())count++;
 if(!Write(pipe,Magic)||!Write(pipe,uint8_t(hookCount>0))||!Write(pipe,uint8_t(active))||!Write(pipe,count))return;
 for(auto& d:snapshot)if(!d.serial.empty()){
  bool recent=Now()-d.seen<2;
  if(!WriteString(pipe,d.serial)||!WriteString(pipe,d.name)||!Write(pipe,d.kind)||
   !Write(pipe,uint8_t(d.connected&&recent))||!Write(pipe,uint8_t(d.valid&&recent))||!Write(pipe,d.samples))return;
  if(extended&&(!Write(pipe,uint8_t(d.hand))||!Write(pipe,uint8_t(d.valid&&recent&&Now()<d.motionUntil))))return;
 }
}
bool ReceiveConfig(HANDLE pipe,bool hasAdaptiveMode,bool hasSensitivity,bool hasPercentage){
 uint8_t on=0,startup=0,adaptive=0,sensitivity=2;uint32_t count=0;
 if(!Read(pipe,on)||!Read(pipe,startup))return false;
 if(hasAdaptiveMode&&(!Read(pipe,adaptive)||adaptive>1))return false;
 if(hasSensitivity&&(!Read(pipe,sensitivity)||sensitivity<1||sensitivity>3))return false;
 uint8_t percentage=0;
 if(hasPercentage&&(!Read(pipe,percentage)||percentage<10||percentage>200))return false;
 if(!Read(pipe,count)||count>MaxEntries)return false;
 std::vector<Setting> updated;
 for(uint32_t i=0;i<count;i++){
  Setting s;uint8_t active=0;
  if(!ReadString(pipe,s.serial)||s.serial.empty()||!Read(pipe,s.position)||!Read(pipe,s.rotation)||!Read(pipe,active))return false;
  if(!std::isfinite(s.position)||!std::isfinite(s.rotation)||s.position<0||s.rotation<0)return false;
  for(const auto& other:updated)if(other.serial==s.serial)return false;
  s.enabled=active!=0;updated.push_back(s);
 }
 std::lock_guard lock(stateMutex);
 bool changed=enabled!=(on!=0);enabled=on!=0;settings=std::move(updated);
 if(hasPercentage)adaptiveSensitivity=percentage;
 else if(hasSensitivity)adaptiveSensitivity=sensitivity==1?50:sensitivity==3?200:100;
 ResolveSettings();if(changed)for(auto& d:devices)d.filter.Reset();
 if(hasAdaptiveMode&&adaptiveSmoothing!=(adaptive!=0)){
  adaptiveSmoothing=adaptive!=0;
  for(auto& d:devices)d.filter.ResetAdaptiveMotion();
 }
 return true;
}
void PipeLoop(){
 SECURITY_ATTRIBUTES sa={sizeof(sa),securityDescriptor,FALSE};
 while(!stopping){
  HANDLE pipe=CreateNamedPipeW(pipeName.c_str(),PIPE_ACCESS_DUPLEX|FILE_FLAG_FIRST_PIPE_INSTANCE,
   PIPE_TYPE_BYTE|PIPE_READMODE_BYTE|PIPE_WAIT|PIPE_REJECT_REMOTE_CLIENTS,1,65536,65536,1000,&sa);
  if(pipe==INVALID_HANDLE_VALUE)break;
  bool connected=ConnectNamedPipe(pipe,nullptr)||GetLastError()==ERROR_PIPE_CONNECTED;
  if(connected&&!stopping){
   uint32_t magic=0,op=0;
   if(Read(pipe,magic)&&magic==Magic&&Read(pipe,op)){
    if(op==1||op==3||op==5||op==7||op==9)Respond(pipe,op!=1);
    else if((op==2||op==4||op==6||op==8||op==10)&&ReceiveConfig(pipe,op>=6,op==8,op==10))Respond(pipe,op!=2);
   }
  }
  if(connected&&!stopping)FlushFileBuffers(pipe);
  DisconnectNamedPipe(pipe);CloseHandle(pipe);
 }
}
using PoseFn=void(*)(void*,uint32_t,const vr::DriverPose_t&,uint32_t);
using GenericFn=void*(*)(void*,const char*,vr::EVRInitError*);
struct HostHook{void* target=nullptr;PoseFn original=nullptr;};
std::array<HostHook,4> hostHooks;
GenericFn originalGeneric=nullptr;
void* genericTarget=nullptr;
std::mutex hookMutex;
bool minhookOwned=false;
void Process(uint32_t index,vr::DriverPose_t& pose){
 if(index>=devices.size())return;
 std::lock_guard lock(stateMutex);
 auto& d=devices[index];double now=Now(),gap=now-d.seen;
 if(pose.deviceIsConnected&&pose.poseIsValid&&d.valid&&d.connected&&gap>0&&gap<0.2){
  double speed2=0,previous2=0,dot=0,angular2=0,previousAngular2=0,angularDot=0;
  for(int i=0;i<3;i++){speed2+=pose.vecVelocity[i]*pose.vecVelocity[i];previous2+=d.previousVelocity[i]*d.previousVelocity[i];dot+=pose.vecVelocity[i]*d.previousVelocity[i];angular2+=pose.vecAngularVelocity[i]*pose.vecAngularVelocity[i];previousAngular2+=d.previousAngular[i]*d.previousAngular[i];angularDot+=pose.vecAngularVelocity[i]*d.previousAngular[i];}
  if((speed2>0.09&&previous2>0.09&&dot<-0.04)||(angular2>4&&previousAngular2>4&&angularDot<-1))d.motionUntil=now+0.15;
 }
 // Keep a short velocity history: reversals usually span multiple driver samples.
 if(gap<=0||gap>0.2||now-d.motionSample>=0.06){for(int i=0;i<3;i++){d.previousVelocity[i]=pose.vecVelocity[i];d.previousAngular[i]=pose.vecAngularVelocity[i];}d.motionSample=now;}
 if(!pose.deviceIsConnected||!pose.poseIsValid)d.motionUntil=0;
 d.connected=pose.deviceIsConnected;d.valid=pose.poseIsValid;d.seen=now;d.samples++;
 if(enabled&&d.setting.enabled&&!d.serial.empty())d.filter.Apply(pose,d.seen,d.setting.position,d.setting.rotation,adaptiveSmoothing,adaptiveSensitivity);
 else d.filter.Reset();
}
template<size_t I>void PoseDetour(void* self,uint32_t index,const vr::DriverPose_t& input,uint32_t size){
 if(size!=sizeof(vr::DriverPose_t)){hostHooks[I].original(self,index,input,size);return;}
 auto pose=input;
 try{Process(index,pose);}catch(...){pose=input;}
 hostHooks[I].original(self,index,pose,size);
}
PoseFn detours[]={PoseDetour<0>,PoseDetour<1>,PoseDetour<2>,PoseDetour<3>};
void InstallHost(void* host){
 if(!host)return;
 std::lock_guard lock(hookMutex);
 void* target=(*reinterpret_cast<void***>(host))[1];
 for(auto& h:hostHooks)if(h.target==target)return;
 for(size_t i=0;i<hostHooks.size();i++)if(!hostHooks[i].target){
  auto& h=hostHooks[i];
  if(MH_CreateHook(target,reinterpret_cast<void*>(detours[i]),reinterpret_cast<void**>(&h.original))!=MH_OK)return;
  h.target=target;
  if(MH_EnableHook(target)==MH_OK)hookCount++;
  else{MH_RemoveHook(target);h={};}
  return;
 }
}
void* GenericDetour(void* self,const char* version,vr::EVRInitError* error){
 void* result=originalGeneric(self,version,error);
 if(version&&(std::strcmp(version,"IVRServerDriverHost_005")==0||std::strcmp(version,"IVRServerDriverHost_006")==0))InstallHost(result);
 return result;
}
class Provider final:public vr::IServerTrackedDeviceProvider{
 double lastEnumeration=0;
public:
 vr::EVRInitError Init(vr::IVRDriverContext* context) override{
  VR_INIT_SERVER_DRIVER_CONTEXT(context);
  auto sid=UserSid();if(sid.empty())return vr::VRInitError_Driver_Failed;
  pipeName=L"\\\\.\\pipe\\SmoothTracking-v1-"+sid;
  std::wstring acl=L"D:P(A;;GA;;;SY)(A;;GA;;;"+sid+L")";
  if(!ConvertStringSecurityDescriptorToSecurityDescriptorW(acl.c_str(),SDDL_REVISION_1,&securityDescriptor,nullptr))return vr::VRInitError_Driver_Failed;
  try{
   // The DLL sits in <root>\app\driver\bin\win64; driver.bin is in <root>, five levels up.
   HMODULE self=nullptr;
   if(!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,reinterpret_cast<LPCWSTR>(&GenericDetour),&self))throw 0;
   std::wstring module(MAX_PATH,L'\0');DWORD n=0;
   for(;;){
    n=GetModuleFileNameW(self,module.data(),static_cast<DWORD>(module.size()));
    if(n==0)throw 0;
    if(n<module.size())break;
    if(module.size()>=32768)throw 0;
    module.resize(module.size()*2);
   }
   module.resize(n);
   configPath=std::filesystem::path(module).parent_path().parent_path().parent_path().parent_path().parent_path()/L"driver.bin";
  }catch(...){LocalFree(securityDescriptor);securityDescriptor=nullptr;return vr::VRInitError_Driver_Failed;}
  LoadConfig();stopping=false;
  auto status=MH_Initialize();minhookOwned=status==MH_OK;
  if(status!=MH_OK&&status!=MH_ERROR_ALREADY_INITIALIZED){Cleanup();return vr::VRInitError_Driver_Failed;}
  genericTarget=(*reinterpret_cast<void***>(context))[0];
  if(MH_CreateHook(genericTarget,reinterpret_cast<void*>(GenericDetour),reinterpret_cast<void**>(&originalGeneric))!=MH_OK){genericTarget=nullptr;Cleanup();return vr::VRInitError_Driver_Failed;}
  if(MH_EnableHook(genericTarget)!=MH_OK){Cleanup();return vr::VRInitError_Driver_Failed;}
  vr::EVRInitError error;
  InstallHost(context->GetGenericInterface("IVRServerDriverHost_006",&error));
  InstallHost(context->GetGenericInterface("IVRServerDriverHost_005",&error));
  if(!hookCount){Cleanup();return vr::VRInitError_Driver_Failed;}
  try{worker=std::thread(PipeLoop);}catch(...){Cleanup();return vr::VRInitError_Driver_Failed;}
  vr::VRDriverLog()->Log("OVR Tracker Smoothing 0.3.0 initialized");
  return vr::VRInitError_None;
 }
 void Cleanup() override{
  stopping=true;
  if(worker.joinable()){
   // Cancel a pending read/connect without waiting for a client to cooperate.
   // Retry briefly to cover the interval before the worker enters a blocking call.
   for(int i=0;i<100;i++){
    CancelSynchronousIo(worker.native_handle());
    HANDLE wake=CreateFileW(pipeName.c_str(),GENERIC_READ|GENERIC_WRITE,0,nullptr,OPEN_EXISTING,0,nullptr);
    if(wake!=INVALID_HANDLE_VALUE)CloseHandle(wake);
    if(workerDone())break;
    std::this_thread::sleep_for(std::chrono::milliseconds(5));
   }
   CancelSynchronousIo(worker.native_handle());worker.join();
  }
  {
   std::lock_guard lock(hookMutex);
   if(genericTarget)MH_DisableHook(genericTarget);
   for(auto& h:hostHooks)if(h.target)MH_DisableHook(h.target);
   // Let detours already running drain; `original` stays valid for them.
   std::this_thread::sleep_for(std::chrono::milliseconds(20));
   if(genericTarget){MH_RemoveHook(genericTarget);genericTarget=nullptr;}
   for(auto& h:hostHooks)if(h.target){MH_RemoveHook(h.target);h.target=nullptr;}
  }
  hookCount=0;if(minhookOwned){MH_Uninitialize();minhookOwned=false;}
  if(securityDescriptor){LocalFree(securityDescriptor);securityDescriptor=nullptr;}
  VR_CLEANUP_SERVER_DRIVER_CONTEXT();
 }
 bool workerDone(){return WaitForSingleObject(worker.native_handle(),0)==WAIT_OBJECT_0;}
 const char* const* GetInterfaceVersions() override{return vr::k_InterfaceVersions;}
 void RunFrame() override{
  if(Now()-lastEnumeration<1)return;lastEnumeration=Now();
  // Property queries are outside the tracking callback and the data lock.
  struct Meta{std::string serial,name;int32_t kind=0;bool hand=false;};std::array<Meta,vr::k_unMaxTrackedDeviceCount> meta;
  for(uint32_t i=0;i<meta.size();i++){
   auto container=vr::VRProperties()->TrackedDeviceToPropertyContainer(i);
   if(container==vr::k_ulInvalidPropertyContainer)continue;
   vr::ETrackedPropertyError error;
   meta[i].serial=vr::VRProperties()->GetStringProperty(container,vr::Prop_SerialNumber_String,&error);
   if(error!=vr::TrackedProp_Success){meta[i].serial.clear();continue;}
   meta[i].name=vr::VRProperties()->GetStringProperty(container,vr::Prop_ModelNumber_String);
   meta[i].kind=vr::VRProperties()->GetInt32Property(container,vr::Prop_DeviceClass_Int32);
   std::string type=meta[i].name+" "+vr::VRProperties()->GetStringProperty(container,vr::Prop_ControllerType_String)+" "+vr::VRProperties()->GetStringProperty(container,vr::Prop_InputProfilePath_String);
   for(auto& c:type)c=static_cast<char>(std::tolower(static_cast<unsigned char>(c)));
   meta[i].hand=type.find("hand")!=std::string::npos;
  }
  std::lock_guard lock(stateMutex);
  for(size_t i=0;i<meta.size();i++){
   auto& d=devices[i];auto& m=meta[i];
   if(d.serial!=m.serial){d.filter.Reset();d.samples=0;d.connected=false;d.valid=false;d.motionUntil=0;d.motionSample=0;d.previousVelocity={};d.previousAngular={};}
   d.serial=m.serial;d.name=m.name;d.kind=m.kind;d.hand=m.hand;
  }
  ResolveSettings();
 }
 bool ShouldBlockStandbyMode() override{return false;}
 void EnterStandby() override{std::lock_guard lock(stateMutex);for(auto& d:devices)d.filter.Reset();}
 void LeaveStandby() override{}
};
Provider provider;
}
extern "C" __declspec(dllexport) void* HmdDriverFactory(const char* name,int* error){
 if(name&&std::strcmp(name,vr::IServerTrackedDeviceProvider_Version)==0)return &provider;
 if(error)*error=vr::VRInitError_Init_InterfaceNotFound;return nullptr;
}
