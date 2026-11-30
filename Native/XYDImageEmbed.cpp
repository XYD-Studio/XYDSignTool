#include "XYDImageEmbed.h"

#include <objbase.h>
#include <ole2.h>
#include <wincodec.h>
#include <wrl/client.h>

#include <algorithm>
#include <cmath>
#include <cstdint>
#include <cstring>
#include <cwchar>
#include <filesystem>
#include <limits>
#include <memory>
#include <new>
#include <vector>

namespace
{
    using Microsoft::WRL::ComPtr;

    HRESULT Win32Failure(DWORD error = GetLastError())
    {
        return HRESULT_FROM_WIN32(error ? error : ERROR_GEN_FAILURE);
    }

    template<class Operation>
    HRESULT NativeCall(Operation&& operation) noexcept
    {
        try
        {
            return operation();
        }
        catch (const std::bad_alloc&)
        {
            return E_OUTOFMEMORY;
        }
        catch (const std::filesystem::filesystem_error& error)
        {
            return Win32Failure(static_cast<DWORD>(error.code().value()));
        }
        catch (...)
        {
            return E_FAIL;
        }
    }

    class ClipboardLock
    {
    public:
        explicit ClipboardLock(HWND owner)
        {
            for (int attempt = 0; attempt < 5; ++attempt)
            {
                if (OpenClipboard(owner))
                {
                    status_ = S_OK;
                    return;
                }
                status_ = Win32Failure();
                if (attempt < 4)
                    Sleep(10);
            }
        }

        ~ClipboardLock()
        {
            if (SUCCEEDED(status_))
                CloseClipboard();
        }

        ClipboardLock(const ClipboardLock&) = delete;
        ClipboardLock& operator=(const ClipboardLock&) = delete;

        HRESULT Status() const { return status_; }

    private:
        HRESULT status_ = E_FAIL;
    };

    UINT DataFormat(UINT format)
    {
        switch (format)
        {
        case CF_DSPBITMAP: return CF_BITMAP;
        case CF_DSPENHMETAFILE: return CF_ENHMETAFILE;
        case CF_DSPMETAFILEPICT: return CF_METAFILEPICT;
        default: return format;
        }
    }

    struct ClipboardHandleDeleter
    {
        UINT format;

        void operator()(HANDLE data) const noexcept
        {
            switch (DataFormat(format))
            {
            case CF_BITMAP:
            case CF_PALETTE:
                DeleteObject(data);
                break;
            case CF_ENHMETAFILE:
                DeleteEnhMetaFile(static_cast<HENHMETAFILE>(data));
                break;
            case CF_METAFILEPICT:
                if (auto picture = static_cast<METAFILEPICT*>(GlobalLock(data)))
                {
                    DeleteMetaFile(picture->hMF);
                    GlobalUnlock(data);
                }
                GlobalFree(data);
                break;
            default:
                GlobalFree(data);
                break;
            }
        }
    };

    using ClipboardHandle = std::unique_ptr<void, ClipboardHandleDeleter>;

    bool CanCopyClipboardFormat(UINT format)
    {
        if (format == CF_OWNERDISPLAY ||
            (format >= CF_PRIVATEFIRST && format <= CF_PRIVATELAST) ||
            (format >= CF_GDIOBJFIRST && format <= CF_GDIOBJLAST))
            return false;

        wchar_t name[64]{};
        if (GetClipboardFormatNameW(format, name, ARRAYSIZE(name)) == 0)
            return true;

        // These OLE formats describe the live owner rather than a transferable payload.
        return std::wcscmp(name, L"DataObject") != 0 &&
            std::wcscmp(name, L"Ole Private Data") != 0;
    }

    struct ClipboardSession
    {
        HWND window;
        HWND expectedOwner = nullptr;
        DWORD sequence = 0;
        bool replaced = false;
        bool takenOver = false;
        std::vector<ClipboardHandle> saved;

        explicit ClipboardSession(HWND owner) : window(owner) {}

        bool IsCurrent()
        {
            if (GetClipboardSequenceNumber() != sequence || GetClipboardOwner() != expectedOwner)
                takenOver = true;
            return !takenOver;
        }

        HRESULT Save()
        {
            ClipboardLock clipboard(window);
            if (FAILED(clipboard.Status()))
                return clipboard.Status();

            for (UINT format = EnumClipboardFormats(0); format; format = EnumClipboardFormats(format))
            {
                if (!CanCopyClipboardFormat(format))
                    continue;

                HANDLE original = GetClipboardData(format);
                if (original == nullptr)
                    continue;

                ClipboardHandle copy(OleDuplicateData(original, static_cast<CLIPFORMAT>(DataFormat(format)),
                    GMEM_MOVEABLE), ClipboardHandleDeleter{ format });
                if (copy)
                    saved.push_back(std::move(copy));
            }

            expectedOwner = GetClipboardOwner();
            sequence = GetClipboardSequenceNumber();
            return S_OK;
        }

