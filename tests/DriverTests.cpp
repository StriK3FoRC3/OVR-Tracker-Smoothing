// Short connection deadline keeps the stalled-client tests fast; one test makes it long to prove Cleanup never waits for it.
#include <atomic>
std::atomic<unsigned> pipeDeadlineMs=300;
#define SMOOTH_PIPE_DEADLINE_MS pipeDeadlineMs
#define SMOOTH_PIPE_PREFIX L"\\\\.\\pipe\\SmoothTracking-native-test-"
#include "../driver/Driver.cpp"
#include <cstdlib>
#include <iostream>
#include <stdexcept>
void check(bool value,const char* name){if(!value)throw std::runtime_error(name);}
HANDLE Connect(){
 // Busy while another client holds the single instance, so the bound covers a full deadline plus a retry.
 for(int i=0;i<300;i++){
  HANDLE h=CreateFileW(pipeName.c_str(),GENERIC_READ|GENERIC_WRITE,0,nullptr,OPEN_EXISTING,0,nullptr);
  if(h!=INVALID_HANDLE_VALUE)return h;
  std::this_thread::sleep_for(std::chrono::milliseconds(10));
 }
 throw std::runtime_error("pipe did not start");
}
struct FakeHost {
 virtual void Reserved(){}
 __declspec(noinline) virtual void Update(uint32_t,const vr::DriverPose_t& input,uint32_t){last=input;calls++;}
 vr::DriverPose_t last{};uint64_t calls=0;
};
// The original pose function blocks until released, so a detour stays in flight.
struct BlockingHost {
 virtual void Reserved(){}
 __declspec(noinline) virtual void Update(uint32_t,const vr::DriverPose_t&,uint32_t){SetEvent(entered);WaitForSingleObject(release,10000);calls++;}
 HANDLE entered=CreateEventW(nullptr,TRUE,FALSE,nullptr),release=CreateEventW(nullptr,TRUE,FALSE,nullptr);std::atomic<uint64_t> calls=0;
};
struct FakeLog:vr::IVRDriverLog {
 std::mutex m;std::vector<std::string> lines;
 void Log(const char* text) override{std::lock_guard l(m);lines.push_back(text);}
 bool Has(const std::string& text){std::lock_guard l(m);for(auto& s:lines)if(s.find(text)!=std::string::npos)return true;return false;}
 bool WaitFor(const std::string& text,int ms){for(auto until=GetTickCount64()+ms;GetTickCount64()<until;Sleep(5))if(Has(text))return true;return Has(text);}
 void Clear(){std::lock_guard l(m);lines.clear();}
};
struct FakeContext:vr::IVRDriverContext {
 __declspec(noinline) void* GetGenericInterface(const char* version,vr::EVRInitError* error) override{
  if(error)*error=vr::VRInitError_None;
  if(gate&&std::strcmp(version,"IVRServerDriverHost_005")==0){SetEvent(gateEntered);WaitForSingleObject(gate,10000);return late;}
  if(std::strcmp(version,vr::IVRDriverLog_Version)==0)return &log;
  if(std::strncmp(version,"IVRServerDriverHost_",20)==0)return host;
  return &unused;
 }
 vr::DriverHandle_t GetDriverHandle() override{return 1;}
 FakeLog log;uint64_t unused=0;void* host=&unused;void* late=nullptr;HANDLE gate=nullptr,gateEntered=nullptr;
};
FakeContext context;
int main(){
 try{
  configPath=std::filesystem::current_path()/"startup-test.bin";
  {
   std::ofstream file(configPath,std::ios::binary);
   auto put=[&](const auto& v){file.write(reinterpret_cast<const char*>(&v),sizeof(v));};
   put(Magic);put(uint8_t(1));put(uint32_t(1));std::string serial="LHR-ONE";
   put(uint32_t(serial.size()));file.write(serial.data(),serial.size());put(1e12);put(25.0);put(uint8_t(1));
  }
  LoadConfig();check(enabled&&adaptiveSmoothing&&settings.size()==1&&settings[0].position==1e12,"legacy startup profile defaults to adaptive");
  {
   std::fstream file(configPath,std::ios::binary|std::ios::in|std::ios::out);file.seekp(sizeof(Magic));char off=0;file.write(&off,1);
  }
  LoadConfig();check(!enabled&&settings[0].rotation==25,"startup disabled honors profile");
  {
   std::ofstream file(configPath,std::ios::binary|std::ios::app);
   file.put(0);
  }
  LoadConfig();check(!adaptiveSmoothing,"adaptive mode restored from startup file");
  std::filesystem::remove(configPath);
  // SteamVR's "held in hand" tracker profiles must not turn a tracker into a hand.
  check(!IsHand(3,"VIVE Tracker Pro MV vive_tracker_handed /input/vive_tracker_handed_profile.json")&&!IsHand(3,"Tundra Tracker tundra_tracker_handed /input/tundra_tracker_handed_profile.json"),"handed trackers are not hands");
  check(IsHand(2,"Hand Tracking hand_tracking /input/hand_tracking_profile.json")&&IsHand(2,"VIVE Tracker vive_tracker_handed x")&&!IsHand(2,"Knuckles Right knuckles /input/index_controller_profile.json"),"other classes keep the name rule");
  pipeName=L"\\\\.\\pipe\\SmoothTracking-native-test-"+std::to_wstring(GetCurrentProcessId());
  devices[1].serial="LHR-ONE";devices[1].name="Test tracker";devices[1].kind=3;
  devices[1].connected=true;devices[1].valid=true;devices[1].seen=Now();
  check(vr::InitServerDriverContext(&context)==vr::VRInitError_None,"fake driver context");
  // Another process holds the pipe name: the driver logs once, retries and comes up once the name is free.
  HANDLE squatter=CreateNamedPipeW(pipeName.c_str(),PIPE_ACCESS_DUPLEX|FILE_FLAG_FIRST_PIPE_INSTANCE,PIPE_TYPE_BYTE|PIPE_WAIT|PIPE_REJECT_REMOTE_CLIENTS,1,0,0,0,nullptr);
  check(squatter!=INVALID_HANDLE_VALUE,"test holds the pipe name");
  stopping=false;check(StartPipe(),"pipe thread start");
  check(context.log.WaitFor("settings pipe unavailable (error ",3000),"failed pipe creation is logged");
  auto started=Now();provider.Cleanup();check(Now()-started<0.4,"Cleanup is prompt while the pipe retries");
  check(vr::InitServerDriverContext(&context)==vr::VRInitError_None,"fake driver context again");context.log.Clear();
  hookCount=1;stopping=false;check(StartPipe(),"pipe thread restart");
  check(context.log.WaitFor("settings pipe unavailable (error ",3000),"failed pipe creation is logged again");
  Sleep(700);CloseHandle(squatter); // spans more than one retry, which must not log again
  HANDLE client=Connect();
  {
   uint32_t magic=0;check(Write(client,Magic)&&Write(client,uint32_t(1))&&Read(client,magic)&&magic==Magic,"pipe served after the name was released");CloseHandle(client);
   std::lock_guard l(context.log.m);check(context.log.lines.size()==2&&context.log.lines[1].find("available again")!=std::string::npos,"one line per failure streak and one on recovery");
  }
  client=Connect();
  check(Write(client,Magic)&&Write(client,uint32_t(2)),"request");
  check(Write(client,uint8_t(1))&&Write(client,uint8_t(1))&&Write(client,uint32_t(1)),"header");
  check(WriteString(client,"LHR-ONE")&&Write(client,1e12)&&Write(client,25.0)&&Write(client,uint8_t(1)),"uncapped settings");
  uint32_t magic=0,count=0;uint8_t hooked=0,on=0;
  check(Read(client,magic)&&magic==Magic&&Read(client,hooked)&&Read(client,on)&&Read(client,count),"response");
  check(hooked&&on&&count==1,"response status");
  std::string serial,name;int32_t kind;uint8_t connected,valid;uint64_t samples;
  check(ReadString(client,serial)&&ReadString(client,name)&&Read(client,kind)&&Read(client,connected)&&Read(client,valid)&&Read(client,samples),"response device");
  check(serial=="LHR-ONE"&&kind==3&&connected&&valid,"device metadata");
  CloseHandle(client);
  {
   std::lock_guard lock(stateMutex);
   check(enabled&&!adaptiveSmoothing&&devices[1].setting.position==1e12&&devices[1].setting.rotation==25,"legacy request maps serials and preserves adaptive mode");
  }
  auto p=vr::DriverPose_t{};p.deviceIsConnected=true;p.poseIsValid=true;p.result=vr::TrackingResult_Running_OK;p.qRotation={1,0,0,0};
  Process(1,p);std::this_thread::sleep_for(std::chrono::milliseconds(2));p.vecPosition[0]=1;Process(1,p);
  check(p.vecPosition[0]>0&&p.vecPosition[0]<1e-6,"hook path filters pose");
  {auto q=p;rescan=false;Process(2,q);bool first=rescan;rescan=false;Process(2,q);check(first&&!rescan,"a slot that connects triggers one early serial scan");}
  client=Connect();
  check(Write(client,Magic)&&Write(client,uint32_t(6)),"adaptive apply request");
  check(Write(client,uint8_t(1))&&Write(client,uint8_t(1))&&Write(client,uint8_t(1))&&Write(client,uint32_t(1)),"adaptive apply header");
  check(WriteString(client,"LHR-ONE")&&Write(client,1e12)&&Write(client,25.0)&&Write(client,uint8_t(1)),"adaptive apply device settings");
  check(Read(client,magic)&&magic==Magic&&Read(client,hooked)&&Read(client,on)&&Read(client,count),"adaptive apply response");
  CloseHandle(client);
  {
   std::lock_guard lock(stateMutex);
   check(adaptiveSmoothing&&devices[1].filter.ready,"live adaptive switch preserves filtered pose");
  }
  {
   std::lock_guard lock(stateMutex);enabled=false;
  }
  p.vecPosition[0]=5;Process(1,p);check(p.vecPosition[0]==5,"global bypass");
  // Motion detection uses raw velocity before smoothing and remains active while bypassed.
  {std::lock_guard lock(stateMutex);devices[1].motionSample=0;devices[1].hand=true;}
  p.vecVelocity[0]=1;Process(1,p);std::this_thread::sleep_for(std::chrono::milliseconds(2));p.vecVelocity[0]=-1;Process(1,p);
  check(devices[1].motionUntil>Now(),"raw shake reversal identified");
  client=Connect();Write(client,Magic);Write(client,uint32_t(3));
  check(Read(client,magic)&&Read(client,hooked)&&Read(client,on)&&Read(client,count),"extended response header");
  uint8_t hand=0,shaking=0;
  check(ReadString(client,serial)&&ReadString(client,name)&&Read(client,kind)&&Read(client,connected)&&Read(client,valid)&&Read(client,samples)&&Read(client,hand)&&Read(client,shaking),"extended device telemetry");
  check(hand&&shaking,"hand classification and shake flag transmitted");CloseHandle(client);
  // The telemetry flag must clear promptly once reversals stop.
  std::this_thread::sleep_for(std::chrono::milliseconds(180));
  client=Connect();Write(client,Magic);Write(client,uint32_t(3));
  check(Read(client,magic)&&Read(client,hooked)&&Read(client,on)&&Read(client,count),"expired motion response header");
  check(ReadString(client,serial)&&ReadString(client,name)&&Read(client,kind)&&Read(client,connected)&&Read(client,valid)&&Read(client,samples)&&Read(client,hand)&&Read(client,shaking),"expired motion telemetry");
  check(!shaking,"shake flag clears within 180 ms after last reversal");CloseHandle(client);
  // Reject a malformed request without changing live settings.
  client=Connect();Write(client,Magic);Write(client,uint32_t(2));Write(client,uint8_t(0));Write(client,uint8_t(0));Write(client,uint32_t(1));
  WriteString(client,"LHR-ONE");Write(client,-1.0);Write(client,0.0);Write(client,uint8_t(1));
  char byte;DWORD received;ReadFile(client,&byte,1,&received,nullptr);CloseHandle(client);
  check(settings.size()==1&&settings[0].position==1e12,"malformed config rejected atomically");
  // Newer ops round trip: 7 and 9 read, 8 sets the sensitivity level, 10 the percentage.
  auto exchange=[&](uint32_t op,auto&& body){
   HANDLE c=Connect();check(Write(c,Magic)&&Write(c,op),"op request");body(c);
   uint32_t m=0,n=0;uint8_t h=0,o=1,cn,v,hd,sh;std::string s,nm;int32_t k;uint64_t sm;
   check(Read(c,m)&&m==Magic&&Read(c,h)&&Read(c,o)&&Read(c,n)&&h&&!o&&n==1,"op response header");
   check(ReadString(c,s)&&ReadString(c,nm)&&Read(c,k)&&Read(c,cn)&&Read(c,v)&&Read(c,sm)&&Read(c,hd)&&Read(c,sh)&&s=="LHR-ONE"&&k==3,"op response device");CloseHandle(c);
  };
  // Ops 8 and 10 both carry one byte after the adaptive flag: level 1..3 or percentage 10..200.
  auto config=[&](uint8_t level){return [=](HANDLE c){
   check(Write(c,uint8_t(0))&&Write(c,uint8_t(0))&&Write(c,uint8_t(1))&&Write(c,level)&&Write(c,uint32_t(1)),"op config header");
   check(WriteString(c,"LHR-ONE")&&Write(c,1e12)&&Write(c,25.0)&&Write(c,uint8_t(1)),"op config device");};};
  exchange(7,[](HANDLE){});exchange(9,[](HANDLE){});
  exchange(8,config(1));{std::lock_guard l(stateMutex);check(adaptiveSensitivity==50&&adaptiveSmoothing&&!enabled,"op 8 applies the sensitivity level");}
  exchange(10,config(150));{std::lock_guard l(stateMutex);check(adaptiveSensitivity==150&&settings.size()==1&&settings[0].position==1e12,"op 10 applies the percentage");adaptiveSensitivity=100;}
  // A stalled client is dropped after one deadline per connection and the next client is served.
  auto served=[&](const char* name){
   auto t=Now();HANDLE c=Connect();uint32_t m=0;check(Write(c,Magic)&&Write(c,uint32_t(1))&&Read(c,m)&&m==Magic,name);CloseHandle(c);
   check(Now()-t<SMOOTH_PIPE_DEADLINE_MS/1000.0+1.5,name);
  };
  {HANDLE stall=Connect();served("client after a silent client");CloseHandle(stall);}
  {HANDLE stall=Connect();check(Write(stall,Magic)&&Write(stall,uint16_t(2)),"half request");served("client after a half request");CloseHandle(stall);}
  {HANDLE stall=Connect();check(Write(stall,Magic)&&Write(stall,uint32_t(3)),"unread request");served("client after a client that never reads");CloseHandle(stall);}
  {
   // One byte every 50 ms must not extend the deadline.
   HANDLE stall=Connect();std::atomic<bool> done=false;
   std::thread trickle([&]{std::string bytes(64,'\0');std::memcpy(bytes.data(),&Magic,4);bytes[4]=2;bytes[8]=1;bytes[9]=1;bytes[10]=1;bytes[14]=100;
    for(int i=0;i<100&&!done;i++){DWORD n=0;if(!WriteFile(stall,&bytes[i%bytes.size()],1,&n,nullptr))break;Sleep(50);}});
   bool ok=true;try{served("client after a trickling client");}catch(...){ok=false;}
   done=true;trickle.join();CloseHandle(stall);check(ok,"client after a trickling client");
  }
  {
   // A client that keeps writing after its request makes every read complete at once: the deadline and the drain cap must still end it.
   HANDLE stall=Connect();std::atomic<bool> done=false;
   std::thread flood([&]{std::vector<char> block(4096,'\0');DWORD n=0;
    if(Write(stall,Magic)&&Write(stall,uint32_t(1)))while(!done&&WriteFile(stall,block.data(),4096,&n,nullptr)){}});
   bool ok=true;try{served("client after a flooding client");}catch(...){ok=false;}
   done=true;while(WaitForSingleObject(flood.native_handle(),10)==WAIT_TIMEOUT)CancelSynchronousIo(flood.native_handle());
   flood.join();CloseHandle(stall);check(ok,"client after a flooding client");
  }
  {auto t=Now();for(int i=0;i<10;i++)served("back-to-back clients");check(Now()-t<2.5,"well-behaved clients do not wait for the deadline");}
  {
   // With a deadline far beyond the bound, Cleanup must end the pipe thread in every connected state on its own.
   pipeDeadlineMs=60000;
   auto prompt=[&](const char* name,auto&& stall){
    HANDLE c=Connect();stall(c);Sleep(100); // lets the pipe thread reach its wait, so Cleanup has to end a blocked read or write
    auto t=Now();provider.Cleanup();bool ok=Now()-t<5;CloseHandle(c);
    check(vr::InitServerDriverContext(&context)==vr::VRInitError_None,"fake driver context for the next state");
    stopping=false;check(StartPipe(),"pipe thread restart for the next state");check(ok,name);
   };
   auto replied=[](HANDLE c){DWORD a=0;auto until=GetTickCount64()+5000;while(PeekNamedPipe(c,nullptr,0,nullptr,&a,nullptr)&&!a&&GetTickCount64()<until)Sleep(1);check(a>0,"reply started");};
   prompt("Cleanup is prompt while a client sends nothing",[](HANDLE){});
   prompt("Cleanup is prompt while a request is half read",[](HANDLE c){check(Write(c,Magic)&&Write(c,uint16_t(2)),"half request");});
   prompt("Cleanup is prompt while waiting for a client that never reads",[&](HANDLE c){check(Write(c,Magic)&&Write(c,uint32_t(3)),"unread request");replied(c);});
   // A reply larger than the 64 KB pipe buffer leaves the server's write pending.
   {std::lock_guard l(stateMutex);devices[2].serial="LHR-BIG";devices[2].name.assign(70000,'x');}
   prompt("Cleanup is prompt while a reply write is blocked",[&](HANDLE c){check(Write(c,Magic)&&Write(c,uint32_t(1)),"big request");replied(c);});
   {std::lock_guard l(stateMutex);devices[2].serial.clear();devices[2].name.clear();}
   pipeDeadlineMs=300;
  }
  // Exercise a real MinHook trampoline with the same vtable slot as SteamVR.
  check(MH_Initialize()==MH_OK,"MinHook initialization");minhookOwned=true;hookCount=0;
  FakeHost host;InstallHost(&host);check(hookCount==1,"pose hook installation");
  auto update=reinterpret_cast<PoseFn>((*reinterpret_cast<void***>(&host))[1]);
  {std::lock_guard lock(stateMutex);enabled=true;devices[1].filter.Reset();}
  p.vecPosition[0]=0;update(&host,1,p,sizeof(p));
  std::this_thread::sleep_for(std::chrono::milliseconds(2));p.vecPosition[0]=1;update(&host,1,p,sizeof(p));
  check(host.calls==2&&host.last.vecPosition[0]>0&&host.last.vecPosition[0]<1e-6,"actual detour filters and forwards");
  // Adaptive filter: arrival jitter must not spike the time constant or output velocity.
  {
   smooth::Filter f;vr::DriverPose_t q{};q.deviceIsConnected=true;q.poseIsValid=true;q.result=vr::TrackingResult_Running_OK;q.qRotation={1,0,0,0};
   double t=1,x=0;q.vecVelocity[0]=0.5;q.vecPosition[0]=x;f.Apply(q,t,100,100,true);
   for(int i=0;i<200;i++){
    double dt=(i%2)?0.008:0.0002;t+=dt;x+=0.5*dt;
    q.vecPosition[0]=x;q.vecVelocity[0]=0.5;q.vecAngularVelocity[0]=q.vecAngularVelocity[1]=q.vecAngularVelocity[2]=0;q.qRotation={1,0,0,0};
    f.Apply(q,t,100,100,true);
    check(q.vecVelocity[0]>=0&&q.vecVelocity[0]<=1,"jittered arrival keeps output velocity sane");
    check(std::hypot(f.linearVelocity[0],f.linearVelocity[1],f.linearVelocity[2])<=0.5+1e-9,"jittered arrival does not spike adaptive motion");
   }
  }
  // Adaptive filter: a raw correction jump with tiny reported velocity must not speed up smoothing.
  {
   smooth::Filter f;vr::DriverPose_t q{};q.deviceIsConnected=true;q.poseIsValid=true;q.result=vr::TrackingResult_Running_OK;q.qRotation={1,0,0,0};
   q.vecVelocity[0]=0.001;f.Apply(q,1,100,100,true);
   q.vecPosition[0]=0.01;q.vecVelocity[0]=0.001;f.Apply(q,1.004,100,100,true);
   double expected=smooth::Alpha(0.004,100)*0.01;
   check(std::abs(q.vecPosition[0]-expected)<expected*0.02,"correction jump does not trigger adaptive speedup");
  }
  provider.Cleanup();
  update(&host,1,p,sizeof(p));check(host.calls==3&&host.last.vecPosition[0]==1,"unhook restores original");
  // Init and Cleanup twice with a fake SteamVR; each Cleanup must wait for a detour that is still inside the original.
  BlockingHost blocking;context.host=&blocking;vr::IVRDriverContext* volatile opaque=&context;
  auto blocked=reinterpret_cast<PoseFn>((*reinterpret_cast<void***>(&blocking))[1]);
  for(int round=0;round<2;round++){
   context.log.Clear();ResetEvent(blocking.entered);ResetEvent(blocking.release);
   check(provider.Init(opaque)==vr::VRInitError_None&&genericTarget&&hookCount==1,"Init hooks the fake SteamVR");
   check(context.log.Has("OVR Tracker Smoothing " SMOOTH_VERSION " initialized")&&std::strcmp(SMOOTH_VERSION,"dev")!=0,"init log names the CMake version");
   {FakeHost late;stopping=true;InstallHost(&late);stopping=false;check(hookCount==1,"no hook is created once Cleanup has started");}
   // The second round takes the size-mismatch early return, which must be counted too.
   std::thread detour([&]{blocked(&blocking,1,p,round?1u:uint32_t(sizeof(p)));});
   bool entered=WaitForSingleObject(blocking.entered,5000)==WAIT_OBJECT_0,counted=inFlight==1;
   HANDLE done=CreateEventW(nullptr,TRUE,FALSE,nullptr);
   std::thread cleaner([&]{provider.Cleanup();SetEvent(done);});
   bool early=WaitForSingleObject(done,300)!=WAIT_TIMEOUT;SetEvent(blocking.release);
   bool finished=WaitForSingleObject(done,5000)==WAIT_OBJECT_0;
   if(!finished){std::cerr<<"FAIL: Cleanup hangs with a detour in flight\n";std::_Exit(1);}
   detour.join();cleaner.join();CloseHandle(done);
   check(entered&&counted,"detour is counted while inside the original");
   check(!early,"Cleanup waits for a running detour");
   check(!genericTarget&&!hostHooks[0].target&&!minhookOwned&&!inFlight&&!worker.joinable(),"Cleanup removes the hooks once the detour returned");
   auto before=blocking.calls.load();blocked(&blocking,1,p,sizeof(p));check(blocking.calls==before+1&&!inFlight,"unhooked call goes straight to the original");
  }
  // A GenericDetour in flight during Cleanup reaches InstallHost late: no deadlock on hookMutex, no new hook.
  {
   check(provider.Init(opaque)==vr::VRInitError_None,"Init for the late generic detour");
   FakeHost lateHost;context.late=&lateHost;context.gateEntered=CreateEventW(nullptr,TRUE,FALSE,nullptr);context.gate=CreateEventW(nullptr,TRUE,FALSE,nullptr);
   std::thread caller([&]{vr::EVRInitError e;opaque->GetGenericInterface("IVRServerDriverHost_005",&e);});
   bool entered=WaitForSingleObject(context.gateEntered,5000)==WAIT_OBJECT_0;
   HANDLE done=CreateEventW(nullptr,TRUE,FALSE,nullptr);
   std::thread cleaner([&]{provider.Cleanup();SetEvent(done);});
   bool early=WaitForSingleObject(done,300)!=WAIT_TIMEOUT;auto t=Now();SetEvent(context.gate);
   bool finished=WaitForSingleObject(done,10000)==WAIT_OBJECT_0;auto waited=Now()-t;
   if(!finished){std::cerr<<"FAIL: Cleanup hangs with a generic detour in flight\n";std::_Exit(1);}
   caller.join();cleaner.join();CloseHandle(done);CloseHandle(context.gate);CloseHandle(context.gateEntered);context.gate=context.gateEntered=nullptr;
   check(entered&&!early,"Cleanup waits for a running generic detour");
   check(waited<1&&!genericTarget&&!hostHooks[0].target&&!hostHooks[1].target&&!inFlight,"late generic detour neither deadlocks Cleanup nor hooks");
   auto calls=lateHost.calls;auto update2=reinterpret_cast<PoseFn>((*reinterpret_cast<void***>(&lateHost))[1]);p.vecPosition[0]=7;update2(&lateHost,1,p,sizeof(p));
   check(lateHost.calls==calls+1&&lateHost.last.vecPosition[0]==7,"late host stays unhooked");
  }
  // A detour that does not return within the bound: nothing it uses is freed, one line is logged, a later Cleanup finishes.
  {
   context.log.Clear();ResetEvent(blocking.entered);ResetEvent(blocking.release);
   check(provider.Init(opaque)==vr::VRInitError_None,"Init for the stuck detour");
   std::thread stuck([&]{blocked(&blocking,1,p,sizeof(p));});
   bool entered=WaitForSingleObject(blocking.entered,5000)==WAIT_OBJECT_0;
   auto t=Now();provider.Cleanup();auto waited=Now()-t;
   bool kept=genericTarget&&hostHooks[0].target&&minhookOwned&&inFlight==1,logged=context.log.Has("did not return");
   bool refused=provider.Init(opaque)!=vr::VRInitError_None&&genericTarget&&hostHooks[0].target&&minhookOwned;
   SetEvent(blocking.release);stuck.join();check(refused,"Init leaves hooks of a timed-out Cleanup alone");
   check(entered&&waited>1.5&&waited<5,"Cleanup gives up after its bound");
   check(kept&&logged,"hooks are left in place and logged while a detour runs");
   provider.Cleanup();check(!genericTarget&&!hostHooks[0].target&&!minhookOwned&&!inFlight,"a later Cleanup removes the left hooks");
   auto before=blocking.calls.load();blocked(&blocking,1,p,sizeof(p));check(blocking.calls==before+1,"original restored after the late Cleanup");
  }
  std::cout<<"PASS: live pipe, pipe retry, stalled clients, ops 1-10, serial mapping, uncapped settings, filtering, bypass, malformed request rejection, startup restore, real pose hook, hook removal, in-flight unhook, Init/Cleanup cycles, version log, handed trackers, shutdown\n";
  return 0;
 }catch(const std::exception& e){
  if(worker.joinable())provider.Cleanup();
  std::cerr<<"FAIL: "<<e.what()<<'\n';return 1;
 }
}
