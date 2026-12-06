// WebView2 实验播放器的 DirectComposition 小组件（scene.dll）
// Copyright (C) 2026 shadowdrop122
// 本程序以 GNU GPL v3 发布，见仓库根目录 LICENSE。
// This program is free software under the GNU General Public License v3.

#include <windows.h>
#include <dcomp.h>
#include <wrl/client.h>
#include <new>
using Microsoft::WRL::ComPtr;
struct Scene {
    ComPtr<IDCompositionDevice> device;
    ComPtr<IDCompositionTarget> target;
    ComPtr<IDCompositionVisual> root;
};
extern "C" __declspec(dllexport) HRESULT create_scene(HWND hwnd, Scene** result, IUnknown** visual) {
    Scene* s = new (std::nothrow) Scene();
    if (!s) return E_OUTOFMEMORY;
    HRESULT hr = DCompositionCreateDevice(nullptr, IID_PPV_ARGS(s->device.GetAddressOf()));
    if (SUCCEEDED(hr)) hr = s->device->CreateTargetForHwnd(hwnd, TRUE, &s->target);
    if (SUCCEEDED(hr)) hr = s->device->CreateVisual(&s->root);
    if (SUCCEEDED(hr)) hr = s->target->SetRoot(s->root.Get());
    if (FAILED(hr)) { delete s; return hr; }
    *result = s;
    return s->root.CopyTo(visual);
}
extern "C" __declspec(dllexport) HRESULT commit(Scene* s) { return s->device->Commit(); }
extern "C" __declspec(dllexport) void destroy_scene(Scene* s) { delete s; }
