#pragma once

#include <Windows.h>

struct ImageSize
{
    int width;
    int height;
};

struct ImagePlacement
{
    double x;
    double y;
    double width;
    double height;
};

using ImageFound = void(WINAPI*)(const wchar_t* path);

extern "C"
{
    __declspec(dllexport) HRESULT WINAPI XydEnumerateImages(const wchar_t* folder, ImageFound onImage);

    __declspec(dllexport) HRESULT WINAPI XydBeginImageClipboard(HWND owner, void** session);

    // Format 0 is a device-independent bitmap. Format 1 is an enhanced metafile.
    __declspec(dllexport) HRESULT WINAPI XydPublishImage(
        void* session, const wchar_t* path, int format, int* pixelWidth, int* pixelHeight);

    __declspec(dllexport) HRESULT WINAPI XydOpenImage(const wchar_t* path, void** image, int* width, int* height);

    // Region coordinates are in pixels from the top-left of the decoded image.
    __declspec(dllexport) HRESULT WINAPI XydPublishImageRegion(
        void* clipboard, void* image, int x, int y, int width, int height, int format);

    __declspec(dllexport) void WINAPI XydCloseImage(void* image);

    __declspec(dllexport) int WINAPI XydImageClipboardIsCurrent(void* session);

    __declspec(dllexport) HRESULT WINAPI XydEndImageClipboard(void* session);

    // Positions are top-left offsets. Positive x goes right and positive y goes down.
    __declspec(dllexport) HRESULT WINAPI XydLayoutImages(
        const ImageSize* pixels, int count, int sizeByWidth, double size, double gapX, double gapY,
        int byRows, int rowOrColumnCount, ImagePlacement* result);
}
