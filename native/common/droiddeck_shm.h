#pragma once

#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#include <shlobj.h>
#include <knownfolders.h>
#include <cstdint>
#include <cstring>
#include <algorithm>
#include <string>

namespace droiddeck {

constexpr uint32_t kShmMagic = 0x4D414344u; // "DCAM"
constexpr uint32_t kShmVersion = 1u;
constexpr int32_t kShmFormatBgra32 = 1;
constexpr int32_t kShmHeaderBytes = 64;
constexpr int32_t kShmMaxWidth = 1920;
constexpr int32_t kShmMaxHeight = 1080;
constexpr int32_t kShmSlotBytes = kShmMaxWidth * kShmMaxHeight * 4;
constexpr int64_t kShmTotalBytes = static_cast<int64_t>(kShmHeaderBytes) + static_cast<int64_t>(kShmSlotBytes) * 2;
// 3 segundos sem quadro novo => entra em standby (quadro escuro limpo)
constexpr int64_t kStaleThresholdTicks = 3LL * 10000000LL;

#pragma pack(push, 1)
struct ShmHeader {
    uint32_t magic;
    uint32_t version;
    int32_t activeSlot;
    int32_t format;
    int32_t width;
    int32_t height;
    int32_t stride;
    int32_t slotBytes;
    int64_t sequence;
    int64_t timestampUtcTicks;
    int32_t fpsHint;
    int32_t flags; // bit 0 = 1 => quadro estático (filtro de privacidade, não expira)
    uint8_t reserved[8];
};
#pragma pack(pop)
static_assert(sizeof(ShmHeader) == 64, "ShmHeader must be 64 bytes");

inline int64_t UtcNowDotNetTicks() {
    FILETIME ft{};
    GetSystemTimeAsFileTime(&ft);
    ULARGE_INTEGER ui{};
    ui.LowPart = ft.dwLowDateTime;
    ui.HighPart = ft.dwHighDateTime;
    // FILETIME epoch: 1601-01-01; .NET DateTime epoch: 0001-01-01
    constexpr uint64_t kEpochDiff = 504911232000000000ULL;
    return static_cast<int64_t>(ui.QuadPart + kEpochDiff);
}

inline std::wstring GetDefaultShmPath() {
    PWSTR programData = nullptr;
    std::wstring path;
    if (SUCCEEDED(SHGetKnownFolderPath(FOLDERID_ProgramData, 0, nullptr, &programData)) && programData) {
        path = programData;
        CoTaskMemFree(programData);
        path += L"\\DroidDeck\\Camera\\frame.shm";
    } else {
        path = L"C:\\ProgramData\\DroidDeck\\Camera\\frame.shm";
    }
    return path;
}

class ShmReader {
public:
    ShmReader() = default;
    ~ShmReader() { Close(); }

    ShmReader(const ShmReader&) = delete;
    ShmReader& operator=(const ShmReader&) = delete;

    bool EnsureOpen() {
        if (view_) return true;
        ULONGLONG now = GetTickCount64();
        if (now - lastOpenAttemptMs_ < 800) return false;
        lastOpenAttemptMs_ = now;

        std::wstring path = GetDefaultShmPath();
        file_ = CreateFileW(
            path.c_str(),
            GENERIC_READ,
            FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
            nullptr,
            OPEN_EXISTING,
            FILE_ATTRIBUTE_NORMAL,
            nullptr);
        if (file_ == INVALID_HANDLE_VALUE) {
            file_ = nullptr;
            return false;
        }

        LARGE_INTEGER size{};
        if (!GetFileSizeEx(file_, &size) || size.QuadPart < kShmTotalBytes) {
            Close();
            return false;
        }

        mapping_ = CreateFileMappingW(file_, nullptr, PAGE_READONLY, 0, 0, nullptr);
        if (!mapping_) {
            Close();
            return false;
        }

        view_ = static_cast<const uint8_t*>(MapViewOfFile(mapping_, FILE_MAP_READ, 0, 0, static_cast<SIZE_T>(kShmTotalBytes)));
        if (!view_) {
            Close();
            return false;
        }
        return true;
    }

    void Close() {
        if (view_) { UnmapViewOfFile(view_); view_ = nullptr; }
        if (mapping_) { CloseHandle(mapping_); mapping_ = nullptr; }
        if (file_) { CloseHandle(file_); file_ = nullptr; }
    }

