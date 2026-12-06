#define UNICODE
#define _UNICODE
#define NOMINMAX
#include <windows.h>
#include <commctrl.h>
#include <dwmapi.h>
#include <shellapi.h>
#include <roapi.h>
#include <winrt/Windows.Data.Json.h>
#include <algorithm>
#include <filesystem>
#include <fstream>
#include "StartupFrame.h"

extern "C" IMAGE_DOS_HEADER __ImageBase;
static constexpr UINT_PTR captionSubclass = 1;
static HMODULE pluginModule;
static HHOOK creationHook;

struct StartupPlacement
{
    RECT normal{};
    bool maximized = false;
    bool fullscreen = false;
    winrt::hstring resolution;
    winrt::hstring theme;
};

static void ReadStartupPlacement(StartupPlacement& placement)
{
    wchar_t executable[32768];
    DWORD length = GetModuleFileNameW(nullptr, executable, ARRAYSIZE(executable));
    if (!length || length == ARRAYSIZE(executable)) return;
    std::ifstream file(std::filesystem::path(executable).parent_path() / L"settings.json", std::ios::binary);
    if (!file) return;
    std::string json{std::istreambuf_iterator<char>(file), std::istreambuf_iterator<char>()};
    if (json.compare(0, 3, "\xef\xbb\xbf") == 0) json.erase(0, 3);

    using winrt::Windows::Data::Json::JsonObject;
    JsonObject settings{nullptr};
    if (!JsonObject::TryParse(winrt::to_hstring(json), settings) || settings.GetNamedNumber(L"version", 0) != 1)
        return;
    bool dark = settings.GetNamedNumber(L"darkMode", 1) != 0;
    placement.theme = (dark ? L"dark/" : L"light/") + settings.GetNamedString(dark ? L"darkTheme" : L"lightTheme", L"");
    auto general = settings.GetNamedObject(L"general", nullptr);
    placement.fullscreen = general && general.GetNamedBoolean(L"Fullscreen", false);
    if (general) placement.resolution = general.GetNamedString(L"ScreenResolution", L"");
    auto window = settings.GetNamedObject(L"window", nullptr);
    if (!window) return;
    auto coordinate = [&](const wchar_t* name) {
        double value = window.GetNamedNumber(name);
        if (value < LONG_MIN || value > LONG_MAX) throw winrt::hresult_invalid_argument();
        return static_cast<LONG>(value);
    };
    placement.normal = {coordinate(L"Left"), coordinate(L"Top"), coordinate(L"Right"), coordinate(L"Bottom")};
    placement.maximized = window.GetNamedBoolean(L"Maximized", false);
}

static HWND startupWindow;
static HWND awaitingStartupFrame;
static bool cloaked, pendingShow;
static HWND priming;
static bool startupComplete;
static bool keepGeometry;
static bool keepMaximized;
static LONG_PTR initialFrame;
static constexpr LONG_PTR frameMask = WS_OVERLAPPEDWINDOW | WS_POPUP;

extern "C" __declspec(dllexport) void __stdcall FinishStartupPlacement()
{
    startupWindow = nullptr;
    startupComplete = true;
}

extern "C" __declspec(dllexport) HWND __stdcall GetStartupWindow()
{
    return startupWindow;
}

extern "C" __declspec(dllexport) uint64_t __stdcall GetStartupFrameKey(int width, int height)
{
    RECT r{};
    if (!awaitingStartupFrame || StartupFrame::cover || !GetClientRect(awaitingStartupFrame, &r) ||
        width != r.right || height != r.bottom || uint64_t(width)*height > StartupFrame::maxPixels) return 0;
    return StartupFrame::key;
}

extern "C" __declspec(dllexport) void __stdcall SaveStartupFrame(uint64_t key, int width, int height, DWORD* rgba)
{
    try { StartupFrame::Save(key, width, height, rgba); }
    catch (const std::exception&) { OutputDebugStringW(L"AffdataEdit: startup frame cache unavailable.\n"); }
}

extern "C" __declspec(dllexport) int __stdcall PresentStartupWindow()
{
    HWND window = awaitingStartupFrame;
    if (!window) return 0;
    bool covered = StartupFrame::cover && !cloaked;
    StartupFrame::Close();
    awaitingStartupFrame = nullptr;
    if (cloaked)
    {
        BOOL hide = FALSE;
        DwmSetWindowAttribute(window, DWMWA_CLOAK, &hide, sizeof(hide));
    }
    else if (pendingShow)
        ShowWindow(window, SW_SHOWNA);
    cloaked = pendingShow = false;
    return covered ? 1 : 0;
}

