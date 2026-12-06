// Cache only the fully drawn Unity startup page, never an editor or desktop image.
#pragma once
#include <compressapi.h>
#include <cstdint>
#include <vector>

namespace StartupFrame
{
    struct Header
    {
        uint64_t key;
        uint32_t width, height, bytes, checksum;
    };

    static constexpr size_t maxPixels = 16 * 1024 * 1024;
    static std::filesystem::path file;
    static uint64_t key;
    static HWND cover;
    static bool painted;
    static BITMAPINFO bitmap{};
    static std::vector<DWORD> pixels;

    static uint32_t Checksum(const std::vector<BYTE>& bytes)
    {
        uint32_t result = 2166136261u;
        for (BYTE b : bytes) result = (result ^ b) * 16777619u;
        return result;
    }

    static bool Draw(HWND window, HDC dc)
    {
        RECT r{};
        GetClientRect(window, &r);
        int rows = StretchDIBits(dc, 0, 0, r.right, r.bottom, 0, 0, bitmap.bmiHeader.biWidth,
            bitmap.bmiHeader.biHeight, pixels.data(), &bitmap, DIB_RGB_COLORS, SRCCOPY);
        return rows > 0;
    }

    static LRESULT CALLBACK Paint(HWND window, UINT msg, WPARAM w, LPARAM l)
    {
        if (msg == WM_ERASEBKGND) return 1;
        if (msg == WM_PRINTCLIENT)
        {
            Draw(window, reinterpret_cast<HDC>(w));
            return 0;
        }
        if (msg == WM_PAINT)
        {
            PAINTSTRUCT ps{};
            HDC dc = BeginPaint(window, &ps);
            if (!IsRectEmpty(&ps.rcPaint) && Draw(window, dc)) painted = true;
            EndPaint(window, &ps);
            return 0;
        }
        return DefWindowProcW(window, msg, w, l);
    }

    static void Close()
    {
        if (cover) DestroyWindow(cover);
        cover = nullptr;
        painted = false;
        std::vector<DWORD>().swap(pixels);
    }

    static bool Open(HWND parent, HINSTANCE module, const winrt::hstring& theme)
    {
        wchar_t exe[32768];
        DWORD n = GetModuleFileNameW(nullptr, exe, ARRAYSIZE(exe));
        if (!n || n == ARRAYSIZE(exe) || theme.empty()) return false;
        const auto root = std::filesystem::path(exe).parent_path();
        std::ifstream boot(root / L"AffdataEdit_Data" / L"boot.config");
        std::string guid;
        while (std::getline(boot, guid))
            if (guid.compare(0, 11, "build-guid=") == 0) break;
        if (guid.size() != 43 || guid.compare(0, 11, "build-guid=") != 0) return false;
        RECT r{};
        if (!GetClientRect(parent, &r) || r.right <= 0 || r.bottom <= 0 ||
            uint64_t(r.right) * r.bottom > maxPixels) return false;
        auto signature = guid + "/" + winrt::to_string(theme) + "/" + std::to_string(GetDpiForWindow(parent));
        key = 14695981039346656037ULL;
        for (unsigned char c : signature) key = (key ^ c) * 1099511628211ULL;
        file = root / L"Cache" / L"StartupFrame.bin";
        std::ifstream input(file, std::ios::binary);
        Header h{};
        if (!input.read(reinterpret_cast<char*>(&h), sizeof(h)) || h.key != key ||
            h.width != DWORD(r.right) || h.height != DWORD(r.bottom) || !h.bytes || h.bytes > 8*1024*1024) return false;
        std::vector<BYTE> compressed(h.bytes);
        if (!input.read(reinterpret_cast<char*>(compressed.data()), h.bytes) || Checksum(compressed) != h.checksum) return false;
        std::vector<DWORD> image(size_t(h.width) * h.height);
        DECOMPRESSOR_HANDLE decoder{};
        if (!CreateDecompressor(COMPRESS_ALGORITHM_XPRESS_HUFF, nullptr, &decoder)) return false;
        SIZE_T actual{};
        BOOL ok = Decompress(decoder, compressed.data(), h.bytes, image.data(), image.size()*4, &actual);
        CloseDecompressor(decoder);
        if (!ok || actual != image.size()*4) return false;
        WNDCLASSW cls{};
        cls.lpfnWndProc = Paint;
        cls.hInstance = module;
        cls.lpszClassName = L"AffdataStartupSurface";
        if (!RegisterClassW(&cls) && GetLastError() != ERROR_CLASS_ALREADY_EXISTS) return false;
        pixels.swap(image);
        bitmap.bmiHeader = { sizeof(BITMAPINFOHEADER), r.right, r.bottom, 1, 32, BI_RGB, 0, 0, 0, 0, 0 };
        cover = CreateWindowExW(WS_EX_NOACTIVATE, cls.lpszClassName, nullptr, WS_CHILD | WS_VISIBLE | WS_DISABLED,
            0, 0, r.right, r.bottom, parent, nullptr, module, nullptr);
        if (!cover) { Close(); return false; }
        RedrawWindow(cover, nullptr, nullptr, RDW_INVALIDATE | RDW_UPDATENOW);
        return true;
    }

    // Called once on a worker, with a managed copy of the submitted 0% pixels.
    static void Save(uint64_t stamp, int width, int height, DWORD* rgba)
    {
        if (!stamp || width <= 0 || height <= 0 || !rgba || uint64_t(width)*height > maxPixels) return;
        size_t count = size_t(width)*height;
        for (size_t i = 0; i < count; ++i)
        {
            DWORD p = rgba[i];
            rgba[i] = ((p & 255) << 16) | (p & 0xff00) | ((p >> 16) & 255);
        }
        std::vector<BYTE> out(std::min<size_t>(count*4 + 65536, 8*1024*1024));
        COMPRESSOR_HANDLE encoder{};
        if (!CreateCompressor(COMPRESS_ALGORITHM_XPRESS_HUFF, nullptr, &encoder)) return;
        SIZE_T used{};
        BOOL ok = Compress(encoder, rgba, count*4, out.data(), out.size(), &used);
        CloseCompressor(encoder);
        if (!ok || !used) return;
        out.resize(used);
        Header h{stamp, DWORD(width), DWORD(height), DWORD(used), Checksum(out)};
        std::error_code ec;
        std::filesystem::create_directories(file.parent_path(), ec);
        if (ec) return;
        auto temp = file;
        temp += L"." + std::to_wstring(GetCurrentProcessId()) + L".tmp";
        std::ofstream output(temp, std::ios::binary | std::ios::trunc);
        output.write(reinterpret_cast<const char*>(&h), sizeof(h));
        output.write(reinterpret_cast<const char*>(out.data()), out.size());
        output.close();
        if (!output || !MoveFileExW(temp.c_str(), file.c_str(), MOVEFILE_REPLACE_EXISTING))
            DeleteFileW(temp.c_str());
    }
}
