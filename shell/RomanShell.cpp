// Roman Wallpaper - Windows 11 desktop context menu: "Roman Wallpaper >" with
//   Next pictures / About this picture / Open control panel.
// Registered through the app's sparse package (AppxManifest.xml); runs in a COM surrogate (dllhost).
// Each item starts RomanWallpaper.exe (same folder as this DLL) with a command-line switch.
#include <windows.h>
#include <shobjidl_core.h>
#include <shlobj.h>
#include <knownfolders.h>
#include <shlwapi.h>
#include <strsafe.h>
#include <new>
#pragma comment(lib, "shlwapi.lib")

// {4B1F6C2A-8E3D-4A57-9B0C-2D7E5F9A1C84}
static const CLSID CLSID_RomanMenu = { 0x4b1f6c2a, 0x8e3d, 0x4a57, { 0x9b, 0x0c, 0x2d, 0x7e, 0x5f, 0x9a, 0x1c, 0x84 } };

static HMODULE g_module = nullptr;
static LONG g_objects = 0;

static void AppExePath(wchar_t* buf, size_t n)
{
    GetModuleFileNameW(g_module, buf, (DWORD)n);
    PathRemoveFileSpecW(buf);
    StringCchCatW(buf, n, L"\\RomanWallpaper.exe");
}

static HRESULT RunApp(const wchar_t* args)
{
    wchar_t exe[MAX_PATH], cmd[MAX_PATH + 32];
    AppExePath(exe, ARRAYSIZE(exe));
    StringCchPrintfW(cmd, ARRAYSIZE(cmd), L"\"%s\" %s", exe, args);
    STARTUPINFOW si = { sizeof(si) };
    PROCESS_INFORMATION pi = {};
    if (!CreateProcessW(exe, cmd, nullptr, nullptr, FALSE, 0, nullptr, nullptr, &si, &pi))
        return HRESULT_FROM_WIN32(GetLastError());
    AllowSetForegroundWindow(pi.dwProcessId);   // let the window it opens come to the front
    CloseHandle(pi.hThread);
    CloseHandle(pi.hProcess);
    return S_OK;
}

// Folder-background menus are registered for every folder; show ours only on the desktop.
static bool IsDesktop(IShellItemArray* items)
{
    IShellItem* item = nullptr;
    if (!items || FAILED(items->GetItemAt(0, &item))) return true;
    bool desktop = false;
    PWSTR path = nullptr;
    if (SUCCEEDED(item->GetDisplayName(SIGDN_FILESYSPATH, &path)))
    {
        const KNOWNFOLDERID* ids[] = { &FOLDERID_Desktop, &FOLDERID_PublicDesktop };
        for (auto id : ids)
        {
            PWSTR desk = nullptr;
            if (SUCCEEDED(SHGetKnownFolderPath(*id, 0, nullptr, &desk)))
            {
                if (lstrcmpiW(path, desk) == 0) desktop = true;
                CoTaskMemFree(desk);
            }
        }
        CoTaskMemFree(path);
    }
    item->Release();
    return desktop;
}

struct Item { const wchar_t* args; };
static const Item g_items[] = { { L"/next" }, { L"/about" }, { L"" } };

// Menu text per language, in the app's order (src\Strings.cs): en nl fr de es it pt pl ja zh.
static const wchar_t* const g_codes[] = { L"en", L"nl", L"fr", L"de", L"es", L"it", L"pt", L"pl", L"ja", L"zh" };
static const wchar_t* const g_titles[][3] = {
    { L"Next pictures", L"About this picture", L"Open control panel" },
    { L"Volgende afbeeldingen", L"Over deze afbeelding", L"Instellingen openen" },
    { L"Images suivantes", L"À propos de cette image", L"Ouvrir les réglages" },
    { L"Nächste Bilder", L"Über dieses Bild", L"Einstellungen öffnen" },
    { L"Siguientes imágenes", L"Acerca de esta imagen", L"Abrir ajustes" },
    { L"Immagini successive", L"Informazioni su questa immagine", L"Apri impostazioni" },
    { L"Imagens seguintes", L"Sobre esta imagem", L"Abrir definições" },
    { L"Następne obrazy", L"O tym obrazie", L"Otwórz ustawienia" },
    { L"次の画像", L"この画像について", L"設定を開く" },
    { L"下一组图片", L"关于此图片", L"打开设置" },
};

// The app's language choice (HKCU\Software\RomanWallpaper\Language), else the Windows display language.
static int LanguageIndex()
{
    wchar_t code[16] = L""; DWORD size = sizeof(code);
    if (RegGetValueW(HKEY_CURRENT_USER, L"Software\\RomanWallpaper", L"Language", RRF_RT_REG_SZ, nullptr, code, &size) == ERROR_SUCCESS && code[0])
        for (int i = 0; i < ARRAYSIZE(g_codes); i++) if (lstrcmpiW(code, g_codes[i]) == 0) return i;
    LANGID id = GetUserDefaultUILanguage();
    switch (PRIMARYLANGID(id))
    {
    case LANG_DUTCH: return 1;
    case LANG_FRENCH: return 2;
    case LANG_GERMAN: return 3;
    case LANG_SPANISH: return 4;
    case LANG_ITALIAN: return 5;
    case LANG_PORTUGUESE: return 6;
    case LANG_POLISH: return 7;
    case LANG_JAPANESE: return 8;
    case LANG_CHINESE: return (SUBLANGID(id) == SUBLANG_CHINESE_SIMPLIFIED || SUBLANGID(id) == SUBLANG_CHINESE_SINGAPORE) ? 9 : 0;
    }
    return 0;
}

