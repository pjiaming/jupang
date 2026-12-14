#pragma once
#include "Common.h"
namespace Jupang {
enum class Shortcut { None, Standard, Terminal };
Shortcut CopyShortcut(const std::wstring& windowClass, const std::vector<std::wstring>& classes, bool textControl);
int CopyDelay(Shortcut shortcut, const std::vector<std::wstring>& classes, bool nativeText);
enum class CopyResult { Success, Busy, Failed };
CopyResult TryWriteClipboard(HWND owner, const std::wstring& text, DWORD expectedSequence);
std::wstring ReadCompatibility(HWND owner, HWND source, Shortcut shortcut, const std::function<bool()>& current, bool& attempted);
bool EmptyEditorMetadata(const std::wstring& json);
}
