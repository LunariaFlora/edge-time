// Gaussian effect interop follows Microsoft Windows.UI.Composition-Win32-Samples.
// https://github.com/microsoft/Windows.UI.Composition-Win32-Samples
#include <windows.h>
#include <d2d1effects.h>
#include <windows.graphics.effects.interop.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Graphics.Effects.h>
#include <winrt/Windows.UI.Composition.h>
namespace ge=winrt::Windows::Graphics::Effects;
namespace abi=ABI::Windows::Graphics::Effects;
using Prop=ABI::Windows::Foundation::IPropertyValue;
enum class Filter { Blur, Saturation };
struct Effect : winrt::implements<Effect,ge::IGraphicsEffect,ge::IGraphicsEffectSource,abi::IGraphicsEffectD2D1Interop> {
 const Filter filter;
 ge::IGraphicsEffectSource source;
 Effect(Filter kind, ge::IGraphicsEffectSource const& input) : filter(kind), source(input) {}
 winrt::hstring Name(){return filter==Filter::Blur ? L"blur" : L"saturation";} void Name(winrt::hstring const&){}
 HRESULT STDMETHODCALLTYPE GetEffectId(GUID* id) noexcept override {*id=filter==Filter::Blur ? CLSID_D2D1GaussianBlur : CLSID_D2D1Saturation;return S_OK;}
 HRESULT STDMETHODCALLTYPE GetNamedPropertyMapping(LPCWSTR name,UINT* index,abi::GRAPHICS_EFFECT_PROPERTY_MAPPING* mapping) noexcept override {if(wcscmp(name,filter==Filter::Blur ? L"BlurAmount" : L"Saturation"))return E_INVALIDARG;*index=0;*mapping=abi::GRAPHICS_EFFECT_PROPERTY_MAPPING_DIRECT;return S_OK;}
 HRESULT STDMETHODCALLTYPE GetPropertyCount(UINT* count) noexcept override {*count=filter==Filter::Blur ? 3 : 1;return S_OK;}
 HRESULT STDMETHODCALLTYPE GetProperty(UINT index,Prop** value) noexcept override try {using winrt::Windows::Foundation::PropertyValue;
  if(filter==Filter::Saturation){
   if(index!=0)return E_BOUNDS;
   *value=PropertyValue::CreateSingle(0.94f).as<Prop>().detach();
   return S_OK;
  }
  switch(index){case 0:*value=PropertyValue::CreateSingle(18.f).as<Prop>().detach();break;case 1:*value=PropertyValue::CreateUInt32(1).as<Prop>().detach();break;case 2:*value=PropertyValue::CreateUInt32(1).as<Prop>().detach();break;default:return E_BOUNDS;}return S_OK;}catch(...){return winrt::to_hresult();}
 HRESULT STDMETHODCALLTYPE GetSource(UINT index,abi::IGraphicsEffectSource** result) noexcept override {if(index)return E_BOUNDS;winrt::copy_to_abi(source,*reinterpret_cast<void**>(result));return S_OK;}
 HRESULT STDMETHODCALLTYPE GetSourceCount(UINT* count) noexcept override {*count=1;return S_OK;}
};
extern "C" __declspec(dllexport) HRESULT __stdcall CreateBlur(IInspectable* input, void** output) noexcept {try {winrt::Windows::Foundation::IInspectable inspected{nullptr};winrt::copy_from_abi(inspected,input);auto compositor=inspected.as<winrt::Windows::UI::Composition::Compositor>();
  auto background=winrt::Windows::UI::Composition::CompositionEffectSourceParameter(L"background");
  auto blur=winrt::make_self<Effect>(Filter::Blur,background);
  auto frosted=winrt::make_self<Effect>(Filter::Saturation,blur.as<ge::IGraphicsEffectSource>());
  auto factory=compositor.CreateEffectFactory(frosted.as<ge::IGraphicsEffect>());
  auto brush=factory.CreateBrush();
  brush.SetSourceParameter(L"background",compositor.CreateBackdropBrush());
  *output=winrt::detach_abi(brush);
  return S_OK;
 }catch(...){return winrt::to_hresult();}
}
