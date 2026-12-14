#include "TrayMenu.h"
#include <dwmapi.h>

namespace Jupang {
using namespace Gdiplus;
static TrayMenu* activeMenu = nullptr;
static constexpr wchar_t RunKey[] = L"Software\\Microsoft\\Windows\\CurrentVersion\\Run";
static std::wstring StartupCommand() { return L"\"" + ExeDirectory() + L"\\Jupang.exe\" --startup"; }
bool TrayMenu::StartupEnabled() {
    wchar_t value[32768]{}; DWORD bytes = sizeof(value);
    return RegGetValueW(HKEY_CURRENT_USER, RunKey, L"Jupang", RRF_RT_REG_SZ, nullptr, value, &bytes) == ERROR_SUCCESS &&
        _wcsicmp(value, StartupCommand().c_str()) == 0;
}
bool TrayMenu::SetStartup(bool enabled) {
    if (!enabled) { LSTATUS result = RegDeleteKeyValueW(HKEY_CURRENT_USER, RunKey, L"Jupang"); return result == ERROR_SUCCESS || result == ERROR_FILE_NOT_FOUND; }
    HKEY key{};
    if (RegCreateKeyExW(HKEY_CURRENT_USER, RunKey, 0, nullptr, 0, KEY_SET_VALUE, nullptr, &key, nullptr) != ERROR_SUCCESS) return false;
    auto command = StartupCommand();
    LSTATUS result = RegSetValueExW(key, L"Jupang", 0, REG_SZ, reinterpret_cast<const BYTE*>(command.c_str()), DWORD((command.size() + 1) * sizeof(wchar_t)));
    RegCloseKey(key); return result == ERROR_SUCCESS;
}
TrayMenu::~TrayMenu() {
    if (menuHook) UnhookWinEvent(menuHook);
    if (main) DestroyMenu(main);
    if (background) DeleteObject(background);
}
void CALLBACK TrayMenu::PopupStarted(HWINEVENTHOOK, DWORD, HWND window, LONG, LONG, DWORD, DWORD) {
    if (WindowClass(window) != L"#32768") return;
    auto menu = activeMenu;
    if (!menu) return;
    Trace("tray popup styled");
    int corners = 2, border = int(0xfffffffe);
    DwmSetWindowAttribute(window, 33, &corners, sizeof(corners));
    DwmSetWindowAttribute(window, 34, &border, sizeof(border));
    SetWindowSubclass(window, FrameProc, 1, reinterpret_cast<DWORD_PTR>(menu));
    RedrawWindow(window, nullptr, nullptr, RDW_FRAME | RDW_INVALIDATE);
}
LRESULT CALLBACK TrayMenu::FrameProc(HWND window, UINT message, WPARAM wparam, LPARAM lparam, UINT_PTR, DWORD_PTR data) {
    if (message == WM_NCDESTROY) {
        RemoveWindowSubclass(window, FrameProc, 1);
        return DefSubclassProc(window, message, wparam, lparam);
    }
    auto menu = reinterpret_cast<TrayMenu*>(data);
    LRESULT result = DefSubclassProc(window, message, wparam, lparam);
    // Tracking repaints individual rows without WM_PAINT; replace the system
    // submenu triangle after those updates as well as the initial frame.
    if (activeMenu == menu && (message == WM_PAINT || menu->arrowDirty)) {
        RECT bounds{}, first{}; GetWindowRect(window, &bounds);
        HMENU popup = menu->main;
        if (!GetMenuItemRect(nullptr, popup, 0, &first) || !PtInRect(&bounds, { first.left, first.top })) popup = menu->theme;
        if (!GetMenuItemRect(nullptr, popup, 0, &first)) return result;
        HDC dc = GetWindowDC(window);
        RECT frame{ 0, 0, bounds.right - bounds.left, bounds.bottom - bounds.top };
        int inset = first.left - bounds.left;
        int saved = SaveDC(dc); ExcludeClipRect(dc, inset, inset, frame.right - inset, frame.bottom - inset);
        FillRect(dc, &frame, menu->background); RestoreDC(dc, saved);
        if (popup == menu->main) {
            menu->arrowDirty = false;
            RECT row{}; GetMenuItemRect(nullptr, popup, 2, &row); OffsetRect(&row, -bounds.left, -bounds.top);
            bool selected = (GetMenuState(popup, 2, MF_BYPOSITION) & MF_HILITE) != 0;
            COLORREF fill = selected ? menu->hover : menu->surface;
            COLORREF ink = selected && menu->high ? GetSysColor(COLOR_HIGHLIGHTTEXT) : menu->ink;
            Graphics graphics(dc); graphics.SetSmoothingMode(SmoothingModeAntiAlias);
            SolidBrush brush(Color(255, GetRValue(fill), GetGValue(fill), GetBValue(fill)));
            int width = int(std::round(18 * menu->scale));
            graphics.FillRectangle(&brush, row.right-width, row.top, width-3, row.bottom-row.top);
            Pen pen(Color(255,GetRValue(ink),GetGValue(ink),GetBValue(ink)),float(1.3*menu->scale));
            pen.SetStartCap(LineCapRound); pen.SetEndCap(LineCapRound);
            float x=float(row.right-12*menu->scale), y=float((row.top+row.bottom)/2.);
            graphics.DrawLine(&pen,x-3*float(menu->scale),y-3*float(menu->scale),x,y);
            graphics.DrawLine(&pen,x,y,x-3*float(menu->scale),y+3*float(menu->scale));
        }
        ReleaseDC(window, dc); return result;
    }
    return result;
}
TrayAction TrayMenu::show(HWND owner, POINT position, const Preferences& preferences, bool selectionPaused) {
    paused = selectionPaused;
    scale = ScaleAt(position); dark = IsDark(preferences.theme); high = HighContrast();
    surface = high ? GetSysColor(COLOR_MENU) : dark ? RGB(38, 38, 38) : RGB(252, 252, 252);
    ink = high ? GetSysColor(COLOR_MENUTEXT) : dark ? RGB(213, 213, 213) : RGB(62, 62, 62);
    hover = high ? GetSysColor(COLOR_HIGHLIGHT) : dark ? RGB(55, 55, 55) : RGB(237, 237, 237);
    const wchar_t* labels[]{ L"模型连接", L"模型管理", L"主题", L"开机启动", paused ? L"恢复划词" : L"暂停划词", L"退出", L"白色", L"黑色", L"跟随系统" };
    const TrayAction actions[]{ TrayAction::Connection, TrayAction::Management, TrayAction::None, TrayAction::Startup, TrayAction::ToggleSelection, TrayAction::Exit,
        TrayAction::Light, TrayAction::Dark, TrayAction::System };
    static_assert(_countof(labels) == TotalRows && _countof(actions) == TotalRows);
    if (!text.render(labels, TotalRows, 14, 58, 34, scale, false)) return TrayAction::None;
    main = CreatePopupMenu(); theme = CreatePopupMenu(); background = CreateSolidBrush(surface);
    MENUINFO style{}; style.cbSize = sizeof(style); style.fMask = MIM_BACKGROUND | MIM_STYLE; style.hbrBack = background; style.dwStyle = MNS_NOCHECK;
    for (auto menu : { main, theme }) SetMenuInfo(menu, &style);
    for (int i = 0; i < TotalRows; ++i) {
        auto& row = rows[i]; row.label = labels[i]; row.action = actions[i];
        row.checked = row.action == TrayAction::Startup ? StartupEnabled() : i >= MainRows &&
            preferences.theme == (row.action == TrayAction::Light ? 1 : row.action == TrayAction::Dark ? 2 : 0);
        row.accessible = { MSAA_MENU_SIG, DWORD(wcslen(labels[i])), const_cast<PWSTR>(labels[i]) };
        MENUITEMINFOW item{}; item.cbSize = sizeof(item); item.fMask = MIIM_FTYPE | MIIM_ID | MIIM_DATA | MIIM_STRING | MIIM_STATE;
        item.fType = MFT_OWNERDRAW; item.wID = UINT(actions[i]); item.dwItemData = reinterpret_cast<ULONG_PTR>(&row);
        item.dwTypeData = const_cast<PWSTR>(labels[i]); item.fState = row.checked ? MFS_CHECKED : MFS_UNCHECKED;
        if (i == 2) { item.fMask |= MIIM_SUBMENU; item.hSubMenu = theme; }
        InsertMenuItemW(i < MainRows ? main : theme, UINT(-1), TRUE, &item);
    }
    menuHook = SetWinEventHook(EVENT_SYSTEM_MENUPOPUPSTART, EVENT_SYSTEM_MENUPOPUPSTART, nullptr, PopupStarted,
        GetCurrentProcessId(), GetCurrentThreadId(), WINEVENT_OUTOFCONTEXT);
    HWND previous = GetForegroundWindow(); SetForegroundWindow(owner);
    activeMenu = this;
    open = true; painted = false;
    auto selected = TrayAction(TrackPopupMenuEx(main, TPM_RETURNCMD | TPM_RIGHTBUTTON | TPM_WORKAREA,
        position.x, position.y, owner, nullptr));
    open = false; PostMessageW(owner, WM_NULL, 0, 0);
    activeMenu = nullptr;
    if (GetForegroundWindow() == owner && IsWindow(previous)) SetForegroundWindow(previous);
    return selected;
}
bool TrayMenu::message(UINT message, LPARAM data) {
    if (message == WM_MEASUREITEM) {
        auto item = reinterpret_cast<MEASUREITEMSTRUCT*>(data);
        if (item->CtlType != ODT_MENU) return false;
        auto row = reinterpret_cast<Row*>(item->itemData);
        item->itemWidth = UINT(std::round(130 * scale));
        item->itemHeight = UINT(std::round((row->action == TrayAction::Exit ? 40 : 34) * scale));
        return true;
    }
    if (message != WM_DRAWITEM) return false;
    auto item = reinterpret_cast<DRAWITEMSTRUCT*>(data);
    if (item->CtlType != ODT_MENU) return false;
    draw(*item); return true;
}
static void MenuIcon(Graphics& graphics, int index, Color ink, bool paused) {
    Pen pen(ink, 1.3f); pen.SetStartCap(LineCapRound); pen.SetEndCap(LineCapRound); pen.SetLineJoin(LineJoinRound);
    GraphicsPath path;
    if (index == 0) {
        path.AddLine(5.3f,2.f,5.3f,4.7f); path.StartFigure(); path.AddLine(10.7f,2.f,10.7f,4.7f);
        path.StartFigure(); path.AddLine(4.f,4.7f,12.f,4.7f); path.AddLine(12.f,4.7f,12.f,7.3f);
        path.AddArc(4.f,3.3f,8.f,8.f,0.f,180.f); path.AddLine(4.f,7.3f,4.f,4.7f);
        path.StartFigure(); path.AddLine(8.f,11.3f,8.f,14.f);
    } else if (index == 1) {
        for (float x : { 2.7f, 9.3f }) for (float y : { 2.7f, 9.3f }) path.AddRectangle(RectF(x,y,4,4));
    } else if (index == 2) {
        path.AddArc(2.f,2.f,12.f,12.f,70,280); path.AddBezier(8.7f,2.1f,5.5f,7.2f,9.f,10.5f,14.f,8.8f);
    } else if (index == 3) {
        path.AddLine(8.f,2.f,8.f,8.f); path.StartFigure(); path.AddArc(2.7f,2.7f,10.6f,10.6f,-53,286);
    } else if (index == 4) {
        if (paused) {
            path.AddLine(4.f,2.5f,13.f,8.f); path.AddLine(13.f,8.f,4.f,13.5f); path.CloseFigure();
        } else {
            pen.SetWidth(2.f);
            path.AddLine(5.f,3.f,5.f,13.f); path.StartFigure(); path.AddLine(11.f,3.f,11.f,13.f);
        }
    } else {
        path.AddLine(6.7f,2.7f,3.3f,2.7f); path.AddLine(3.3f,2.7f,3.3f,13.3f); path.AddLine(3.3f,13.3f,6.7f,13.3f);
        path.StartFigure(); path.AddLine(6.7f,8.f,14.f,8.f); path.StartFigure(); path.AddLine(11.3f,5.3f,14.f,8.f); path.AddLine(14.f,8.f,11.3f,10.7f);
    }
    graphics.DrawPath(&pen,&path);
}
void TrayMenu::draw(const DRAWITEMSTRUCT& item) {
    auto row = reinterpret_cast<const Row*>(item.itemData); int index = int(row - rows);
    Graphics graphics(item.hDC); graphics.SetSmoothingMode(SmoothingModeAntiAlias); graphics.SetPixelOffsetMode(PixelOffsetModeHalf);
    SolidBrush base(Color(255,GetRValue(surface),GetGValue(surface),GetBValue(surface)));
    graphics.FillRectangle(&base, item.rcItem.left, item.rcItem.top, item.rcItem.right-item.rcItem.left, item.rcItem.bottom-item.rcItem.top);
    bool selected = (item.itemState & ODS_SELECTED) != 0;
    float x = float(item.rcItem.left) / float(scale), y = float(item.rcItem.top) / float(scale) + (row->action == TrayAction::Exit ? 6.f : 0);
    graphics.ScaleTransform(float(scale),float(scale));
    if (selected) {
        SolidBrush fill(Color(255,GetRValue(hover),GetGValue(hover),GetBValue(hover)));
        GraphicsPath shape; float left=x+2, top=y, width=float(item.rcItem.right-item.rcItem.left)/float(scale)-4;
        shape.AddArc(left,top,8.f,8.f,180.f,90.f); shape.AddArc(left+width-8,top,8.f,8.f,270.f,90.f);
        shape.AddArc(left+width-8,top+26,8.f,8.f,0.f,90.f); shape.AddArc(left,top+26,8.f,8.f,90.f,90.f); shape.CloseFigure(); graphics.FillPath(&fill,&shape);
    }
    COLORREF foreground = selected && high ? GetSysColor(COLOR_HIGHLIGHTTEXT) : ink;
    SetTextColor(item.hDC, foreground); SetBkColor(item.hDC, selected ? hover : surface);
    Color color(255,GetRValue(foreground),GetGValue(foreground),GetBValue(foreground));
    if (index < MainRows) { auto state=graphics.Save(); graphics.TranslateTransform(x+10,y+9); MenuIcon(graphics,index,color,paused); graphics.Restore(state); }
    text.draw(graphics,index,int(std::round((x+34)*scale)),int(std::round(y*scale)),color);
    Pen pen(color,1.3f); pen.SetStartCap(LineCapRound); pen.SetEndCap(LineCapRound); pen.SetLineJoin(LineJoinRound);
    float right = float(item.rcItem.right)/float(scale)-12;
    if (row->checked) { float start = index < MainRows ? right-7 : x+11; graphics.DrawLine(&pen,start,y+17,start+3,y+20); graphics.DrawLine(&pen,start+3,y+20,start+9,y+13); }
    if (index == 2) arrowDirty = true;
    if (!painted) { painted=true; Trace("tray painted"); }
}
}
