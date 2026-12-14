#include "Common.h"
#include <dwmapi.h>
#include <shcore.h>
#include <shellscalingapi.h>
#include <shlobj.h>
#include <shlwapi.h>
#include <xmllite.h>
#include <cwctype>

namespace Jupang {
int ToolbarSlot(double buttonLeft) {
    return std::clamp(int(std::round((buttonLeft - 4) / 59.)), 0, 2);
}
bool MoveToolbarAction(Preferences& prefs, Action action, int slot) {
    auto first = prefs.order;
    auto found = std::find(first, first + 3, action);
    if (slot < 0 || slot > 2 || found == first + 3 || found == first + slot) return false;
    auto target = first + slot;
    if (found < target) std::rotate(found, found + 1, target + 1);
    else std::rotate(target, found, found + 1);
    return true;
}
double ScaleAt(POINT point) {
    UINT x = 96, y = 96;
    GetDpiForMonitor(MonitorFromPoint(point, MONITOR_DEFAULTTONEAREST), MDT_EFFECTIVE_DPI, &x, &y);
    return x / 96.;
}
Rect WorkAt(POINT point) {
    MONITORINFO info{ sizeof(info) };
    GetMonitorInfoW(MonitorFromPoint(point, MONITOR_DEFAULTTONEAREST), &info);
    return { double(info.rcWork.left), double(info.rcWork.top), double(info.rcWork.right - info.rcWork.left), double(info.rcWork.bottom - info.rcWork.top) };
}
Rect Place(Rect anchor, POINT release, Rect work, double width, double height, double scale, Rect avoid, double preferredSpace) {
    double gap = 8 * scale;
    width = std::min(width * scale, work.w); height = std::min(height * scale, work.h);
    double top = anchor.empty() ? release.y : anchor.y, bottom = anchor.empty() ? release.y : anchor.bottom();
    avoid.intersect(work);
    if (!avoid.empty()) { top = std::min(top, avoid.y); bottom = std::max(bottom, avoid.bottom()); }
    double left = !anchor.empty() ? anchor.x : !avoid.empty() ? avoid.x : release.x;
    Rect result{ std::clamp(left, work.x, work.right() - width), bottom + gap, width, height };
    double upper = top - gap - work.y, lower = work.bottom() - result.y;
    if (lower < height || (lower < preferredSpace * scale && upper > lower && upper >= height)) result.y = top - gap - height;
    result.y = std::clamp(result.y, work.y, work.bottom() - height);
    if (avoid.overlaps(result)) {
        if (avoid.right() + gap + width <= work.right()) result.x = avoid.right() + gap;
        else if (avoid.x - gap - width >= work.x) result.x = avoid.x - gap - width;
    }
    return result;
}
Rect Protect(Rect bounds, POINT start, POINT release, double scale) {
    double first = std::min(start.y, release.y), last = std::max(start.y, release.y);
    if (!bounds.empty() && first >= bounds.y - 2 * scale && last <= bounds.bottom() + 2 * scale) return bounds;
    Rect gesture{ double(std::min(start.x, release.x)), first - 18 * scale, double(std::abs(start.x - release.x) + 1), last - first + 36 * scale };
    gesture.unite(bounds); return gesture;
}
bool NearGesture(Rect bounds, POINT start, POINT release, double scale) {
    // Some applications retain the previous text selection while the user
    // drags a splitter, a scrollbar or the window itself.
    if (bounds.empty()) return true;
    const double margin = 14 * scale;
    Rect gesture{ std::min(start.x, release.x) - margin, std::min(start.y, release.y) - margin,
        std::abs(start.x - release.x) + 2 * margin, std::abs(start.y - release.y) + 2 * margin };
    return bounds.overlaps(gesture);
}
Rect EditorSelection(Rect bounds, Rect row, Rect viewport, POINT start, POINT release, const std::wstring& text) {
    if (row.empty()) return bounds;
    size_t visible = text.size();
    while (visible && IsWhitespace(text[visible - 1])) --visible;
    int lines = 1, trailing = 0;
    for (size_t i = 0; i < text.size(); ++i) if (text[i] == L'\n') (i < visible ? lines : trailing)++;
    int gestureRows = int(std::abs(std::floor((release.y - row.y) / row.h) - std::floor((start.y - row.y) / row.h))) + 1;
    bool blank = trailing > 0 && gestureRows >= lines + trailing;
    int rows = std::max(lines, std::max(1, gestureRows - (blank ? trailing : 0)));
    double releaseRow = row.y + std::floor((release.y - row.y) / row.h) * row.h;
    double top = release.y >= start.y ? releaseRow - (rows - 1 + (blank ? trailing : 0)) * row.h : releaseRow;
    double left = rows > 1 ? row.x : bounds.empty() ? std::min(start.x, release.x) : bounds.x;
    double right = std::max(left + 1, double(std::max(start.x, release.x)));
    if (!bounds.empty()) right = std::max(right, bounds.right());
    Rect result{ left, top, right - left, rows * row.h };
    if (!viewport.empty()) result.intersect(viewport);
    return result;
}
std::wstring ExeDirectory() {
    wchar_t path[32768]{}; GetModuleFileNameW(nullptr, path, 32768);
    std::wstring value(path); return value.substr(0, value.find_last_of(L'\\'));
}
std::wstring ConfigPath() {
    PWSTR path{};
    if (FAILED(SHGetKnownFolderPath(FOLDERID_LocalAppData, 0, nullptr, &path))) return {};
    std::wstring value = std::wstring(path) + L"\\Jupang\\connections.xml";
    CoTaskMemFree(path); return value;
}
std::wstring WindowClass(HWND window) { wchar_t name[256]{}; GetClassNameW(window, name, 256); return name; }
DWORD ProcessOf(HWND window) { DWORD id = 0; GetWindowThreadProcessId(window, &id); return id; }
bool IsWhitespace(wchar_t value) {
    // Match .NET Char.IsWhiteSpace independently of the process C locale.
    return (value >= L'\t' && value <= L'\r') || value == L' ' || value == 0x85 || value == 0xa0 || value == 0x1680 ||
        (value >= 0x2000 && value <= 0x200a) || value == 0x2028 || value == 0x2029 || value == 0x202f || value == 0x205f || value == 0x3000;
}
bool HasText(const std::wstring& text) { return std::any_of(text.begin(), text.end(), [](wchar_t c) { return !IsWhitespace(c); }); }
void Trace(const char* event) {
    wchar_t path[32768]{};
    if (!GetEnvironmentVariableW(L"JUPANG_NATIVE_TRACE", path, 32768)) return;
    HANDLE file = CreateFileW(path, FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE) return;
    std::string line = std::to_string(GetTickCount64()) + " " + event + "\r\n"; DWORD written = 0;
    WriteFile(file, line.data(), DWORD(line.size()), &written, nullptr); CloseHandle(file);
}
bool HighContrast() { HIGHCONTRASTW high{ sizeof(high) }; SystemParametersInfoW(SPI_GETHIGHCONTRAST, sizeof(high), &high, 0); return (high.dwFlags & HCF_HIGHCONTRASTON) != 0; }
bool IsDark(int preference) {
    if (HighContrast()) return GetSysColor(COLOR_WINDOW) == RGB(0, 0, 0);
    if (preference) return preference == 2;
    DWORD light = 1, size = sizeof(light);
    RegGetValueW(HKEY_CURRENT_USER, L"Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize", L"AppsUseLightTheme", RRF_RT_REG_DWORD, nullptr, &light, &size);
    return light == 0;
}
bool ApplyMaterial(HWND window, bool dark, bool glass) {
    int mode = dark, corners = 2, border = HighContrast() ? int(GetSysColor(COLOR_WINDOWTEXT)) : int(0xfffffffe);
    DwmSetWindowAttribute(window, 20, &mode, sizeof(mode));
    DwmSetWindowAttribute(window, 33, &corners, sizeof(corners));
    DwmSetWindowAttribute(window, 34, &border, sizeof(border));
    DWORD effects = 1, size = sizeof(effects);
    RegGetValueW(HKEY_CURRENT_USER, L"Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize", L"EnableTransparency", RRF_RT_REG_DWORD, nullptr, &effects, &size);
    int backdrop = glass && effects && !HighContrast() ? 3 : 1;
    if (FAILED(DwmSetWindowAttribute(window, 38, &backdrop, sizeof(backdrop)))) backdrop = 1;
    MARGINS margins = backdrop == 3 ? MARGINS{ -1, -1, -1, -1 } : MARGINS{};
    DwmExtendFrameIntoClientArea(window, &margins);
    return backdrop == 3;
}
bool ReadPreferences(Preferences& prefs, const std::wstring& path) {
    if (path.empty()) return false;
    if (GetFileAttributesW(path.c_str()) == INVALID_FILE_ATTRIBUTES && GetLastError() == ERROR_FILE_NOT_FOUND) { prefs = {}; return true; }
    ComPtr<IStream> stream;
    if (FAILED(SHCreateStreamOnFileEx(path.c_str(), STGM_READ | STGM_SHARE_DENY_WRITE, FILE_ATTRIBUTE_NORMAL, FALSE, nullptr, &stream))) return false;
    STATSTG stat{};
    if (FAILED(stream->Stat(&stat, STATFLAG_NONAME)) || stat.cbSize.QuadPart > 1048576) return false;
    ComPtr<IXmlReader> reader;
    if (FAILED(CreateXmlReader(IID_PPV_ARGS(&reader), nullptr)) || FAILED(reader->SetInput(stream.Get()))) return false;
    reader->SetProperty(XmlReaderProperty_DtdProcessing, DtdProcessing_Prohibit);
    Preferences next;
    XmlNodeType type; HRESULT hr; bool root = false, order = false; int slot = 0;
    while ((hr = reader->Read(&type)) == S_OK) {
        const wchar_t* name{}; reader->GetLocalName(&name, nullptr);
        if (type == XmlNodeType_Element) {
            if (!root) {
                if (wcscmp(name, L"JupangConnections")) return false;
                root = true;
                if (reader->MoveToAttributeByName(L"ThemePreference", nullptr) == S_OK) {
                    const wchar_t* value{}; reader->GetValue(&value, nullptr);
                    if (!wcscmp(value, L"Dark")) next.theme = 2;
                    else if (!wcscmp(value, L"Light")) next.theme = 1;
                    else if (wcscmp(value, L"System")) return false;
                }
                reader->MoveToElement();
                if (reader->MoveToAttributeByName(L"CurrentConnectionId", nullptr) == S_OK) {
                    const wchar_t* value{}; reader->GetValue(&value, nullptr); next.configured = *value != 0;
                }
                reader->MoveToElement();
            }
            else if (!wcscmp(name, L"ToolbarOrder")) { order = true; slot = 0; }
        }
        else if (type == XmlNodeType_Text && order) {
            const wchar_t* value{}; reader->GetValue(&value, nullptr);
            if (slot >= 3) return false;
            if (!wcscmp(value, L"Translate")) next.order[slot++] = Action::Translate;
            else if (!wcscmp(value, L"Explain")) next.order[slot++] = Action::Explain;
            else if (!wcscmp(value, L"Copy")) next.order[slot++] = Action::Copy;
            else return false;
        }
        else if (type == XmlNodeType_EndElement && !wcscmp(name, L"ToolbarOrder")) {
            if (slot != 3 || next.order[0] == next.order[1] || next.order[0] == next.order[2] || next.order[1] == next.order[2]) return false;
            order = false;
        }
    }
    if (hr != S_FALSE || !root || order) return false;
    prefs = next; return true;
}
}
