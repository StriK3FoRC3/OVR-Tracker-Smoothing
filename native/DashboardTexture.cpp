#include <windows.h>
#include <d3d11.h>
#include <dxgi.h>
#include <wrl/client.h>
#include <memory>
using Microsoft::WRL::ComPtr;
struct TextureState {
 ComPtr<ID3D11Device> device;ComPtr<ID3D11DeviceContext> context;
 ComPtr<ID3D11Texture2D> textures[2];ComPtr<ID3D11Query> finished;
 unsigned width=0,height=0,index=0;
};
extern "C" __declspec(dllexport) void* __cdecl ST_Create(int adapterIndex,unsigned width,unsigned height){
 if(!width||!height||width>4096||height>4096)return nullptr;
 auto state=std::make_unique<TextureState>();ComPtr<IDXGIFactory1> factory;ComPtr<IDXGIAdapter1> adapter;
 if(adapterIndex>=0){if(FAILED(CreateDXGIFactory1(IID_PPV_ARGS(&factory)))||FAILED(factory->EnumAdapters1(adapterIndex,&adapter)))return nullptr;}
 D3D_FEATURE_LEVEL level;
 if(FAILED(D3D11CreateDevice(adapter.Get(),adapter?D3D_DRIVER_TYPE_UNKNOWN:D3D_DRIVER_TYPE_HARDWARE,nullptr,D3D11_CREATE_DEVICE_BGRA_SUPPORT,nullptr,0,D3D11_SDK_VERSION,&state->device,&level,&state->context)))return nullptr;
 D3D11_TEXTURE2D_DESC desc{};desc.Width=width;desc.Height=height;desc.MipLevels=1;desc.ArraySize=1;desc.Format=DXGI_FORMAT_B8G8R8A8_UNORM;desc.SampleDesc.Count=1;desc.Usage=D3D11_USAGE_DEFAULT;desc.BindFlags=D3D11_BIND_SHADER_RESOURCE|D3D11_BIND_RENDER_TARGET;desc.MiscFlags=D3D11_RESOURCE_MISC_SHARED;
 for(auto& texture:state->textures)if(FAILED(state->device->CreateTexture2D(&desc,nullptr,&texture)))return nullptr;
 D3D11_QUERY_DESC query{D3D11_QUERY_EVENT,0};if(FAILED(state->device->CreateQuery(&query,&state->finished)))return nullptr;
 state->width=width;state->height=height;return state.release();
}
extern "C" __declspec(dllexport) void* __cdecl ST_Upload(void* handle,const void* pixels,unsigned stride){
 auto* state=static_cast<TextureState*>(handle);if(!state||!pixels||stride<state->width*4)return nullptr;
 auto* texture=state->textures[state->index].Get();
 state->context->UpdateSubresource(texture,0,nullptr,pixels,stride,0);
 state->context->End(state->finished.Get());state->context->Flush();
 auto start=GetTickCount64();HRESULT status;
 while((status=state->context->GetData(state->finished.Get(),nullptr,0,0))==S_FALSE){if(GetTickCount64()-start>200)return nullptr;Sleep(0);}
 if(FAILED(status))return nullptr;state->index^=1;return texture;
}
extern "C" __declspec(dllexport) void __cdecl ST_Destroy(void* handle){delete static_cast<TextureState*>(handle);}

extern "C" __declspec(dllexport) int __cdecl ST_ReadPixel(void* handle,void* viewPointer,unsigned* pixel){
 auto* state=static_cast<TextureState*>(handle);if(!state||!viewPointer||!pixel)return 0;
 auto* view=static_cast<ID3D11ShaderResourceView*>(viewPointer);ComPtr<ID3D11Resource> resource;view->GetResource(&resource);
 ComPtr<ID3D11Texture2D> texture;if(FAILED(resource.As(&texture)))return 0;
 D3D11_TEXTURE2D_DESC desc{};desc.Width=desc.Height=desc.MipLevels=desc.ArraySize=1;desc.Format=DXGI_FORMAT_B8G8R8A8_UNORM;desc.SampleDesc.Count=1;desc.Usage=D3D11_USAGE_STAGING;desc.CPUAccessFlags=D3D11_CPU_ACCESS_READ;
 ComPtr<ID3D11Texture2D> staging;if(FAILED(state->device->CreateTexture2D(&desc,nullptr,&staging)))return 0;
 D3D11_BOX box{0,0,0,1,1,1};state->context->CopySubresourceRegion(staging.Get(),0,0,0,0,texture.Get(),0,&box);
 D3D11_MAPPED_SUBRESOURCE mapped{};if(FAILED(state->context->Map(staging.Get(),0,D3D11_MAP_READ,0,&mapped)))return 0;
 *pixel=*static_cast<const unsigned*>(mapped.pData);state->context->Unmap(staging.Get(),0);return 1;
}
