#pragma once
#include "Common.h"
#include <gdiplus.h>

namespace Jupang {
inline bool LoadingAnimationEnabled() {
    BOOL enabled = TRUE;
    SystemParametersInfoW(SPI_GETCLIENTAREAANIMATION, 0, &enabled, 0);
    return enabled != FALSE;
}
inline RECT LoadingBounds(double x, double y, double scale) {
    return { LONG(std::floor(x * scale)), LONG(std::floor(y * scale)), LONG(std::ceil((x + 18) * scale)), LONG(std::ceil((y + 16) * scale)) };
}
inline void DrawLoadingIndicator(Gdiplus::Graphics& graphics, Gdiplus::Color ink, float x, float y) {
    bool animate = LoadingAnimationEnabled();
    double phase = double(GetTickCount64() % 1200) / 1200;
    for (int i = 0; i < 3; ++i) {
        double opacity = animate ? 0.35 + 0.65 * (0.5 + 0.5 * std::sin(phase * 6.283185307179586 - i * 1.570796326794897)) : 0.7;
        Gdiplus::SolidBrush brush(Gdiplus::Color(BYTE(std::round(ink.GetA() * opacity)), ink.GetR(), ink.GetG(), ink.GetB()));
        graphics.FillEllipse(&brush, x + 1.4f + i * 6, y + 6.4f, 3.2f, 3.2f);
    }
}
}
