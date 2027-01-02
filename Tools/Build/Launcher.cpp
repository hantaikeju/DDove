// Windows x64 bootstrap. The actual UI and the SDK setup live in the workspace.
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <filesystem>
#include <string>

namespace fs = std::filesystem;

int WINAPI wWinMain(HINSTANCE instance, HINSTANCE, PWSTR arguments, int) {
    wchar_t name[128]{};
    if (!LoadStringW(instance, 1, name, 128)) {
        MessageBoxW(nullptr, L"启动器缺少工具名称，请重新构建。", L"DDove", MB_OK | MB_ICONERROR);
        return 1;
    }
    const std::wstring tool(name);
    const std::wstring title = L"DDove · Open" + tool;
    auto error = [&](const std::wstring& message) {
        MessageBoxW(nullptr, message.c_str(), title.c_str(), MB_OK | MB_ICONERROR);
        return 1;
    };

    constexpr DWORD capacity = 32768;
    static wchar_t filename[capacity], path[capacity], python[capacity];
    const DWORD length = GetModuleFileNameW(nullptr, filename, capacity);
    if (!length || length >= capacity)
        return error(L"无法定位启动器。");
    const auto root = fs::path(filename).parent_path().parent_path();
    const auto script = root / L"Tools" / L"desktop.py";
    if (GetFileAttributesW(script.c_str()) == INVALID_FILE_ATTRIBUTES)
        return error(L"找不到 Tools\\desktop.py。请从 DDove 工作区的 Launchers 目录启动。");

    const DWORD size = GetEnvironmentVariableW(L"PATH", path, capacity);
    const DWORD found = size && size < capacity ? SearchPathW(path, L"py.exe", nullptr, capacity, python, nullptr) : 0;
    if (!found || found >= capacity)
        return error(L"未找到 py.exe。请安装 Python 3 和 Windows Python 启动器，并将其加入 PATH。");

    // Pass the original argument tail directly, without a shell or a second round of quoting.
    std::wstring command = L"\"" + std::wstring(python) + L"\" -3 \"" + script.wstring() + L"\" --windowed " + tool + L" " + arguments;
    STARTUPINFOW startup{};
    startup.cb = sizeof(startup);
    PROCESS_INFORMATION process{};
    if (!CreateProcessW(python, command.data(), nullptr, nullptr, FALSE, CREATE_NO_WINDOW,
                        nullptr, root.c_str(), &startup, &process))
        return error(L"无法启动 Python。请检查 py -3 是否可用。");
    CloseHandle(process.hThread);
    WaitForSingleObject(process.hProcess, INFINITE);
    DWORD code = 1;
    GetExitCodeProcess(process.hProcess, &code);
    CloseHandle(process.hProcess);
    if (code)
        return error(L"启动失败。请检查 Output\\Open" + tool +
                     L".log，或从工作区运行 py -3 Tools\\desktop.py " + tool + L"。");
    return 0;
}
