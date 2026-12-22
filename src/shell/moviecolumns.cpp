// MovieColumns - shell property handler
// Copyright (C) 2026 Guilamu
// SPDX-License-Identifier: GPL-3.0-or-later
//
// Wraps the property handlers that ship with Windows for .mkv, .mp4 and .avi files. Every call is relayed to the
// original handler (length, dimensions, tag editing...); three extra properties come from
// %LOCALAPPDATA%\MovieColumns\ratings.tsv. No network access, and if anything goes wrong with the ratings the
// original handler still answers.
//
// Why wrap instead of registering a new handler: for these extensions Windows reads the CLSID from
// HKLM\...\PropertySystem\SystemPropertyHandlers, which even administrators cannot edit. The installer therefore
// redirects those CLSIDs to this DLL for the current user only (HKCU\Software\Classes\CLSID).
#include <windows.h>
#include <shlwapi.h>
#include <shlobj.h>
#include <exdisp.h>
#include <propsys.h>
#include <propkey.h>
#include <propvarutil.h>
#include <algorithm>
#include <cstdlib>
#include <initializer_list>
#include <new>
#include <string>
#include <vector>

// Keep in sync with moviecolumns.propdesc
static const GUID FMT = {0x5c0e3a86, 0x1f7b, 0x4d29, {0x8e, 0x64, 0x9b, 0x2f, 0x7a, 0xc1, 0x53, 0xd0}};
enum { PID_IMDB = 100, PID_META = 101, PID_VOTES = 102 };

static LONG g_refs = 0;

// ------------------------------------------------------------------ ratings
struct Rating { std::wstring name; double imdb; ULONG votes, meta; };   // 0 = none
static SRWLOCK g_lock = SRWLOCK_INIT;
static std::vector<Rating> g_ratings;
static FILETIME g_stamp = {};
static ULONGLONG g_checked = 0;

static bool Less(const std::wstring &a, const std::wstring &b) {
    return CompareStringOrdinal(a.c_str(), (int)a.size(), b.c_str(), (int)b.size(), TRUE) == CSTR_LESS_THAN;
}

// Called with the lock held: reloads the file if it changed.
static void Refresh() {
    wchar_t path[MAX_PATH];
    DWORD n = ExpandEnvironmentStringsW(L"%LOCALAPPDATA%\\MovieColumns\\ratings.tsv", path, MAX_PATH);
    if (!n || n > MAX_PATH) return;
    HANDLE h = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                           nullptr, OPEN_EXISTING, 0, nullptr);
    if (h == INVALID_HANDLE_VALUE) return;
    FILETIME t; LARGE_INTEGER size; std::string raw; bool ok = false;
    try {
        if (GetFileTime(h, nullptr, nullptr, &t) && CompareFileTime(&t, &g_stamp) &&
            GetFileSizeEx(h, &size) && size.QuadPart < 64 << 20) {
            raw.resize((size_t)size.QuadPart);
            DWORD got = 0;
            ok = ReadFile(h, raw.data(), (DWORD)raw.size(), &got, nullptr) && got == raw.size();
        }
    } catch (...) { CloseHandle(h); throw; }
    CloseHandle(h);
    if (!ok) return;
    std::vector<Rating> v;
    for (size_t p = 0; p < raw.size();) {
        size_t e = raw.find('\n', p);
        if (e == std::string::npos) e = raw.size();
        std::string line = raw.substr(p, e - p);
        p = e + 1;
        size_t tab = line.find('\t');
        if (tab == std::string::npos || !tab) continue;
        const char *s = line.c_str() + tab + 1;
        Rating k;
        // stored as an integer number of tenths: no dependency on the decimal separator
        char *q; k.imdb = strtoul(s, &q, 10) / 10.0;
        k.votes = strtoul(q, &q, 10);
        k.meta = strtoul(q, &q, 10);
        int w = MultiByteToWideChar(CP_UTF8, 0, line.data(), (int)tab, nullptr, 0);
        k.name.resize(w);
        MultiByteToWideChar(CP_UTF8, 0, line.data(), (int)tab, k.name.data(), w);
        v.push_back(std::move(k));
    }
    std::sort(v.begin(), v.end(), [](const Rating &a, const Rating &b) { return Less(a.name, b.name); });
    g_ratings.swap(v);
    g_stamp = t;
}

