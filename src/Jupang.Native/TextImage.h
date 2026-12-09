#pragma once
#include "Common.h"
#include <gdiplus.h>

namespace Jupang {
class TextImage {
public:
    bool render(const wchar_t* const* labels, int count, double size, double width, double height, double dpi, bool centered = true, double topInset = 0);
    void draw(Gdiplus::Graphics& graphics, int index, int x, int y, Gdiplus::Color color) const;
private:
    std::vector<uint32_t> pixels;
    int width = 0, height = 0, count = 0;
    double scale = 0;
};
}
