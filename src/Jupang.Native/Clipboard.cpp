#include "Clipboard.h"
#include <cwctype>
#include <limits>

namespace Jupang {
Shortcut CopyShortcut(const std::wstring& windowClass, const std::vector<std::wstring>& classes, bool textControl) {
    if (windowClass == L"ConsoleWindowClass") return Shortcut::None;
    if (windowClass == L"CASCADIA_HOSTING_WINDOW_CLASS") return Shortcut::Terminal;
    for (const auto& name : classes) {
        if (name == L"xterm-helper-textarea" || name == L"xterm-screen" || name.find(L"terminal xterm") == 0) return Shortcut::Terminal;
        if (name == L"native-edit-context" || name.find(L"monaco-editor") != std::wstring::npos) textControl = true;
    }
    return textControl ? Shortcut::Standard : Shortcut::None;
}
int CopyDelay(Shortcut shortcut, const std::vector<std::wstring>& classes, bool nativeText) {
    if (shortcut == Shortcut::Terminal) return 120;
    for (const auto& name : classes) if (name == L"native-edit-context" || name.find(L"monaco-editor") != std::wstring::npos) return 60;
    return nativeText ? 240 : 160;
}
static void Pause(HWND owner, int milliseconds) {
    MSG message;
    while (PeekMessageW(&message, owner, 0, 0, PM_REMOVE)) { TranslateMessage(&message); DispatchMessageW(&message); }
    Sleep(milliseconds);
}
static bool ModifiersDown() {
    for (int key : { VK_LBUTTON, VK_SHIFT, VK_CONTROL, VK_MENU, VK_LWIN, VK_RWIN }) if (GetAsyncKeyState(key) & 0x8000) return true;
    return false;
}
static bool SendCopy(Shortcut shortcut) {
    std::vector<WORD> keys{ VK_CONTROL };
    if (shortcut == Shortcut::Terminal) keys.push_back(VK_SHIFT);
    keys.push_back('C');
    std::vector<INPUT> input(keys.size() * 2);
    for (size_t i = 0; i < keys.size(); ++i) {
        input[i].type = INPUT_KEYBOARD; input[i].ki.wVk = keys[i];
        auto& up = input[input.size() - i - 1]; up.type = INPUT_KEYBOARD; up.ki.wVk = keys[i]; up.ki.dwFlags = KEYEVENTF_KEYUP;
    }
    UINT sent = SendInput(UINT(input.size()), input.data(), sizeof(INPUT));
    if (sent == input.size()) return true;
    if (sent) {
        std::vector<INPUT> release(keys.size());
        for (size_t i = 0; i < keys.size(); ++i) { release[i].type = INPUT_KEYBOARD; release[i].ki.wVk = keys[keys.size() - i - 1]; release[i].ki.dwFlags = KEYEVENTF_KEYUP; }
        SendInput(UINT(release.size()), release.data(), sizeof(INPUT));
    }
    return false;
}
static void FreeFormat(UINT format, HANDLE handle) {
    if (format == CF_BITMAP || format == CF_PALETTE || format == CF_DSPBITMAP) DeleteObject(handle);
    else if (format == CF_ENHMETAFILE || format == CF_DSPENHMETAFILE) DeleteEnhMetaFile(HENHMETAFILE(handle));
    else if (format == CF_METAFILEPICT || format == CF_DSPMETAFILEPICT) {
        auto picture = static_cast<METAFILEPICT*>(GlobalLock(handle));
        if (picture) { DeleteMetaFile(picture->hMF); GlobalUnlock(handle); }
        GlobalFree(handle);
    }
    else GlobalFree(handle);
}
struct ClipboardSnapshot {
    struct Item { UINT format; HANDLE handle; };
    std::vector<Item> items;
    DWORD sequence = 0;
    ~ClipboardSnapshot() { for (const auto& item : items) if (item.handle) FreeFormat(item.format, item.handle); }
    bool capture(HWND owner) {
        bool opened = false;
        // Clipboard synchronizers can hold the lock briefly after a source copy.
        // Only acquiring the lock is retried; no shortcut has been sent yet.
        for (int i = 0; i < 14 && !(opened = OpenClipboard(owner)); ++i) Pause(owner, 15);
        if (!opened) { Trace(("snapshot clipboard busy, holder PID " + std::to_string(ProcessOf(GetOpenClipboardWindow()))).c_str()); return false; }
        bool complete = true; size_t bytes = 0;
        for (UINT format = 0; (format = EnumClipboardFormats(format)) != 0;) {
            if (format == CF_OWNERDISPLAY || (format >= CF_PRIVATEFIRST && format < 0xc000)) { Trace("snapshot contains non-transferable format"); complete = false; break; }
            wchar_t name[256]{}; GetClipboardFormatNameW(format, name, 256);
            if (!wcscmp(name, L"Ole Private Data") || !wcscmp(name, L"DataObject")) continue;
            if ((format == CF_TEXT || format == CF_OEMTEXT || format == CF_LOCALE) && IsClipboardFormatAvailable(CF_UNICODETEXT)) continue;
            HANDLE original = GetClipboardData(format);
            if (!original) { Trace(("snapshot unavailable format " + std::to_string(format)).c_str()); complete = false; break; }
            if (format != CF_BITMAP && format != CF_PALETTE && format != CF_ENHMETAFILE && format != CF_DSPBITMAP && format != CF_DSPENHMETAFILE) bytes += GlobalSize(original);
            if (bytes > 32 * 1024 * 1024) { Trace("snapshot exceeds safety size"); complete = false; break; }
            HANDLE copy = OleDuplicateData(original, CLIPFORMAT(format), GMEM_MOVEABLE);
            if (!copy) { Trace(("snapshot duplicate failed format " + std::to_string(format)).c_str()); complete = false; break; }
            items.push_back({ format, copy });
        }
        sequence = GetClipboardSequenceNumber(); CloseClipboard(); return complete;
    }
    // Return false only while the clipboard is busy, so the caller can retry.
    bool restore(HWND owner, DWORD source, DWORD expected) {
        if (!OpenClipboard(owner)) return false;
        if (ProcessOf(GetClipboardOwner()) == source && GetClipboardSequenceNumber() == expected && expected != sequence && EmptyClipboard()) {
            for (auto& item : items) if (SetClipboardData(item.format, item.handle)) item.handle = nullptr;
        }
        CloseClipboard(); return true;
    }
};
static std::vector<uint8_t> ReadBytes(UINT format, size_t limit) {
    HANDLE handle = GetClipboardData(format);
    size_t size = handle ? GlobalSize(handle) : 0;
    if (!size || size > limit) return {};
    auto data = static_cast<const uint8_t*>(GlobalLock(handle));
    if (!data) return {};
    std::vector<uint8_t> value(data, data + size); GlobalUnlock(handle); return value;
}
static std::wstring ReadUnicode() {
    auto bytes = ReadBytes(CF_UNICODETEXT, 2 * 1024 * 1024);
    if (bytes.empty() || bytes.size() % 2) return {};
    const auto text = reinterpret_cast<const wchar_t*>(bytes.data());
    size_t length = 0, count = bytes.size() / 2;
    while (length < count && text[length]) ++length;
    return std::wstring(text, length);
}
// Read only the metadata boolean at the owning clipboard boundary. Parse the
// surrounding JSON to avoid confusing an escaped string with the real property.
class MetadataReader {
public:
    explicit MetadataReader(const std::wstring& source) : data(source) {}
    bool read() { bool empty = false; space(); bool valid = object(0, true, empty); space(); return !valid || pos != data.size() || empty; }
private:
    const std::wstring& data; size_t pos = 0;
    void space() { while (pos < data.size() && iswspace(data[pos])) ++pos; }
    bool take(wchar_t c) { space(); if (pos == data.size() || data[pos] != c) return false; ++pos; return true; }
    bool literal(const wchar_t* value) { size_t n = wcslen(value); if (data.compare(pos, n, value)) return false; pos += n; return true; }
    bool string(std::wstring& result) {
        if (!take('"')) return false;
        while (pos < data.size()) {
            wchar_t c = data[pos++]; if (c == '"') return true;
            if (c < 32) return false;
            if (c == '\\') {
                if (pos == data.size()) return false;
                c = data[pos++];
                if (c == 'u') {
                    unsigned value = 0;
                    for (int i = 0; i < 4; ++i) {
                        if (pos == data.size()) return false;
                        wchar_t hex = data[pos++]; unsigned digit = hex >= '0' && hex <= '9' ? hex - '0' : hex >= 'a' && hex <= 'f' ? hex - 'a' + 10 : hex >= 'A' && hex <= 'F' ? hex - 'A' + 10 : 16;
                        if (digit == 16) return false; value = value * 16 + digit;
                    }
                    c = wchar_t(value);
                }
                else if (c == 'b') c = '\b'; else if (c == 'f') c = '\f'; else if (c == 'n') c = '\n'; else if (c == 'r') c = '\r'; else if (c == 't') c = '\t';
                else if (c != '"' && c != '\\' && c != '/') return false;
            }
            result.push_back(c);
        }
        return false;
    }
    bool object(int depth, bool top, bool& empty) {
        if (depth > 32 || !take('{')) return false;
        if (take('}')) return true;
        do {
            std::wstring key; if (!string(key) || !take(':')) return false;
            space();
            if (top && key == L"isFromEmptySelection" && data.compare(pos, 4, L"true") == 0) empty = true;
            if (!value(depth + 1) ) return false;
            if (take('}')) return true;
        } while (take(','));
        return false;
    }
    bool value(int depth) {
        space(); if (pos == data.size() || depth > 32) return false;
        if (data[pos] == '{') { bool ignored = false; return object(depth, false, ignored); }
        if (data[pos] == '[') {
            ++pos; if (take(']')) return true;
            do { if (!value(depth + 1)) return false; if (take(']')) return true; } while (take(',')); return false;
        }
        if (data[pos] == '"') { std::wstring ignored; return string(ignored); }
        if (literal(L"true") || literal(L"false") || literal(L"null")) return true;
        size_t start = pos;
        if (data[pos] == '-') ++pos;
        if (pos == data.size() || !iswdigit(data[pos])) return false;
        if (data[pos] == '0') ++pos; else while (pos < data.size() && iswdigit(data[pos])) ++pos;
        if (pos < data.size() && data[pos] == '.') { ++pos; size_t digits = pos; while (pos < data.size() && iswdigit(data[pos])) ++pos; if (pos == digits) return false; }
        if (pos < data.size() && (data[pos] == 'e' || data[pos] == 'E')) { ++pos; if (pos < data.size() && (data[pos] == '+' || data[pos] == '-')) ++pos; size_t digits = pos; while (pos < data.size() && iswdigit(data[pos])) ++pos; if (pos == digits) return false; }
        return pos > start;
    }
};
bool EmptyEditorMetadata(const std::wstring& json) { return MetadataReader(json).read(); }
static bool EmptyEditorSelection() {
    UINT format = RegisterClipboardFormatW(L"vscode-editor-data");
    if (IsClipboardFormatAvailable(format)) {
        auto bytes = ReadBytes(format, 1024 * 1024);
        if (bytes.empty()) return true;
        int count = MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, reinterpret_cast<const char*>(bytes.data()), int(bytes.size()), nullptr, 0);
        if (!count) return true;
        std::wstring json(size_t(count), L'\0');
        MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, reinterpret_cast<const char*>(bytes.data()), int(bytes.size()), json.data(), count);
        while (!json.empty() && json.back() == 0) json.pop_back();
        if (json.find(L'\0') != std::wstring::npos) {
            if (bytes.size() % 2) return true;
            json.assign(reinterpret_cast<const wchar_t*>(bytes.data()), bytes.size() / 2);
            while (!json.empty() && json.back() == 0) json.pop_back();
        }
        return EmptyEditorMetadata(json);
    }
    format = RegisterClipboardFormatW(L"Chromium Web Custom MIME Data Format");
    if (!IsClipboardFormatAvailable(format)) return false;
    auto custom = ReadBytes(format, 1024 * 1024);
    if (custom.size() < 8) return true;
    auto integer = [&](size_t offset) { int value; memcpy(&value, custom.data() + offset, 4); return value; };
    int payload = integer(0), count = integer(4);
    if (payload < 4 || size_t(payload) > custom.size() - 4 || count < 0 || count > payload / 8) return true;
    size_t limit = size_t(payload) + 4, offset = 8;
    auto string = [&](std::wstring& value) {
        if (offset > limit - 4) return false;
        int chars = integer(offset); offset += 4;
        if (chars < 0 || size_t(chars) > (limit - offset) / 2) return false;
        value.assign(reinterpret_cast<const wchar_t*>(custom.data() + offset), size_t(chars));
        offset += (size_t(chars) * 2 + 3) & ~size_t(3); return offset <= limit;
    };
    for (int i = 0; i < count; ++i) {
        std::wstring name, value;
        if (!string(name) || !string(value)) return true;
        if (name == L"vscode-editor-data") return EmptyEditorMetadata(value);
    }
    return false;
}
std::wstring ReadCompatibility(HWND owner, HWND source, Shortcut shortcut, const std::function<bool()>& current, bool& attempted) {
    attempted = false;
    if (shortcut == Shortcut::None || !current()) { Trace("compatibility copy cancelled before capture"); return {}; }
    if (ModifiersDown()) { Trace("compatibility copy waiting for modifiers"); return {}; }
    ClipboardSnapshot saved;
    if (!saved.capture(owner)) { Trace("compatibility clipboard snapshot unavailable"); return {}; }
    if (!current() || ModifiersDown()) { Trace("compatibility copy cancelled after capture"); return {}; }
    if (GetClipboardSequenceNumber() != saved.sequence) { Trace("compatibility clipboard changed after capture"); return {}; }
    DWORD sourceId = ProcessOf(source);
    if (!sourceId) return {};
    attempted = true;
    if (!SendCopy(shortcut)) return {};
    auto start = Clock::now(), settled = start;
    DWORD observed = saved.sequence, capturedSequence = 0, lastOwner = 0;
    int changes = 0;
    bool external = false, sourceWrote = false, empty = false;
    std::wstring text;
    while (Clock::now() - start < std::chrono::milliseconds(650)) {
        DWORD sequence = GetClipboardSequenceNumber();
        if (sequence != observed) { observed = sequence; settled = Clock::now(); ++changes; }
        if (sequence != saved.sequence) {
            DWORD clipboardId = ProcessOf(GetClipboardOwner());
            lastOwner = clipboardId;
            if (clipboardId && clipboardId != sourceId) {
                external = true;
                if (sourceWrote) return current() ? text : L"";
                Pause(owner, 3); continue;
            }
            if ((!sourceWrote || capturedSequence != sequence) && OpenClipboard(owner)) {
                if (ProcessOf(GetClipboardOwner()) == sourceId && GetClipboardSequenceNumber() != saved.sequence) {
                    text = ReadUnicode(); empty = shortcut != Shortcut::Terminal && EmptyEditorSelection();
                    if (empty || !HasText(text)) text.clear();
                    // Whitespace, non-text or oversized selections still replaced the
                    // user's clipboard. Restore the snapshot even without a toolbar.
                    capturedSequence = GetClipboardSequenceNumber(); sourceWrote = true;
                }
                CloseClipboard();
            }
            if (sourceWrote && capturedSequence == sequence && Clock::now() - settled >= std::chrono::milliseconds(45)) {
                if (!external && !saved.restore(owner, sourceId, capturedSequence)) { Pause(owner, 3); continue; }
                return current() ? text : L"";
            }
        }
        Pause(owner, 3);
    }
    if (!external && sourceWrote) saved.restore(owner, sourceId, capturedSequence);
    Trace(("compatibility copy timeout: source=" + std::to_string(sourceId) + "; lastOwner=" + std::to_string(lastOwner) +
        "; changes=" + std::to_string(changes) + "; external=" + std::to_string(external) + "; sourceWrote=" + std::to_string(sourceWrote) +
        "; emptyEditor=" + std::to_string(empty)).c_str());
    return current() ? text : L"";
}
CopyResult TryWriteClipboard(HWND owner, const std::wstring& text, DWORD expectedSequence) {
    Trace("clipboard write begin");
    if (text.empty()) return CopyResult::Failed;
    if (!OpenClipboard(owner)) return CopyResult::Busy;
    if (GetClipboardSequenceNumber() != expectedSequence) {
        CloseClipboard();
        return CopyResult::Failed;
    }
    Trace("clipboard opened");
    HGLOBAL memory = GlobalAlloc(GMEM_MOVEABLE, (text.size() + 1) * sizeof(wchar_t));
    bool success = false;
    if (memory) {
        void* bytes = GlobalLock(memory);
        if (bytes) {
            memcpy(bytes, text.c_str(), (text.size() + 1) * sizeof(wchar_t)); GlobalUnlock(memory);
            Trace("clipboard empty begin");
            success = EmptyClipboard(); Trace("clipboard empty end");
            success = success && SetClipboardData(CF_UNICODETEXT, memory);
        }
        if (!success) GlobalFree(memory);
    }
    CloseClipboard(); return success ? CopyResult::Success : CopyResult::Failed;
}
}