// With no saved bounds, use the same first-run client size as AdeScreenResolution.
static RECT DefaultPlacement(HWND window, const MONITORINFO& monitor, const winrt::hstring& preset)
{
    const RECT& work = monitor.rcWork;
    int width = 0, height = 0;
    if (swscanf_s(preset.c_str(), L"%dx%d", &width, &height) != 2 || width <= 0 || height <= 0)
    {
        bool large = work.right - work.left >= 1952 && work.bottom - work.top >= 1144;
        width = large ? 1920 : 1280;
        height = large ? 1080 : 720;
    }
    double scale = std::min({1.0, std::max(1L, work.right - work.left - 32) / double(width),
        std::max(1L, work.bottom - work.top - 64) / double(height)});
    RECT frame{0, 0, std::max(1L, LONG(width * scale)), std::max(1L, LONG(height * scale))};
    AdjustWindowRectExForDpi(&frame, WS_OVERLAPPEDWINDOW, FALSE,
        static_cast<DWORD>(GetWindowLongPtrW(window, GWL_EXSTYLE)), GetDpiForWindow(window));
    const LONG w = frame.right - frame.left, h = frame.bottom - frame.top;
    const RECT& screen = monitor.rcMonitor;
    LONG x = std::clamp(screen.left + (screen.right - screen.left - w) / 2,
        work.left, std::max(work.left, work.right - w));
    LONG y = std::clamp(screen.top + (screen.bottom - screen.top - h) / 2,
        work.top, std::max(work.top, work.bottom - h));
    // SetWindowPlacement expects workspace coordinates for a top-level app.
    x -= work.left - monitor.rcMonitor.left;
    y -= work.top - monitor.rcMonitor.top;
    return {x, y, x + w, y + h};
}

// Embedded, batch and explicitly hidden/minimized launches keep their caller's
// presentation schedule.
static int InitialShowCommand()
{
    STARTUPINFOW info{};
    info.cb = sizeof(info);
    GetStartupInfoW(&info);
    if ((info.dwFlags & STARTF_USESHOWWINDOW) &&
        (info.wShowWindow == SW_HIDE || info.wShowWindow == SW_MINIMIZE ||
         info.wShowWindow == SW_SHOWMINIMIZED || info.wShowWindow == SW_SHOWMINNOACTIVE))
        return SW_HIDE;

    int count = 0;
    wchar_t** args = CommandLineToArgvW(GetCommandLineW(), &count);
    if (!args) return SW_HIDE;
    bool interactive = true;
    for (int i = 1; i < count; ++i)
    {
        if (!_wcsicmp(args[i], L"-batchmode") || !_wcsicmp(args[i], L"-nographics") ||
            !_wcsicmp(args[i], L"-parentHWND"))
        {
            interactive = false;
            break;
        }
    }
    LocalFree(args);
    if (!interactive) return SW_HIDE;
    if ((info.dwFlags & STARTF_USESHOWWINDOW) &&
        (info.wShowWindow == SW_SHOWNA || info.wShowWindow == SW_SHOWNOACTIVATE)) return SW_SHOWNA;
    return SW_SHOW;
}

