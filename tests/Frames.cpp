// Desktop Duplication timestamps use the same QPC clock as Stopwatch.
// Inspect only the marker area, never persist pixels or encode a screenshot.
#define NOMINMAX
#include <d3d11.h>
#include <dxgi1_2.h>
#include <wrl/client.h>
#include <algorithm>
#pragma comment(lib,"d3d11.lib")
#pragma comment(lib,"user32.lib")
#pragma comment(lib,"gdi32.lib")

using Microsoft::WRL::ComPtr;
static ComPtr<ID3D11Device> device;
static ComPtr<ID3D11DeviceContext> context;
static ComPtr<IDXGIOutputDuplication> capture;
static ComPtr<ID3D11Texture2D> crop;
static RECT screen;
#define CHECK(expr) do { HRESULT hr_ = (expr); if (FAILED(hr_)) return hr_; } while (0)

extern "C" __declspec(dllexport) HRESULT InitializeCapture(int* width,int* height,int* hz) {
    SetProcessDPIAware();
    CHECK(D3D11CreateDevice(nullptr,D3D_DRIVER_TYPE_HARDWARE,nullptr,0,nullptr,0,
        D3D11_SDK_VERSION,&device,nullptr,&context));
    ComPtr<IDXGIDevice> dxgi;
    ComPtr<IDXGIAdapter> adapter;
    CHECK(device.As(&dxgi));
    CHECK(dxgi->GetAdapter(&adapter));
    for (UINT index=0;;index++) {
        ComPtr<IDXGIOutput> output;
        CHECK(adapter->EnumOutputs(index,&output));
        DXGI_OUTPUT_DESC desc;
        CHECK(output->GetDesc(&desc));
        screen = desc.DesktopCoordinates;
        if (!desc.AttachedToDesktop || screen.left || screen.top) continue;
        if (desc.Rotation != DXGI_MODE_ROTATION_IDENTITY) return DXGI_ERROR_UNSUPPORTED;
        ComPtr<IDXGIOutput1> source;
        CHECK(output.As(&source));
        CHECK(source->DuplicateOutput(device.Get(),&capture));
        break;
    }
    *width = screen.right;
    *height = screen.bottom;
    HDC dc = GetDC(nullptr);
    *hz = GetDeviceCaps(dc,VREFRESH);
    ReleaseDC(nullptr,dc);
    D3D11_TEXTURE2D_DESC d = {};
    d.Width = 512;
    d.Height = 160;
    d.MipLevels = d.ArraySize = d.SampleDesc.Count = 1;
    d.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
    d.Usage = D3D11_USAGE_STAGING;
    d.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
    return device->CreateTexture2D(&d,nullptr,&crop);
}

extern "C" __declspec(dllexport) void EndCapture() {
    capture.Reset();
    crop.Reset();
    context.Reset();
    device.Reset();
}

extern "C" __declspec(dllexport) HRESULT NextFrame(HWND grid,int width,int height,BOOL startup,LONGLONG* ticks,int* step) {
    *ticks = 0;
    DXGI_OUTDUPL_FRAME_INFO info = {};
    ComPtr<IDXGIResource> resource;
    HRESULT hr = capture->AcquireNextFrame(30,&info,&resource);
    if (hr == DXGI_ERROR_WAIT_TIMEOUT) return S_FALSE;
    CHECK(hr);
    struct Release { ~Release() { capture->ReleaseFrame(); } } release;
    if (!info.LastPresentTime.QuadPart) return S_FALSE;
    RECT r;
    if (!GetWindowRect(grid,&r)) return E_HANDLE;
    // Allow for the opening animation. For input, sample only the rightmost
    // strip of the new cell so the preceding frame can never satisfy the test.
    int w = startup ? std::min(width+64,512) : 4;
    int h = startup ? std::min(height+64,160) : std::min(height,160);
    int x = r.left + (startup ? 0 : width-w);
    int y = r.top;
    if (step) {
        x = r.left + 12*width;
        y += height/2;
        w = 7*width;
        h = 1;
        if (w>512) return E_BOUNDS;
    }
    if (x<0 || y<0 || x+w>screen.right || y+h>screen.bottom) return E_BOUNDS;
    ComPtr<ID3D11Texture2D> texture;
    CHECK(resource.As(&texture));
    D3D11_BOX box = {UINT(x),UINT(y),0,UINT(x+w),UINT(y+h),1};
    context->CopySubresourceRegion(crop.Get(),0,0,0,0,texture.Get(),0,&box);
    D3D11_MAPPED_SUBRESOURCE map;
    CHECK(context->Map(crop.Get(),0,D3D11_MAP_READ,0,&map));
    if (step) {
        int value = 0;
        for (int i=0; i<7; ++i) {
            auto p = static_cast<const BYTE*>(map.pData)+4*(i*width+width/2);
            bool one = p[1]>170 && p[0]<150;
            bool zero = p[0]>200 && p[1]<150;
            if (p[2]>50 || !(one || zero)) { value = -1; break; }
            value = value*2 + int(one);
        }
        context->Unmap(crop.Get(),0);
        *step = value;
        if (value>=0) *ticks = info.LastPresentTime.QuadPart;
        return S_OK;
    }
    int green = 0;
    for (int row=0; row<h; row++) {
        auto p = static_cast<const BYTE*>(map.pData)+row*map.RowPitch;
        for (int col=0; col<w; col++,p+=4) {
            if (p[2]<30 && p[1]>176 && p[1]<235 && p[0]>77 && p[0]<133) green++;
        }
    }
    context->Unmap(crop.Get(),0);
    if (green >= (startup ? width*height/4 : h)) *ticks = info.LastPresentTime.QuadPart;
    return S_OK;
}
