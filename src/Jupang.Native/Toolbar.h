#pragma once
#include "Common.h"
#include "TextImage.h"
namespace Jupang {
class Toolbar {
public:
    Toolbar(HINSTANCE instance, std::function<void(Action)> action, std::function<void(const std::vector<Action>&)> order);
    ~Toolbar();
    void show(const Selection& selection, const Preferences& preferences);
    void hide();
    void configure(const Preferences& preferences);
    void copyError();
    HWND window() const { return hwnd; }
    const Selection& selection() const { return selected; }
    bool visible() const { return IsWindowVisible(hwnd) != FALSE; }
private:
    HWND hwnd{}, buttons[3]{};
    WNDPROC buttonProc{};
    Preferences prefs;
    Selection selected;
    double scale = 1;
    TextImage text;
    int hover = -1, held = -1, pressedX = 0, buttonX = 0;
    bool sorting = false, cancelled = false, failed = false, glass = false;
    POINT press{};
    std::function<void(Action)> invoke;
    std::function<void(const std::vector<Action>&)> saveOrder;
    void paint();
    bool renderLabels();
    void layout();
    void finish(bool commit);
    static LRESULT CALLBACK WindowProc(HWND window, UINT message, WPARAM wparam, LPARAM lparam);
    static LRESULT CALLBACK ButtonProc(HWND window, UINT message, WPARAM wparam, LPARAM lparam);
};
}
