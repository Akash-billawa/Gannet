/*
 * Tiny native launchers for Gannet. Built with clang + the Windows SDK by
 * packaging\build-installer.ps1. Win32 APIs only - no C runtime dependency.
 *
 * Variants (one source, five -D switches):
 *   -DLAUNCH_SHELL      app\Gannet.Shell.exe         -> app\Gannet.Shell.dll (in-process hostfxr, GUI)
 *   -DLAUNCH_REPORTER   app\Gannet.CrashReporter.exe -> app\Gannet.CrashReporter.dll (in-process hostfxr, GUI)
 *   -DLAUNCH_HOST       host\Gannet.Host.exe         -> host\Gannet.Host.dll (in-process hostfxr, Console/stdio)
 *   -DLAUNCH_INSTALLER  installer\Gannet.Installer.exe -> its managed dll (in-process hostfxr, GUI)
 *   -DBOOTSTRAP         dist\SetupGannet.exe        -> unpack appended zip, run installer (GUI)
 *
 * The app, reporter, host, and installer binaries load hostfxr.dll in-process from the
 * single private runtime\ folder so process identity (Environment.ProcessPath,
 * Taskbar, single-instance focus, CloseMainWindow, Startup registration) stays
 * Gannet.Shell.exe / Gannet.CrashReporter.exe / Gannet.Host.exe / Gannet.Installer.exe while sharing ONE
 * .NET 10 Desktop Runtime installation.
 */

#include <windows.h>
#include <shellapi.h>
#include <stdint.h>

#if defined(LAUNCH_SHELL)
#define TARGET_DLL L"Gannet.Shell.dll"
#elif defined(LAUNCH_REPORTER)
#define TARGET_DLL L"Gannet.CrashReporter.dll"
#elif defined(LAUNCH_HOST)
#define TARGET_DLL L"Gannet.Host.dll"
#else
#define TARGET_DLL L"Gannet.Installer.dll"
#endif

#define CAP (MAX_PATH * 2)
#define CMDCAP 16384

/* Minimal helpers normally supplied by the MSVC CRT, which is not installed
 * with the Windows SDK. Stack frames here are small, so no probing is needed. */
void __chkstk(void) { }
__attribute__((used)) void *memset(void *p, int c, size_t n)
{
    unsigned char *b = (unsigned char *)p;
    for (size_t i = 0; i < n; i++) b[i] = (unsigned char)c;
    return p;
}

static const char MARKER[] = "READEM_PAYLOAD_V1";
#define MARKER_LEN (sizeof(MARKER) - 1)

/* --- tiny string helpers (Win32 only) --- */

static void setw(wchar_t *dst, const wchar_t *src) { lstrcpyW(dst, src); }
static void addw(wchar_t *dst, const wchar_t *src, size_t cap)
{
    if (lstrlenW(dst) + lstrlenW(src) + 1 < (int)cap) lstrcatW(dst, src);
}
static void setq(wchar_t *dst, const wchar_t *value, size_t cap)
{
    setw(dst, L"\""); addw(dst, value, cap); addw(dst, L"\"", cap);
}
static void addq(wchar_t *dst, const wchar_t *value, size_t cap)
{
    addw(dst, L" \"", cap); addw(dst, value, cap); addw(dst, L"\"", cap);
}
static int exists_w(const wchar_t *p)
{
    return GetFileAttributesW(p) != INVALID_FILE_ATTRIBUTES;
}

static int g_argc;
static wchar_t **g_argv;
static void parse_args(void)
{
    g_argv = CommandLineToArgvW(GetCommandLineW(), &g_argc);
    if (!g_argv || g_argc < 1) { g_argc = 1; }
}

static void dir_of(const wchar_t *file, wchar_t *out, size_t cap)
{
    size_t n = (size_t)lstrlenW(file);
    while (n > 0 && file[n - 1] != L'\\' && file[n - 1] != L'/') n--;
    size_t m = (n > 0 ? n - 1 : 0);
    if (m > cap - 1) m = cap - 1;
    for (size_t i = 0; i < m; i++) out[i] = file[i];
    out[m] = L'\0';
}

