#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <filesystem>
#include <fstream>
#include <string>
#include <sstream>
#include <iomanip>
#include <cstdio>
std::string Stamp(){SYSTEMTIME t;GetSystemTime(&t);char value[40];sprintf_s(value,"%04u-%02u-%02uT%02u:%02u:%02u.%03uZ",t.wYear,t.wMonth,t.wDay,t.wHour,t.wMinute,t.wSecond,t.wMilliseconds);return value;}
void Append(const std::filesystem::path& file,const std::string& text){try{std::ofstream out(file,std::ios::app|std::ios::binary);out<<Stamp()<<" [crash-monitor] "<<text<<"\n";out.flush();}catch(...){}}
std::string Meaning(DWORD code){switch(code){case 0xC0000005:return "access violation";case 0xC00000FD:return "stack overflow";case 0xE0434352:return "unhandled CLR exception";case 0xC0000409:return "fail-fast or security-check failure";default:return code?"non-zero exit":"no completed-shutdown marker";}}
int wmain(int argc,wchar_t** argv){
 if(argc!=4)return 2;
 try{
  DWORD pid=std::stoul(argv[1]);auto expected=std::stoull(argv[2]);std::filesystem::path log(argv[3]);
  HANDLE parent=OpenProcess(SYNCHRONIZE|PROCESS_QUERY_LIMITED_INFORMATION,FALSE,pid);
  if(!parent){Append(log,"COULD NOT ATTACH; parent="+std::to_string(pid)+"; Win32 error="+std::to_string(GetLastError()));return 1;}
  FILETIME created,exited,kernel,user;if(!GetProcessTimes(parent,&created,&exited,&kernel,&user)){CloseHandle(parent);return 1;}
  ULARGE_INTEGER time;time.LowPart=created.dwLowDateTime;time.HighPart=created.dwHighDateTime;if(time.QuadPart!=expected){Append(log,"PID identity mismatch; monitor canceled");CloseHandle(parent);return 1;}
  auto ready=log;ready+=L".watching";{std::ofstream marker(ready);marker<<pid;}
  JOBOBJECT_EXTENDED_LIMIT_INFORMATION limits{};BOOL inJob=FALSE;IsProcessInJob(GetCurrentProcess(),nullptr,&inJob);QueryInformationJobObject(nullptr,JobObjectExtendedLimitInformation,&limits,sizeof(limits),nullptr);
  Append(log,"ATTACHED; parent="+std::to_string(pid)+"; monitor in job="+std::to_string(inJob)+"; job limits="+std::to_string(limits.BasicLimitInformation.LimitFlags));
  WaitForSingleObject(parent,INFINITE);DWORD code=0;if(!GetExitCodeProcess(parent,&code)){Append(log,"GetExitCodeProcess failed");CloseHandle(parent);return 1;}CloseHandle(parent);
  auto marker=log;marker+=L".complete";bool clean=std::filesystem::exists(marker)&&code==0;
  std::ostringstream status;status<<(clean?"NORMAL EXIT":"UNEXPECTED EXIT")<<"; parent="<<pid<<"; exitCode="<<code<<" (0x"<<std::hex<<std::uppercase<<std::setw(8)<<std::setfill('0')<<code<<")";
  if(!clean)status<<"; "<<Meaning(code);Append(log,status.str());
  if(!clean){std::ofstream report(log.parent_path()/L"last-crash.txt",std::ios::binary);report<<Stamp()<<"\n"<<status.str()<<"\nAn exit code alone does not prove a crash; forced termination can also cause an unexpected exit.\nSession log: ";auto utf8=log.u8string();report.write(reinterpret_cast<const char*>(utf8.data()),utf8.size());report<<"\n";}
  return 0;
 }catch(...){return 1;}
}
