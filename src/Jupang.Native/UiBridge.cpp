#include "Common.h"

namespace Jupang {
static bool WriteAll(HANDLE pipe, const void* bytes, DWORD count) {
    auto data = static_cast<const uint8_t*>(bytes);
    while (count) { DWORD written = 0; if (!WriteFile(pipe, data, count, &written, nullptr) || !written) return false; data += written; count -= written; }
    return true;
}
static bool ReadAll(HANDLE pipe, void* bytes, DWORD count) {
    auto data = static_cast<uint8_t*>(bytes);
    while (count) { DWORD read = 0; if (!ReadFile(pipe, data, count, &read, nullptr) || !read) return false; data += read; count -= read; }
    return true;
}
UiBridge::UiBridge(HWND window) : host(window) {
    job = CreateJobObjectW(nullptr, nullptr);
    if (job) { JOBOBJECT_EXTENDED_LIMIT_INFORMATION limits{}; limits.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE; SetInformationJobObject(job, JobObjectExtendedLimitInformation, &limits, sizeof(limits)); }
}
UiBridge::~UiBridge() { shutdown(); if (job) CloseHandle(job); }
bool UiBridge::launch() {
    SECURITY_ATTRIBUTES security{ sizeof(security), nullptr, TRUE };
    HANDLE childInput{}, childOutput{};
    if (!CreatePipe(&childInput, &input, &security, 65536)) return false;
    if (!CreatePipe(&output, &childOutput, &security, 65536)) { CloseHandle(childInput); CloseHandle(input); input = nullptr; return false; }
    SetHandleInformation(input, HANDLE_FLAG_INHERIT, 0); SetHandleInformation(output, HANDLE_FLAG_INHERIT, 0);
    SIZE_T length = 0; InitializeProcThreadAttributeList(nullptr, 1, 0, &length);
    std::vector<uint8_t> attributes(length);
    STARTUPINFOEXW start{}; start.StartupInfo.cb = sizeof(start); start.StartupInfo.dwFlags = STARTF_USESHOWWINDOW; start.StartupInfo.wShowWindow = SW_HIDE;
    start.lpAttributeList = reinterpret_cast<LPPROC_THREAD_ATTRIBUTE_LIST>(attributes.data());
    HANDLE handles[]{ childInput, childOutput };
    bool initialized = InitializeProcThreadAttributeList(start.lpAttributeList, 1, 0, &length) != FALSE;
    bool allowed = initialized && UpdateProcThreadAttribute(start.lpAttributeList, 0, PROC_THREAD_ATTRIBUTE_HANDLE_LIST, handles, sizeof(handles), nullptr, nullptr);
    PROCESS_INFORMATION child{};
    std::wstring path = ExeDirectory() + L"\\Jupang.Ui.exe";
    std::wstring command = L"\"" + path + L"\" --resident-ui " + std::to_wstring(GetCurrentProcessId()) + L" " +
        std::to_wstring(reinterpret_cast<uintptr_t>(childInput)) + L" " + std::to_wstring(reinterpret_cast<uintptr_t>(childOutput));
    bool launched = allowed && CreateProcessW(path.c_str(), command.data(), nullptr, nullptr, TRUE,
        EXTENDED_STARTUPINFO_PRESENT | CREATE_SUSPENDED, nullptr, ExeDirectory().c_str(), &start.StartupInfo, &child);
    if (initialized) DeleteProcThreadAttributeList(start.lpAttributeList);
    CloseHandle(childInput); CloseHandle(childOutput);
    if (!launched) { CloseHandle(input); CloseHandle(output); input = output = nullptr; return false; }
    if (job) AssignProcessToJobObject(job, child.hProcess);
    process = child.hProcess; pid = child.dwProcessId; stopping = false;
    ResumeThread(child.hThread); CloseHandle(child.hThread);
    writer = std::thread([this] {
        for (;;) {
            std::vector<Packet> work;
            { std::unique_lock<std::mutex> guard(lock); changed.wait(guard, [&] { return stopping || !pending.empty(); }); if (stopping) return; work.swap(pending); }
            for (const auto& packet : work) {
                uint32_t header[]{ ProtocolVersion, uint32_t(packet.command), uint32_t(packet.data.size()) };
                if (!WriteAll(input, header, sizeof(header)) || (!packet.data.empty() && !WriteAll(input, packet.data.data(), DWORD(packet.data.size())))) return;
            }
        }
    });
    reader = std::thread([this, childId = child.dwProcessId] {
        uint32_t message[3]{};
        while (ReadAll(output, message, sizeof(message))) {
            if (message[0] != ProtocolVersion || message[1] < uint32_t(UiEvent::State) || message[1] > uint32_t(UiEvent::SettingsPresented)) break;
            PostMessageW(host, WM_UI_EVENT, message[1], message[2]);
        }
        PostMessageW(host, WM_UI_EVENT, 0, childId);
    });
    return true;
}
bool UiBridge::send(Packet packet) {
    if (packet.data.size() > MaxPacket) return false;
    // A command arriving at the idle-exit boundary belongs to a fresh UI
    // instance, not to the dispatcher already processing Shutdown.
    if (retiring) collect();
    if (process && WaitForSingleObject(process, 0) == WAIT_OBJECT_0) collect();
    if (!process && !launch()) return false;
    { std::lock_guard<std::mutex> guard(lock); pending.push_back(std::move(packet)); }
    changed.notify_one(); return true;
}
void UiBridge::collect() {
    if (!process) return;
    // EOF precedes process teardown; wait for the app's normal cleanup before reuse.
    WaitForSingleObject(process, 5000);
    { std::lock_guard<std::mutex> guard(lock); stopping = true; pending.clear(); }
    changed.notify_one();
    CancelSynchronousIo(writer.native_handle()); CancelSynchronousIo(reader.native_handle());
    if (writer.joinable()) writer.join(); if (reader.joinable()) reader.join();
    CloseHandle(input); CloseHandle(output); CloseHandle(process);
    input = output = process = nullptr; pid = 0; retiring = false;
}
void UiBridge::retire() {
    if (!process || retiring) return;
    if (WaitForSingleObject(process, 0) != WAIT_OBJECT_0) send(Packet(Command::Shutdown));
    retiring = true;
}
void UiBridge::shutdown() {
    if (!process) return;
    retire();
    collect();
}
}