static int is_net10_dir(const wchar_t *name)
{
    return name && name[0] == L'1' && name[1] == L'0' && name[2] == L'.';
}

static int has_net10_desktop(const wchar_t *root)
{
    if (!root || !root[0]) return 0;
    const wchar_t *sub = L"\\shared\\Microsoft.WindowsDesktop.App\\*";
    if (lstrlenW(root) + lstrlenW(sub) + 1 >= CAP) return 0;

    wchar_t pattern[CAP];
    setw(pattern, root); addw(pattern, sub, CAP);

    WIN32_FIND_DATAW fd;
    HANDLE h = FindFirstFileW(pattern, &fd);
    if (h == INVALID_HANDLE_VALUE) return 0;

    int found = 0;
    do {
        if (!(fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY)) continue;
        if (is_net10_dir(fd.cFileName)) {
            found = 1;
            break;
        }
    } while (FindNextFileW(h, &fd));
    FindClose(h);
    return found;
}

static int try_runtime_candidate(const wchar_t *base, const wchar_t *suffix, wchar_t *out, size_t cap)
{
    wchar_t c[CAP];
    if (!base || !base[0]) return 0;
    if (lstrlenW(base) + lstrlenW(suffix) + 1 >= CAP) return 0;
    setw(c, base); addw(c, suffix, CAP);
    if ((size_t)lstrlenW(c) >= cap || !has_net10_desktop(c)) return 0;
    setw(out, c);
    return 1;
}

static void trim_trailing_slash(wchar_t *p)
{
    int n = lstrlenW(p);
    while (n > 1 && (p[n - 1] == L'\\' || p[n - 1] == L'/') && !(n == 3 && p[1] == L':')) {
        p[--n] = L'\0';
    }
}

static int try_env_runtime(const wchar_t *var, const wchar_t *suffix, wchar_t *out, size_t cap)
{
    wchar_t c[CAP];
    DWORD n = GetEnvironmentVariableW(var, c, CAP);
    if (n == 0 || n >= CAP) return 0;
    trim_trailing_slash(c);
    if (suffix && suffix[0]) {
        if (lstrlenW(c) + lstrlenW(suffix) + 1 >= CAP) return 0;
        addw(c, suffix, CAP);
    }
    if ((size_t)lstrlenW(c) >= cap || !has_net10_desktop(c)) return 0;
    setw(out, c);
    return 1;
}

static void find_runtime(const wchar_t *exeDir, wchar_t *out, size_t cap)
{
    if (cap == 0) return;
    if (try_runtime_candidate(exeDir, L"\\runtime", out, cap)) return;
    wchar_t parent[CAP];
    dir_of(exeDir, parent, CAP);
    if (try_runtime_candidate(parent, L"\\runtime", out, cap)) return;
    if (try_env_runtime(L"DOTNET_ROOT", L"", out, cap)) return;
    if (try_env_runtime(L"LOCALAPPDATA", L"\\Programs\\dotnet", out, cap)) return;
    if (try_env_runtime(L"ProgramFiles", L"\\dotnet", out, cap)) return;
    setw(out, L"");
}

static void find_dll(const wchar_t *exeDir, wchar_t *out, size_t cap)
{
    wchar_t c[CAP];
    setw(c, exeDir); addw(c, L"\\", CAP); addw(c, TARGET_DLL, CAP);
    if (exists_w(c)) { setw(out, c); return; }
    setw(c, exeDir); addw(c, L"\\installer\\", CAP); addw(c, TARGET_DLL, CAP);
    setw(out, c);
}