static bool Find(const wchar_t *file, Rating &out) {
    std::wstring key = PathFindFileNameW(file);
    ULONGLONG now = GetTickCount64();
    AcquireSRWLockExclusive(&g_lock);
    bool found = false;
    try {
        if (!g_checked || now - g_checked > 2000) { g_checked = now; Refresh(); }
        auto it = std::lower_bound(g_ratings.begin(), g_ratings.end(), key,
                                   [](const Rating &a, const std::wstring &b) { return Less(a.name, b); });
        if (it != g_ratings.end() && !Less(key, it->name)) { out = *it; found = true; }
    } catch (...) {}
    ReleaseSRWLockExclusive(&g_lock);
    return found;
}

// ------------------------------------------------------------------ original handlers
struct Original { CLSID clsid; INIT_ONCE once; IClassFactory *factory; };
static Original g_originals[] = {
    {{0xc591f150, 0x4106, 0x4141, {0xb5, 0xc1, 0x30, 0xb2, 0x10, 0x14, 0x53, 0xbd}}, INIT_ONCE_STATIC_INIT, nullptr},  // MKV, WebM
    {{0xf81b1b56, 0x7613, 0x4ee4, {0xbc, 0x05, 0x1f, 0xab, 0x5d, 0xe5, 0xc0, 0x7e}}, INIT_ONCE_STATIC_INIT, nullptr},  // MP4, M4V, MOV
    {{0xe2fb4720, 0xf45f, 0x4a3c, {0x8c, 0xb2, 0x20, 0x60, 0xe1, 0x24, 0x25, 0xc3}}, INIT_ONCE_STATIC_INIT, nullptr},  // AVI
};

// Loads the DLL that Windows declares in HKLM. CoCreateInstance would come straight back to us.
static BOOL CALLBACK LoadOriginal(PINIT_ONCE, void *param, void **) {
    auto o = (Original *)param;
    wchar_t id[64], key[160], path[MAX_PATH];
    StringFromGUID2(o->clsid, id, 64);
    wsprintfW(key, L"SOFTWARE\\Classes\\CLSID\\%s\\InProcServer32", id);
    DWORD cb = sizeof path;
    if (RegGetValueW(HKEY_LOCAL_MACHINE, key, nullptr, RRF_RT_REG_SZ | RRF_RT_REG_EXPAND_SZ, nullptr, path, &cb)) return TRUE;
    HMODULE m = LoadLibraryExW(path, nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32 | LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR);
    if (!m) return TRUE;                                           // kept loaded until the process ends
    auto get = (HRESULT(WINAPI *)(REFCLSID, REFIID, void **))(void *)GetProcAddress(m, "DllGetClassObject");
    if (!get || FAILED(get(o->clsid, IID_PPV_ARGS(&o->factory)))) o->factory = nullptr;
    return TRUE;
}
static HRESULT CreateOriginal(Original *o, IUnknown **out) {
    InitOnceExecuteOnce(&o->once, LoadOriginal, o, nullptr);
    return o->factory ? o->factory->CreateInstance(nullptr, IID_PPV_ARGS(out)) : CLASS_E_CLASSNOTAVAILABLE;
}

// ------------------------------------------------------------------ COM object
class Handler final : public IInitializeWithStream, public IPropertyStore, public IPropertyStoreCapabilities {
    Original *const original;
    LONG refs = 1;
    bool ready = false;
    IPropertyStore *inner = nullptr;
    IPropertyStoreCapabilities *caps = nullptr;
    struct { DWORD pid; double num; } own[3];
    DWORD nOwn = 0;

