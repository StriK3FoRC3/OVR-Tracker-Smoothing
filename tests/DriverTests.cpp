#include "../driver/Driver.cpp"
#include <iostream>
#include <stdexcept>
void check(bool value,const char* name){if(!value)throw std::runtime_error(name);}
HANDLE Connect(){
 for(int i=0;i<100;i++){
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
  pipeName=L"\\\\.\\pipe\\SmoothTracking-native-test-"+std::to_wstring(GetCurrentProcessId());
  devices[1].serial="LHR-ONE";devices[1].name="Test tracker";devices[1].kind=3;
  devices[1].connected=true;devices[1].valid=true;devices[1].seen=Now();
  hookCount=1;stopping=false;worker=std::thread(PipeLoop);
  HANDLE client=Connect();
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
  std::cout<<"PASS: live pipe, serial mapping, uncapped settings, filtering, bypass, malformed request rejection, startup restore, real pose hook, hook removal, shutdown\n";
  return 0;
 }catch(const std::exception& e){
  if(worker.joinable())provider.Cleanup();
  std::cerr<<"FAIL: "<<e.what()<<'\n';return 1;
 }
}