static int find_hostfxr(const wchar_t *runtimeDir, wchar_t *out, size_t cap)
{
    if (!runtimeDir || !runtimeDir[0] || cap == 0) return 0;
    const wchar_t *fxrSub = L"\\host\\fxr";
    if (lstrlenW(runtimeDir) + lstrlenW(fxrSub) + 3 >= CAP) return 0;

    wchar_t fxrBase[CAP], pattern[CAP];
    setw(fxrBase, runtimeDir); addw(fxrBase, fxrSub, CAP);
    setw(pattern, fxrBase); addw(pattern, L"\\*", CAP);

    WIN32_FIND_DATAW fd;
    HANDLE h = FindFirstFileW(pattern, &fd);
    if (h == INVALID_HANDLE_VALUE) return 0;

    wchar_t best10[MAX_PATH], bestAny[MAX_PATH];
    best10[0] = L'\0';
    bestAny[0] = L'\0';
    do {
        if (!(fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY)) continue;
        if (lstrcmpW(fd.cFileName, L".") == 0 || lstrcmpW(fd.cFileName, L"..") == 0) continue;
        if (lstrlenW(fxrBase) + 1 + lstrlenW(fd.cFileName) + 12 + 1 >= CAP) continue;
        wchar_t candidate[CAP];
        setw(candidate, fxrBase); addw(candidate, L"\\", CAP);
        addw(candidate, fd.cFileName, CAP); addw(candidate, L"\\hostfxr.dll", CAP);
        if (!exists_w(candidate)) continue;
        if (is_net10_dir(fd.cFileName)) {
            if (!best10[0] || lstrcmpW(fd.cFileName, best10) > 0) {
                lstrcpynW(best10, fd.cFileName, MAX_PATH);
            }
        }
        if (!bestAny[0] || lstrcmpW(fd.cFileName, bestAny) > 0) {
            lstrcpynW(bestAny, fd.cFileName, MAX_PATH);
        }
    } while (FindNextFileW(h, &fd));
    FindClose(h);

    const wchar_t *chosen = best10[0] ? best10 : bestAny;
    if (!chosen[0]) return 0;
    if ((size_t)(lstrlenW(fxrBase) + 1 + lstrlenW(chosen) + 12 + 1) >= cap) return 0;
    setw(out, fxrBase); addw(out, L"\\", cap);
    addw(out, chosen, cap); addw(out, L"\\hostfxr.dll", cap);
    return 1;
}

static int has_command_arg(const wchar_t *name);

static int is_automated_mode(void)
{
    return has_command_arg(L"--silent")
        || has_command_arg(L"/SILENT")
        || has_command_arg(L"/S")
        || has_command_arg(L"-s")
        || has_command_arg(L"--silent-with-progress")
        || has_command_arg(L"/silent-with-progress")
        || has_command_arg(L"--smoke-install");
}

static void fail(const wchar_t *what)
{
#ifdef LAUNCH_HOST
    DWORD written = 0;
    HANDLE err = GetStdHandle(STD_ERROR_HANDLE);
    if (err != INVALID_HANDLE_VALUE && err != NULL) {
        char buf[256];
        int len = WideCharToMultiByte(CP_UTF8, 0, what, -1, buf, sizeof(buf) - 2, NULL, NULL);
        if (len > 1) {
            buf[len - 1] = '\n';
            WriteFile(err, buf, (DWORD)len, &written, NULL);
        }
    }
#else
    if (!is_automated_mode()) {
        MessageBoxW(NULL, what, L"Gannet", MB_ICONERROR | MB_OK);
    }
#endif
}

#ifndef BOOTSTRAP

typedef int32_t (__cdecl *hostfxr_main_startupinfo_fn)(
    const int argc,
    const wchar_t **argv,
    const wchar_t *host_path,
    const wchar_t *dotnet_root,
    const wchar_t *app_path);

