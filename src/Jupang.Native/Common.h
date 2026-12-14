#pragma once
#ifndef UNICODE
#define UNICODE
#define _UNICODE
#endif
#define NOMINMAX
#include <windows.h>
#include <wrl/client.h>
#include <algorithm>
#include <atomic>
#include <chrono>
#include <cmath>
#include <condition_variable>
#include <cstdint>
#include <functional>
#include <memory>
#include <mutex>
#include <string>
#include <thread>
#include <vector>

namespace Jupang {
using Microsoft::WRL::ComPtr;
using Clock = std::chrono::steady_clock;
constexpr UINT WM_SELECTION = WM_APP + 1, WM_UI_EVENT = WM_APP + 2;
constexpr UINT WM_REOPEN = WM_APP + 3, WM_RELOAD = WM_APP + 4;
constexpr uint32_t ProtocolVersion = 1, MaxPacket = 32 * 1024 * 1024;
enum class Command : uint32_t { Selection = 1, Settings = 2, Dismiss = 4, Theme, Order, Shutdown, CancelSettings };
enum class UiEvent : uint32_t { State = 1, Configuration, SaveFailed, ExitHost, Presented, SettingsPresented };
enum State : uint32_t { ResultVisible = 1, Pinned = 2, SettingsVisible = 4 };
enum class Action : int { Translate, Explain, Copy };
struct Rect {
    double x = 0, y = 0, w = 0, h = 0;
    bool empty() const { return w <= 0 || h <= 0; }
    double right() const { return x + w; }
    double bottom() const { return y + h; }
    void unite(const Rect& r) {
        if (r.empty()) return;
        if (empty()) { *this = r; return; }
        double endX = std::max(right(), r.right()), endY = std::max(bottom(), r.bottom());
        x = std::min(x, r.x); y = std::min(y, r.y); w = endX - x; h = endY - y;
    }
    void intersect(const Rect& r) {
        double endX = std::min(right(), r.right()), endY = std::min(bottom(), r.bottom());
        x = std::max(x, r.x); y = std::max(y, r.y); w = std::max(0., endX - x); h = std::max(0., endY - y);
    }
    bool overlaps(const Rect& r) const { return !empty() && !r.empty() && x < r.right() && right() > r.x && y < r.bottom() && bottom() > r.y; }
};
struct Selection {
    HWND source{};
    POINT start{}, release{};
    Rect anchor{}, exclusion{}, editorRow{}, viewport{};
    std::wstring text;
    uint64_t generation = 0;
    Clock::time_point released = Clock::now();
    bool compatibility = false;
};
double ScaleAt(POINT point);
Rect WorkAt(POINT point);
Rect Place(Rect anchor, POINT release, Rect work, double width, double height, double scale, Rect avoid, double preferredSpace = 0);
Rect Protect(Rect bounds, POINT start, POINT release, double scale);
bool NearGesture(Rect bounds, POINT start, POINT release, double scale);
Rect EditorSelection(Rect bounds, Rect row, Rect viewport, POINT start, POINT release, const std::wstring& text);
std::wstring ExeDirectory();
std::wstring ConfigPath();
std::wstring WindowClass(HWND window);
DWORD ProcessOf(HWND window);
bool HasText(const std::wstring& text);
bool IsWhitespace(wchar_t value);
void Trace(const char* event);

struct Preferences {
    int theme = 0;
    Action order[3] = { Action::Translate, Action::Explain, Action::Copy };
    bool configured = false;
};
int ToolbarSlot(double buttonLeft);
bool MoveToolbarAction(Preferences& prefs, Action action, int slot);
bool ReadPreferences(Preferences& prefs, const std::wstring& path = ConfigPath());
bool SavePreferences(const Preferences& prefs, bool themeOnly, const std::wstring& path = ConfigPath());
bool IsDark(int preference);
bool HighContrast();
bool ApplyMaterial(HWND window, bool dark, bool glass = true);

struct Packet {
    Command command;
    std::vector<uint8_t> data;
    explicit Packet(Command kind) : command(kind) {}
    template<class T> void add(const T& value) {
        auto bytes = reinterpret_cast<const uint8_t*>(&value);
        data.insert(data.end(), bytes, bytes + sizeof(T));
    }
    void text(const std::wstring& value) {
        add(static_cast<uint32_t>(value.size()));
        auto bytes = reinterpret_cast<const uint8_t*>(value.data());
        data.insert(data.end(), bytes, bytes + value.size() * sizeof(wchar_t));
    }
};
class UiBridge {
public:
    explicit UiBridge(HWND host);
    ~UiBridge();
    bool send(Packet packet);
    void collect();
    void retire();
    void shutdown();
    DWORD processId() const { return pid.load(); }
    bool running() const { return process && !retiring && WaitForSingleObject(process, 0) == WAIT_TIMEOUT; }
private:
    bool launch();
    HWND host;
    HANDLE process{}, input{}, output{}, job{};
    std::atomic<DWORD> pid{ 0 };
    std::thread writer, reader;
    std::mutex lock;
    std::condition_variable changed;
    std::vector<Packet> pending;
    bool stopping = false, retiring = false;
};
}