    // Preenche destino BGRA32 (top-down se bottomUp=false, bottom-up se bottomUp=true para DirectShow RGB32).
    // Retorna true se havia quadro ativo recente, false se desenhou standby.
    bool ReadBgra32(uint8_t* dst, int dstW, int dstH, int dstStride, bool bottomUp) {
        if (!dst || dstW <= 0 || dstH <= 0) return false;

        if (EnsureOpen()) {
            const auto* hdr = reinterpret_cast<const ShmHeader*>(view_);
            if (hdr->magic == kShmMagic && hdr->version == kShmVersion) {
                MemoryBarrier();
                int64_t seq = hdr->sequence;
                int64_t ts = hdr->timestampUtcTicks;
                int32_t slot = hdr->activeSlot;
                int32_t srcW = hdr->width;
                int32_t srcH = hdr->height;
                int32_t srcStride = hdr->stride;
                int64_t nowTicks = UtcNowDotNetTicks();
                bool isStatic = (hdr->flags & 1) != 0;

                if (seq > 0 && ts > 0 && (isStatic || (nowTicks - ts) <= kStaleThresholdTicks) &&
                    (slot == 0 || slot == 1) &&
                    srcW > 0 && srcW <= kShmMaxWidth &&
                    srcH > 0 && srcH <= kShmMaxHeight &&
                    srcStride >= srcW * 4) {
                    const uint8_t* src = view_ + kShmHeaderBytes + static_cast<size_t>(slot) * kShmSlotBytes;
                    BlitFitBgra(src, srcW, srcH, srcStride, dst, dstW, dstH, dstStride, bottomUp);
                    return true;
                }
            }
        }

        DrawStandbyBgra(dst, dstW, dstH, dstStride, bottomUp);
        return false;
    }

    // Preenche destino NV12 (Y plane dstW*dstH + interleaved UV plane dstW*dstH/2) para Media Foundation.
    // Fast-path sem cópia intermediária quando as dimensões na Shared Memory já batem com o destino.
    bool ReadNv12(uint8_t* dstY, int yStride, uint8_t* dstUV, int uvStride, int dstW, int dstH) {
        if (!dstY || !dstUV || dstW <= 0 || dstH <= 0) return false;

        if (EnsureOpen()) {
            const auto* hdr = reinterpret_cast<const ShmHeader*>(view_);
            if (hdr->magic == kShmMagic && hdr->version == kShmVersion) {
                MemoryBarrier();
                int64_t seq = hdr->sequence;
                int64_t ts = hdr->timestampUtcTicks;
                int32_t slot = hdr->activeSlot;
                int32_t srcW = hdr->width;
                int32_t srcH = hdr->height;
                int32_t srcStride = hdr->stride;
                int64_t nowTicks = UtcNowDotNetTicks();
                bool isStatic = (hdr->flags & 1) != 0;

                if (seq > 0 && ts > 0 && (isStatic || (nowTicks - ts) <= kStaleThresholdTicks) &&
                    (slot == 0 || slot == 1) &&
                    srcW == dstW && srcH == dstH &&
                    srcStride >= srcW * 4) {
                    const uint8_t* src = view_ + kShmHeaderBytes + static_cast<size_t>(slot) * kShmSlotBytes;
                    BgraToNv12(src, dstW, dstH, srcStride, dstY, yStride, dstUV, uvStride);
                    return true;
                }
            }
        }

        const size_t bgraBytes = static_cast<size_t>(dstW) * static_cast<size_t>(dstH) * 4;
        if (scratchBgraSize_ < bgraBytes) {
            delete[] scratchBgra_;
            scratchBgra_ = new uint8_t[bgraBytes];
            scratchBgraSize_ = bgraBytes;
        }

        bool live = ReadBgra32(scratchBgra_, dstW, dstH, dstW * 4, /*bottomUp=*/false);
        BgraToNv12(scratchBgra_, dstW, dstH, dstW * 4, dstY, yStride, dstUV, uvStride);
        return live;
    }

private:
    static void BlitFitBgra(
        const uint8_t* src, int srcW, int srcH, int srcStride,
        uint8_t* dst, int dstW, int dstH, int dstStride, bool bottomUp) {
        // Caso rápido: mesma dimensão
        if (srcW == dstW && srcH == dstH) {
            for (int y = 0; y < dstH; ++y) {
                int dstY = bottomUp ? (dstH - 1 - y) : y;
                std::memcpy(dst + static_cast<size_t>(dstY) * dstStride,
                            src + static_cast<size_t>(y) * srcStride,
                            static_cast<size_t>(dstW) * 4);
            }
            return;
        }

        // Letterbox preservando proporção (sem distorcer vídeo retrato/paisagem)
        double scaleX = static_cast<double>(dstW) / srcW;
        double scaleY = static_cast<double>(dstH) / srcH;
        double scale = (scaleX < scaleY) ? scaleX : scaleY;
        int fitW = std::max(1, static_cast<int>(srcW * scale + 0.5));
        int fitH = std::max(1, static_cast<int>(srcH * scale + 0.5));
        int offX = (dstW - fitW) / 2;
        int offY = (dstH - fitH) / 2;

        // Fundo preto
        for (int y = 0; y < dstH; ++y) {
            std::memset(dst + static_cast<size_t>(y) * dstStride, 0, static_cast<size_t>(dstW) * 4);
        }

        for (int y = 0; y < fitH; ++y) {
            int sy = (y * srcH) / fitH;
            if (sy >= srcH) sy = srcH - 1;
            const uint32_t* sRow = reinterpret_cast<const uint32_t*>(src + static_cast<size_t>(sy) * srcStride);
            int targetY = offY + y;
            int dstY = bottomUp ? (dstH - 1 - targetY) : targetY;
            uint32_t* dRow = reinterpret_cast<uint32_t*>(dst + static_cast<size_t>(dstY) * dstStride) + offX;
            for (int x = 0; x < fitW; ++x) {
                int sx = (x * srcW) / fitW;
                if (sx >= srcW) sx = srcW - 1;
                dRow[x] = sRow[sx];
            }
        }
    }