static void PlaceStartupWindow(HWND window)
{
    int command = InitialShowCommand();
    if (command != SW_HIDE)
    {
        // Keep the swap chain renderable and the real normal/maximized geometry
        // available to Unity without compositing an empty client area.
        awaitingStartupFrame = window;
        BOOL hide = TRUE;
        cloaked = SUCCEEDED(DwmSetWindowAttribute(window, DWMWA_CLOAK, &hide, sizeof(hide)));
    }
    StartupPlacement settings;
    HRESULT apartment = RoInitialize(RO_INIT_SINGLETHREADED);
    if (SUCCEEDED(apartment) || apartment == RPC_E_CHANGED_MODE)
    {
        try { ReadStartupPlacement(settings); }
        catch (const winrt::hresult_error&)
        {
            settings = {};
            OutputDebugStringW(L"AffdataEdit: using default startup placement.\n");
        }
    }
    if (SUCCEEDED(apartment)) RoUninitialize();

    WINDOWPLACEMENT placement{};
    placement.length = sizeof(placement);
    if (!GetWindowPlacement(window, &placement)) return;
    bool saved = !IsRectEmpty(&settings.normal);
    HMONITOR display = saved ? MonitorFromRect(&settings.normal, MONITOR_DEFAULTTONEAREST)
        : MonitorFromWindow(window, MONITOR_DEFAULTTONEAREST);
    MONITORINFO monitor{sizeof(monitor), {}, {}, 0};
    if (!GetMonitorInfoW(display, &monitor)) return;
    placement.rcNormalPosition = saved ? settings.normal : DefaultPlacement(window, monitor, settings.resolution);
    keepMaximized = settings.maximized && !settings.fullscreen;
    initialFrame = settings.fullscreen ? WS_POPUP : WS_OVERLAPPEDWINDOW;
    LONG_PTR style = GetWindowLongPtrW(window, GWL_STYLE);
    SetWindowLongPtrW(window, GWL_STYLE, (style & ~frameMask) | initialFrame);
    if (settings.fullscreen)
    {
        RECT r = monitor.rcMonitor;
        if (!SetWindowPos(window, nullptr, r.left, r.top, r.right - r.left, r.bottom - r.top, SWP_NOACTIVATE | SWP_NOZORDER | SWP_FRAMECHANGED)) return;
    }
    else
    {
        placement.showCmd = settings.maximized ? SW_SHOWMAXIMIZED : SW_HIDE;
        // Let Windows map workspace bounds to a live monitor and remember the
        // restore rectangle, even when maximized, before the first visible frame.
        priming = window;
        BOOL placed = SetWindowPlacement(window, &placement);
        priming = nullptr;
        if (!placed) return;
    }
    startupWindow = window;
    keepGeometry = true;
    if (cloaked)
    {
        try
        {
            if (StartupFrame::Open(window, pluginModule, settings.theme))
            {
                if (!GetWindowTextLengthW(window)) SetWindowTextW(window, L"AffdataEdit");
                ShowWindow(window, command);
                RedrawWindow(StartupFrame::cover, nullptr, nullptr, RDW_INVALIDATE | RDW_UPDATENOW);
                BOOL hide = FALSE;
                if (StartupFrame::painted && SUCCEEDED(DwmSetWindowAttribute(window, DWMWA_CLOAK, &hide, sizeof(hide))))
                    cloaked = false;
                else StartupFrame::Close();
            }
        }
        catch (const std::exception&) { StartupFrame::Close(); }
    }
}


static HICON LoadCaption(UINT dpi)
{
    const int size = GetSystemMetricsForDpi(SM_CXICON, dpi);
    return static_cast<HICON>(LoadImageW(pluginModule,
        MAKEINTRESOURCEW(201), IMAGE_ICON, size, size, 0));
}

