#pragma once
#include "TextImage.h"
#include <oleacc.h>
#include <commctrl.h>

namespace Jupang {
enum class TrayAction : UINT { None, Connection, Management, Startup, Exit, ToggleSelection, Light = 10, Dark, System };
class TrayMenu {
public:
    ~TrayMenu();
    TrayAction show(HWND owner, POINT position, const Preferences& preferences, bool paused);
    bool message(UINT message, LPARAM data);
    bool visible() const { return open; }
    void hide() { if (open) EndMenu(); }
    static bool StartupEnabled();
    static bool SetStartup(bool enabled);
private:
    struct Row { MSAAMENUINFO accessible{}; const wchar_t* label{}; TrayAction action{}; bool checked = false; };
    static constexpr int MainRows = 6, TotalRows = MainRows + 3;
    Row rows[TotalRows]{};
    HMENU main{}, theme{};
    HBRUSH background{};
    TextImage text;
    double scale = 1;
    bool dark = false, high = false, open = false, painted = false, arrowDirty = false, paused = false;
    COLORREF surface{}, ink{}, hover{};
    HWINEVENTHOOK menuHook{};
    void draw(const DRAWITEMSTRUCT& item);
    static void CALLBACK PopupStarted(HWINEVENTHOOK, DWORD, HWND window, LONG, LONG, DWORD, DWORD);
    static LRESULT CALLBACK FrameProc(HWND window, UINT message, WPARAM, LPARAM, UINT_PTR, DWORD_PTR);
};
}
