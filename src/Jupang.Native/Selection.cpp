#include "Selection.h"
#include <cwctype>

namespace Jupang {
static void Check(HRESULT result) { if (FAILED(result)) throw result; }
static std::wstring Bstr(BSTR value) { std::wstring text(value ? value : L"", value ? SysStringLen(value) : 0); SysFreeString(value); return text; }
struct Element {
    ComPtr<IUIAutomationElement> value;
    int password = -1;
    CONTROLTYPEID type = 0;
    HWND window{};
    Rect bounds;
    std::wstring name;
    explicit Element(IUIAutomationElement* source) : value(source) {
        VARIANT property; VariantInit(&property);
        Check(value->GetCachedPropertyValueEx(UIA_IsPasswordPropertyId, TRUE, &property));
        if (property.vt == VT_BOOL) password = property.boolVal == VARIANT_TRUE ? 1 : 0;
        VariantClear(&property);
        UIA_HWND native{};
        Check(value->get_CachedControlType(&type)); Check(value->get_CachedNativeWindowHandle(&native)); window = reinterpret_cast<HWND>(native);
        RECT rect{}; Check(value->get_CachedBoundingRectangle(&rect));
        bounds = { double(rect.left), double(rect.top), double(rect.right - rect.left), double(rect.bottom - rect.top) };
        BSTR className{}; Check(value->get_CachedClassName(&className)); name = Bstr(className);
    }
};
static bool Same(IUIAutomation* automation, IUIAutomationElement* a, IUIAutomationElement* b) { BOOL same = FALSE; if (a && b) Check(automation->CompareElements(a, b, &same)); return same != FALSE; }
SelectionEngine::SelectionEngine(HWND window, std::atomic<uint64_t>& counter, std::atomic<uint32_t>& state) : host(window), generation(counter), uiState(state) {
    copySignal = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    worker = std::thread(&SelectionEngine::run, this);
    copier = std::thread(&SelectionEngine::runCopies, this);
    watcher = std::thread(&SelectionEngine::runWatches, this);
}
SelectionEngine::~SelectionEngine() {
    // Publish the stop flag under the same mutex as the wait predicates so
    // shutdown cannot miss a worker just about to go to sleep.
    { std::lock_guard<std::mutex> guard(lock); stopping = true; }
    changed.notify_all(); SetEvent(copySignal);
    worker.join(); copier.join(); watcher.join();
    CloseHandle(copySignal);
}
void SelectionEngine::queue(Selection value) {
    Trace("selection gesture queued");
    auto request = std::make_shared<Request>(); request->value = std::move(value);
    { std::lock_guard<std::mutex> guard(lock); latest = watchRequest = request; }
    changed.notify_all();
}
void SelectionEngine::cancel() {
    { std::lock_guard<std::mutex> guard(lock); latest.reset(); watchRequest.reset(); }
    changed.notify_all();
}
void SelectionEngine::notify() { changed.notify_all(); }
bool SelectionEngine::current(const std::shared_ptr<Request>& request) const {
    return !stopping && !(uiState.load() & Pinned) && request->value.generation == generation.load() && GetForegroundWindow() == request->value.source;
}
void SelectionEngine::deliver(const std::shared_ptr<Request>& request) {
    if (!current(request) || request->delivered.exchange(true)) return;
    auto selection = new Selection;
    { std::lock_guard<std::mutex> guard(request->geometry); *selection = request->value; }
    if (!PostMessageW(host, WM_SELECTION, 0, reinterpret_cast<LPARAM>(selection))) delete selection;
    changed.notify_all();
}
bool SelectionEngine::read(IUIAutomation* automation, IUIAutomationTreeWalker* walker, IUIAutomationCacheRequest* cache, const std::shared_ptr<Request>& request) {
    auto& gesture = request->value;
    if (!current(request) || request->delivered) return true;
    ComPtr<IUIAutomationElement> root, focused, pointed;
    Check(automation->ElementFromHandleBuildCache(gesture.source, cache, &root));
    Check(automation->GetFocusedElementBuildCache(cache, &focused));
    Check(automation->ElementFromPointBuildCache(gesture.release, cache, &pointed));
    bool same = Same(automation, focused.Get(), pointed.Get());
    std::vector<ComPtr<IUIAutomationElement>> candidates;
    if (focused) candidates.push_back(focused);
    if (pointed && !same) candidates.push_back(pointed);
    std::wstring windowClass = WindowClass(gesture.source);
    bool terminal = windowClass == L"ConsoleWindowClass" || windowClass == L"CASCADIA_HOSTING_WINDOW_CLASS";
    bool textControl = false, fallback = false, nativeText = false, unrelatedSelection = false;
    if (pointed) {
        CONTROLTYPEID type = 0;
        if (SUCCEEDED(pointed->get_CachedControlType(&type)) && (type == UIA_ScrollBarControlTypeId ||
            type == UIA_ThumbControlTypeId || type == UIA_SliderControlTypeId || type == UIA_TitleBarControlTypeId)) return true;
    }
    std::vector<std::wstring> classes;
    for (const auto& candidate : candidates) {
        std::vector<Element> ancestry;
        auto value = candidate; bool confirmed = false;
        for (int depth = 0; value && depth < 40; ++depth) {
            Element item(value.Get());
            if (item.password == 1) return true;
            if ((item.type == UIA_EditControlTypeId || (item.type == UIA_DocumentControlTypeId && !terminal)) && item.password < 0) return false;
            ancestry.push_back(item);
            if (Same(automation, value.Get(), root.Get()) || (item.window && GetAncestor(item.window, GA_ROOT) == gesture.source)) { confirmed = true; break; }
            ComPtr<IUIAutomationElement> parent; Check(walker->GetParentElementBuildCache(value.Get(), cache, &parent)); value = parent;
        }
        if (!confirmed) continue;
        Rect editorRow, viewport;
        for (size_t i = 0; i < ancestry.size(); ++i) if (ancestry[i].name == L"native-edit-context") {
            editorRow = ancestry[i].bounds;
            if (i + 1 < ancestry.size()) viewport = ancestry[i + 1].bounds;
            break;
        }
        if (candidate == focused) for (const auto& item : ancestry) classes.push_back(item.name);
        if (candidate == pointed || same) {
            auto type = ancestry[0].type;
            if (type == UIA_ButtonControlTypeId || type == UIA_HyperlinkControlTypeId || type == UIA_MenuItemControlTypeId || type == UIA_ScrollBarControlTypeId || type == UIA_SliderControlTypeId || type == UIA_TabItemControlTypeId) continue;
            fallback = true;
            if (!editorRow.empty()) { std::lock_guard<std::mutex> guard(request->geometry); gesture.editorRow = editorRow; gesture.viewport = viewport; }
            for (const auto& item : ancestry) {
                classes.push_back(item.name);
                if ((item.type == UIA_EditControlTypeId || item.type == UIA_DocumentControlTypeId || item.type == UIA_TextControlTypeId || item.type == UIA_DataItemControlTypeId) && item.password == 0) textControl = true;
            }
        }
        for (const auto& item : ancestry) {
            ComPtr<IUIAutomationTextPattern> pattern;
            if (FAILED(item.value->GetCachedPatternAs(UIA_TextPatternId, IID_PPV_ARGS(&pattern))) || !pattern) continue;
            if (item.password != 0 && !(terminal && item.type == UIA_DocumentControlTypeId && item.password < 0)) return true;
            SupportedTextSelection supported{}; Check(pattern->get_SupportedTextSelection(&supported));
            if (supported == SupportedTextSelection_None) continue;
            nativeText = true;
            ComPtr<IUIAutomationTextRangeArray> ranges; Check(pattern->GetSelection(&ranges));
            int count = 0; Check(ranges->get_Length(&count));
            std::wstring text; Rect bounds;
            for (int i = 0; i < count; ++i) {
                ComPtr<IUIAutomationTextRange> range; Check(ranges->GetElement(i, &range));
                int comparison = 0; Check(range->CompareEndpoints(TextPatternRangeEndpoint_Start, range.Get(), TextPatternRangeEndpoint_End, &comparison));
                if (!comparison) continue;
                BSTR partText{}; Check(range->GetText(-1, &partText)); std::wstring part = Bstr(partText);
                if (!text.empty()) text += L'\n'; text += part;
                size_t visible = part.size(); while (visible && IsWhitespace(part[visible - 1])) --visible;
                if (!visible) continue;
                ComPtr<IUIAutomationTextRange> measured = range;
                if (visible != part.size()) {
                    int units = int(part.size() - visible);
                    for (size_t j = visible; j + 1 < part.size(); ++j) if (part[j] == '\r' && part[j + 1] == '\n') { --units; ++j; }
                    ComPtr<IUIAutomationTextRange> trimmed;
                    if (SUCCEEDED(range->Clone(&trimmed))) {
                        int moved = 0;
                        if (SUCCEEDED(trimmed->MoveEndpointByUnit(TextPatternRangeEndpoint_End, TextUnit_Character, -units, &moved))) {
                            BSTR shortText{};
                            if (SUCCEEDED(trimmed->GetText(-1, &shortText)) && Bstr(shortText) == part.substr(0, visible)) measured = trimmed;
                        }
                    }
                }
                SAFEARRAY* rectangles{};
                if (SUCCEEDED(measured->GetBoundingRectangles(&rectangles)) && rectangles) {
                    double* data{}; LONG lower = 0, upper = -1;
                    SafeArrayGetLBound(rectangles, 1, &lower); SafeArrayGetUBound(rectangles, 1, &upper);
                    if (SUCCEEDED(SafeArrayAccessData(rectangles, reinterpret_cast<void**>(&data)))) {
                        for (LONG j = 0; j + 3 <= upper - lower; j += 4) {
                            Rect rect{ data[j], data[j + 1], data[j + 2], data[j + 3] };
                            if (std::isfinite(rect.x) && std::isfinite(rect.y) && std::isfinite(rect.w) && std::isfinite(rect.h)) bounds.unite(rect);
                        }
                        SafeArrayUnaccessData(rectangles);
                    }
                    SafeArrayDestroy(rectangles);
                }
            }
            if (!HasText(text)) continue;
            if (!editorRow.empty()) bounds = EditorSelection(bounds, editorRow, viewport, gesture.start, gesture.release, text);
            if (!NearGesture(bounds, gesture.start, gesture.release, ScaleAt(gesture.release))) {
                unrelatedSelection = true;
                continue;
            }
            if (!current(request)) return true;
            {
                std::lock_guard<std::mutex> guard(request->geometry);
                if (request->delivered) return true;
                gesture.text = std::move(text); gesture.anchor = bounds;
                gesture.exclusion = editorRow.empty() ? Protect(bounds, gesture.start, gesture.release, ScaleAt(gesture.release)) : bounds;
            }
            deliver(request); return true;
        }
    }
    if (unrelatedSelection || !fallback || request->attempted || request->copying || !current(request)) return false;
    Shortcut shortcut = CopyShortcut(windowClass, classes, textControl);
    Trace(shortcut == Shortcut::Standard ? "compatibility route standard" : shortcut == Shortcut::Terminal ? "compatibility route terminal" : "no compatibility route");
    if (shortcut == Shortcut::None) return false;
    request->copyAfter = CopyDelay(shortcut, classes, nativeText);
    if (Clock::now() - gesture.released >= std::chrono::milliseconds(request->copyAfter)) {
        request->shortcut = shortcut; request->copying = true;
        { std::lock_guard<std::mutex> guard(lock); copyRequest = request; }
        SetEvent(copySignal); changed.notify_all();
    }
    return false;
}
void SelectionEngine::run() {
    CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    {
        ComPtr<IUIAutomation> automation; ComPtr<IUIAutomationTreeWalker> walker; ComPtr<IUIAutomationCacheRequest> cache;
        if (SUCCEEDED(CoCreateInstance(CLSID_CUIAutomation8, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&automation))) &&
            SUCCEEDED(automation->get_ControlViewWalker(&walker)) && SUCCEEDED(automation->CreateCacheRequest(&cache))) {
            cache->put_TreeScope(TreeScope_Element);
            for (auto property : { UIA_IsPasswordPropertyId, UIA_ControlTypePropertyId, UIA_ClassNamePropertyId, UIA_NativeWindowHandlePropertyId, UIA_BoundingRectanglePropertyId }) cache->AddProperty(property);
            cache->AddPattern(UIA_TextPatternId);
            std::shared_ptr<Request> previous;
            while (!stopping) {
                std::shared_ptr<Request> request;
                { std::unique_lock<std::mutex> guard(lock); changed.wait(guard, [&] { return stopping || latest != previous; }); request = latest; }
                previous = request;
                if (!request) continue;
                auto& gesture = request->value;
                Clock::time_point lastRead{};
                int attempt = 0; bool finalRead = false;
                while (current(request) && !request->delivered && attempt < 10) {
                    if (request->copying && request->copyAfter <= 120) {
                        std::unique_lock<std::mutex> guard(lock);
                        changed.wait(guard, [&] { return !current(request) || request->delivered || !request->copying; });
                        if (!current(request) || request->delivered) break;
                    }
                    auto now = Clock::now();
                    int elapsed = int(std::chrono::duration_cast<std::chrono::milliseconds>(now - gesture.released).count());
                    if (attempt > 0 && elapsed >= 500) {
                        if (!request->attempted || finalRead) break;
                        finalRead = true;
                    }
                    // Provider event bursts can wake this loop several times before
                    // the selection settles. Preserve the managed reader's 30 ms
                    // spacing instead of spending all ten reads on the same state.
                    auto earliest = std::max(gesture.released + std::chrono::milliseconds(45), lastRead + std::chrono::milliseconds(30));
                    if (Clock::now() < earliest) { std::unique_lock<std::mutex> guard(lock); changed.wait_until(guard, earliest, [&] { return !current(request) || request->delivered; }); if (!current(request) || request->delivered) break; }
                    lastRead = Clock::now();
                    ++attempt;
                    bool done = false;
                    try { done = read(automation.Get(), walker.Get(), cache.Get(), request); }
                    catch (HRESULT error) { Trace(("UIA read HRESULT " + std::to_string(static_cast<unsigned long>(error))).c_str()); }
                    if (done) break;
                    now = Clock::now(); elapsed = int(std::chrono::duration_cast<std::chrono::milliseconds>(now - gesture.released).count());
                    int due = 500;
                    for (int at : { 80, 140, 220, 340, 480 }) if (at > elapsed) { due = at; break; }
                    if (!request->attempted && !request->copying && request->copyAfter > elapsed) due = std::min(due, request->copyAfter);
                    std::unique_lock<std::mutex> guard(lock);
                    if (current(request) && !request->delivered) changed.wait_until(guard, gesture.released + std::chrono::milliseconds(due));
                }
                { std::lock_guard<std::mutex> guard(lock); if (watchRequest == request) watchRequest.reset(); }
                changed.notify_all();
            }
        }
        else PostMessageW(host, WM_UI_EVENT, UINT_PTR(UiEvent::SaveFailed), 2);
    }
    CoUninitialize();
}
void SelectionEngine::runCopies() {
    CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    HWND owner = CreateWindowExW(0, L"STATIC", L"句旁兼容取词", 0, 0, 0, 0, 0, HWND_MESSAGE, nullptr, GetModuleHandleW(nullptr), nullptr);
    while (!stopping) {
        MsgWaitForMultipleObjectsEx(1, &copySignal, INFINITE, QS_ALLINPUT, MWMO_INPUTAVAILABLE);
        std::shared_ptr<Request> request;
        { std::lock_guard<std::mutex> guard(lock); request = copyRequest; copyRequest.reset(); }
        MSG message; while (PeekMessageW(&message, owner, 0, 0, PM_REMOVE)) { TranslateMessage(&message); DispatchMessageW(&message); }
        if (!request) continue;
        if (!owner || !current(request) || request->delivered) {
            { std::lock_guard<std::mutex> guard(lock); request->copying = false; }
            changed.notify_all();
            continue;
        }
        bool attempted = false;
        Trace("compatibility copy started");
        std::wstring text = ReadCompatibility(owner, request->value.source, request->shortcut, [&] { return !request->delivered && current(request); }, attempted);
        Trace(!text.empty() ? "compatibility copy captured text" : attempted ? "compatibility copy yielded no text" : "compatibility copy deferred");
        {
            std::lock_guard<std::mutex> guard(lock);
            request->attempted = attempted;
            request->copying = false;
        }
        if (!text.empty() && current(request)) {
            { std::lock_guard<std::mutex> guard(request->geometry);
              if (!request->delivered) {
                  auto& gesture = request->value; gesture.text = std::move(text); gesture.compatibility = true;
                  auto bounds = EditorSelection({}, gesture.editorRow, gesture.viewport, gesture.start, gesture.release, gesture.text);
                  gesture.exclusion = gesture.editorRow.empty() ? Protect(bounds, gesture.start, gesture.release, ScaleAt(gesture.release)) : bounds;
                  gesture.anchor = gesture.exclusion;
              } }
            deliver(request);
        }
        changed.notify_all();
    }
    if (owner) DestroyWindow(owner);
    CoUninitialize();
}
class SelectionEvent : public IUIAutomationEventHandler {
public:
    explicit SelectionEvent(SelectionEngine* source) : engine(source) {}
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id, void** result) override {
        if (!result) return E_POINTER;
        if (id == __uuidof(IUnknown) || id == __uuidof(IUIAutomationEventHandler)) { *result = this; AddRef(); return S_OK; }
        *result = nullptr; return E_NOINTERFACE;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return ++references; }
    ULONG STDMETHODCALLTYPE Release() override { auto count = --references; if (!count) delete this; return count; }
    HRESULT STDMETHODCALLTYPE HandleAutomationEvent(IUIAutomationElement*, EVENTID) override { std::lock_guard<std::mutex> guard(gate); if (engine) engine->notify(); return S_OK; }
    void disconnect() { std::lock_guard<std::mutex> guard(gate); engine = nullptr; }
