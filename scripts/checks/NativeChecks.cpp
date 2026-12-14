#include "Clipboard.h"
#include <iostream>
#include <fstream>
#include <stdexcept>
#include <cwctype>
#include <limits>

// Simulate the Win32 clipboard in memory. Do not use the desktop clipboard or inject keys.
namespace Jupang {
namespace Fake {
static HGLOBAL value{};
static HWND source = HWND(1), owner{};
static DWORD sequence = 0;
static bool interfere = false, interfereAfterRead = false, busy = false;
static int shortcuts = 0;
static std::wstring next;
static void replace(const std::wstring& text, HWND from) {
    if (value) GlobalFree(value);
    size_t size = (text.size() + 1) * sizeof(wchar_t);
    value = GlobalAlloc(GMEM_MOVEABLE, size);
    void* bytes = GlobalLock(value);
    memcpy(bytes, text.c_str(), size);
    GlobalUnlock(value);
    owner = from;
    ++sequence;
}
}
static auto OpenClipboard = [](HWND) { return !Fake::busy; };
static auto CloseClipboard = [] {
    if (Fake::interfere) {
        Fake::interfere = false;
        Fake::replace(L"external", HWND(2));
    }
    return true;
};
static auto GetClipboardSequenceNumber = [] { return Fake::sequence; };
static auto GetClipboardOwner = [] { return Fake::owner; };
static auto GetOpenClipboardWindow = [] { return HWND(0); };
static auto GetClipboardFormatNameW = [](UINT, wchar_t*, int) { return 0; };
static auto RegisterClipboardFormatW = [](const wchar_t*) { return 0xc001; };
static auto EnumClipboardFormats = [](UINT format) { return format || !Fake::value ? 0 : CF_UNICODETEXT; };
static auto IsClipboardFormatAvailable = [](UINT format) { return format == CF_UNICODETEXT && Fake::value; };
static auto GetClipboardData = [](UINT format) {
    if (Fake::interfereAfterRead && Fake::owner == Fake::source) Fake::interfere = true;
    return format == CF_UNICODETEXT ? Fake::value : nullptr;
};
static auto EmptyClipboard = [] {
    if (Fake::value) GlobalFree(Fake::value);
    Fake::value = nullptr; ++Fake::sequence;
    return true;
};
static auto SetClipboardData = [](UINT, HANDLE handle) {
    Fake::value = handle; ++Fake::sequence;
    return handle;
};
static auto GetAsyncKeyState = [](int) {
    return 0;
};
static auto SendInput = [](UINT count, INPUT*, int) {
    ++Fake::shortcuts; Fake::replace(Fake::next, Fake::source);
    return count;
};
static DWORD SimulatedProcess(HWND hwnd) { return static_cast<DWORD>(reinterpret_cast<ULONG_PTR>(hwnd)); }
}
#define ProcessOf SimulatedProcess
#include "Clipboard.cpp"
#undef ProcessOf
using namespace Jupang;
static int passed = 0;
static void check(bool value, const char* name) {
    if (!value) throw std::runtime_error(name);
    ++passed;
}
static void copyExample(const std::wstring& selection, bool expectedText) {
    Fake::replace(L"original",HWND(3));
    Fake::next = selection;
    bool attempted = false;
    auto result = ReadCompatibility(HWND(4), Fake::source, Shortcut::Standard, []{ return true; }, attempted);
    check(attempted && result == (expectedText ? selection : L""), "selected text");
    check(ReadUnicode() == L"original","restore previous clipboard");
}
static void checkPlacement() {
    check(ToolbarSlot(-50) == 0 && ToolbarSlot(4) == 0 && ToolbarSlot(63) == 1 && ToolbarSlot(240) == 2, "toolbar slots");
    for (int from = 0; from < 3; ++from) {
        for (int to = 0; to < 3; ++to) {
            Preferences prefs;
            auto action = prefs.order[from];
            bool changed = MoveToolbarAction(prefs, action, to);
            check(changed == (from != to) && prefs.order[to] == action, "drop on previewed slot");
            MoveToolbarAction(prefs, action, from);
            check(prefs.order[0] == Action::Translate && prefs.order[1] == Action::Explain &&
                prefs.order[2] == Action::Copy, "other toolbar actions retain relative order");
        }
    }
    const Rect work{ -1920, -120, 1920, 1080 };
    for (double dpi : { 1.0, 1.25, 1.5, 2.0 }) {
        const Rect bounds{ -620, 780, 400, 60 };
        check(NearGesture(bounds, { -220, 810 }, { -620, 810 }, dpi), "backwards selection");
        check(NearGesture(bounds, { -235, 810 }, { -235, 810 }, dpi), "double click");
        check(!NearGesture(bounds, { -5, 810 }, { -5, 860 }, dpi), "old selection while scrolling");
        check(NearGesture({}, { -520, 50 }, { -450, 50 }, dpi), "missing text geometry");
        const auto card = Place(bounds, { -230, 810 }, work, 420, 200, dpi, bounds);
        check(card.x >= work.x && card.right() <= work.right() && card.y >= work.y && card.bottom() < bounds.y, "card above selection");
        const Rect low{ -820, work.bottom() - 230 * dpi, 120, 22 * dpi };
        const auto pending = Place(low, { -800, LONG(low.y) }, work, 320, 176, dpi, low, 232);
        check(pending.bottom() <= low.y, "avoid flipping loading card when text arrives");
        const Rect column{ -1850, -100, 700, 1040 };
        const auto side = Place(column, { -1180, 928 }, work, 420, 380, dpi, column);
        check(side.x > column.right() && side.right() <= work.right() && !column.overlaps(side), "side placement");
    }
}
static void checkPreferences() {
    GUID id{};
    if (FAILED(CoCreateGuid(&id))) throw std::runtime_error("temporary preference name");
    wchar_t name[40]{};
    StringFromGUID2(id, name, 40);
    const auto path = ExeDirectory() + L"\\" + name + L".xml";
    struct Cleanup {
        const std::wstring& file;
        ~Cleanup() { DeleteFileW(file.c_str()); }
    } cleanup{ path };
    Preferences prefs, read;
    prefs.theme = 2;
    check(SavePreferences(prefs, true, path) && ReadPreferences(read, path) && read.theme == 2,
        "first preference before model setup");
    {
        std::ofstream file(path.c_str(), std::ios::binary | std::ios::trunc);
        file << R"(<?xml version="1.0" encoding="utf-8"?>
<JupangConnections xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" Version="2"
 CurrentConnectionId="0123456789abcdef0123456789abcdef" TranslationTarget="French" ThemePreference="Light" ReadingSize="18">
 <ToolbarOrder><Action>Translate</Action><Action>Explain</Action><Action>Copy</Action></ToolbarOrder>
 <Connection Id="0123456789abcdef0123456789abcdef" Name="A &amp; B" Provider="Custom" BaseAddress="https://example.invalid/v1" Model="model-name" />
</JupangConnections>)";
    }
    std::swap(prefs.order[0], prefs.order[2]);
    check(SavePreferences(prefs, false, path) && ReadPreferences(read, path) && read.theme == 1 &&
        read.configured && read.order[0] == Action::Copy, "save toolbar order only");
    check(SavePreferences(prefs, true, path) && ReadPreferences(read, path) && read.theme == 2 &&
        read.configured && read.order[0] == Action::Copy, "save theme without changing order");
    std::ifstream file(path.c_str(), std::ios::binary);
    std::string xml((std::istreambuf_iterator<char>(file)), {});
    check(xml.find("model-name") != std::string::npos && xml.find("French") != std::string::npos &&
        xml.find("A &amp; B") != std::string::npos, "preserve model and language settings");
    check(xml.find("ReadingSize=\"18\"") != std::string::npos, "preserve preferred font size when changing theme or toolbar order");
}
int wmain() {
    try {
        if (FAILED(CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED))) throw std::runtime_error("COM");
        checkPreferences();
        CoUninitialize();
        checkPlacement();
        copyExample(L"selected",true);
        copyExample(L"\x3000\t\r\n",false);
        copyExample(L"",false);
        copyExample(std::wstring(1024 * 1024 + 20,L'x'),false);
        check(Fake::shortcuts==4, "only one shortcut per attempt");
        Fake::replace(L"original", HWND(3)); Fake::next = L"now";
        bool attempted = false;
        auto result = ReadCompatibility(HWND(4),Fake::source,Shortcut::Standard,[] { return false; }, attempted);
        check(result.empty() && !attempted && Fake::shortcuts==4 && ReadUnicode()==L"original", "cancel before shortcut");
        check(EmptyEditorMetadata(L"{\"isFromEmptySelection\":true}") && !EmptyEditorMetadata(L"{\"text\":\"isFromEmptySelection\",\"isFromEmptySelection\":false}"), "editor metadata");
        Fake::interfereAfterRead = true;
        result = ReadCompatibility(HWND(4),Fake::source,Shortcut::Standard,[] { return true; }, attempted);
        check(attempted && result == L"now" && ReadUnicode()==L"external","never overwrite an external write");
        Fake::interfereAfterRead = false;
        Fake::replace(L"old", HWND(3));
        result = ReadCompatibility(HWND(4),Fake::source,Shortcut::Standard,[] { return Fake::shortcuts == 5; }, attempted);
        check(attempted && result.empty() && ReadUnicode()==L"old","cancel after shortcut still restores snapshot");
        auto sequence = Fake::sequence;
        Fake::busy = true;
        check(TryWriteClipboard(HWND(4), L"old selection", sequence) == CopyResult::Busy, "nonblocking clipboard busy");
        Fake::busy = false;
        Fake::replace(L"new clipboard", HWND(2));
        check(TryWriteClipboard(HWND(4), L"old selection", sequence) == CopyResult::Failed && ReadUnicode() == L"new clipboard",
            "a delayed copy cannot overwrite a newer write");
        check(TryWriteClipboard(HWND(4), L"", Fake::sequence) == CopyResult::Failed && ReadUnicode() == L"new clipboard",
            "empty selection never clears clipboard");
        check(TryWriteClipboard(HWND(4), L"new selection", Fake::sequence) == CopyResult::Success && ReadUnicode() == L"new selection",
            "explicit copy succeeds on retry");
        Jupang::EmptyClipboard();
        std::cout << passed << " native checks passed\n";
        return 0;
    } catch(const std::exception& e) {std::cerr << "Failed: " << e.what() << "\n"; return 1;}
}
