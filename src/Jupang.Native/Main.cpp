#include "Common.h"
#include "Selection.h"
#include "Toolbar.h"
#include "TrayMenu.h"
#include "SettingsLoading.h"
#include <shellapi.h>
#include <sddl.h>
#include <gdiplus.h>
#include <uxtheme.h>

namespace Jupang {
constexpr UINT WM_TRAY = WM_APP + 10, WM_MOUSE_INPUT = WM_APP + 11, WM_FOREGROUND_INPUT = WM_APP + 12;
struct MouseInput { UINT message; MSLLHOOKSTRUCT mouse; HWND source, target; uint64_t generation; };
class Host {
public:
    HWND window{};
    std::atomic<uint64_t> generation{ 0 };
    std::atomic<uint32_t> uiState{ 0 };
    std::atomic<bool> stopping{ false }, paused{ false };
    std::unique_ptr<UiBridge> bridge;
    std::unique_ptr<SelectionEngine> selections;
    std::unique_ptr<Toolbar> toolbar;
    std::unique_ptr<TrayMenu> menu;
    std::unique_ptr<SettingsLoading> settingsLoading;
    int settingsRequest = 0;
    Preferences preferences;
    HHOOK mouseHook{}; HWINEVENTHOOK foregroundHook{};
    DWORD inputThread = 0;
    std::thread input;
    HANDLE inputReady{};
    NOTIFYICONDATAW tray{};
    POINT down{}, lastDown{};
    DWORD lastDownAt = 0;
    HWND foreground{};
    bool pressed = false, multiple = false, actionPending = false;
    uint64_t copyGesture = 0;
    DWORD copySequence = 0;
    int copyAttempts = 0;
    static Host* active;
    void setTrayTip() {
        wcscpy_s(tray.szTip, paused ? L"句旁 · 已暂停划词，右键恢复" : L"句旁 · 划词翻译与解释");
    }
    bool own(HWND candidate) const { DWORD id = ProcessOf(candidate); return id == GetCurrentProcessId() || (bridge && id && id == bridge->processId()); }
    bool start(HINSTANCE instance, bool startup) {
        WNDCLASSW type{}; type.lpfnWndProc = WindowProc; type.hInstance = instance; type.lpszClassName = L"JupangResident";
        RegisterClassW(&type);
        window = CreateWindowExW(WS_EX_TOOLWINDOW, type.lpszClassName, L"句旁常驻", WS_POPUP, 0, 0, 0, 0, nullptr, nullptr, instance, this);
        if (!window) return false;
        bridge = std::make_unique<UiBridge>(window);
        settingsLoading = std::make_unique<SettingsLoading>(instance, [this] {
            settingsLoading->hide();
            if (bridge->running()) { Packet packet(Command::CancelSettings); packet.add(settingsRequest); send(std::move(packet)); }
        });
        toolbar = std::make_unique<Toolbar>(instance, [this](Action action) { invoke(action); }, [this] { dismiss(); }, [this](const std::vector<Action>& order) {
            Trace("order requested");
            Preferences next = preferences; std::copy(order.begin(), order.end(), next.order);
            if (bridge->running()) {
                std::copy(order.begin(), order.end(), preferences.order);
                Packet packet(Command::Order); for (auto action : order) packet.add(int(action)); send(std::move(packet));
            } else if (SavePreferences(next, false)) { preferences = next; Trace("order saved"); }
            else {
                ReadPreferences(preferences); toolbar->configure(preferences);
                MessageBoxW(window,L"顺序未能保存，已恢复。请重试。",L"句旁",MB_OK|MB_ICONWARNING);
            }
        });
        ReadPreferences(preferences);
        selections = std::make_unique<SelectionEngine>(window, generation, uiState);
        foreground = GetForegroundWindow();
        inputReady = CreateEventW(nullptr, TRUE, FALSE, nullptr);
        active = this;
        input = std::thread([this] {
            inputThread = GetCurrentThreadId(); MSG message; PeekMessageW(&message, nullptr, WM_USER, WM_USER, PM_NOREMOVE);
            mouseHook = SetWindowsHookExW(WH_MOUSE_LL, MouseHook, GetModuleHandleW(nullptr), 0);
            foregroundHook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, nullptr, ForegroundHook, 0, 0, WINEVENT_OUTOFCONTEXT);
            SetEvent(inputReady);
            while (GetMessageW(&message, nullptr, 0, 0) > 0) { TranslateMessage(&message); DispatchMessageW(&message); }
            if (mouseHook) UnhookWindowsHookEx(mouseHook); if (foregroundHook) UnhookWinEvent(foregroundHook);
        });
        WaitForSingleObject(inputReady, INFINITE); CloseHandle(inputReady); inputReady = nullptr;
        if (!mouseHook || !foregroundHook) return false;
        tray.cbSize = sizeof(tray); tray.hWnd = window; tray.uID = 1; tray.uFlags = NIF_ICON | NIF_MESSAGE | NIF_TIP;
        tray.uCallbackMessage = WM_TRAY; tray.hIcon = LoadIconW(instance, MAKEINTRESOURCEW(1));
        setTrayTip();
        if (!Shell_NotifyIconW(NIM_ADD, &tray)) return false;
        tray.uVersion = NOTIFYICON_VERSION_4; Shell_NotifyIconW(NIM_SETVERSION, &tray);
        if (!preferences.configured && !startup) showSettings();
        return true;
    }
    ~Host() {
        Trace("host shutdown begin");
        stopping = true; ++generation;
        if (input.joinable()) { PostThreadMessageW(inputThread, WM_QUIT, 0, 0); input.join(); }
        Trace("input stopped");
        selections.reset();
        Trace("selection workers stopped");
        if (bridge) bridge->shutdown();
        if (tray.hWnd) Shell_NotifyIconW(NIM_DELETE, &tray);
        toolbar.reset(); bridge.reset();
        if (window) DestroyWindow(window);
        active = nullptr;
        MSG queued;
        while (PeekMessageW(&queued, window, WM_SELECTION, WM_SELECTION, PM_REMOVE)) delete reinterpret_cast<Selection*>(queued.lParam);
        while (PeekMessageW(&queued, window, WM_MOUSE_INPUT, WM_MOUSE_INPUT, PM_REMOVE)) delete reinterpret_cast<MouseInput*>(queued.lParam);
    }
    bool send(Packet packet) {
        KillTimer(window, 1);
        if (bridge->send(std::move(packet))) return true;
        MessageBoxW(nullptr, L"界面未能启动，请确认 Jupang.exe 与 Jupang.Ui.exe 位于同一目录。", L"句旁", MB_OK | MB_ICONWARNING);
        return false;
    }
    void showSettings(bool management = false) {
        Trace("settings requested");
        toolbar->hide();
        bool loading = settingsLoading->visible() || !(uiState.load() & SettingsVisible) || !bridge->running();
        if (loading) { ++settingsRequest; settingsLoading->show(preferences); }
        Packet packet(Command::Settings); packet.add(management ? 1 : 0); packet.add(loading ? settingsRequest : 0);
        if (!send(std::move(packet))) settingsLoading->hide();
    }
    void showTray(POINT position) {
        if (menu && menu->visible()) { menu->hide(); return; }
        toolbar->hide(); ++generation; selections->cancel(); foreground = GetForegroundWindow();
        Trace("tray requested");
        menu = std::make_unique<TrayMenu>();
        auto action = menu->show(window, position, preferences, paused);
        menu.reset();
        if (action == TrayAction::Connection || action == TrayAction::Management) {
            showSettings(action == TrayAction::Management);
        }
        else if (action == TrayAction::Startup) {
            if (!TrayMenu::SetStartup(!TrayMenu::StartupEnabled())) MessageBoxW(window,L"开机启动设置未能保存，请检查当前用户启动项的访问权限后重试。",L"句旁",MB_OK|MB_ICONWARNING);
        }
        else if (action == TrayAction::ToggleSelection) {
            paused = !paused;
            ++generation;
            pressed = multiple = false;
            lastDownAt = 0;
            dismiss();
            setTrayTip();
            Shell_NotifyIconW(NIM_MODIFY, &tray);
        }
        else if (action == TrayAction::Exit) PostQuitMessage(0);
        else if (action == TrayAction::Light || action == TrayAction::Dark || action == TrayAction::System) {
            Trace("theme requested");
            int preference = action == TrayAction::Light ? 1 : action == TrayAction::Dark ? 2 : 0;
            if (bridge->running()) { Packet packet(Command::Theme); packet.add(preference); send(std::move(packet)); }
            else {
                Preferences next = preferences; next.theme = preference;
                if (SavePreferences(next, true)) { preferences = next; toolbar->configure(preferences); Trace("theme saved"); }
                else MessageBoxW(window,L"主题未能保存，当前设置未更改。请检查本机配置目录后重试。",L"句旁",MB_OK|MB_ICONWARNING);
            }
        }
    }
    void tryCopy() {
        // Retry on the message loop, never dispatch nested input while holding
        // a reference to a toolbar selection that might be replaced.
        KillTimer(window, 2);
        if (!copyAttempts || !toolbar->visible() || toolbar->pending() || toolbar->selection().generation != copyGesture) {
            copyAttempts = 0;
            return;
        }
        HWND source = toolbar->selection().source;
        auto result = TryWriteClipboard(window, toolbar->selection().text, copySequence);
        if (result == CopyResult::Busy && --copyAttempts && SetTimer(window, 2, 50, nullptr)) return;
        copyAttempts = 0;
        if (result != CopyResult::Success) { toolbar->copyError(); return; }
        Trace("copy written");
        // Restore only our own activation, never a different user app.
        bool restoreFocus = own(GetForegroundWindow());
        toolbar->hide(); ++generation; selections->cancel();
        if (restoreFocus && IsWindow(source)) SetForegroundWindow(source);
        Trace("copy dismissed");
    }
    void invoke(Action action) {
        Trace(action == Action::Copy ? "copy invoked" : "model invoked");
        if (!toolbar->visible() || toolbar->pending()) return;
        if (action == Action::Copy) {
            copyGesture = toolbar->selection().generation;
            copySequence = GetClipboardSequenceNumber();
            copyAttempts = 5;
            tryCopy();
            return;
        }
        const auto& value = toolbar->selection();
        Packet packet(Command::Selection); packet.add(int(action));
        packet.add(int64_t(reinterpret_cast<intptr_t>(value.source))); packet.add(value.generation);
        packet.add(double(value.start.x)); packet.add(double(value.start.y)); packet.add(double(value.release.x)); packet.add(double(value.release.y));
        for (auto rect : { value.anchor, value.exclusion }) { packet.add(rect.x); packet.add(rect.y); packet.add(rect.w); packet.add(rect.h); }
        // More than 16,000 UTF-16 units always exceeds the 8,000-code-point
        // limit. Keep the original for Copy, skip transferring it to WPF.
        if (value.text.size() > 2 * 8000) packet.add(int32_t(-1));
        else packet.text(value.text);
        toolbar->showPending(action);
        actionPending = true;
        if (!send(std::move(packet))) { toolbar->hide(); actionPending = false; }
    }
    void dismiss() {
        if (menu) menu->hide();
        toolbar->hide();
        selections->cancel();
        auto state = uiState.load();
        if (bridge->processId() && ((state & ResultVisible) || actionPending) && !(state & Pinned)) send(Packet(Command::Dismiss));
        actionPending = false;
    }
    void foregroundChanged(HWND candidate) {
        if (own(candidate) || candidate == foreground || GetForegroundWindow() != candidate) return;
        foreground = candidate; ++generation; selections->cancel(); dismiss();
    }
    void mouse(const MouseInput& captured) {
        if (paused) return;
        if (captured.message != WM_LBUTTONDOWN && captured.message != WM_LBUTTONUP) {
            pressed = false;
            if (!own(captured.target)) dismiss();
            return;
        }
        if (captured.message == WM_LBUTTONDOWN) {
            down = captured.mouse.pt; pressed = !own(captured.target);
            multiple = captured.mouse.time - lastDownAt <= GetDoubleClickTime() && std::abs(down.x - lastDown.x) < 5 && std::abs(down.y - lastDown.y) < 5;
            lastDown = down; lastDownAt = captured.mouse.time;
            if (!own(captured.target)) dismiss();
            return;
        }
        bool wasPressed = pressed; pressed = false;
        if (!wasPressed || (!multiple && std::abs(captured.mouse.pt.x - down.x) < 4 && std::abs(captured.mouse.pt.y - down.y) < 4)) return;
        if (own(captured.source) || captured.source != captured.target || (uiState.load() & Pinned)) return;
        if (captured.generation != generation.load()) return;
        foregroundChanged(captured.source);
        Selection gesture; gesture.source = captured.source; gesture.start = down; gesture.release = captured.mouse.pt; gesture.generation = generation.load();
        selections->queue(std::move(gesture));
    }
    static LRESULT CALLBACK MouseHook(int code, WPARAM message, LPARAM data) {
        if (code >= 0 && active && !active->stopping && !active->paused && (message == WM_LBUTTONDOWN || message == WM_LBUTTONUP ||
            message == WM_RBUTTONDOWN || message == WM_MBUTTONDOWN || message == WM_XBUTTONDOWN)) {
            auto mouse = reinterpret_cast<MSLLHOOKSTRUCT*>(data);
            if (message != WM_LBUTTONUP) ++active->generation;
            auto captured = new MouseInput{ UINT(message), *mouse, GetForegroundWindow(), GetAncestor(WindowFromPoint(mouse->pt), GA_ROOT), active->generation.load() };
            if (!PostMessageW(active->window, WM_MOUSE_INPUT, 0, reinterpret_cast<LPARAM>(captured))) delete captured;
        }
        return CallNextHookEx(nullptr, code, message, data);
    }
    static void CALLBACK ForegroundHook(HWINEVENTHOOK, DWORD, HWND window, LONG, LONG, DWORD, DWORD) { if (active && !active->stopping) PostMessageW(active->window, WM_FOREGROUND_INPUT, 0, reinterpret_cast<LPARAM>(window)); }
    static LRESULT CALLBACK WindowProc(HWND window, UINT message, WPARAM wparam, LPARAM lparam) {
        auto self = reinterpret_cast<Host*>(GetWindowLongPtrW(window, GWLP_USERDATA));
        if (message == WM_NCCREATE) { self = static_cast<Host*>(reinterpret_cast<CREATESTRUCTW*>(lparam)->lpCreateParams); SetWindowLongPtrW(window, GWLP_USERDATA, reinterpret_cast<LONG_PTR>(self)); }
        if (!self) return DefWindowProcW(window, message, wparam, lparam);
        static UINT taskbarCreated = RegisterWindowMessageW(L"TaskbarCreated");
        if (message == taskbarCreated && self->tray.hWnd) { Shell_NotifyIconW(NIM_ADD, &self->tray); self->tray.uVersion = NOTIFYICON_VERSION_4; Shell_NotifyIconW(NIM_SETVERSION, &self->tray); return 0; }
        switch (message) {
            case WM_MEASUREITEM: case WM_DRAWITEM: if (self->menu && self->menu->message(message,lparam)) return TRUE; break;
            case WM_MOUSE_INPUT: { std::unique_ptr<MouseInput> input(reinterpret_cast<MouseInput*>(lparam)); self->mouse(*input); return 0; }
            case WM_FOREGROUND_INPUT: self->foregroundChanged(reinterpret_cast<HWND>(lparam)); return 0;
            case WM_SELECTION: {
                std::unique_ptr<Selection> selection(reinterpret_cast<Selection*>(lparam));
                if (!self->paused && selection->generation == self->generation && GetForegroundWindow() == selection->source && !(self->uiState.load() & Pinned)) self->toolbar->show(*selection, self->preferences);
                return 0;
            }
            case WM_TRAY:
                if (LOWORD(lparam) == WM_CONTEXTMENU) {
                    POINT position{}; GetCursorPos(&position); self->showTray(position);
                }
                else if (LOWORD(lparam) == WM_LBUTTONDBLCLK || LOWORD(lparam) == NIN_KEYSELECT) self->showSettings();
                return 0;
            case WM_UI_EVENT:
                if (!wparam) {
                    if (DWORD(lparam) != self->bridge->processId()) return 0;
                    self->bridge->collect(); self->uiState = 0; self->actionPending = false; KillTimer(window, 1); ReadPreferences(self->preferences);
                    if (self->toolbar->pending()) self->toolbar->hide();
                    self->settingsLoading->hide();
                }
                else if (wparam == UINT_PTR(UiEvent::State)) {
                    self->uiState = uint32_t(lparam); KillTimer(window, 1);
                    if (lparam & ResultVisible) self->actionPending = false;
                    if (!lparam && !self->actionPending && !self->settingsLoading->visible()) SetTimer(window, 1, 5000, nullptr);
                }
                else if (wparam == UINT_PTR(UiEvent::Configuration)) { ReadPreferences(self->preferences); self->toolbar->configure(self->preferences); self->settingsLoading->configure(self->preferences); }
                else if (wparam == UINT_PTR(UiEvent::SaveFailed)) {
                    ReadPreferences(self->preferences); self->toolbar->configure(self->preferences);
                    MessageBoxW(nullptr, lparam == 2 ? L"系统取词接口初始化失败，请重新启动句旁。" : L"顺序未能保存，已恢复。请重试。", L"句旁", MB_OK | MB_ICONWARNING);
                }
                else if (wparam == UINT_PTR(UiEvent::ExitHost)) PostQuitMessage(0);
                else if (wparam == UINT_PTR(UiEvent::Presented)) {
                    if (self->toolbar->pending() && uint32_t(lparam) == uint32_t(self->toolbar->selection().generation)) {
                        Trace("result card presented"); self->toolbar->hide();
                    }
                }
                else if (wparam == UINT_PTR(UiEvent::SettingsPresented) && int(lparam) == self->settingsRequest && self->settingsLoading->visible()) {
                    if (GetForegroundWindow() == self->settingsLoading->window()) {
                        struct Target { DWORD process; HWND window; } target{self->bridge->processId(),nullptr};
                        EnumWindows([](HWND candidate, LPARAM value) -> BOOL {
                            auto target = reinterpret_cast<Target*>(value); wchar_t title[64]{};
                            if (ProcessOf(candidate) == target->process && IsWindowVisible(candidate)) {
                                GetWindowTextW(candidate,title,64);
                                if (!wcscmp(title,L"句旁 · 模型连接")) { target->window=candidate; return FALSE; }
                            }
                            return TRUE;
                        },reinterpret_cast<LPARAM>(&target));
                        if (target.window) SetForegroundWindow(target.window);
                    }
                    Trace("settings presented"); self->settingsLoading->hide();
                }
                return 0;
            case WM_TIMER:
                if (wparam == 2) { self->tryCopy(); return 0; }
                if (wparam == 1) {
                    KillTimer(window, 1);
                    if (self->uiState.load() == 0 && !self->actionPending && !self->toolbar->pending() && !self->settingsLoading->visible() && self->bridge->processId()) self->bridge->retire();
                }
                return 0;
            case WM_REOPEN: self->showSettings(); return 0;
            case WM_SETTINGCHANGE: case WM_THEMECHANGED: ReadPreferences(self->preferences); self->toolbar->configure(self->preferences); return 0;
            case WM_CLOSE: PostQuitMessage(0); return 0;
        }
        return DefWindowProcW(window, message, wparam, lparam);
    }
};
Host* Host::active = nullptr;
static std::wstring Identity() {
    HANDLE token{}; if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token)) return {};
    DWORD count = 0; GetTokenInformation(token, TokenUser, nullptr, 0, &count);
    std::vector<uint8_t> bytes(count); std::wstring identity;
    if (GetTokenInformation(token, TokenUser, bytes.data(), count, &count)) {
        PWSTR sid{}; if (ConvertSidToStringSidW(reinterpret_cast<TOKEN_USER*>(bytes.data())->User.Sid, &sid)) { identity = sid; LocalFree(sid); }
    }
    CloseHandle(token); return identity;
}
static void CALLBACK ShowExisting(void* parameter, BOOLEAN) { PostMessageW(static_cast<HWND>(parameter), WM_REOPEN, 0, 0); }
}
int WINAPI wWinMain(HINSTANCE instance, HINSTANCE, PWSTR, int) {
    using namespace Jupang;
    int argumentCount = 0;
    auto arguments = CommandLineToArgvW(GetCommandLineW(), &argumentCount);
    bool startup = arguments && argumentCount == 2 && wcscmp(arguments[1], L"--startup") == 0;
    if (arguments) LocalFree(arguments);
    auto sid = Identity(); if (sid.empty()) return 1;
    HANDLE mutex = CreateMutexW(nullptr, TRUE, (L"Local\\Jupang-" + sid).c_str());
    if (!mutex) return 1;
    if (GetLastError() == ERROR_ALREADY_EXISTS) {
        if (startup) { CloseHandle(mutex); return 0; }
        HWND previous = FindWindowW(L"JupangResident", nullptr);
        if (previous) PostMessageW(previous, WM_REOPEN, 0, 0);
        else { HANDLE show = OpenEventW(EVENT_MODIFY_STATE, FALSE, (L"Local\\Jupang-Settings-" + sid).c_str()); if (show) { SetEvent(show); CloseHandle(show); } }
        CloseHandle(mutex); return 0;
    }
    CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
    ULONG_PTR drawing{}; Gdiplus::GdiplusStartupInput graphics; Gdiplus::GdiplusStartup(&drawing, &graphics, nullptr); BufferedPaintInit();
    int result = 0;
    {
        Host host;
        if (host.start(instance, startup)) {
            HANDLE show = CreateEventW(nullptr, FALSE, FALSE, (L"Local\\Jupang-Settings-" + sid).c_str()), wait{};
            if (show) RegisterWaitForSingleObject(&wait, show, ShowExisting, host.window, INFINITE, WT_EXECUTEDEFAULT);
            MSG message; while (GetMessageW(&message, nullptr, 0, 0) > 0) { TranslateMessage(&message); DispatchMessageW(&message); }
            if (wait) UnregisterWaitEx(wait, INVALID_HANDLE_VALUE); if (show) CloseHandle(show);
        }
        else { MessageBoxW(nullptr, L"句旁未能启动，请检查系统通知区与桌面可访问性。", L"句旁", MB_OK | MB_ICONERROR); result = 1; }
    }
    BufferedPaintUnInit(); Gdiplus::GdiplusShutdown(drawing); CoUninitialize(); ReleaseMutex(mutex); CloseHandle(mutex); return result;
}
