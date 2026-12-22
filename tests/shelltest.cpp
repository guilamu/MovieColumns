// Compares the original Windows property handlers with moviecolumns.dll, file by file, without installing anything:
// the DLL replaces them in this process only.
//   shelltest.exe <moviecolumns.dll> <folder>... (ratings come from %LOCALAPPDATA%\\MovieColumns\\ratings.tsv)
// Copyright (C) 2026 Guilamu
// SPDX-License-Identifier: GPL-3.0-or-later
#include <windows.h>
#include <shlobj.h>
#include <propsys.h>
#include <propvarutil.h>
#include <propkey.h>
#include <shlwapi.h>
#include <stdio.h>
#include <io.h>
#include <fcntl.h>
#include <atomic>
#include <initializer_list>
#include <map>
#include <string>
#include <thread>
#include <vector>
typedef std::map<std::wstring, std::wstring> Props;
static const CLSID IDS[] = {
    {0xc591f150, 0x4106, 0x4141, {0xb5, 0xc1, 0x30, 0xb2, 0x10, 0x14, 0x53, 0xbd}},
    {0xf81b1b56, 0x7613, 0x4ee4, {0xbc, 0x05, 0x1f, 0xab, 0x5d, 0xe5, 0xc0, 0x7e}},
    {0xe2fb4720, 0xf45f, 0x4a3c, {0x8c, 0xb2, 0x20, 0x60, 0xe1, 0x24, 0x25, 0xc3}}};
static const GUID FMT = {0x5c0e3a86, 0x1f7b, 0x4d29, {0x8e, 0x64, 0x9b, 0x2f, 0x7a, 0xc1, 0x53, 0xd0}};
static std::atomic<int> g_created;
static int g_failures;

struct Counting : IClassFactory {                 // proves that the shell goes through the DLL
    IClassFactory *f = nullptr;
    STDMETHODIMP QueryInterface(REFIID r, void **p) override {
        if (r == __uuidof(IUnknown) || r == __uuidof(IClassFactory)) { *p = this; return S_OK; }
        *p = nullptr; return E_NOINTERFACE; }
    STDMETHODIMP_(ULONG) AddRef() override { return 2; }
    STDMETHODIMP_(ULONG) Release() override { return 1; }
    STDMETHODIMP CreateInstance(IUnknown *o, REFIID r, void **p) override { g_created++; return f->CreateInstance(o, r, p); }
    STDMETHODIMP LockServer(BOOL b) override { return f->LockServer(b); }
};
static Counting g_ours[3];
static void Register(DWORD *cookies) { for (int i = 0; i < 3; i++) CoRegisterClassObject(IDS[i], &g_ours[i], CLSCTX_INPROC_SERVER, REGCLS_MULTIPLEUSE, &cookies[i]); }
static void Revoke(DWORD *cookies) { for (int i = 0; i < 3; i++) CoRevokeClassObject(cookies[i]); }

static bool Read(const std::wstring &path, Props &out) {
    IPropertyStore *s;
    if (FAILED(SHGetPropertyStoreFromParsingName(path.c_str(), nullptr, GPS_HANDLERPROPERTIESONLY, IID_PPV_ARGS(&s)))) return false;
    DWORD n = 0; s->GetCount(&n);
    for (DWORD i = 0; i < n; i++) {
        PROPERTYKEY k; PROPVARIANT v; PropVariantInit(&v);
        if (FAILED(s->GetAt(i, &k)) || FAILED(s->GetValue(k, &v))) { out[L"error"] = L"!"; continue; }
        wchar_t ks[PKEYSTR_MAX]; PSStringFromPropertyKey(k, ks, PKEYSTR_MAX);
        PWSTR t = nullptr; PropVariantToStringAlloc(v, &t);
        out[ks] = std::to_wstring(v.vt) + L":" + (t ? t : L""); CoTaskMemFree(t); PropVariantClear(&v);
    }
    s->Release();
    return true;
}
static bool Rated(const Props &p) {
    PROPERTYKEY k = {FMT, 100}; wchar_t ks[PKEYSTR_MAX]; PSStringFromPropertyKey(k, ks, PKEYSTR_MAX); return p.count(ks) != 0; }