static int launch_in_process(void)
{
    static wchar_t self[CAP], exeDir[CAP], runtime[CAP], dll[CAP], fxrPath[CAP];
    GetModuleFileNameW(NULL, self, CAP);
    dir_of(self, exeDir, CAP);

    find_runtime(exeDir, runtime, CAP);
    if (!runtime[0]) {
        fail(L".NET 10 Desktop runtime was not found. Please install .NET 10 Desktop Runtime or reinstall Gannet.");
        return 1;
    }
    find_dll(exeDir, dll, CAP);
    if (!exists_w(dll)) {
        fail(L"Gannet application assembly is missing. Please reinstall Gannet.");
        return 1;
    }
    if (!find_hostfxr(runtime, fxrPath, CAP)) {
        fail(L"A usable .NET 10 Desktop runtime (hostfxr.dll) was not found. Please install .NET 10 Desktop Runtime or reinstall Gannet.");
        return 1;
    }

    SetEnvironmentVariableW(L"DOTNET_ROOT", runtime);

    HMODULE fxr = LoadLibraryW(fxrPath);
    if (!fxr) {
        fail(L"Could not load Gannet .NET runtime (hostfxr.dll).");
        return 1;
    }

    hostfxr_main_startupinfo_fn hostMain =
        (hostfxr_main_startupinfo_fn)GetProcAddress(fxr, "hostfxr_main_startupinfo");
    if (!hostMain) {
        FreeLibrary(fxr);
        fail(L"Unsupported .NET runtime version (hostfxr_main_startupinfo missing).");
        return 1;
    }

    parse_args();
    int argc = g_argc > 0 ? g_argc : 1;
    HANDLE heap = GetProcessHeap();
    const wchar_t **argv = (const wchar_t **)HeapAlloc(heap, 0, (SIZE_T)argc * sizeof(wchar_t *));
    if (!argv) {
        FreeLibrary(fxr);
        return 1;
    }
    argv[0] = self;
    for (int i = 1; i < argc; i++) {
        argv[i] = (g_argv && g_argv[i]) ? g_argv[i] : L"";
    }

    int rc = (int)hostMain(argc, argv, self, runtime, dll);
    HeapFree(heap, 0, (LPVOID)argv);
    return rc;
}

#ifdef LAUNCH_HOST
int wmain(void)
{
    ExitProcess((UINT)launch_in_process());
}
#else
int WINAPI wWinMain(HINSTANCE hInst, HINSTANCE hPrev, PWSTR lpCmdLine, int nShow)
{
    (void)hInst; (void)hPrev; (void)lpCmdLine; (void)nShow;
    ExitProcess((UINT)launch_in_process());
}
#endif

#else /* BOOTSTRAP */

static int write_payload_zip(const wchar_t *self, const wchar_t *zipPath)
{
    HANDLE h = CreateFileW(self, GENERIC_READ, FILE_SHARE_READ, NULL,
                           OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, NULL);
    if (h == INVALID_HANDLE_VALUE) return 0;
    DWORD size = GetFileSize(h, NULL);
    HANDLE heap = GetProcessHeap();
    unsigned char *buf = (unsigned char *)HeapAlloc(heap, 0, size);
    if (!buf) { CloseHandle(h); return 0; }
    DWORD got = 0;
    if (!ReadFile(h, buf, size, &got, NULL) || got != size) { HeapFree(heap, 0, buf); CloseHandle(h); return 0; }
    CloseHandle(h);

    /* Search backwards: the marker also exists as a string constant inside
     * this executable. Only the occurrence whose declared length reaches EOF
     * is the real appended payload. */
    size_t at = 0;
    uint64_t zipLen = 0;
    for (size_t i = size; i >= MARKER_LEN + 8; i--) {
        size_t p = i - MARKER_LEN - 8;
        size_t j = 0;
        while (j < MARKER_LEN && buf[p + j] == (unsigned char)MARKER[j]) j++;
        if (j != MARKER_LEN) continue;
        uint64_t n = 0;
        for (int b = 0; b < 8; b++) n |= ((uint64_t)buf[p + MARKER_LEN + b]) << (b * 8);
        if (n != 0 && p + MARKER_LEN + 8 + n == size) {
            at = p + MARKER_LEN;
            zipLen = n;
            break;
        }
    }
    if (at == 0) { HeapFree(heap, 0, buf); return 0; }

    HANDLE out = CreateFileW(zipPath, GENERIC_WRITE, 0, NULL, CREATE_ALWAYS,
                             FILE_ATTRIBUTE_NORMAL, NULL);
    if (out == INVALID_HANDLE_VALUE) { HeapFree(heap, 0, buf); return 0; }
    DWORD written = 0;
    WriteFile(out, buf + at + 8, (DWORD)zipLen, &written, NULL);
    CloseHandle(out);
    HeapFree(heap, 0, buf);
    return written == (DWORD)zipLen;
}

