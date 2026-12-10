#include "Common.h"
#include <shlobj.h>
#include <shlwapi.h>
#include <xmllite.h>

namespace Jupang {
static const wchar_t* ThemeName(int value) { return value == 1 ? L"Light" : value == 2 ? L"Dark" : L"System"; }
static HRESULT WriteOrder(IXmlWriter* writer, const Preferences& prefs) {
    HRESULT result = writer->WriteStartElement(nullptr, L"ToolbarOrder", nullptr);
    const wchar_t* names[]{ L"Translate", L"Explain", L"Copy" };
    for (auto action : prefs.order) {
        if (SUCCEEDED(result)) result = writer->WriteElementString(nullptr, L"Action", nullptr, names[int(action)]);
    }
    return FAILED(result) ? result : writer->WriteEndElement();
}
static HRESULT CopyNode(IXmlReader* reader, IXmlWriter* writer, XmlNodeType type) {
    const wchar_t *name{}, *prefix{}, *space{}, *value{};
    reader->GetLocalName(&name, nullptr); reader->GetPrefix(&prefix, nullptr);
    reader->GetNamespaceUri(&space, nullptr); reader->GetValue(&value, nullptr);
    switch (type) {
        case XmlNodeType_Element: {
            bool empty = reader->IsEmptyElement();
            HRESULT result = writer->WriteStartElement(prefix, name, space);
            for (HRESULT attribute = reader->MoveToFirstAttribute(); SUCCEEDED(result) && attribute == S_OK; attribute = reader->MoveToNextAttribute()) {
                reader->GetLocalName(&name, nullptr); reader->GetPrefix(&prefix, nullptr);
                reader->GetNamespaceUri(&space, nullptr); reader->GetValue(&value, nullptr);
                result = writer->WriteAttributeString(prefix, name, space, value);
            }
            reader->MoveToElement();
            return SUCCEEDED(result) && empty ? writer->WriteEndElement() : result;
        }
        case XmlNodeType_EndElement: return writer->WriteFullEndElement();
        case XmlNodeType_Text: return writer->WriteString(value);
        case XmlNodeType_Whitespace: return writer->WriteWhitespace(value);
        case XmlNodeType_CDATA: return writer->WriteCData(value);
        case XmlNodeType_Comment: return writer->WriteComment(value);
        case XmlNodeType_ProcessingInstruction: return writer->WriteProcessingInstruction(name, value);
        default: return E_INVALIDARG;
    }
}
bool SavePreferences(const Preferences& prefs, bool themeOnly, const std::wstring& path) {
    if (path.empty()) return false;
    auto directory = path.substr(0, path.find_last_of(L'\\'));
    int created = SHCreateDirectoryExW(nullptr, directory.c_str(), nullptr);
    if (created != ERROR_SUCCESS && created != ERROR_ALREADY_EXISTS && created != ERROR_FILE_EXISTS) return false;
    GUID id{}; if (FAILED(CoCreateGuid(&id))) return false;
    wchar_t suffix[40]{}; StringFromGUID2(id, suffix, 40);
    auto temporary = path + L"." + suffix + L".tmp";
    ComPtr<IStream> source, output;
    ComPtr<IXmlReader> reader;
    ComPtr<IXmlWriter> writer;
    HRESULT result = SHCreateStreamOnFileEx(path.c_str(), STGM_READ | STGM_SHARE_DENY_WRITE, FILE_ATTRIBUTE_NORMAL, FALSE, nullptr, &source);
    bool exists = SUCCEEDED(result);
    if (!exists && result != HRESULT_FROM_WIN32(ERROR_FILE_NOT_FOUND)) return false;
    if (exists) {
        STATSTG size{};
        if (FAILED(source->Stat(&size, STATFLAG_NONAME)) || size.cbSize.QuadPart > 1048576) return false;
        if (FAILED(CreateXmlReader(IID_PPV_ARGS(&reader), nullptr)) || FAILED(reader->SetInput(source.Get()))) return false;
        reader->SetProperty(XmlReaderProperty_DtdProcessing, DtdProcessing_Prohibit);
    }
    result = SHCreateStreamOnFileEx(temporary.c_str(), STGM_WRITE | STGM_CREATE | STGM_SHARE_EXCLUSIVE, FILE_ATTRIBUTE_NORMAL, TRUE, nullptr, &output);
    if (SUCCEEDED(result)) result = CreateXmlWriter(IID_PPV_ARGS(&writer), nullptr);
    if (SUCCEEDED(result)) result = writer->SetOutput(output.Get());
    if (SUCCEEDED(result)) result = writer->WriteStartDocument(XmlStandalone_Omit);
    bool root = false;
    XmlNodeType type{};
    while (exists && SUCCEEDED(result) && (result = reader->Read(&type)) == S_OK) {
        UINT depth = 0; reader->GetDepth(&depth);
        const wchar_t* name{}; reader->GetLocalName(&name, nullptr);
        if (type == XmlNodeType_XmlDeclaration) continue;
        if (type == XmlNodeType_Element && depth == 0) {
            if (root || wcscmp(name, L"JupangConnections")) { result = E_INVALIDARG; break; }
            root = true;
            result = writer->WriteStartElement(nullptr, L"JupangConnections", nullptr);
            bool hasTheme = false;
            for (HRESULT attribute = reader->MoveToFirstAttribute(); SUCCEEDED(result) && attribute == S_OK; attribute = reader->MoveToNextAttribute()) {
                const wchar_t *prefix{}, *space{}, *value{};
                reader->GetPrefix(&prefix, nullptr); reader->GetLocalName(&name, nullptr);
                reader->GetNamespaceUri(&space, nullptr); reader->GetValue(&value, nullptr);
                if (!wcscmp(name, L"Version") && wcscmp(value, L"1") && wcscmp(value, L"2")) { result = E_INVALIDARG; break; }
                if (!wcscmp(name, L"ThemePreference")) { hasTheme = true; if (themeOnly) value = ThemeName(prefs.theme); }
                result = writer->WriteAttributeString(prefix, name, space, value);
            }
            reader->MoveToElement();
            if (SUCCEEDED(result) && themeOnly && !hasTheme) result = writer->WriteAttributeString(nullptr, L"ThemePreference", nullptr, ThemeName(prefs.theme));
            if (SUCCEEDED(result) && !themeOnly) result = WriteOrder(writer.Get(), prefs);
            if (reader->IsEmptyElement() && SUCCEEDED(result)) {
                if (SUCCEEDED(result)) result = writer->WriteEndElement();
            }
        } else if (!themeOnly && type == XmlNodeType_Element && depth == 1 && !wcscmp(name, L"ToolbarOrder")) {
            if (!reader->IsEmptyElement()) {
                while (SUCCEEDED(result) && (result = reader->Read(&type)) == S_OK) {
                    reader->GetDepth(&depth);
                    // XMLLite reports an end element one level deeper than its start.
                    if (type == XmlNodeType_EndElement && depth == 2) break;
                }
            }
        } else {
            if (SUCCEEDED(result)) result = CopyNode(reader.Get(), writer.Get(), type);
        }
    }
    if (!exists && SUCCEEDED(result)) {
        result = writer->WriteStartElement(nullptr, L"JupangConnections", nullptr);
        if (SUCCEEDED(result)) result = writer->WriteAttributeString(nullptr, L"Version", nullptr, L"2");
        if (SUCCEEDED(result)) result = writer->WriteAttributeString(nullptr, L"ThemePreference", nullptr, ThemeName(prefs.theme));
        if (SUCCEEDED(result)) result = WriteOrder(writer.Get(), prefs);
        if (SUCCEEDED(result)) result = writer->WriteEndElement();
        root = true;
    }
    if (SUCCEEDED(result) && root) result = writer->WriteEndDocument(); else result = E_INVALIDARG;
    if (SUCCEEDED(result)) result = writer->Flush();
    if (SUCCEEDED(result)) result = output->Commit(STGC_DEFAULT);
    writer.Reset(); output.Reset(); reader.Reset(); source.Reset();
    bool saved = false;
    if (SUCCEEDED(result)) {
        if (exists) {
            for (int attempt = 0; ; ++attempt) {
                saved = ReplaceFileW(path.c_str(), temporary.c_str(), nullptr, 0, nullptr, nullptr) != FALSE;
                if (saved || GetLastError() != ERROR_UNABLE_TO_REMOVE_REPLACED || attempt == 3) break;
                Sleep(20 * (attempt + 1));
            }
        } else saved = MoveFileExW(temporary.c_str(), path.c_str(), MOVEFILE_WRITE_THROUGH) != FALSE;
    }
    if (!saved) DeleteFileW(temporary.c_str());
    return saved;
}
}