        HRESULT Publish(ClipboardHandle& data)
        {
            HRESULT status = S_OK;
            {
                ClipboardLock clipboard(window);
                if (FAILED(clipboard.Status()))
                    return clipboard.Status();
                if (!IsCurrent())
                    return HRESULT_FROM_WIN32(ERROR_RETRY);
                if (!EmptyClipboard())
                    return Win32Failure();

                replaced = true;
                if (SetClipboardData(data.get_deleter().format, data.get()) == nullptr)
                    status = Win32Failure();
                else
                    data.release();

                expectedOwner = window;
                sequence = GetClipboardSequenceNumber();
            }

            // Synthesized formats can be added when Windows closes the clipboard.
            if (GetClipboardOwner() != expectedOwner)
            {
                takenOver = true;
                return HRESULT_FROM_WIN32(ERROR_RETRY);
            }
            sequence = GetClipboardSequenceNumber();
            return status;
        }

        HRESULT Restore()
        {
            if (!replaced)
                return IsCurrent() ? S_OK : S_FALSE;

            ClipboardLock clipboard(window);
            if (FAILED(clipboard.Status()))
                return clipboard.Status();
            if (!IsCurrent())
                return S_FALSE;
            if (!EmptyClipboard())
                return Win32Failure();

            HRESULT status = S_OK;
            for (auto& data : saved)
            {
                if (SetClipboardData(data.get_deleter().format, data.get()) != nullptr)
                    data.release();
                else if (SUCCEEDED(status))
                    status = Win32Failure();
            }
            return status;
        }
    };

    class ComApartment
    {
    public:
        ComApartment() : status_(CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED)) {}
        ~ComApartment()
        {
            if (SUCCEEDED(status_))
                CoUninitialize();
        }

        ComApartment(const ComApartment&) = delete;
        ComApartment& operator=(const ComApartment&) = delete;

        HRESULT Status() const { return status_ == RPC_E_CHANGED_MODE ? S_OK : status_; }