    void Add(DWORD pid, double v) { if (v > 0) { own[nOwn].pid = pid; own[nOwn++].num = v; } }
    ~Handler() {
        if (caps) caps->Release();
        if (inner) inner->Release();
        InterlockedDecrement(&g_refs);
    }
public:
    explicit Handler(Original *o) : original(o) { InterlockedIncrement(&g_refs); }

    STDMETHODIMP QueryInterface(REFIID riid, void **ppv) override {
        static const QITAB tab[] = {
            {&__uuidof(IInitializeWithStream), (int)OFFSETOFCLASS(IInitializeWithStream, Handler)},
            {&__uuidof(IPropertyStore), (int)OFFSETOFCLASS(IPropertyStore, Handler)},
            {&__uuidof(IPropertyStoreCapabilities), (int)OFFSETOFCLASS(IPropertyStoreCapabilities, Handler)},
            {nullptr, 0}};
        return QISearch(this, tab, riid, ppv);
    }
    STDMETHODIMP_(ULONG) AddRef() override { return InterlockedIncrement(&refs); }
    STDMETHODIMP_(ULONG) Release() override {
        LONG r = InterlockedDecrement(&refs);
        if (!r) delete this;
        return r;
    }

    STDMETHODIMP Initialize(IStream *stream, DWORD mode) override {
        if (!stream) return E_INVALIDARG;
        if (ready) return HRESULT_FROM_WIN32(ERROR_ALREADY_INITIALIZED);
        STATSTG st = {};
        if (FAILED(stream->Stat(&st, STATFLAG_DEFAULT))) st.pwcsName = nullptr;

        IUnknown *unk = nullptr;
        HRESULT hr = CreateOriginal(original, &unk);
        if (SUCCEEDED(hr)) {
            IInitializeWithStream *init = nullptr;
            hr = unk->QueryInterface(IID_PPV_ARGS(&init));
            if (SUCCEEDED(hr)) { hr = init->Initialize(stream, mode); init->Release(); }
            if (SUCCEEDED(hr)) hr = unk->QueryInterface(IID_PPV_ARGS(&inner));
            if (SUCCEEDED(hr) && FAILED(unk->QueryInterface(IID_PPV_ARGS(&caps)))) caps = nullptr;
            unk->Release();
        }
        try {
            Rating n;
            if (st.pwcsName && Find(st.pwcsName, n)) {
                Add(PID_IMDB, n.imdb); Add(PID_META, n.meta); Add(PID_VOTES, n.votes);
            }
        } catch (...) {}
        CoTaskMemFree(st.pwcsName);
        if (!inner && !nOwn) return FAILED(hr) ? hr : E_FAIL;     // same as the original
        ready = true;
        return S_OK;
    }

    STDMETHODIMP GetCount(DWORD *c) override {
        if (!c) return E_POINTER;
        *c = 0;
        if (!ready) return E_UNEXPECTED;
        HRESULT hr = inner ? inner->GetCount(c) : S_OK;
        if (SUCCEEDED(hr)) *c += nOwn;
        return hr;
    }
    STDMETHODIMP GetAt(DWORD i, PROPERTYKEY *k) override {
        if (!k) return E_POINTER;
        if (!ready) return E_UNEXPECTED;
        DWORD n = 0;
        if (inner && FAILED(inner->GetCount(&n))) n = 0;
        if (i < n) return inner->GetAt(i, k);
        if (i - n >= nOwn) return E_INVALIDARG;
        k->fmtid = FMT; k->pid = own[i - n].pid;
        return S_OK;
    }
    STDMETHODIMP GetValue(REFPROPERTYKEY k, PROPVARIANT *v) override {
        if (!v) return E_POINTER;
        PropVariantInit(v);
        if (!ready) return E_UNEXPECTED;
        if (IsEqualGUID(k.fmtid, FMT)) {
            for (DWORD i = 0; i < nOwn; i++)
                if (own[i].pid == k.pid) {
                    if (k.pid == PID_IMDB) { v->vt = VT_R8; v->dblVal = own[i].num; }
                    else { v->vt = VT_UI4; v->ulVal = (ULONG)own[i].num; }
                }
            return S_OK;
        }
        return inner ? inner->GetValue(k, v) : S_OK;
    }
    STDMETHODIMP SetValue(REFPROPERTYKEY k, REFPROPVARIANT v) override {
        if (!ready) return E_UNEXPECTED;
        return inner && !IsEqualGUID(k.fmtid, FMT) ? inner->SetValue(k, v) : STG_E_ACCESSDENIED;
    }
    STDMETHODIMP Commit() override {
        if (!ready) return E_UNEXPECTED;
        return inner ? inner->Commit() : STG_E_ACCESSDENIED;
    }
    STDMETHODIMP IsPropertyWritable(REFPROPERTYKEY k) override {
        if (IsEqualGUID(k.fmtid, FMT) || !inner) return S_FALSE;
        return caps ? caps->IsPropertyWritable(k) : S_OK;         // S_OK is the default without this interface
    }
};