static void delete_tree(const wchar_t *dir)
{
    wchar_t pattern[CAP];
    setw(pattern, dir); addw(pattern, L"\\*", CAP);
    WIN32_FIND_DATAW fd;
    HANDLE h = FindFirstFileW(pattern, &fd);
    if (h != INVALID_HANDLE_VALUE) {
        do {
            if (lstrcmpW(fd.cFileName, L".") == 0 || lstrcmpW(fd.cFileName, L"..") == 0) continue;
            wchar_t child[CAP];
            setw(child, dir); addw(child, L"\\", CAP); addw(child, fd.cFileName, CAP);
            if (fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) delete_tree(child);
            else DeleteFileW(child);
        } while (FindNextFileW(h, &fd));
        FindClose(h);
    }
    RemoveDirectoryW(dir);
}

static int spawn(const wchar_t *exe, wchar_t *cmd, DWORD flags)
{
    STARTUPINFOW si;
    PROCESS_INFORMATION pi;
    ZeroMemory(&si, sizeof(si));
    ZeroMemory(&pi, sizeof(pi));
    si.cb = sizeof(si);
    if (!CreateProcessW(exe, cmd, NULL, NULL, FALSE, flags,
                        NULL, NULL, &si, &pi)) return -1;
    WaitForSingleObject(pi.hProcess, INFINITE);
    DWORD code = 0;
    GetExitCodeProcess(pi.hProcess, &code);
    CloseHandle(pi.hThread);
    CloseHandle(pi.hProcess);
    return (int)code;
}

static int has_usable_runtime(const wchar_t *payloadDir)
{
    wchar_t dummy[CAP];
    /* Diagnostic/repair hook: force runtime provisioning; SHA-256 pinning in runtime-provision.ps1 still applies. */
    if (GetEnvironmentVariableW(L"GANNET_FORCE_RUNTIME_PROVISION", dummy, CAP) > 0) return 0;
    if (try_runtime_candidate(payloadDir, L"\\runtime", dummy, CAP)) return 1;
    if (try_env_runtime(L"DOTNET_ROOT", L"", dummy, CAP)) return 1;
    if (try_env_runtime(L"LOCALAPPDATA", L"\\Programs\\dotnet", dummy, CAP)) return 1;
    if (try_env_runtime(L"ProgramFiles", L"\\dotnet", dummy, CAP)) return 1;
    return 0;
}

static int resolve_provision_runtime_dir(wchar_t *out, size_t cap)
{
    DWORD n = GetEnvironmentVariableW(L"GANNET_RUNTIME_DIR_OVERRIDE", out, (DWORD)cap);
    if (n > 0 && n < cap) {
        trim_trailing_slash(out);
        return out[0] != L'\0';
    }
    n = GetEnvironmentVariableW(L"LOCALAPPDATA", out, (DWORD)cap);
    if (n == 0 || n >= cap) return 0;
    trim_trailing_slash(out);
    const wchar_t *suffix = L"\\Programs\\Gannet\\runtime";
    if (lstrlenW(out) + lstrlenW(suffix) + 1 >= (int)cap) return 0;
    addw(out, suffix, cap);
    return 1;
}

static int read_result_ok(const wchar_t *workDir)
{
    wchar_t path[CAP];
    if (lstrlenW(workDir) + 12 >= CAP) return 0;
    setw(path, workDir);
    addw(path, L"\\result.txt", CAP);

    HANDLE h = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ, NULL,
                           OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, NULL);
    if (h == INVALID_HANDLE_VALUE) return 0;

    char buf[64];
    DWORD got = 0;
    BOOL ok = ReadFile(h, buf, sizeof(buf) - 1, &got, NULL);
    CloseHandle(h);
    if (!ok || got < 2) return 0;

    DWORD start = 0;
    if (got >= 3 && (unsigned char)buf[0] == 0xEF &&
        (unsigned char)buf[1] == 0xBB && (unsigned char)buf[2] == 0xBF) {
        start = 3;
    }
    while (got > start && (buf[got - 1] == '\r' || buf[got - 1] == '\n' ||
                           buf[got - 1] == ' '  || buf[got - 1] == '\t')) {
        got--;
    }
    return (got - start == 2 && buf[start] == 'O' && buf[start + 1] == 'K');
}