    private:
        HRESULT status_;
    };

    class GlobalView
    {
    public:
        explicit GlobalView(HGLOBAL memory) : memory_(memory), bytes_(GlobalLock(memory)) {}
        ~GlobalView()
        {
            if (bytes_ != nullptr)
                GlobalUnlock(memory_);
        }

        GlobalView(const GlobalView&) = delete;
        GlobalView& operator=(const GlobalView&) = delete;

        void* Bytes() const { return bytes_; }

    private:
        HGLOBAL memory_;
        void* bytes_;
    };

    bool IsImageFile(const std::filesystem::path& path)
    {
        const auto extension = path.extension();
        for (const wchar_t* supported : { L".jpg", L".jpeg", L".png", L".bmp", L".tif", L".tiff" })
        {
            if (CompareStringOrdinal(extension.c_str(), -1, supported, -1, TRUE) == CSTR_EQUAL)
                return true;
        }
        return false;
    }

    BYTE OverWhite(BYTE channel, BYTE alpha)
    {
        return static_cast<BYTE>((channel * alpha + 255 * (255 - alpha) + 127) / 255);
    }

    constexpr int BitmapDpi = 96;

    struct DecodedImage
    {
        ClipboardHandle dib{ nullptr, ClipboardHandleDeleter{ CF_DIB } };
        UINT width = 0;
        UINT height = 0;
    };

    std::uint64_t DibStride(UINT width)
    {
        return (3ULL * width + 3) & ~3ULL;
    }

    HRESULT DecodeDib(const wchar_t* path, ClipboardHandle& dib, UINT& width, UINT& height)
    {
        ComApartment apartment;
        if (FAILED(apartment.Status()))
            return apartment.Status();

        ComPtr<IWICImagingFactory> factory;
        HRESULT status = CoCreateInstance(CLSID_WICImagingFactory, nullptr, CLSCTX_INPROC_SERVER,
            IID_PPV_ARGS(factory.GetAddressOf()));
        if (FAILED(status))
            return status;

        ComPtr<IWICBitmapDecoder> decoder;
        status = factory->CreateDecoderFromFilename(path, nullptr, GENERIC_READ, WICDecodeMetadataCacheOnDemand,
            decoder.GetAddressOf());
        if (FAILED(status))
            return status;

        ComPtr<IWICBitmapFrameDecode> frame;
        status = decoder->GetFrame(0, frame.GetAddressOf());
        if (FAILED(status))
            return status;

        status = frame->GetSize(&width, &height);
        if (FAILED(status))
            return status;
        if (width == 0 || height == 0 || width > INT_MAX || height > INT_MAX)
            return WINCODEC_ERR_BADIMAGE;

        const std::uint64_t sourceStride = 4ULL * width;
        const std::uint64_t sourceBytes = sourceStride * height;
        const std::uint64_t dibStride = DibStride(width);
        const std::uint64_t dibBytes = dibStride * height;
        if (sourceBytes > UINT_MAX || dibBytes > DWORD_MAX)
            return HRESULT_FROM_WIN32(ERROR_FILE_TOO_LARGE);

        ComPtr<IWICFormatConverter> converter;
        status = factory->CreateFormatConverter(converter.GetAddressOf());
        if (FAILED(status))
            return status;
        status = converter->Initialize(frame.Get(), GUID_WICPixelFormat32bppBGRA, WICBitmapDitherTypeNone,
            nullptr, 0, WICBitmapPaletteTypeCustom);
        if (FAILED(status))
            return status;

        std::vector<BYTE> pixels(static_cast<size_t>(sourceBytes));
        status = converter->CopyPixels(nullptr, static_cast<UINT>(sourceStride), static_cast<UINT>(sourceBytes),
            pixels.data());
        if (FAILED(status))
            return status;

        dib.reset(GlobalAlloc(GMEM_MOVEABLE | GMEM_ZEROINIT, sizeof(BITMAPINFOHEADER) + dibBytes));
        if (!dib)
            return E_OUTOFMEMORY;
        GlobalView view(dib.get());
        auto header = static_cast<BITMAPINFOHEADER*>(view.Bytes());
        if (header == nullptr)
            return Win32Failure();

        header->biSize = sizeof(BITMAPINFOHEADER);
        header->biWidth = static_cast<LONG>(width);
        header->biHeight = static_cast<LONG>(height);
        header->biPlanes = 1;
        header->biBitCount = 24;
        header->biCompression = BI_RGB;
        header->biSizeImage = static_cast<DWORD>(dibBytes);
        header->biXPelsPerMeter = header->biYPelsPerMeter = MulDiv(BitmapDpi, 10000, 254);

        auto destination = reinterpret_cast<BYTE*>(header + 1);
        for (UINT y = 0; y < height; ++y)
        {
            const BYTE* source = pixels.data() + sourceStride * y;
            BYTE* row = destination + dibStride * (height - y - 1);
            for (UINT x = 0; x < width; ++x)
            {
                row[0] = OverWhite(source[0], source[3]);
                row[1] = OverWhite(source[1], source[3]);
                row[2] = OverWhite(source[2], source[3]);
                source += 4;
                row += 3;
            }
        }
        return S_OK;
    }

    HRESULT CopyDibRegion(const DecodedImage& image, int x, int y, int width, int height, ClipboardHandle& result)
    {
        if (x < 0 || y < 0 || width <= 0 || height <= 0 ||
            x > static_cast<int>(image.width) - width || y > static_cast<int>(image.height) - height)
            return E_INVALIDARG;

        const auto sourceStride = DibStride(image.width);
        const auto destStride = DibStride(static_cast<UINT>(width));
        const auto destBytes = destStride * height;
        result.reset(GlobalAlloc(GMEM_MOVEABLE | GMEM_ZEROINIT, sizeof(BITMAPINFOHEADER) + destBytes));
        if (!result)
            return E_OUTOFMEMORY;

        GlobalView sourceView(image.dib.get());
        const auto sourceHeader = static_cast<const BITMAPINFOHEADER*>(sourceView.Bytes());
        if (sourceHeader == nullptr)
            return Win32Failure();
        GlobalView destView(result.get());
        auto destHeader = static_cast<BITMAPINFOHEADER*>(destView.Bytes());
        if (destHeader == nullptr)
            return Win32Failure();

        *destHeader = *sourceHeader;
        destHeader->biWidth = width;
        destHeader->biHeight = height;
        destHeader->biSizeImage = static_cast<DWORD>(destBytes);
        const auto sourcePixels = reinterpret_cast<const BYTE*>(sourceHeader + 1);
        auto destPixels = reinterpret_cast<BYTE*>(destHeader + 1);
        const auto fromBottom = image.height - static_cast<UINT>(y + height);
        const auto xBytes = 3ULL * x;
        const auto rowBytes = 3ULL * width;
        for (int row = 0; row < height; ++row)
        {
            const auto sourceRow = sourcePixels + sourceStride * (fromBottom + row) + xBytes;
            std::memcpy(destPixels + destStride * row, sourceRow, rowBytes);
        }
        return S_OK;
    }

    HRESULT MakeMetafile(HGLOBAL dib, int width, int height, ClipboardHandle& metafile)
    {
        GlobalView view(dib);
        auto header = static_cast<BITMAPINFOHEADER*>(view.Bytes());
        if (header == nullptr)
            return Win32Failure();

        HDC reference = GetDC(nullptr);
        if (reference == nullptr)
            return Win32Failure();

        // EMF frames use hundredths of a millimeter and the physical display resolution.
        const RECT frame{ 0, 0,
            MulDiv(width, 100 * GetDeviceCaps(reference, HORZSIZE), GetDeviceCaps(reference, DESKTOPHORZRES)),
            MulDiv(height, 100 * GetDeviceCaps(reference, VERTSIZE), GetDeviceCaps(reference, DESKTOPVERTRES)) };
        HDC dc = nullptr;
        if (frame.right > 0 && frame.bottom > 0)
            dc = CreateEnhMetaFileW(reference, nullptr, &frame, nullptr);
        const DWORD createError = GetLastError();
        ReleaseDC(nullptr, reference);
        if (frame.right <= 0 || frame.bottom <= 0)
            return HRESULT_FROM_WIN32(ERROR_ARITHMETIC_OVERFLOW);
        if (dc == nullptr)
            return Win32Failure(createError);

        const int copied = StretchDIBits(dc, 0, 0, width, height, 0, 0, width, height, header + 1,
            reinterpret_cast<const BITMAPINFO*>(header), DIB_RGB_COLORS, SRCCOPY);
        const HRESULT stretchStatus = copied == GDI_ERROR || copied == 0 ? Win32Failure() : S_OK;
        metafile.reset(CloseEnhMetaFile(dc));
        if (FAILED(stretchStatus))
            return stretchStatus;
        return metafile ? S_OK : Win32Failure();
    }

    HRESULT PublishDib(ClipboardSession& state, ClipboardHandle& dib, int width, int height, int format)
    {
        if (format == 0)
            return state.Publish(dib);

        ClipboardHandle metafile(nullptr, ClipboardHandleDeleter{ CF_ENHMETAFILE });
        const HRESULT status = MakeMetafile(dib.get(), width, height, metafile);
        return SUCCEEDED(status) ? state.Publish(metafile) : status;
    }
}