class Factory final : public IClassFactory {
    Original *const original;
public:
    explicit Factory(Original *o) : original(o) {}

    STDMETHODIMP QueryInterface(REFIID riid, void **ppv) override {
        if (!ppv) return E_POINTER;
        if (riid == __uuidof(IUnknown) || riid == __uuidof(IClassFactory)) { *ppv = this; return S_OK; }
        *ppv = nullptr;
        return E_NOINTERFACE;
    }
    STDMETHODIMP_(ULONG) AddRef() override { return 2; }          // static object
    STDMETHODIMP_(ULONG) Release() override { return 1; }
    STDMETHODIMP CreateInstance(IUnknown *outer, REFIID riid, void **ppv) override {
        if (!ppv) return E_POINTER;
        *ppv = nullptr;
        if (outer) return CLASS_E_NOAGGREGATION;
        Handler *h = new (std::nothrow) Handler(original);
        if (!h) return E_OUTOFMEMORY;
        HRESULT hr = h->QueryInterface(riid, ppv);
        h->Release();
        return hr;
    }
    STDMETHODIMP LockServer(BOOL lock) override {
        if (lock) InterlockedIncrement(&g_refs); else InterlockedDecrement(&g_refs);
        return S_OK;
    }
};
static Factory g_factories[] = {Factory(&g_originals[0]), Factory(&g_originals[1]), Factory(&g_originals[2])};

// ------------------------------------------------------------------ helpers called by MovieColumns.exe
// Reads a file the way Explorer does. length: 100 ns units, rating: 0 if none, schema: are the columns registered?
static HRESULT Probe(const wchar_t *file, ULONGLONG *length, double *rating, BOOL *schema) {
    *length = 0; *rating = 0;
    const PROPERTYKEY key = {FMT, PID_IMDB};
    IPropertyDescription *d = nullptr;
    *schema = SUCCEEDED(PSGetPropertyDescription(key, IID_PPV_ARGS(&d)));
    if (d) d->Release();
    IShellItem2 *item;
    HRESULT hr = SHCreateItemFromParsingName(file, nullptr, IID_PPV_ARGS(&item));
    if (FAILED(hr)) return hr;
    item->GetUInt64(PKEY_Media_Duration, length);
    PROPVARIANT v; PropVariantInit(&v);
    if (SUCCEEDED(item->GetProperty(key, &v)) && v.vt == VT_R8) *rating = v.dblVal;
    PropVariantClear(&v);
    item->Release();
    return S_OK;
}