static void write_update_progress(const wchar_t *stage)
{
    const wchar_t *path = NULL;
    for (int i = 1; i + 1 < g_argc; i++)
    {
        if (g_argv && g_argv[i] && g_argv[i + 1] && lstrcmpW(g_argv[i], L"--progress-file") == 0)
        {
            path = g_argv[i + 1];
            break;
        }
    }
    if (!path) return;
    HANDLE h = CreateFileW(path, FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE, NULL, OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
    if (h == INVALID_HANDLE_VALUE) return;
    SYSTEMTIME st;
    GetSystemTime(&st);
    wchar_t line[256];
    int n = wsprintfW(line, L"%04d-%02d-%02dT%02d:%02d:%02dZ stage=%s\n",
        st.wYear, st.wMonth, st.wDay, st.wHour, st.wMinute, st.wSecond, stage);
    DWORD written = 0;
    if (n > 0) WriteFile(h, line, (DWORD)(n * sizeof(wchar_t)), &written, NULL);
    CloseHandle(h);
}

static const char unpack_progress_ps1[] =
    "param([string]$DoneFile)\r\n"
    "Add-Type -AssemblyName System.Windows.Forms\r\n"
    "$f = New-Object System.Windows.Forms.Form\r\n"
    "$f.Text = \"Gannet Update\"\r\n"
    "$f.Width = 440\r\n"
    "$f.Height = 140\r\n"
    "$f.FormBorderStyle = \"FixedDialog\"\r\n"
    "$f.MaximizeBox = $false\r\n"
    "$f.MinimizeBox = $false\r\n"
    "$f.StartPosition = \"CenterScreen\"\r\n"
    "$f.TopMost = $true\r\n"
    "$l = New-Object System.Windows.Forms.Label\r\n"
    "$l.Text = \"Extracting Gannet files...\"\r\n"
    "$l.SetBounds(12, 16, 400, 22)\r\n"
    "$p = New-Object System.Windows.Forms.ProgressBar\r\n"
    "$p.Style = \"Marquee\"\r\n"
    "$p.MarqueeAnimationSpeed = 30\r\n"
    "$p.SetBounds(12, 46, 400, 22)\r\n"
    "$f.Controls.Add($l)\r\n"
    "$f.Controls.Add($p)\r\n"
    "$t = New-Object System.Windows.Forms.Timer\r\n"
    "$t.Interval = 250\r\n"
    "$t.Add_Tick({ if ($DoneFile -and (Test-Path -LiteralPath $DoneFile)) { $t.Stop(); $f.Close() } })\r\n"
    "$t.Start()\r\n"
    "[void]$f.ShowDialog()\r\n";

static int write_unpack_progress_script(const wchar_t *dir)
{
    if (!dir || !dir[0]) return 0;
    const wchar_t *suffix = L"\\unpack-progress.ps1";
    if (lstrlenW(dir) + lstrlenW(suffix) + 1 >= CAP) return 0;
    wchar_t path[CAP];
    setw(path, dir);
    addw(path, suffix, CAP);
    HANDLE h = CreateFileW(path, GENERIC_WRITE, 0, NULL, CREATE_ALWAYS,
                           FILE_ATTRIBUTE_NORMAL, NULL);
    if (h == INVALID_HANDLE_VALUE) return 0;
    DWORD total = (DWORD)(sizeof(unpack_progress_ps1) - 1);
    DWORD written = 0;
    BOOL ok = WriteFile(h, unpack_progress_ps1, total, &written, NULL);
    CloseHandle(h);
    return (ok && written == total) ? 1 : 0;
}

static void close_unpack_progress(const wchar_t *dir, PROCESS_INFORMATION *pi, int progressShown)
{
    if (!progressShown) return;
    wchar_t donePath[CAP];
    if (lstrlenW(dir) + 13 < CAP) {
        setw(donePath, dir);
        addw(donePath, L"\\unpack.done", CAP);
        HANDLE h = CreateFileW(donePath, GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
                               NULL, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
        if (h != INVALID_HANDLE_VALUE) CloseHandle(h);
    }
    if (WaitForSingleObject(pi->hProcess, 5000) == WAIT_TIMEOUT) {
        TerminateProcess(pi->hProcess, 0);
        WaitForSingleObject(pi->hProcess, 1000);
    }
    CloseHandle(pi->hThread);
    CloseHandle(pi->hProcess);
}

int WINAPI wWinMain(HINSTANCE hInst, HINSTANCE hPrev, PWSTR lpCmdLine, int nShow)
{
    (void)hInst; (void)hPrev; (void)lpCmdLine; (void)nShow;
    parse_args();
    static wchar_t temp[CAP], dir[CAP], zip[CAP], self[CAP];
    GetTempPathW(CAP, temp);
    SetCurrentDirectoryW(temp); /* never hold a CWD inside the install root during the swap */
    setw(dir, temp); addw(dir, L"gannet-payload-", CAP);
    DWORD pid = GetCurrentProcessId();
    wchar_t digits[16];
    int n = 0;
    DWORD tmp = pid;
    if (tmp == 0) digits[n++] = L'0';
    while (tmp > 0) { digits[n++] = (wchar_t)(L'0' + (tmp % 10)); tmp /= 10; }
    digits[n] = L'\0';
    for (int i = 0; i < n / 2; i++) {
        wchar_t t = digits[i]; digits[i] = digits[n - 1 - i]; digits[n - 1 - i] = t;
    }
    addw(dir, digits, CAP);
    setw(zip, dir); addw(zip, L"\\payload.zip", CAP);

    GetModuleFileNameW(NULL, self, CAP);
    CreateDirectoryW(dir, NULL);
    write_update_progress(L"unpacking");

    PROCESS_INFORMATION piProgress = {0};
    int progressShown = 0;
    if ((has_command_arg(L"--progress-file") || has_command_arg(L"--silent-with-progress") || has_command_arg(L"/silent-with-progress")) && write_unpack_progress_script(dir)) {
        static wchar_t psExe[CAP], psScript[CAP], doneFile[CAP], psCmd[CMDCAP];
        const wchar_t *psSuffix = L"\\WindowsPowerShell\\v1.0\\powershell.exe";
        UINT sysLen = GetSystemDirectoryW(psExe, CAP);
        if (sysLen > 0 && sysLen < CAP &&
            lstrlenW(psExe) + lstrlenW(psSuffix) + 1 < CAP &&
            lstrlenW(dir) + 21 < CAP) {
            addw(psExe, psSuffix, CAP);
            setw(psScript, dir); addw(psScript, L"\\unpack-progress.ps1", CAP);
            setw(doneFile, dir); addw(doneFile, L"\\unpack.done", CAP);

            setw(psCmd, L"powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File");
            addq(psCmd, psScript, CMDCAP);
            addw(psCmd, L" -DoneFile", CMDCAP);
            addq(psCmd, doneFile, CMDCAP);

            STARTUPINFOW siProgress;
            ZeroMemory(&siProgress, sizeof(siProgress));
            siProgress.cb = sizeof(siProgress);
            if (CreateProcessW(psExe, psCmd, NULL, NULL, FALSE, CREATE_NO_WINDOW,
                               NULL, NULL, &siProgress, &piProgress)) {
                progressShown = 1;
            }
        }
    }

    if (!write_payload_zip(self, zip)) {
        close_unpack_progress(dir, &piProgress, progressShown);
        delete_tree(dir);
        fail(L"Embedded payload is missing or corrupt.");
        ExitProcess(1);
    }

    static wchar_t tarcmd[CMDCAP], tar[CAP];
    setw(tarcmd, L"tar.exe -xf ");
    addq(tarcmd, zip, CMDCAP);
    addw(tarcmd, L" -C ", CMDCAP);
    addq(tarcmd, dir, CMDCAP);
    GetSystemDirectoryW(tar, CAP);
    addw(tar, L"\\tar.exe", CAP);
    int rc = spawn(tar, tarcmd, CREATE_NO_WINDOW);
    if (rc != 0) {
        close_unpack_progress(dir, &piProgress, progressShown);
        delete_tree(dir);
        fail(L"Payload extraction failed.");
        ExitProcess((UINT)(rc == -1 ? 1 : rc));
    }
    close_unpack_progress(dir, &piProgress, progressShown);
    write_update_progress(L"unpacked");

    static wchar_t instExe[CAP], instDll[CAP];
    setw(instExe, dir); addw(instExe, L"\\installer\\Gannet.Installer.exe", CAP);
    setw(instDll, dir); addw(instDll, L"\\installer\\Gannet.Installer.dll", CAP);
    if (!exists_w(instExe) || !exists_w(instDll)) {
        delete_tree(dir);
        fail(L"Unpacked payload is incomplete.");
        ExitProcess(1);
    }

    if (!has_usable_runtime(dir)) {
        static wchar_t psScript[CAP], psExe[CAP], workDir[CAP], runtimeDir[CAP];
        static wchar_t psCmd[CMDCAP];

        setw(psScript, dir);
        addw(psScript, L"\\installer\\runtime-provision.ps1", CAP);
        if (!exists_w(psScript)) {
            delete_tree(dir);
            fail(L"No usable .NET 10 Desktop runtime was found and the provisioning script is missing.");
            ExitProcess(1);
        }

        if (!resolve_provision_runtime_dir(runtimeDir, CAP)) {
            delete_tree(dir);
            fail(L"No usable .NET 10 Desktop runtime was found and LOCALAPPDATA could not be resolved.");
            ExitProcess(1);
        }

        setw(workDir, temp);
        addw(workDir, L"gannet-rtprov-", CAP);
        addw(workDir, digits, CAP);
        CreateDirectoryW(workDir, NULL);

        GetSystemDirectoryW(psExe, CAP);
        addw(psExe, L"\\WindowsPowerShell\\v1.0\\powershell.exe", CAP);

        setw(psCmd, L"powershell.exe -NoProfile -NonInteractive -Sta -ExecutionPolicy Bypass -File");
        addq(psCmd, psScript, CMDCAP);
        addw(psCmd, L" -WorkDir", CMDCAP);
        addq(psCmd, workDir, CMDCAP);
        addw(psCmd, L" -RuntimeDir", CMDCAP);
        addq(psCmd, runtimeDir, CMDCAP);
        addw(psCmd, L" -ShowProgress", CMDCAP);

        write_update_progress(L"runtime-downloading");
        rc = spawn(psExe, psCmd, CREATE_NO_WINDOW);
        int ok = (rc == 0 && read_result_ok(workDir));
        if (!ok) {
            delete_tree(dir);
            fail(L"No usable .NET 10 Desktop runtime was found and online provisioning failed. Check your internet connection or install .NET 10 Desktop Runtime, then retry.");
            ExitProcess(1);
        }
        if (!has_net10_desktop(runtimeDir)) {
            delete_tree(dir);
            fail(L"No usable .NET 10 Desktop runtime was found after provisioning. Please install .NET 10 Desktop Runtime manually and retry.");
            ExitProcess(1);
        }
        delete_tree(workDir);
        SetEnvironmentVariableW(L"DOTNET_ROOT", runtimeDir);
        write_update_progress(L"runtime-ready");
    }

    static wchar_t cmd[CMDCAP];
    setq(cmd, instExe, CMDCAP);
    addw(cmd, L" --payload-root ", CMDCAP);
    addq(cmd, dir, CMDCAP);
    parse_args();
    for (int i = 1; i < g_argc; i++) {
        if (g_argv && g_argv[i]) addq(cmd, g_argv[i], CMDCAP);
    }

    write_update_progress(L"launching-installer");
    rc = spawn(instExe, cmd, 0);
    delete_tree(dir);   /* do not leave extracted files in %TEMP% */
    ExitProcess((UINT)(rc == -1 ? 1 : rc));
}
#endif

static int has_command_arg(const wchar_t *name)
{
    if (!name || !g_argv) return 0;
    for (int i = 1; i < g_argc; i++) {
        if (g_argv[i] && lstrcmpW(g_argv[i], name) == 0) return 1;
    }
    return 0;
}