static LRESULT CALLBACK CaptionProc(HWND window, UINT message, WPARAM kind,
    LPARAM value, UINT_PTR id, DWORD_PTR data)
{
    HICON caption = reinterpret_cast<HICON>(data);
    switch (message)
    {
    case WM_CREATE:
    {
        SendMessageW(window, WM_SETICON, ICON_BIG, GetClassLongPtrW(window, GCLP_HICON));
        SendMessageW(window, WM_SETICON, ICON_SMALL, reinterpret_cast<LPARAM>(caption));
        LRESULT created = DefSubclassProc(window, message, kind, value);
        if (created != -1 && !startupComplete && !startupWindow) PlaceStartupWindow(window);
        return created;
    }
    case WM_SETICON:
        // Unity may reset the caption while applying a window mode or shutting down.
        if (kind == ICON_SMALL && reinterpret_cast<HICON>(value) != caption)
            return 0;
        if (kind == ICON_BIG && !value) value = GetClassLongPtrW(window, GCLP_HICON);
        break;
    case WM_STYLECHANGING:
        if (window == startupWindow && keepGeometry && static_cast<int>(kind) == GWL_STYLE)
        {
            auto change = reinterpret_cast<STYLESTRUCT*>(value);
            change->styleNew = (change->styleNew & ~static_cast<DWORD>(frameMask)) | static_cast<DWORD>(initialFrame);
        }
        break;
    case WM_WINDOWPOSCHANGING:
        if (window == priming) reinterpret_cast<WINDOWPOS*>(value)->flags &= ~SWP_SHOWWINDOW;
        if (window == awaitingStartupFrame && !cloaked && !StartupFrame::cover)
        {
            auto position = reinterpret_cast<WINDOWPOS*>(value);
            if (position->flags & SWP_SHOWWINDOW) pendingShow = true;
            position->flags &= ~SWP_SHOWWINDOW;
        }
        if (window == startupWindow && keepGeometry && !IsIconic(window))
        {
            auto position = reinterpret_cast<WINDOWPOS*>(value);
            LRESULT result = DefSubclassProc(window, message, kind, value);
            // The engine can replay another installation's size and monitor.
            // Acknowledge visibility and z-order, keeping our native bounds.
            position->flags |= SWP_NOMOVE | SWP_NOSIZE;
            return result;
        }
        break;
    case WM_SIZE:
        if (window == awaitingStartupFrame && StartupFrame::cover)
            SetWindowPos(StartupFrame::cover, nullptr, 0, 0, LOWORD(value), HIWORD(value), SWP_NOACTIVATE | SWP_NOZORDER);
        break;
    case WM_SYSCOMMAND:
        if ((kind & 0xfff0) != SC_MOVE && (kind & 0xfff0) != SC_SIZE && (kind & 0xfff0) != SC_MAXIMIZE
            && (kind & 0xfff0) != SC_RESTORE && (kind & 0xfff0) != SC_MINIMIZE) break;
        [[fallthrough]];
    case WM_ENTERSIZEMOVE:
        if (window == startupWindow) keepGeometry = false;
        break;
    case WM_DPICHANGED:
    {
        HICON next = LoadCaption(HIWORD(kind));
        if (next)
        {
            if (SetWindowSubclass(window, CaptionProc, id, reinterpret_cast<DWORD_PTR>(next)))
            {
                SendMessageW(window, WM_SETICON, ICON_SMALL, reinterpret_cast<LPARAM>(next));
                DestroyIcon(caption);
            }
            else DestroyIcon(next);
        }
        break;
    }
    case WM_NCDESTROY:
    {
        if (window == startupWindow) startupWindow = nullptr;
        if (window == awaitingStartupFrame)
        {
            StartupFrame::Close();
            awaitingStartupFrame = nullptr;
            cloaked = pendingShow = false;
        }
        RemoveWindowSubclass(window, CaptionProc, id);
        LRESULT result = DefSubclassProc(window, message, kind, value);
        DestroyIcon(caption);
        return result;
    }
    }
    return DefSubclassProc(window, message, kind, value);
}

static bool IsPlayerWindow(HWND window)
{
    wchar_t name[64]{};
    return GetClassNameW(window, name, ARRAYSIZE(name)) && lstrcmpW(name, L"UnityWndClass") == 0;
}

static void Attach(HWND window)
{
    if (!IsPlayerWindow(window) || (GetWindowLongPtrW(window, GWL_STYLE) & WS_CHILD)) return;
    HICON caption = LoadCaption(GetDpiForWindow(window));
    if (!caption || !SetWindowSubclass(window, CaptionProc, captionSubclass, reinterpret_cast<DWORD_PTR>(caption)))
    {
        if (caption) DestroyIcon(caption);
        OutputDebugStringW(L"AffdataEdit could not attach the title bar icon.\n");
    }
}

static LRESULT CALLBACK CreatingWindow(int code, WPARAM window, LPARAM data)
{
    if (code == HCBT_MINMAX && keepGeometry && startupWindow && reinterpret_cast<HWND>(window) == startupWindow)
    {
        int mode = LOWORD(data);
        if ((!keepMaximized && mode == SW_MAXIMIZE) || (keepMaximized && IsZoomed(startupWindow)
            && (mode == SW_RESTORE || mode == SW_SHOWNORMAL)))
            return 1;
    }
    if (code == HCBT_CREATEWND) Attach(reinterpret_cast<HWND>(window));
    return CallNextHookEx(creationHook, code, window, data);
}

struct IUnityInterfaces;

// The Win64 player preloads this plug-in on its GUI thread before creating UnityWndClass.
extern "C" __declspec(dllexport) void __stdcall UnityPluginLoad(IUnityInterfaces*)
{
    // The native window (and its subclass) can outlive Unity's plug-in shutdown.
    if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_PIN,
        reinterpret_cast<LPCWSTR>(&__ImageBase), &pluginModule))
    {
        OutputDebugStringW(L"AffdataEdit could not retain the caption plug-in.\n");
        return;
    }
    creationHook = SetWindowsHookExW(WH_CBT, CreatingWindow, nullptr, GetCurrentThreadId());
    if (!creationHook) OutputDebugStringW(L"AffdataEdit could not observe player window creation.\n");
}

extern "C" __declspec(dllexport) void __stdcall UnityPluginUnload()
{
    if (creationHook) UnhookWindowsHookEx(creationHook);
    creationHook = nullptr;
}
