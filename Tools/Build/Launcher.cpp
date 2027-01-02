// Windows x64 bootstrap. The actual UI and the SDK setup live in the workspace.
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <filesystem>
#include <string>
#include <fstream>
#include <winrt/Windows.Foundation.Collections.h>
#include <winrt/Windows.Data.Json.h>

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
    static wchar_t filename[capacity], path[capacity], launcher[capacity];
    const DWORD length = GetModuleFileNameW(nullptr, filename, capacity);
    if (!length || length >= capacity)
        return error(L"无法定位启动器。");
    const auto root = fs::path(filename).parent_path().parent_path();
    const auto script = root / L"Tools" / L"desktop.py";
    if (GetFileAttributesW(script.c_str()) == INVALID_FILE_ATTRIBUTES)
        return error(L"找不到 Tools\\desktop.py。请从 DDove 工作区的 Launchers 目录启动。");

    // Bootstrap with the workspace interpreter even when py.exe is absent from PATH.
    const auto config = root / L"Environment/Local/paths.json";
    fs::path python;
    try {
        if (fs::exists(config)) {
            winrt::init_apartment();
            std::ifstream file(config, std::ios::binary);
            if (!file) return error(L"无法打开 " + config.wstring());
            std::string json{std::istreambuf_iterator<char>(file), {}};
            if (json.compare(0, 3, "\xef\xbb\xbf") == 0) json.erase(0, 3);
            auto settings = winrt::Windows::Data::Json::JsonObject::Parse(winrt::to_hstring(json));
            if (settings.HasKey(L"python")) {
                auto value = settings.GetNamedString(L"python");
                if (!value.empty()) python = root / value.c_str();
            }
        }
        if (!python.empty() && (!python.is_absolute() || !fs::is_regular_file(python) ||
                                _wcsicmp(python.filename().c_str(), L"python.exe") != 0))
            return error(L"请在 " + config.wstring() + L" 中指定有效的 python.exe。");
    } catch (...) {
        return error(L"无法读取 Python 路径，请检查 " + config.wstring());
    }

    const bool useLauncher = python.empty();
    if (useLauncher) {
        const DWORD size = GetEnvironmentVariableW(L"PATH", path, capacity);
        const DWORD found = size && size < capacity ? SearchPathW(path, L"py.exe", nullptr, capacity, launcher, nullptr) : 0;
        if (!found || found >= capacity)
            return error(L"找不到 py.exe。请在 " + config.wstring() + L" 中设置 python 路径。");
        python = launcher;
    }
    // Pass the original argument tail without an intermediate shell.
    std::wstring command = L"\"" + python.wstring() + (useLauncher ? L"\" -3 \"" : L"\" \"")
                         + script.wstring() + L"\" --windowed " + tool + L" " + arguments;
    STARTUPINFOW startup{};
    startup.cb = sizeof(startup);
    PROCESS_INFORMATION process{};
    if (!CreateProcessW(python.c_str(), command.data(), nullptr, nullptr, FALSE, CREATE_NO_WINDOW,
                        nullptr, root.c_str(), &startup, &process))
        return error(L"无法启动 Python。请检查 " + python.wstring());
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
