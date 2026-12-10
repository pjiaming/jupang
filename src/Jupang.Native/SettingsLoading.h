#pragma once
#include "TextImage.h"

namespace Jupang {
class SettingsLoading {
public:
    SettingsLoading(HINSTANCE instance, std::function<void()> cancel);
    ~SettingsLoading();
    void show(bool management, const Preferences& preferences);
    void hide();
    bool visible() const { return IsWindowVisible(hwnd) != FALSE; }
    HWND window() const { return hwnd; }
    void configure(const Preferences& preferences);
private:
    HWND hwnd{}, close{};
    Preferences prefs;
    TextImage heading, status;
    double scale = 1;
    bool management = false;
    std::function<void()> cancel;
    void paint();
    void drawClose(const DRAWITEMSTRUCT& item);
    static LRESULT CALLBACK WindowProc(HWND, UINT, WPARAM, LPARAM);
};
}