HRESULT WINAPI XydEnumerateImages(const wchar_t* folder, ImageFound onImage)
{
    if (folder == nullptr || *folder == L'\0' || onImage == nullptr)
        return E_INVALIDARG;

    return NativeCall([&]() -> HRESULT
    {
        std::vector<std::filesystem::path> files;
        for (const auto& entry : std::filesystem::directory_iterator(folder))
        {
            std::error_code status;
            if (IsImageFile(entry.path()) && entry.is_regular_file(status))
                files.push_back(entry.path());
        }

        std::sort(files.begin(), files.end(), [](const auto& left, const auto& right)
        {
            const auto leftName = left.filename();
            const auto rightName = right.filename();
            const int order = CompareStringOrdinal(leftName.c_str(), -1, rightName.c_str(), -1, TRUE);
            if (order != CSTR_EQUAL)
                return order == CSTR_LESS_THAN;
            return CompareStringOrdinal(leftName.c_str(), -1, rightName.c_str(), -1, FALSE) == CSTR_LESS_THAN;
        });

        for (const auto& path : files)
            onImage(path.c_str());
        return S_OK;
    });
}

HRESULT WINAPI XydBeginImageClipboard(HWND owner, void** session)
{
    if (session == nullptr)
        return E_POINTER;
    *session = nullptr;
    if (owner == nullptr || !IsWindow(owner))
        return E_INVALIDARG;

    return NativeCall([&]() -> HRESULT
    {
        auto state = std::make_unique<ClipboardSession>(owner);
        const HRESULT status = state->Save();
        if (SUCCEEDED(status))
            *session = state.release();
        return status;
    });
}

