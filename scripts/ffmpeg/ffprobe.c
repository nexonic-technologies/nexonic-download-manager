/* ffprobe: starts the FFmpeg program in the same folder as ffprobe, with the same arguments, input and output.
 * The two programs share one copy of FFmpeg this way (see one_program in scripts/build-ffmpeg.sh). */
#define MARK "NDM_RUN_FFPROBE"

#ifdef _WIN32
#include <wchar.h>
#include <windows.h>

int main(void)
{
    static wchar_t path[32768];
    DWORD n = GetModuleFileNameW(NULL, path, 32700), code = 1;
    wchar_t *slash;
    STARTUPINFOW si;
    PROCESS_INFORMATION pi;
    HANDLE job;
    JOBOBJECT_EXTENDED_LIMIT_INFORMATION limit;

    if (!n || n >= 32700 || !(slash = wcsrchr(path, L'\\'))) return 1;
    wcscpy(slash + 1, L"ffmpeg.exe");
    SetEnvironmentVariableA(MARK, "1");
    ZeroMemory(&si, sizeof(si));
    GetStartupInfoW(&si);
    /* Stopping this program stops the one it started. */
    job = CreateJobObjectW(NULL, NULL);
    ZeroMemory(&limit, sizeof(limit));
    limit.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
    if (job) SetInformationJobObject(job, JobObjectExtendedLimitInformation, &limit, sizeof(limit));
    if (!CreateProcessW(path, GetCommandLineW(), NULL, NULL, TRUE, CREATE_SUSPENDED, NULL, NULL, &si, &pi)) return 1;
    if (job) AssignProcessToJobObject(job, pi.hProcess);
    ResumeThread(pi.hThread);
    WaitForSingleObject(pi.hProcess, INFINITE);
    GetExitCodeProcess(pi.hProcess, &code);
    return (int)code;
}
#else
#define _GNU_SOURCE
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>
#ifdef __APPLE__
#include <mach-o/dyld.h>
#include <stdint.h>
#endif

int main(int argc, char **argv)
{
    static char path[8192];
    char *name;
#ifdef __APPLE__
    uint32_t size = sizeof(path) - 32;
    if (_NSGetExecutablePath(path, &size)) return 1;
#else
    ssize_t n = readlink("/proc/self/exe", path, sizeof(path) - 32);
    if (n <= 0) return 1;
    path[n] = 0;
#endif
    (void)argc;
    if (!(name = strrchr(path, '/'))) return 1;
    /* Android keeps programs as lib….so files. */
    strcpy(name + 1, strncmp(name + 1, "lib", 3) ? "ffmpeg" : "libffmpeg.so");
    setenv(MARK, "1", 1);
    execv(path, argv);
    perror(path);
    return 1;
}
#endif