static HRESULT SetTitle(const std::wstring &path, const wchar_t *title) {      // what the Properties window does
    IPropertyStore *s; HRESULT hr = SHGetPropertyStoreFromParsingName(path.c_str(), nullptr, GPS_READWRITE, IID_PPV_ARGS(&s));
    if (FAILED(hr)) return hr;
    PROPVARIANT v; InitPropVariantFromString(title, &v); hr = s->SetValue(PKEY_Title, v); if (SUCCEEDED(hr)) hr = s->Commit();
    PropVariantClear(&v); s->Release(); return hr; }
static std::wstring Title(const std::wstring &path) {
    IShellItem2 *i; PWSTR t = nullptr; std::wstring r; if (FAILED(SHCreateItemFromParsingName(path.c_str(), nullptr, IID_PPV_ARGS(&i)))) return r;
    if (SUCCEEDED(i->GetString(PKEY_Title, &t))) r = t;
    CoTaskMemFree(t); i->Release(); return r; }
static double Ms() { LARGE_INTEGER f, t; QueryPerformanceFrequency(&f); QueryPerformanceCounter(&t); return t.QuadPart * 1e3 / f.QuadPart; }
static void Collect(const std::wstring &dir, std::vector<std::wstring> &files) {
    WIN32_FIND_DATAW d; HANDLE h = FindFirstFileW((dir + L"\\*").c_str(), &d); if (h == INVALID_HANDLE_VALUE) return;
    do { std::wstring p = dir + L"\\" + d.cFileName; const wchar_t *e = PathFindExtensionW(d.cFileName);
        if (d.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) { if (d.cFileName[0] != L'.') Collect(p, files); }
        else for (auto x : {L".mkv", L".mp4", L".m4v", L".mov", L".avi", L".webm"}) if (!lstrcmpiW(e, x)) files.push_back(p);
    } while (FindNextFileW(h, &d)); FindClose(h); }