HRESULT WINAPI XydPublishImage(void* session, const wchar_t* path, int format, int* pixelWidth, int* pixelHeight)
{
    if (session == nullptr || path == nullptr || *path == L'\0' ||
        pixelWidth == nullptr || pixelHeight == nullptr || (format != 0 && format != 1))
        return E_INVALIDARG;

    *pixelWidth = 0;
    *pixelHeight = 0;
    return NativeCall([&]() -> HRESULT
    {
        auto& state = *static_cast<ClipboardSession*>(session);
        if (!state.IsCurrent())
            return HRESULT_FROM_WIN32(ERROR_RETRY);

        ClipboardHandle dib(nullptr, ClipboardHandleDeleter{ CF_DIB });
        UINT width = 0;
        UINT height = 0;
        HRESULT status = DecodeDib(path, dib, width, height);
        if (FAILED(status))
            return status;

        status = PublishDib(state, dib, static_cast<int>(width), static_cast<int>(height), format);
        if (SUCCEEDED(status))
        {
            *pixelWidth = static_cast<int>(width);
            *pixelHeight = static_cast<int>(height);
        }
        return status;
    });
}

HRESULT WINAPI XydOpenImage(const wchar_t* path, void** image, int* width, int* height)
{
    if (image == nullptr || width == nullptr || height == nullptr)
        return E_POINTER;
    *image = nullptr;
    *width = 0;
    *height = 0;
    if (path == nullptr || *path == L'\0')
        return E_INVALIDARG;

    return NativeCall([&]() -> HRESULT
    {
        auto decoded = std::make_unique<DecodedImage>();
        const HRESULT status = DecodeDib(path, decoded->dib, decoded->width, decoded->height);
        if (SUCCEEDED(status))
        {
            *width = static_cast<int>(decoded->width);
            *height = static_cast<int>(decoded->height);
            *image = decoded.release();
        }
        return status;
    });
}

HRESULT WINAPI XydPublishImageRegion(void* clipboard, void* image, int x, int y, int width, int height, int format)
{
    if (clipboard == nullptr || image == nullptr || (format != 0 && format != 1))
        return E_INVALIDARG;

    return NativeCall([&]() -> HRESULT
    {
        auto& state = *static_cast<ClipboardSession*>(clipboard);
        if (!state.IsCurrent())
            return HRESULT_FROM_WIN32(ERROR_RETRY);

        ClipboardHandle dib(nullptr, ClipboardHandleDeleter{ CF_DIB });
        const HRESULT status = CopyDibRegion(*static_cast<const DecodedImage*>(image), x, y, width, height, dib);
        return SUCCEEDED(status) ? PublishDib(state, dib, width, height, format) : status;
    });
}

void WINAPI XydCloseImage(void* image)
{
    delete static_cast<DecodedImage*>(image);
}

int WINAPI XydImageClipboardIsCurrent(void* session)
{
    return session != nullptr && static_cast<ClipboardSession*>(session)->IsCurrent() ? 1 : 0;
}

HRESULT WINAPI XydEndImageClipboard(void* session)
{
    if (session == nullptr)
        return E_INVALIDARG;

    std::unique_ptr<ClipboardSession> state(static_cast<ClipboardSession*>(session));
    return state->Restore();
}

HRESULT WINAPI XydLayoutImages(const ImageSize* pixels, int count, int sizeByWidth, double size,
    double gapX, double gapY, int byRows, int rowOrColumnCount, ImagePlacement* result)
{
    if (count < 0 || rowOrColumnCount <= 0 || !std::isfinite(size) || size <= 0 ||
        !std::isfinite(gapX) || gapX < 0 || !std::isfinite(gapY) || gapY < 0)
        return E_INVALIDARG;
    if (count == 0)
        return S_OK;
    if (pixels == nullptr || result == nullptr)
        return E_POINTER;

    const int rows = std::min(rowOrColumnCount, count);
    double y = 0;
    int offset = 0;
    for (int row = 0; offset < count; ++row)
    {
        const int remaining = count - offset;
        const int rowCount = byRows ? count / rows + (row < count % rows ? 1 : 0) :
            std::min(rowOrColumnCount, remaining);
        double x = 0;
        double rowHeight = 0;
        for (int column = 0; column < rowCount; ++column)
        {
            const int index = offset + column;
            const auto& image = pixels[index];
            if (image.width <= 0 || image.height <= 0)
                return E_INVALIDARG;

            const double aspect = static_cast<double>(image.width) / image.height;
            const double width = sizeByWidth ? size : size * aspect;
            const double height = sizeByWidth ? size / aspect : size;
            const double endX = x + width;
            const double endY = y + height;
            if (!std::isfinite(endX) || !std::isfinite(endY) || width <= 0 || height <= 0)
                return HRESULT_FROM_WIN32(ERROR_ARITHMETIC_OVERFLOW);

            result[index] = { x, y, width, height };
            x = endX + gapX;
            rowHeight = std::max(rowHeight, height);
        }
        offset += rowCount;
        y += rowHeight + gapY;
    }
    return S_OK;
}
