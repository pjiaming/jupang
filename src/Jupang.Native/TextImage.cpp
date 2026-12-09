#include "TextImage.h"
#include <dwrite_1.h>

namespace Jupang {
bool TextImage::render(const wchar_t* const* labels, int length, double size, double logicalWidth, double logicalHeight, double dpi, bool centered, double topInset) {
    int w = int(std::ceil(logicalWidth * dpi)), h = int(std::ceil(logicalHeight * dpi));
    if (width == w && height == h && count == length && scale == dpi) return true;
    ComPtr<IDWriteFactory> factory;
    ComPtr<IDWriteGdiInterop> interop;
    ComPtr<IDWriteFont> font;
    ComPtr<IDWriteFontFace> face;
    ComPtr<IDWriteBitmapRenderTarget> target;
    ComPtr<IDWriteBitmapRenderTarget1> grayscale;
    ComPtr<IDWriteRenderingParams> parameters;
    LOGFONTW logical{}; logical.lfWeight = FW_NORMAL; logical.lfCharSet = DEFAULT_CHARSET;
    wcscpy_s(logical.lfFaceName, L"Microsoft YaHei UI");
    if (FAILED(DWriteCreateFactory(DWRITE_FACTORY_TYPE_ISOLATED, __uuidof(IDWriteFactory), reinterpret_cast<IUnknown**>(factory.GetAddressOf()))) ||
        FAILED(factory->GetGdiInterop(&interop)) || FAILED(interop->CreateFontFromLOGFONT(&logical, &font)) ||
        FAILED(font->CreateFontFace(&face)) || FAILED(interop->CreateBitmapRenderTarget(nullptr, w * length, h, &target)) ||
        FAILED(target.As(&grayscale)) || FAILED(grayscale->SetTextAntialiasMode(DWRITE_TEXT_ANTIALIAS_MODE_GRAYSCALE)) ||
        FAILED(factory->CreateRenderingParams(&parameters))) return false;
    target->SetPixelsPerDip(1);
    PatBlt(target->GetMemoryDC(), 0, 0, w * length, h, BLACKNESS);
    DWRITE_FONT_METRICS metrics{}; face->GetMetrics(&metrics);
    float em = float(size * dpi), unit = em / metrics.designUnitsPerEm;
    float baseline = (h - (metrics.ascent + metrics.descent) * unit) / 2 + metrics.ascent * unit;
    for (int i = 0; i < length; ++i) {
        size_t characters = wcslen(labels[i]);
        std::vector<UINT32> codepoints(labels[i], labels[i] + characters);
        std::vector<UINT16> indices(characters); std::vector<DWRITE_GLYPH_METRICS> glyphs(characters); std::vector<FLOAT> advances(characters);
        if (FAILED(face->GetGlyphIndices(codepoints.data(), UINT32(characters), indices.data())) ||
            FAILED(face->GetDesignGlyphMetrics(indices.data(), UINT32(characters), glyphs.data()))) return false;
        float textWidth = 0;
        for (size_t j = 0; j < characters; ++j) { advances[j] = glyphs[j].advanceWidth * unit; textWidth += advances[j]; }
        DWRITE_GLYPH_RUN run{}; run.fontFace = face.Get(); run.fontEmSize = em; run.glyphCount = UINT32(characters);
        run.glyphIndices = indices.data(); run.glyphAdvances = advances.data();
        if (FAILED(target->DrawGlyphRun(float(i * w) + (centered ? (w - textWidth) / 2 : 0), baseline,
            DWRITE_MEASURING_MODE_NATURAL, &run, parameters.Get(), RGB(255, 255, 255)))) return false;
    }
    DIBSECTION bitmap{};
    if (!GetObjectW(GetCurrentObject(target->GetMemoryDC(), OBJ_BITMAP), sizeof(bitmap), &bitmap) || !bitmap.dsBm.bmBits) return false;
    auto sourcePixels = static_cast<const uint32_t*>(bitmap.dsBm.bmBits);
    pixels.resize(size_t(w) * length * h);
    // Match visible glyph centers at every DPI, including the toolbar's rounded top inset.
    double center = (topInset + logicalHeight / 2) * dpi - std::round(topInset * dpi);
    for (int label = 0; label < length; ++label) {
        int top = h, bottom = -1;
        for (int y = 0; y < h; ++y) for (int x = 0; x < w; ++x) {
            if ((sourcePixels[size_t(y) * w * length + label * w + x] & 255) < 32) continue;
            top = std::min(top, y); bottom = std::max(bottom, y);
        }
        if (bottom < top) return false;
        int shift = int(std::round(center - (bottom - top + 1) / 2.)) - top;
        for (int y = 0; y < h; ++y) for (int x = 0; x < w; ++x) {
            int row = y - shift;
            pixels[size_t(y) * w * length + label * w + x] = row >= 0 && row < h ?
                (sourcePixels[size_t(row) * w * length + label * w + x] & 255) * 0x01010101u : 0;
        }
    }
    width = w; height = h; count = length; scale = dpi;
    return true;
}
void TextImage::draw(Gdiplus::Graphics& graphics, int index, int x, int y, Gdiplus::Color ink) const {
    using namespace Gdiplus;
    Bitmap image(width * count, height, width * count * 4, PixelFormat32bppPARGB, reinterpret_cast<BYTE*>(const_cast<uint32_t*>(pixels.data())));
    ColorMatrix color{}; color.m[0][0] = ink.GetR() / 255.f; color.m[1][1] = ink.GetG() / 255.f;
    color.m[2][2] = ink.GetB() / 255.f; color.m[3][3] = color.m[4][4] = 1;
    ImageAttributes attributes; attributes.SetColorMatrix(&color);
    auto state = graphics.Save(); graphics.ResetTransform();
    graphics.SetPixelOffsetMode(PixelOffsetModeHalf); graphics.SetInterpolationMode(InterpolationModeNearestNeighbor);
    graphics.DrawImage(&image, Gdiplus::Rect(x, y, width, height), index * width, 0, width, height, UnitPixel, &attributes);
    graphics.Restore(state);
}
}