template <class I> class ComObject : public I
{
    LONG m_ref = 1;
public:
    ComObject() { InterlockedIncrement(&g_objects); }
    virtual ~ComObject() { InterlockedDecrement(&g_objects); }
    IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override
    {
        if (!ppv) return E_POINTER;
        if (riid == IID_IUnknown || riid == __uuidof(I)) { *ppv = static_cast<I*>(this); AddRef(); return S_OK; }
        *ppv = nullptr;
        return E_NOINTERFACE;
    }
    IFACEMETHODIMP_(ULONG) AddRef() override { return InterlockedIncrement(&m_ref); }
    IFACEMETHODIMP_(ULONG) Release() override
    {
        LONG r = InterlockedDecrement(&m_ref);
        if (r == 0) delete this;
        return r;
    }
};

// One command: the "Roman Wallpaper" parent (index -1) or one of g_items.
class Command final : public ComObject<IExplorerCommand>
{
    int m_index;
public:
    explicit Command(int index) : m_index(index) {}

    IFACEMETHODIMP GetTitle(IShellItemArray*, LPWSTR* name) override
    {
        return SHStrDupW(m_index < 0 ? L"Roman Wallpaper" : g_titles[LanguageIndex()][m_index], name);
    }
    IFACEMETHODIMP GetIcon(IShellItemArray*, LPWSTR* icon) override
    {
        if (m_index >= 0) { *icon = nullptr; return E_NOTIMPL; }
        wchar_t path[MAX_PATH + 8];
        AppExePath(path, MAX_PATH);
        StringCchCatW(path, ARRAYSIZE(path), L",0");
        return SHStrDupW(path, icon);
    }
    IFACEMETHODIMP GetToolTip(IShellItemArray*, LPWSTR* tip) override { *tip = nullptr; return E_NOTIMPL; }
    IFACEMETHODIMP GetCanonicalName(GUID* guid) override { *guid = m_index < 0 ? CLSID_RomanMenu : GUID_NULL; return S_OK; }
    IFACEMETHODIMP GetState(IShellItemArray* items, BOOL, EXPCMDSTATE* state) override
    {
        *state = (m_index >= 0 || IsDesktop(items)) ? ECS_ENABLED : ECS_HIDDEN;
        return S_OK;
    }
    IFACEMETHODIMP GetFlags(EXPCMDFLAGS* flags) override { *flags = m_index < 0 ? ECF_HASSUBCOMMANDS : ECF_DEFAULT; return S_OK; }
    IFACEMETHODIMP EnumSubCommands(IEnumExplorerCommand** e) override;
    IFACEMETHODIMP Invoke(IShellItemArray*, IBindCtx*) override
    {
        return m_index < 0 ? E_NOTIMPL : RunApp(g_items[m_index].args);
    }
};

class SubCommands final : public ComObject<IEnumExplorerCommand>
{
    ULONG m_pos = 0;
public:
    IFACEMETHODIMP Next(ULONG count, IExplorerCommand** out, ULONG* fetched) override
    {
        ULONG n = 0;
        while (n < count && m_pos < ARRAYSIZE(g_items))
        {
            auto* c = new (std::nothrow) Command((int)m_pos);
            if (!c) break;
            out[n++] = c;
            m_pos++;
        }
        if (fetched) *fetched = n;
        return n == count ? S_OK : S_FALSE;
    }
    IFACEMETHODIMP Skip(ULONG count) override { m_pos += count; return m_pos <= ARRAYSIZE(g_items) ? S_OK : S_FALSE; }
    IFACEMETHODIMP Reset() override { m_pos = 0; return S_OK; }
    IFACEMETHODIMP Clone(IEnumExplorerCommand** e) override { *e = nullptr; return E_NOTIMPL; }
};

IFACEMETHODIMP Command::EnumSubCommands(IEnumExplorerCommand** e)
{
    if (m_index >= 0) { *e = nullptr; return E_NOTIMPL; }
    *e = new (std::nothrow) SubCommands();
    return *e ? S_OK : E_OUTOFMEMORY;
}

class Factory final : public IClassFactory
{
public:
    IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override
    {
        if (!ppv) return E_POINTER;
        if (riid == IID_IUnknown || riid == IID_IClassFactory) { *ppv = static_cast<IClassFactory*>(this); return S_OK; }
        *ppv = nullptr;
        return E_NOINTERFACE;
    }
    IFACEMETHODIMP_(ULONG) AddRef() override { return 2; }   // static object
    IFACEMETHODIMP_(ULONG) Release() override { return 1; }
    IFACEMETHODIMP CreateInstance(IUnknown* outer, REFIID riid, void** ppv) override
    {
        if (outer) return CLASS_E_NOAGGREGATION;
        auto* cmd = new (std::nothrow) Command(-1);
        if (!cmd) return E_OUTOFMEMORY;
        HRESULT hr = cmd->QueryInterface(riid, ppv);
        cmd->Release();
        return hr;
    }
    IFACEMETHODIMP LockServer(BOOL lock) override
    {
        if (lock) InterlockedIncrement(&g_objects); else InterlockedDecrement(&g_objects);
        return S_OK;
    }
};

static Factory g_factory;

extern "C" HRESULT __stdcall DllGetClassObject(REFCLSID clsid, REFIID riid, void** ppv)
{
    if (clsid != CLSID_RomanMenu) return CLASS_E_CLASSNOTAVAILABLE;
    return g_factory.QueryInterface(riid, ppv);
}

extern "C" HRESULT __stdcall DllCanUnloadNow() { return g_objects == 0 ? S_OK : S_FALSE; }

BOOL APIENTRY DllMain(HMODULE module, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH) { g_module = module; DisableThreadLibraryCalls(module); }
    return TRUE;
}