int wmain(int argc, wchar_t **argv) {
    _setmode(1, _O_U8TEXT);
    if (argc < 3) return 2;
    CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    std::vector<std::wstring> files;
    for (int a = 2; a < argc; a++) Collect(argv[a], files);
    if (files.empty()) { wprintf(L"no video\n"); return 2; }
    std::vector<Props> before(files.size()), after(files.size());
    std::vector<char> okB(files.size()), okA(files.size());
    for (size_t i = 0; i < files.size(); i++) { Props p; Read(files[i], p); }       // warms up the disk cache
    double t1 = Ms();
    for (size_t i = 0; i < files.size(); i++) okB[i] = Read(files[i], before[i]);
    double t2 = Ms();

    wchar_t tmp[MAX_PATH]; GetTempPathW(MAX_PATH, tmp);
    std::wstring original = std::wstring(tmp) + L"mc_original", copy = std::wstring(tmp) + L"mc_copy", smallest; ULONGLONG best = 60 << 20;
    for (auto &f : files) { WIN32_FILE_ATTRIBUTE_DATA d; if (!lstrcmpiW(PathFindExtensionW(f.c_str()), L".mp4") && GetFileAttributesExW(f.c_str(), GetFileExInfoStandard, &d) && !d.nFileSizeHigh && d.nFileSizeLow < best) { best = d.nFileSizeLow; smallest = f; } }
    HRESULT w1 = E_FAIL; std::wstring r1; original += L".mp4"; copy += L".mp4";
    if (!smallest.empty()) { CopyFileW(smallest.c_str(), original.c_str(), FALSE); CopyFileW(smallest.c_str(), copy.c_str(), FALSE); w1 = SetTitle(original, L"Test title"); r1 = Title(original); }

    HMODULE m = LoadLibraryW(argv[1]);
    auto get = (HRESULT(WINAPI *)(REFCLSID, REFIID, void **))(void *)GetProcAddress(m, "DllGetClassObject");
    auto unload = (HRESULT(WINAPI *)())(void *)GetProcAddress(m, "DllCanUnloadNow");
    if (!get) { wprintf(L"cannot load the DLL\n"); return 1; }
    for (int i = 0; i < 3; i++) if (FAILED(get(IDS[i], IID_PPV_ARGS(&g_ours[i].f)))) return 1;
    DWORD cookies[3]; Register(cookies);

    double t3 = Ms();
    for (size_t i = 0; i < files.size(); i++) okA[i] = Read(files[i], after[i]);
    double t4 = Ms();
    int diff = 0, rated = 0;
    for (size_t i = 0; i < files.size(); i++) {
        for (auto &[k, v] : before[i]) if (!after[i].count(k) || after[i][k] != v) { if (diff++ < 5) wprintf(L"DIFFERENT %ls %ls\n", files[i].c_str(), k.c_str()); }
        if (okB[i] != okA[i] && !Rated(after[i])) { diff++; wprintf(L"STATE %d->%d %ls\n", okB[i], okA[i], files[i].c_str()); }
        rated += Rated(after[i]);
    }
    wprintf(L"%d files, %d handlers created, %d rated, %d differences with Windows\n", (int)files.size(), (int)g_created, rated, diff);
    wprintf(L"per file: Windows %.2f ms, MovieColumns %.2f ms\n", (t2 - t1) / files.size(), (t4 - t3) / files.size());
    g_failures += diff + (g_created < (int)files.size());

    if (!smallest.empty()) {
        HRESULT w2 = SetTitle(copy, L"Test title"); std::wstring r2 = Title(copy); HANDLE a = CreateFileW(original.c_str(), GENERIC_READ, 7, nullptr, OPEN_EXISTING, 0, nullptr), b = CreateFileW(copy.c_str(), GENERIC_READ, 7, nullptr, OPEN_EXISTING, 0, nullptr);
        LARGE_INTEGER s1, s2; GetFileSizeEx(a, &s1); GetFileSizeEx(b, &s2); CloseHandle(a); CloseHandle(b);
        bool ok = w1 == w2 && r1 == r2 && s1.QuadPart == s2.QuadPart; g_failures += !ok;
        wprintf(L"editing the title of an mp4: Windows %08lx \"%ls\", MovieColumns %08lx \"%ls\", %ls\n", w1, r1.c_str(), w2, r2.c_str(), ok ? L"same" : L"DIFFERENT");
        DeleteFileW(original.c_str()); DeleteFileW(copy.c_str());
    }
    std::atomic<int> bad{0}; std::vector<std::thread> threads;
    for (int t = 0; t < 8; t++) threads.emplace_back([&, t] {
        CoInitializeEx(nullptr, t & 1 ? COINIT_MULTITHREADED : COINIT_APARTMENTTHREADED); DWORD c[3]; Register(c);
        for (size_t i = t; i < files.size() * 2; i += 3) { Props p; size_t j = i % files.size(); Read(files[j], p); if (p != after[j]) bad++; }
        Revoke(c); CoUninitialize(); });
    for (auto &t : threads) t.join();
    wprintf(L"8 threads: %d errors\n", (int)bad); g_failures += bad;

    for (auto ext : {L".mkv", L".mp4", L".avi"}) for (DWORD size : {0, 1000, 4096}) {       // broken files
        std::wstring p = std::wstring(tmp) + L"mc_broken" + ext; std::vector<char> buf(size); DWORD n;
        if (size == 1000) { HANDLE s = CreateFileW(files[0].c_str(), GENERIC_READ, 7, nullptr, OPEN_EXISTING, 0, nullptr); (void)!ReadFile(s, buf.data(), size, &n, nullptr); CloseHandle(s); }
        HANDLE h = CreateFileW(p.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, 0, nullptr); WriteFile(h, buf.data(), size, &n, nullptr); CloseHandle(h);
        Props q; Read(p, q); if (!DeleteFileW(p.c_str())) { g_failures++; wprintf(L"file left locked: %ls\n", ext); } }
    Revoke(cookies);
    if (unload() != S_OK) { g_failures++; wprintf(L"leaked objects\n"); }
    wprintf(g_failures ? L"FAILED\n" : L"OK\n"); fflush(stdout);
    return g_failures ? 1 : 0;
}
