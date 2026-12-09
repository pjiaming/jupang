#include "Toolbar.h"
#include <gdiplus.h>
#include <uxtheme.h>
#include <windowsx.h>

namespace Jupang {
using namespace Gdiplus;
static Color ColorRef(COLORREF value) { return Color(255, GetRValue(value), GetGValue(value), GetBValue(value)); }
static void RoundFill(Graphics& graphics, const RectF& rect, float radius, const Brush& brush) {
    GraphicsPath path;
    float d = radius * 2;
    path.AddArc(rect.X, rect.Y, d, d, 180, 90); path.AddArc(rect.GetRight() - d, rect.Y, d, d, 270, 90);
    path.AddArc(rect.GetRight() - d, rect.GetBottom() - d, d, d, 0, 90); path.AddArc(rect.X, rect.GetBottom() - d, d, d, 90, 90); path.CloseFigure();
    graphics.FillPath(&brush, &path);
}
static void DrawIcon(Graphics& graphics, Action action, bool failed, const Color& color) {
    Pen pen(color, 1.6f); pen.SetStartCap(LineCapRound); pen.SetEndCap(LineCapRound); pen.SetLineJoin(LineJoinRound);
    GraphicsPath path;
    if (failed) {
        path.AddLine(12.f, 4.f, 21.f, 20.f); path.AddLine(21.f, 20.f, 3.f, 20.f); path.CloseFigure();
        path.StartFigure(); path.AddLine(12.f, 9.f, 12.f, 13.f); path.StartFigure(); path.AddLine(12.f, 16.f, 12.f, 16.5f);
    }
    else if (action == Action::Translate) {
        path.AddLine(3.f, 5.5f, 14.f, 5.5f); path.StartFigure(); path.AddLine(8.5f, 3.f, 8.5f, 5.5f);
        path.StartFigure(); path.AddBezier(11.8f, 5.5f, 11.1f, 10.3f, 8.2f, 13.5f, 3.4f, 15.5f);
        path.StartFigure(); path.AddBezier(5.f, 9.f, 6.3f, 11.3f, 8.4f, 13.2f, 11.f, 14.5f);
        path.StartFigure(); path.AddLine(12.f, 21.f, 16.4f, 10.f); path.AddLine(16.4f, 10.f, 21.f, 21.f);
        path.StartFigure(); path.AddLine(13.5f, 17.3f, 19.5f, 17.3f);
    }
    else if (action == Action::Explain) {
        path.AddBezier(12.f, 6.f, 10.f, 4.f, 6.3f, 3.4f, 3.f, 4.4f); path.AddLine(3.f, 4.4f, 3.f, 17.4f);
        path.AddBezier(3.f, 17.4f, 6.3f, 16.5f, 10.f, 17.f, 12.f, 19.2f);
        path.AddBezier(12.f, 19.2f, 14.f, 17.f, 17.7f, 16.5f, 21.f, 17.4f); path.AddLine(21.f, 17.4f, 21.f, 4.4f);
        path.AddBezier(21.f, 4.4f, 17.7f, 3.4f, 14.f, 4.f, 12.f, 6.f); path.AddLine(12.f, 6.f, 12.f, 19.f);
    }
    else {
        path.AddLine(10.f, 7.f, 18.f, 7.f); path.AddBezier(18.f, 7.f, 20.f, 7.f, 20.f, 7.f, 20.f, 9.f);
        path.AddLine(20.f, 9.f, 20.f, 19.f); path.AddBezier(20.f, 19.f, 20.f, 21.f, 20.f, 21.f, 18.f, 21.f);
        path.AddLine(18.f, 21.f, 10.f, 21.f); path.AddBezier(10.f, 21.f, 8.f, 21.f, 8.f, 21.f, 8.f, 19.f);
        path.AddLine(8.f, 19.f, 8.f, 9.f); path.AddBezier(8.f, 9.f, 8.f, 7.f, 8.f, 7.f, 10.f, 7.f);
        path.StartFigure(); path.AddLine(15.5f, 4.f, 6.f, 4.f); path.AddBezier(6.f, 4.f, 4.f, 4.f, 4.f, 4.f, 4.f, 6.f); path.AddLine(4.f, 6.f, 4.f, 16.f);
    }
    RectF bounds; path.GetBounds(&bounds);
    Matrix centered; centered.Translate(0, 12 - bounds.Y - bounds.Height / 2);
    path.Transform(&centered);
    auto state = graphics.Save();
    graphics.SetPixelOffsetMode(PixelOffsetModeHalf);
    graphics.DrawPath(&pen, &path);
    graphics.Restore(state);
}
Toolbar::Toolbar(HINSTANCE instance, std::function<void(Action)> action, std::function<void(const std::vector<Action>&)> order) : invoke(std::move(action)), saveOrder(std::move(order)) {
    WNDCLASSW type{}; type.lpfnWndProc = WindowProc; type.hInstance = instance; type.lpszClassName = L"JupangToolbar"; type.hCursor = LoadCursorW(nullptr, IDC_ARROW);
    RegisterClassW(&type);
    hwnd = CreateWindowExW(WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST, type.lpszClassName, L"句旁", WS_POPUP, 0, 0, 184, 34, nullptr, nullptr, instance, this);
    const wchar_t* names[]{ L"翻译", L"解释", L"复制选中文字" };
    for (int i = 0; i < 3; ++i) {
        buttons[i] = CreateWindowExW(WS_EX_NOACTIVATE, L"BUTTON", names[i], WS_CHILD | WS_VISIBLE | BS_OWNERDRAW, 0, 0, 58, 28, hwnd, HMENU(INT_PTR(i + 1)), instance, nullptr);
        SetWindowLongPtrW(buttons[i], GWLP_USERDATA, reinterpret_cast<LONG_PTR>(this));
        auto previous = reinterpret_cast<WNDPROC>(SetWindowLongPtrW(buttons[i], GWLP_WNDPROC, reinterpret_cast<LONG_PTR>(ButtonProc)));
        if (!buttonProc) buttonProc = previous;
    }
}
Toolbar::~Toolbar() { DestroyWindow(hwnd); }
void Toolbar::show(const Selection& selection, const Preferences& preferences) {
    hide(); selected = selection; prefs = preferences; scale = ScaleAt(selection.release); failed = false;
    Rect bounds = Place(selection.anchor, selection.release, WorkAt(selection.release), 184, 34, scale, selection.exclusion);
    glass = ApplyMaterial(hwnd, IsDark(prefs.theme));
    SetWindowPos(hwnd, HWND_TOPMOST, int(std::round(bounds.x)), int(std::round(bounds.y)), int(std::round(bounds.w)), int(std::round(bounds.h)), SWP_NOACTIVATE);
    layout(); ShowWindow(hwnd, SW_SHOWNOACTIVATE); InvalidateRect(hwnd, nullptr, FALSE);
}
void Toolbar::showPending(Action action) {
    finish(false); loading = true; pendingAction = action; hover = -1;
    Rect bounds = Place(selected.anchor, selected.release, WorkAt(selected.release), action == Action::Explain ? 420 : 320, 200, scale, selected.exclusion);
    for (auto button : buttons) ShowWindow(button, SW_HIDE);
    SetWindowPos(hwnd, HWND_TOPMOST, int(std::round(bounds.x)), int(std::round(bounds.y)), int(std::round(bounds.w)), int(std::round(bounds.h)), SWP_NOACTIVATE);
    SetTimer(hwnd, 2, 80, nullptr);
    InvalidateRect(hwnd, nullptr, FALSE); UpdateWindow(hwnd);
    Trace("pending card painted");
}
void Toolbar::hide() {
    finish(false); KillTimer(hwnd, 2); ShowWindow(hwnd, SW_HIDE); loading = false;
    for (auto button : buttons) ShowWindow(button, SW_SHOWNOACTIVATE);
    selected = Selection{}; hover = -1; failed = false; SetWindowTextW(buttons[int(Action::Copy)], L"复制选中文字");
}
void Toolbar::configure(const Preferences& preferences) { prefs = preferences; if (visible()) { glass = ApplyMaterial(hwnd, IsDark(prefs.theme)); layout(); InvalidateRect(hwnd, nullptr, FALSE); } }
void Toolbar::copyError() { failed = true; SetWindowTextW(buttons[int(Action::Copy)], L"复制失败，请重试"); InvalidateRect(hwnd, nullptr, FALSE); }
void Toolbar::layout() {
    for (int i = 0; i < 3; ++i) SetWindowPos(buttons[int(prefs.order[i])], nullptr, int(std::round((4 + i * 59) * scale)), int(std::round(3 * scale)), int(std::round(58 * scale)), int(std::round(28 * scale)), SWP_NOZORDER | SWP_NOACTIVATE);
}
void Toolbar::finish(bool commit) {
    KillTimer(hwnd, 1);
    if (held < 0) return;
    int from = 0; for (int i = 0; i < 3; ++i) if (int(prefs.order[i]) == held) from = i;
    POINT cursor{}; GetCursorPos(&cursor); ScreenToClient(hwnd, &cursor);
    bool inside = cursor.x >= 0 && cursor.x < int(184 * scale) && cursor.y >= 0 && cursor.y < int(34 * scale);
    if (commit && sorting && inside) {
        int to = std::clamp(int(std::round((buttonX / scale - 4) / 59.)), 0, 2);
        if (from != to) {
            auto value = prefs.order[from];
            if (from < to) for (int i = from; i < to; ++i) prefs.order[i] = prefs.order[i + 1];
            else for (int i = from; i > to; --i) prefs.order[i] = prefs.order[i - 1];
            prefs.order[to] = value; saveOrder({ prefs.order, prefs.order + 3 });
        }
    }
    held = -1; sorting = false; cancelled = false;
    if (GetCapture() && IsChild(hwnd, GetCapture())) ReleaseCapture();
    layout(); InvalidateRect(hwnd, nullptr, FALSE);
}
bool Toolbar::renderLabels() {
    const wchar_t* labels[]{ L"翻译", L"解释", L"复制" };
    return text.render(labels, 3, 13, 29, 28, scale, true, 3);
}
void Toolbar::paintPending(Graphics& graphics, bool dark, bool high) {
    Color ink = high ? ColorRef(GetSysColor(COLOR_WINDOWTEXT)) : dark ? Color(255,232,232,232) : Color(255,41,41,41);
    Color muted = high ? ink : dark ? Color(255,193,193,193) : Color(255,93,93,93);
    SolidBrush track(high ? ColorRef(GetSysColor(COLOR_MENU)) : dark ? Color(255,40,40,40) : Color(255,233,233,233));
    RoundFill(graphics, RectF(10,16,108,30), 10, track);
    SolidBrush active(high ? ColorRef(GetSysColor(COLOR_HIGHLIGHT)) : dark ? Color(255,84,84,84) : Color(255,255,255,255));
    RoundFill(graphics, RectF(pendingAction == Action::Translate ? 12.f : 64.f,18,52,26), 8, active);
    for (int i=0; i<2; ++i) {
        Color label = int(pendingAction) == i ? (high ? ColorRef(GetSysColor(COLOR_HIGHLIGHTTEXT)) : ink) : muted;
        text.draw(graphics,i,int(std::round((25+i*52)*scale)),int(std::round(17*scale)),label);
    }
    const wchar_t* labels[]{ L"正在翻译…", L"正在解释…" };
    if (pendingText.render(labels,2,14,128,32,scale,false))
        pendingText.draw(graphics,int(pendingAction),int(std::round(40*scale)),int(std::round(62*scale)),muted);
    Pen spinner(muted,1.5f); spinner.SetStartCap(LineCapRound); spinner.SetEndCap(LineCapRound);
    graphics.DrawArc(&spinner,16.f,70.f,16.f,16.f,float(GetTickCount64()%1000)*.36f,260.f);
}
void Toolbar::paint() {
    PAINTSTRUCT paint; HDC target = BeginPaint(hwnd, &paint);
    if (!renderLabels()) {
        EndPaint(hwnd, &paint); hide();
        MessageBoxW(nullptr, L"浮条文字未能绘制，请重新启动句旁后重试。", L"句旁", MB_OK | MB_ICONWARNING);
        return;
    }
    RECT client{}; GetClientRect(hwnd, &client); HDC buffer{};
    auto painting = BeginBufferedPaint(target, &client, BPBF_TOPDOWNDIB, nullptr, &buffer);
    if (!painting) { EndPaint(hwnd, &paint); return; }
    {
        Graphics graphics(buffer); graphics.SetCompositingMode(CompositingModeSourceCopy);
        bool dark = IsDark(prefs.theme), high = HighContrast();
        BYTE coverage = glass ? 232 : 255;
        graphics.Clear(high ? ColorRef(GetSysColor(COLOR_WINDOW)) : dark ? Color(coverage, 52, 52, 52) : Color(coverage, 248, 248, 248));
        graphics.SetCompositingMode(CompositingModeSourceOver); graphics.SetSmoothingMode(SmoothingModeAntiAlias);
        graphics.ScaleTransform(float(scale), float(scale));
        if (loading) paintPending(graphics,dark,high);
        else {
            Color ink = high ? ColorRef(GetSysColor(COLOR_WINDOWTEXT)) : dark ? Color(255, 232, 232, 232) : Color(255, 41, 41, 41);
            SolidBrush rule(high ? ink : dark ? Color(18, 232, 232, 232) : Color(22, 41, 41, 41));
            for (int i = 0; i < 2; ++i) graphics.FillRectangle(&rule, float(62 + i * 59), 10.f, 1.f, 14.f);
            auto draw = [&](Action action, float x) {
                int index = int(action);
                Color foreground = high && (index == hover || index == held) ? ColorRef(GetSysColor(COLOR_HIGHLIGHTTEXT)) : ink;
                if (index == hover || index == held) {
                    bool pressed = held == index;
                    SolidBrush fill(high ? ColorRef(GetSysColor(COLOR_HIGHLIGHT)) : dark ? (pressed ? Color(255, 99, 99, 99) : Color(255, 85, 85, 85)) : (pressed ? Color(255, 219, 219, 219) : Color(255, 231, 231, 231)));
                    RoundFill(graphics, RectF(x, 3, 58, 28), 10, fill);
                }
                if (sorting && held == index) { Pen line(high ? ColorRef(GetSysColor(COLOR_HIGHLIGHT)) : dark ? Color(255, 184, 184, 184) : Color(255, 133, 133, 133), 1); graphics.DrawRectangle(&line, x + 1, 4.f, 56.f, 26.f); }
                auto state = graphics.Save(); graphics.TranslateTransform(x + 6, 9); graphics.ScaleTransform(16.f / 24, 16.f / 24);
                Color icon = high ? foreground : failed && action == Action::Copy ? (dark ? Color(255, 255, 163, 156) : Color(255, 176, 42, 36)) : dark ? Color(255, 218, 218, 218) : Color(255, 72, 72, 72);
                DrawIcon(graphics, action, failed && action == Action::Copy, icon); graphics.Restore(state);
                text.draw(graphics, index, int(std::round((x + 25) * scale)), int(std::round(3 * scale)), foreground);
            };
            for (int i = 0; i < 3; ++i) if (!sorting || int(prefs.order[i]) != held) draw(prefs.order[i], float(4 + i * 59));
            if (sorting && held >= 0) draw(Action(held), float(buttonX / scale));
        }
    }
    EndBufferedPaint(painting, TRUE); EndPaint(hwnd, &paint);
}
LRESULT CALLBACK Toolbar::WindowProc(HWND window, UINT message, WPARAM wparam, LPARAM lparam) {
    auto self = reinterpret_cast<Toolbar*>(GetWindowLongPtrW(window, GWLP_USERDATA));
    if (message == WM_NCCREATE) { self = static_cast<Toolbar*>(reinterpret_cast<CREATESTRUCTW*>(lparam)->lpCreateParams); SetWindowLongPtrW(window, GWLP_USERDATA, reinterpret_cast<LONG_PTR>(self)); }
    if (!self) return DefWindowProcW(window, message, wparam, lparam);
    switch (message) {
        case WM_MOUSEACTIVATE: return MA_NOACTIVATE;
        case WM_ERASEBKGND: return 1;
        case WM_PAINT: self->paint(); return 0;
        case WM_DRAWITEM: InvalidateRect(window, nullptr, FALSE); return TRUE;
        case WM_COMMAND: if (HIWORD(wparam) == BN_CLICKED && LOWORD(wparam) >= 1 && LOWORD(wparam) <= 3) self->invoke(Action(LOWORD(wparam) - 1)); return 0;
        case WM_TIMER:
            if (wparam == 2) { if (self->loading) InvalidateRect(window,nullptr,FALSE); return 0; }
            if (wparam == 1 && self->held >= 0 && !self->cancelled && (GetAsyncKeyState(VK_LBUTTON) & 0x8000)) { self->sorting = true; InvalidateRect(window, nullptr, FALSE); } KillTimer(window, 1); return 0;
        case WM_SETTINGCHANGE: case WM_THEMECHANGED: self->configure(self->prefs); return 0;
    }
    return DefWindowProcW(window, message, wparam, lparam);
}
LRESULT CALLBACK Toolbar::ButtonProc(HWND window, UINT message, WPARAM wparam, LPARAM lparam) {
    auto self = reinterpret_cast<Toolbar*>(GetWindowLongPtrW(window, GWLP_USERDATA));
    if (!self) return DefWindowProcW(window, message, wparam, lparam);
    int index = GetDlgCtrlID(window) - 1;
    switch (message) {
        case BM_CLICK: Trace("toolbar BM_CLICK"); self->invoke(Action(index)); return 0;
        case WM_ERASEBKGND: return 1;
        case WM_PAINT: { PAINTSTRUCT paint; BeginPaint(window, &paint); EndPaint(window, &paint); return 0; }
        case WM_MOUSEACTIVATE: return MA_NOACTIVATE;
        case WM_LBUTTONDOWN: {
            self->finish(false); self->held = index; self->press = { GET_X_LPARAM(lparam), GET_Y_LPARAM(lparam) }; ClientToScreen(window, &self->press);
            RECT rect{}; GetWindowRect(window, &rect); POINT position{ rect.left, rect.top }; ScreenToClient(self->hwnd, &position);
            self->buttonX = position.x; self->pressedX = self->press.x - rect.left;
            SetCapture(window); SetTimer(self->hwnd, 1, 400, nullptr); InvalidateRect(self->hwnd, nullptr, FALSE); return 0;
        }
        case WM_MOUSEMOVE: {
            self->hover = index; TRACKMOUSEEVENT track{ sizeof(track), TME_LEAVE, window, 0 }; TrackMouseEvent(&track);
            if (self->held == index) {
                POINT cursor{ GET_X_LPARAM(lparam), GET_Y_LPARAM(lparam) }; ClientToScreen(window, &cursor);
                if (!self->sorting && (std::abs(cursor.x - self->press.x) > 4 || std::abs(cursor.y - self->press.y) > 4)) { self->cancelled = true; KillTimer(self->hwnd, 1); }
                if (self->sorting) {
                    ScreenToClient(self->hwnd, &cursor); self->buttonX = cursor.x - self->pressedX;
                    SetWindowPos(window, HWND_TOP, self->buttonX, int(3 * self->scale), 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
                }
            }
            InvalidateRect(self->hwnd, nullptr, FALSE); return 0;
        }
        case WM_MOUSELEAVE: self->hover = -1; InvalidateRect(self->hwnd, nullptr, FALSE); return 0;
        case WM_LBUTTONUP: {
            bool click = self->held == index && !self->sorting && !self->cancelled;
            RECT rect{}; GetClientRect(window, &rect); POINT point{ GET_X_LPARAM(lparam), GET_Y_LPARAM(lparam) }; click = click && PtInRect(&rect, point);
            self->finish(true); if (click) self->invoke(Action(index)); return 0;
        }
        case WM_CAPTURECHANGED: if (self->held >= 0) self->finish(false); return 0;
    }
    return CallWindowProcW(self->buttonProc, window, message, wparam, lparam);
}
}