private:
    std::atomic<ULONG> references{ 1 }; SelectionEngine* engine; std::mutex gate;
};
void SelectionEngine::runWatches() {
    CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    {
        ComPtr<IUIAutomation> automation;
        if (SUCCEEDED(CoCreateInstance(CLSID_CUIAutomation8, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&automation)))) {
            ComPtr<IUIAutomationEventHandler> handler; handler.Attach(new SelectionEvent(this));
            std::shared_ptr<Request> previous;
            while (!stopping) {
                std::shared_ptr<Request> request;
                { std::unique_lock<std::mutex> guard(lock); changed.wait(guard, [&] { return stopping || watchRequest != previous; }); request = watchRequest; }
                previous = request;
                if (!request || !current(request)) continue;
                ComPtr<IUIAutomationElement> element;
                auto end = request->value.released + std::chrono::milliseconds(500);
                if (Clock::now() < end && SUCCEEDED(automation->ElementFromHandle(request->value.source, &element)) &&
                    SUCCEEDED(automation->AddAutomationEventHandler(UIA_Text_TextSelectionChangedEventId, element.Get(), TreeScope_Subtree, nullptr, handler.Get()))) {
                    { std::unique_lock<std::mutex> guard(lock); changed.wait_until(guard, end, [&] { return stopping || watchRequest != request || request->delivered; }); }
                    automation->RemoveAutomationEventHandler(UIA_Text_TextSelectionChangedEventId, element.Get(), handler.Get());
                }
            }
            static_cast<SelectionEvent*>(handler.Get())->disconnect();
        }
    }
    CoUninitialize();
}
}