    static void DrawStandbyBgra(uint8_t* dst, int dstW, int dstH, int dstStride, bool bottomUp) {
        // Fundo escuro elegante (#141820) com ícone 3x3 amarelo da marca DroidDeck no centro
        const int cell = std::max(8, std::min(dstW, dstH) / 18);
        const int gap = std::max(3, cell / 4);
        const int grid = cell * 3 + gap * 2;
        const int gx0 = (dstW - grid) / 2;
        const int gy0 = (dstH - grid) / 2;

        for (int y = 0; y < dstH; ++y) {
            int dstY = bottomUp ? (dstH - 1 - y) : y;
            uint8_t* row = dst + static_cast<size_t>(dstY) * dstStride;
            for (int x = 0; x < dstW; ++x) {
                uint8_t b = 0x20, g = 0x18, r = 0x14;
                if (x >= gx0 && x < gx0 + grid && y >= gy0 && y < gy0 + grid) {
                    int lx = (x - gx0) % (cell + gap);
                    int ly = (y - gy0) % (cell + gap);
                    if (lx < cell && ly < cell) {
                        // Amarelo DroidDeck (#F5B301 -> BGR: 01, B3, F5)
                        b = 0x01; g = 0xB3; r = 0xF5;
                    }
                }
                row[x * 4 + 0] = b;
                row[x * 4 + 1] = g;
                row[x * 4 + 2] = r;
                row[x * 4 + 3] = 0xFF;
            }
        }
    }

    static void BgraToNv12(
        const uint8_t* bgra, int w, int h, int bgraStride,
        uint8_t* dstY, int yStride, uint8_t* dstUV, int uvStride) {
        // Passe único em blocos 2x2 (BT.601 studio range): lê cada pixel BGRA apenas uma vez.
        auto clampU8 = [](int v, int lo, int hi) -> uint8_t {
            return static_cast<uint8_t>(v < lo ? lo : (v > hi ? hi : v));
        };
        const int hEven = h & ~1;
        const int wEven = w & ~1;
        for (int y = 0; y < hEven; y += 2) {
            const uint8_t* p0 = bgra + static_cast<size_t>(y) * bgraStride;
            const uint8_t* p1 = p0 + bgraStride;
            uint8_t* y0 = dstY + static_cast<size_t>(y) * yStride;
            uint8_t* y1 = y0 + yStride;
            uint8_t* uv = dstUV + static_cast<size_t>(y >> 1) * uvStride;

            for (int x = 0; x < wEven; x += 2) {
                int b00 = p0[0], g00 = p0[1], r00 = p0[2];
                int b01 = p0[4], g01 = p0[5], r01 = p0[6];
                int b10 = p1[0], g10 = p1[1], r10 = p1[2];
                int b11 = p1[4], g11 = p1[5], r11 = p1[6];

                y0[x]     = clampU8(((66 * r00 + 129 * g00 + 25 * b00 + 128) >> 8) + 16, 16, 235);
                y0[x + 1] = clampU8(((66 * r01 + 129 * g01 + 25 * b01 + 128) >> 8) + 16, 16, 235);
                y1[x]     = clampU8(((66 * r10 + 129 * g10 + 25 * b10 + 128) >> 8) + 16, 16, 235);
                y1[x + 1] = clampU8(((66 * r11 + 129 * g11 + 25 * b11 + 128) >> 8) + 16, 16, 235);

                int b = (b00 + b01 + b10 + b11) >> 2;
                int g = (g00 + g01 + g10 + g11) >> 2;
                int r = (r00 + r01 + r10 + r11) >> 2;
                uv[x]     = clampU8(((-38 * r - 74 * g + 112 * b + 128) >> 8) + 128, 16, 240);
                uv[x + 1] = clampU8(((112 * r - 94 * g - 18 * b + 128) >> 8) + 128, 16, 240);

                p0 += 8;
                p1 += 8;
            }
        }
    }

    HANDLE file_ = nullptr;
    HANDLE mapping_ = nullptr;
    const uint8_t* view_ = nullptr;
    ULONGLONG lastOpenAttemptMs_ = 0;
    uint8_t* scratchBgra_ = nullptr;
    size_t scratchBgraSize_ = 0;
};

} // namespace droiddeck
