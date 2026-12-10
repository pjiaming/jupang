#include "SettingsLoading.h"
#include <uxtheme.h>

namespace Jupang {
using namespace Gdiplus;
static Color SystemColor(int index) { auto value = GetSysColor(index); return Color(255,GetRValue(value),GetGValue(value),GetBValue(value)); }
static Color Ink(bool dark) { return HighContrast() ? SystemColor(COLOR_WINDOWTEXT) : dark ? Color(255,232,232,232) : Color(255,41,41,41); }
static Color Surface(bool dark) { return HighContrast() ? SystemColor(COLOR_WINDOW) : dark ? Color(255,52,52,52) : Color(255,248,248,248); }
SettingsLoading::SettingsLoading(HINSTANCE instance, std::function<void()> cancel) : cancel(std::move(cancel)) {
    WNDCLASSW type{}; type.lpfnWndProc = WindowProc; type.hInstance = instance;
    type.lpszClassName = L"JupangSettingsLoading"; type.hCursor = LoadCursorW(nullptr, IDC_ARROW);
    RegisterClassW(&type);
    hwnd = CreateWindowExW(WS_EX_TOOLWINDOW, type.lpszClassName, L"句旁 · 正在打开设置", WS_POPUP | WS_SYSMENU,
        0, 0, 0, 0, nullptr, nullptr, instance, this);
    close = CreateWindowExW(0, L"BUTTON", L"关闭设置", WS_CHILD | WS_VISIBLE | BS_OWNERDRAW,
        0, 0, 28, 28, hwnd, HMENU(1), instance, nullptr);
}
SettingsLoading::~SettingsLoading() { DestroyWindow(hwnd); }
void SettingsLoading::show(bool manage, const Preferences& preferences) {
    management = manage; prefs = preferences;
    POINT cursor{}; GetCursorPos(&cursor); scale = ScaleAt(cursor); Rect work = WorkAt(cursor);
    int width = int(std::round(std::min(440 * scale, work.w))), height = int(std::round(std::min(220 * scale, work.h)));
    ApplyMaterial(hwnd, IsDark(prefs.theme), false);
    SetWindowPos(hwnd, HWND_TOP, int(work.x + (work.w-width)/2), int(work.y + (work.h-height)/2), width, height, SWP_NOACTIVATE);
    SetWindowPos(close, nullptr, width-int(57*scale), int(29*scale), int(28*scale), int(28*scale), SWP_NOZORDER | SWP_NOACTIVATE);
    ShowWindow(hwnd, SW_SHOWNORMAL); SetForegroundWindow(hwnd); SetFocus(hwnd);
    SetTimer(hwnd, 1, 80, nullptr); InvalidateRect(hwnd, nullptr, FALSE); UpdateWindow(hwnd);
    Trace("settings loading painted");
}
void SettingsLoading::hide() { KillTimer(hwnd, 1); ShowWindow(hwnd, SW_HIDE); }
void SettingsLoading::configure(const Preferences& preferences) {
    prefs = preferences;
    if (visible()) { ApplyMaterial(hwnd, IsDark(prefs.theme), false); InvalidateRect(hwnd, nullptr, FALSE); InvalidateRect(close, nullptr, FALSE); }
}
void SettingsLoading::paint() {
    PAINTSTRUCT paint; HDC target = BeginPaint(hwnd, &paint); RECT bounds{}; GetClientRect(hwnd, &bounds);
    HDC dc{}; auto buffer = BeginBufferedPaint(target, &bounds, BPBF_TOPDOWNDIB, nullptr, &dc);
    if (buffer) {
        Graphics graphics(dc); graphics.Clear(Surface(IsDark(prefs.theme))); graphics.SetSmoothingMode(SmoothingModeAntiAlias);
        const wchar_t* title[]{ L"模型连接" };
        const wchar_t* labels[]{ L"正在打开连接设置…", L"正在打开模型管理…" };
        Color color = Ink(IsDark(prefs.theme));
        if (heading.render(title,1,24,180,40,scale,false)) heading.draw(graphics,0,int(29*scale),int(26*scale),color);
        if (status.render(labels,2,14,240,32,scale,false)) status.draw(graphics,management?1:0,int(57*scale),int(100*scale),color);
        graphics.ScaleTransform(float(scale),float(scale));
        Pen spinner(color,1.5f); spinner.SetStartCap(LineCapRound); spinner.SetEndCap(LineCapRound);
        graphics.DrawArc(&spinner,29.f,108.f,16.f,16.f,float(GetTickCount64()%1000)*.36f,260.f);
    }
    if (buffer) EndBufferedPaint(buffer, TRUE);
    EndPaint(hwnd, &paint);
}
void SettingsLoading::drawClose(const DRAWITEMSTRUCT& item) {
    Graphics graphics(item.hDC); bool dark = IsDark(prefs.theme);
    graphics.Clear(Surface(dark)); graphics.SetSmoothingMode(SmoothingModeAntiAlias);
    graphics.ScaleTransform(float(scale),float(scale));
    bool pressed = (item.itemState & ODS_SELECTED) != 0;
    if (pressed) { SolidBrush fill(HighContrast() ? SystemColor(COLOR_HIGHLIGHT) : dark ? Color(255,85,85,85) : Color(255,225,225,225)); graphics.FillEllipse(&fill,0.f,0.f,28.f,28.f); }
    Pen pen(pressed && HighContrast() ? SystemColor(COLOR_HIGHLIGHTTEXT) : Ink(dark),1.4f); pen.SetStartCap(LineCapRound); pen.SetEndCap(LineCapRound);
    graphics.DrawLine(&pen,9.f,9.f,19.f,19.f); graphics.DrawLine(&pen,19.f,9.f,9.f,19.f);
}
LRESULT CALLBACK SettingsLoading::WindowProc(HWND window, UINT message, WPARAM wparam, LPARAM lparam) {
    auto self = reinterpret_cast<SettingsLoading*>(GetWindowLongPtrW(window, GWLP_USERDATA));
    if (message == WM_NCCREATE) { self = static_cast<SettingsLoading*>(reinterpret_cast<CREATESTRUCTW*>(lparam)->lpCreateParams); SetWindowLongPtrW(window,GWLP_USERDATA,reinterpret_cast<LONG_PTR>(self)); }
    if (!self) return DefWindowProcW(window,message,wparam,lparam);
    switch (message) {
        case WM_PAINT: self->paint(); return 0;
        case WM_ERASEBKGND: return 1;
        case WM_DRAWITEM: self->drawClose(*reinterpret_cast<DRAWITEMSTRUCT*>(lparam)); return TRUE;
        case WM_TIMER: InvalidateRect(window,nullptr,FALSE); return 0;
        case WM_KEYDOWN: if (wparam != VK_ESCAPE) break; [[fallthrough]];
        case WM_CLOSE: self->cancel(); return 0;
        case WM_COMMAND: if (LOWORD(wparam) == 1 && HIWORD(wparam) == BN_CLICKED) { self->cancel(); return 0; } break;
    }
    return DefWindowProcW(window,message,wparam,lparam);
}
}
