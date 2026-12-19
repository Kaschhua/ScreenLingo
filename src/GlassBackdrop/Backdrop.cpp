#define NOMINMAX
#include <windows.h>
#include <dwmapi.h>
#include <DispatcherQueue.h>
#include <windows.ui.composition.interop.h>
#include <windows.graphics.effects.interop.h>
#include <d2d1effects.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Graphics.Effects.h>
#include <winrt/Windows.System.h>
#include <winrt/Windows.UI.Composition.h>
#include <winrt/Windows.UI.Composition.Desktop.h>
#include <memory>

namespace wc = winrt::Windows::UI::Composition;
namespace ge = winrt::Windows::Graphics::Effects;
namespace abi = ABI::Windows::Graphics::Effects;
using winrt::check_hresult;
using winrt::Windows::Foundation::PropertyValue;
using winrt::Windows::System::DispatcherQueueController;

// Small effect descriptors for the Windows compositor. No capture loop or Win2D dependency.
struct Filter : winrt::implements<Filter, ge::IGraphicsEffect, ge::IGraphicsEffectSource,
                                        abi::IGraphicsEffectD2D1Interop> {
    ge::IGraphicsEffectSource input;
    bool blur;
    float amount;
    winrt::hstring name;
    Filter(ge::IGraphicsEffectSource const& source, bool gaussian, float value)
        : input(source), blur(gaussian), amount(value) {}
    winrt::hstring Name() { return name; }
    void Name(winrt::hstring const& value) { name = value; }
    HRESULT __stdcall GetEffectId(GUID* id) noexcept override {
        *id = blur ? CLSID_D2D1GaussianBlur : CLSID_D2D1Saturation;
        return S_OK;
    }
    HRESULT __stdcall GetNamedPropertyMapping(LPCWSTR, UINT*, abi::GRAPHICS_EFFECT_PROPERTY_MAPPING*) noexcept override {
        return E_INVALIDARG;
    }
    HRESULT __stdcall GetPropertyCount(UINT* count) noexcept override { *count = blur ? 3 : 1; return S_OK; }
    HRESULT __stdcall GetProperty(UINT index, ABI::Windows::Foundation::IPropertyValue** value) noexcept override {
        try {
            if (index > (blur ? 2u : 0u)) return E_INVALIDARG;
            auto property = index == 0 ? PropertyValue::CreateSingle(amount)
                : PropertyValue::CreateUInt32(index == 1 ? (UINT)D2D1_GAUSSIANBLUR_OPTIMIZATION_BALANCED
                                                         : (UINT)D2D1_BORDER_MODE_HARD);
            *value = reinterpret_cast<ABI::Windows::Foundation::IPropertyValue*>(
                winrt::detach_abi(property.as<winrt::Windows::Foundation::IPropertyValue>()));
            return S_OK;
        } catch (...) { return winrt::to_hresult(); }
    }
    HRESULT __stdcall GetSourceCount(UINT* count) noexcept override { *count = 1; return S_OK; }
    HRESULT __stdcall GetSource(UINT index, abi::IGraphicsEffectSource** source) noexcept override {
        if (index != 0) return E_INVALIDARG;
        winrt::copy_to_abi(input,*reinterpret_cast<void**>(source));
        return S_OK;
    }
};

struct Pane { int x, y, width, height, radius, clipTop, clipBottom; };

struct Backdrop {
    HWND surface{};
    DispatcherQueueController queue{nullptr};
    wc::Compositor compositor{nullptr};
    wc::Desktop::DesktopWindowTarget target{nullptr};
    wc::SpriteVisual visual{nullptr};
    wc::CompositionBackdropBrush source{nullptr};
    float lastBlur = -1, lastSaturation = -1;

