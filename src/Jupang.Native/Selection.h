#pragma once
#include "Common.h"
#include "Clipboard.h"
#include <uiautomation.h>

namespace Jupang {
class SelectionEngine {
public:
    SelectionEngine(HWND host, std::atomic<uint64_t>& generation, std::atomic<uint32_t>& uiState);
    ~SelectionEngine();
    void queue(Selection selection);
    void cancel();
    void notify();
private:
    struct Request {
        Selection value;
        std::atomic<bool> delivered{ false }, copying{ false }, attempted{ false };
        int copyAfter = 0;
        Shortcut shortcut = Shortcut::None;
        std::mutex geometry;
    };
    HWND host;
    std::atomic<uint64_t>& generation;
    std::atomic<uint32_t>& uiState;
    std::atomic<bool> stopping{ false };
    std::mutex lock;
    std::condition_variable changed;
    std::shared_ptr<Request> latest, copyRequest, watchRequest;
    std::thread worker, copier, watcher;
    HANDLE copySignal{};
    bool current(const std::shared_ptr<Request>& request) const;
    void deliver(const std::shared_ptr<Request>& request);
    bool read(IUIAutomation* automation, IUIAutomationTreeWalker* walker, IUIAutomationCacheRequest* cache, const std::shared_ptr<Request>& request);
    void run();
    void runCopies();
    void runWatches();
};
}
