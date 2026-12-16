// Roman Wallpaper - Windows 11 context-menu handler ("Next Roman wallpaper" on the desktop).
// Registered through the app's sparse package (AppxManifest.xml); runs in a COM surrogate (dllhost).
// Invoking it starts RomanWallpaper.exe /next from the same folder as this DLL.
#include <windows.h>
#include <shobjidl_core.h>
#include <shlobj.h>
#include <knownfolders.h>
#include <shlwapi.h>
#include <strsafe.h>
#include <new>
#pragma comment(lib, "shlwapi.lib")

// {4B1F6C2A-8E3D-4A57-9B0C-2D7E5F9A1C84}
static const CLSID CLSID_RomanNext = { 0x4b1f6c2a, 0x8e3d, 0x4a57, { 0x9b, 0x0c, 0x2d, 0x7e, 0x5f, 0x9a, 0x1c, 0x84 } };

static HMODULE g_module = nullptr;
static LONG g_objects = 0;

static void AppExePath(wchar_t* buf, size_t n)
{
    GetModuleFileNameW(g_module, buf, (DWORD)n);
    PathRemoveFileSpecW(buf);
    StringCchCatW(buf, n, L"\\RomanWallpaper.exe");
}

class NextCommand final : public IExplorerCommand
{
    LONG m_ref = 1;
public:
    NextCommand() { InterlockedIncrement(&g_objects); }
    ~NextCommand() { InterlockedDecrement(&g_objects); }

    IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override
    {
        if (!ppv) return E_POINTER;
        if (riid == IID_IUnknown || riid == __uuidof(IExplorerCommand))
        {
            *ppv = static_cast<IExplorerCommand*>(this);
            AddRef();
            return S_OK;
        }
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

    IFACEMETHODIMP GetTitle(IShellItemArray*, LPWSTR* name) override { return SHStrDupW(L"Next Roman wallpaper", name); }
    IFACEMETHODIMP GetIcon(IShellItemArray*, LPWSTR* icon) override
    {
        wchar_t path[MAX_PATH + 8];
        AppExePath(path, MAX_PATH);
        StringCchCatW(path, ARRAYSIZE(path), L",0");
        return SHStrDupW(path, icon);
    }
    IFACEMETHODIMP GetToolTip(IShellItemArray*, LPWSTR* tip) override { *tip = nullptr; return E_NOTIMPL; }
    IFACEMETHODIMP GetCanonicalName(GUID* guid) override { *guid = CLSID_RomanNext; return S_OK; }
    // Registered for folder backgrounds; show it only on the desktop itself.
    IFACEMETHODIMP GetState(IShellItemArray* items, BOOL, EXPCMDSTATE* state) override
    {
        *state = ECS_ENABLED;
        IShellItem* item = nullptr;
        if (items && SUCCEEDED(items->GetItemAt(0, &item)))
        {
            *state = ECS_HIDDEN;
            PWSTR path = nullptr;
            if (SUCCEEDED(item->GetDisplayName(SIGDN_FILESYSPATH, &path)))
            {
                const KNOWNFOLDERID* ids[] = { &FOLDERID_Desktop, &FOLDERID_PublicDesktop };
                for (auto id : ids)
                {
                    PWSTR desk = nullptr;
                    if (SUCCEEDED(SHGetKnownFolderPath(*id, 0, nullptr, &desk)))
                    {
                        if (lstrcmpiW(path, desk) == 0) *state = ECS_ENABLED;
                        CoTaskMemFree(desk);
                    }
                }
                CoTaskMemFree(path);
            }
            item->Release();
        }
        return S_OK;
    }
    IFACEMETHODIMP GetFlags(EXPCMDFLAGS* flags) override { *flags = ECF_DEFAULT; return S_OK; }
    IFACEMETHODIMP EnumSubCommands(IEnumExplorerCommand** e) override { *e = nullptr; return E_NOTIMPL; }

    IFACEMETHODIMP Invoke(IShellItemArray*, IBindCtx*) override
    {
        wchar_t exe[MAX_PATH], cmd[MAX_PATH + 16];
        AppExePath(exe, ARRAYSIZE(exe));
        StringCchPrintfW(cmd, ARRAYSIZE(cmd), L"\"%s\" /next", exe);
        STARTUPINFOW si = { sizeof(si) };
        PROCESS_INFORMATION pi = {};
        if (!CreateProcessW(exe, cmd, nullptr, nullptr, FALSE, CREATE_NO_WINDOW, nullptr, nullptr, &si, &pi))
            return HRESULT_FROM_WIN32(GetLastError());
        CloseHandle(pi.hThread);
        CloseHandle(pi.hProcess);
        return S_OK;
    }
};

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
        auto* cmd = new (std::nothrow) NextCommand();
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
    if (clsid != CLSID_RomanNext) return CLASS_E_CLASSNOTAVAILABLE;
    return g_factory.QueryInterface(riid, ppv);
}

extern "C" HRESULT __stdcall DllCanUnloadNow() { return g_objects == 0 ? S_OK : S_FALSE; }

BOOL APIENTRY DllMain(HMODULE module, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH) { g_module = module; DisableThreadLibraryCalls(module); }
    return TRUE;
}