// Adds the IMDb and Metacritic columns after the name in an open Explorer window. S_FALSE: no window on that folder yet.
static HRESULT AddColumns(const wchar_t *folder, HWND *window) {
    IShellWindows *windows;
    HRESULT hr = CoCreateInstance(CLSID_ShellWindows, nullptr, CLSCTX_ALL, IID_PPV_ARGS(&windows));
    if (FAILED(hr)) return hr;
    long n = 0;
    windows->get_Count(&n);
    hr = S_FALSE;
    for (long i = n - 1; i >= 0 && hr == S_FALSE; i--) {
        VARIANT vi; vi.vt = VT_I4; vi.lVal = i;
        IDispatch *disp = nullptr;
        if (windows->Item(vi, &disp) != S_OK) continue;
        IServiceProvider *sp = nullptr; IShellBrowser *browser = nullptr; IShellView *view = nullptr;
        IFolderView *fv = nullptr; IShellItem *item = nullptr; IColumnManager *cm = nullptr; PWSTR path = nullptr;
        if (SUCCEEDED(disp->QueryInterface(IID_PPV_ARGS(&sp))) &&
            SUCCEEDED(sp->QueryService(SID_STopLevelBrowser, IID_PPV_ARGS(&browser))) &&
            SUCCEEDED(browser->QueryActiveShellView(&view)) && SUCCEEDED(view->QueryInterface(IID_PPV_ARGS(&fv))) &&
            SUCCEEDED(fv->GetFolder(IID_PPV_ARGS(&item))) && SUCCEEDED(item->GetDisplayName(SIGDN_FILESYSPATH, &path)) &&
            !StrCmpIW(path, folder) && SUCCEEDED(view->QueryInterface(IID_PPV_ARGS(&cm)))) {
            fv->SetCurrentViewMode(FVM_DETAILS);
            PROPERTYKEY keys[64]; UINT c = 0;
            hr = cm->GetColumnCount(CM_ENUM_VISIBLE, &c);
            if (SUCCEEDED(hr) && c <= 60 && SUCCEEDED(hr = cm->GetColumns(CM_ENUM_VISIBLE, keys, c))) {
                std::vector<PROPERTYKEY> v(keys, keys + c);
                std::erase_if(v, [](const PROPERTYKEY &k) { return IsEqualGUID(k.fmtid, FMT) && k.pid != PID_VOTES; });
                const PROPERTYKEY ours[] = {{FMT, PID_IMDB}, {FMT, PID_META}};
                v.insert(v.begin() + (v.empty() ? 0 : 1), ours, ours + 2);
                hr = cm->SetColumns(v.data(), (UINT)v.size());
            }
            if (window) browser->GetWindow(window);
        }
        CoTaskMemFree(path);
        for (IUnknown *u : {(IUnknown *)cm, (IUnknown *)item, (IUnknown *)fv, (IUnknown *)view, (IUnknown *)browser,
                            (IUnknown *)sp, (IUnknown *)disp}) if (u) u->Release();
    }
    windows->Release();
    return hr;
}

extern "C" {
HRESULT WINAPI DllGetClassObject(REFCLSID clsid, REFIID riid, void **ppv) {
    if (!ppv) return E_POINTER;
    *ppv = nullptr;
    for (size_t i = 0; i < ARRAYSIZE(g_originals); i++)
        if (IsEqualCLSID(clsid, g_originals[i].clsid)) return g_factories[i].QueryInterface(riid, ppv);
    return CLASS_E_CLASSNOTAVAILABLE;
}
HRESULT WINAPI DllCanUnloadNow() { return g_refs ? S_FALSE : S_OK; }
HRESULT WINAPI ProbeFile(const wchar_t *file, ULONGLONG *length, double *rating, BOOL *schema) {
    try { return Probe(file, length, rating, schema); } catch (...) { return E_FAIL; }
}
HRESULT WINAPI ShowColumns(const wchar_t *folder, HWND *window) {
    try { return AddColumns(folder, window); } catch (...) { return E_FAIL; }
}
BOOL WINAPI DllMain(HINSTANCE h, DWORD why, void *) {
    if (why == DLL_PROCESS_ATTACH) DisableThreadLibraryCalls(h);
    return TRUE;
}
}