    void init() {
        if (!winrt::Windows::System::DispatcherQueue::GetForCurrentThread()) {
            DispatcherQueueOptions options{sizeof(options),DQTYPE_THREAD_CURRENT,DQTAT_COM_NONE};
            check_hresult(CreateDispatcherQueueController(options,
                reinterpret_cast<PDISPATCHERQUEUECONTROLLER*>(winrt::put_abi(queue))));
        }
        surface = CreateWindowExW(WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_NOREDIRECTIONBITMAP |
            WS_EX_TRANSPARENT, L"STATIC", L"", WS_POPUP | WS_DISABLED,
            0,0,0,0,nullptr,nullptr,GetModuleHandleW(nullptr),nullptr);
        if (!surface) winrt::throw_last_error();
        BOOL enabled = TRUE;
        DwmSetWindowAttribute(surface,DWMWA_TRANSITIONS_FORCEDISABLED,&enabled,sizeof(enabled));
        check_hresult(DwmSetWindowAttribute(surface,DWMWA_USE_HOSTBACKDROPBRUSH,&enabled,sizeof(enabled)));
        compositor = wc::Compositor();
        auto desktop = compositor.as<ABI::Windows::UI::Composition::Desktop::ICompositorDesktopInterop>();
        check_hresult(desktop->CreateDesktopWindowTarget(surface,TRUE,
            reinterpret_cast<ABI::Windows::UI::Composition::Desktop::IDesktopWindowTarget**>(winrt::put_abi(target))));
        source = compositor.CreateHostBackdropBrush();
        visual = compositor.CreateSpriteVisual();
        visual.RelativeSizeAdjustment({1,1});
        target.Root(visual);
    }
    void material(float sigma, float saturation) {
        if (sigma == lastBlur && saturation == lastSaturation) return;
        if (sigma == 0 && saturation == 1) visual.Brush(source);
        else {
            wc::CompositionEffectSourceParameter parameter(L"Desktop");
            auto color = winrt::make<Filter>(parameter,false,saturation);
            auto blur = winrt::make<Filter>(color.as<ge::IGraphicsEffectSource>(),true,sigma);
            auto factory = compositor.CreateEffectFactory(blur);
            check_hresult(factory.ExtendedError());
            auto brush = factory.CreateBrush();
            brush.SetSourceParameter(L"Desktop",source);
            visual.Brush(brush);
        }
        lastBlur = sigma;
        lastSaturation = saturation;
    }
    ~Backdrop() {
        if (surface) DestroyWindow(surface);
        try { if (target) target.Close(); if (compositor) compositor.Close(); } catch (...) {}
    }
};

extern "C" __declspec(dllexport) HRESULT CreateGlass(Backdrop** result) noexcept {
    try {
        auto glass = std::make_unique<Backdrop>();
        glass->init();
        *result = glass.release();
        return S_OK;
    } catch (...) { return winrt::to_hresult(); }
}
extern "C" __declspec(dllexport) void DestroyGlass(Backdrop* glass) noexcept { delete glass; }
extern "C" __declspec(dllexport) void HideGlass(Backdrop* glass) noexcept { ShowWindow(glass->surface,SW_HIDE); }
extern "C" __declspec(dllexport) BOOL GlassVisible(Backdrop* glass) noexcept { return IsWindowVisible(glass->surface); }

extern "C" __declspec(dllexport) HRESULT PlaceGlassClipped(Backdrop* glass, HWND front,
    Pane* panes, int count, float sigma, float saturation) noexcept {
    try {
        RECT bounds{};
        if (!GetWindowRect(front,&bounds)) winrt::throw_last_error();
        glass->material(sigma,saturation);
        HRGN mask = CreateRectRgn(0,0,0,0);
        if (!mask) return E_OUTOFMEMORY;
        for (int i=0; i<count; ++i) {
            auto p = panes[i];
            HRGN part = CreateRoundRectRgn(p.x,p.y,p.x+p.width+1,p.y+p.height+1,2*p.radius,2*p.radius);
            if (!part) { DeleteObject(mask); return E_OUTOFMEMORY; }
            // Intersect after rounding. A partially scrolled card has a straight cut edge.
            if (p.y < p.clipTop || p.y+p.height > p.clipBottom) {
                HRGN viewport = CreateRectRgn(p.x,p.clipTop,p.x+p.width,p.clipBottom);
                if (!viewport || CombineRgn(part,part,viewport,RGN_AND)==ERROR) {
                    if (viewport) DeleteObject(viewport);
                    DeleteObject(part); DeleteObject(mask); return E_FAIL;
                }
                DeleteObject(viewport);
            }
            int ok=CombineRgn(mask,mask,part,RGN_OR);
            DeleteObject(part);
            if (ok==ERROR) { DeleteObject(mask); return E_FAIL; }
        }
        if (!SetWindowRgn(glass->surface,mask,FALSE)) { DeleteObject(mask); return E_FAIL; }
        if (!SetWindowPos(glass->surface,front,bounds.left,bounds.top,
            bounds.right-bounds.left,bounds.bottom-bounds.top,SWP_SHOWWINDOW|SWP_NOACTIVATE|SWP_NOOWNERZORDER))
            winrt::throw_last_error();
        return S_OK;
    } catch (...) { return winrt::to_hresult(); }
}
