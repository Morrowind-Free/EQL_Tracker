using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using EQLTracker.Core.Memory;

namespace EQLTracker.App.Platform;

public sealed record GameProcessInfo(int Pid, string ExePath, IntPtr MainWindowHandle, string Title);

public sealed class AccessDeniedException : Exception
{
    public AccessDeniedException(string message) : base(message) { }
}

/// <summary>
/// Strictly read-only Win32 process memory reader using PROCESS_VM_READ | PROCESS_QUERY_INFORMATION (0x0410).
/// Never opens with write access, never injects, and never sends input.
/// </summary>
public sealed class Win32ProcessMemory : IMemorySource, IDisposable
{
    private const uint ProcessVmRead = 0x0010;
    private const uint ProcessQueryInformation = 0x0400;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint ListModulesAll = 0x03;

    private IntPtr _handle;
    private bool _disposed;

    public int Pid { get; }
    public ulong ModuleBase { get; }
    public string ExePath { get; }
    public IntPtr MainWindowHandle { get; }

    private Win32ProcessMemory(IntPtr handle, int pid, ulong moduleBase, string exePath, IntPtr mainHwnd)
    {
        _handle = handle;
        Pid = pid;
        ModuleBase = moduleBase;
        ExePath = exePath;
        MainWindowHandle = mainHwnd;
    }

    public static IntPtr GetForegroundWindowHandle() => GetForegroundWindow();

    public static IReadOnlyList<GameProcessInfo> EnumerateClients()
    {
        var result = new List<GameProcessInfo>();
        foreach (int pid in GetAllPids())
        {
            IntPtr hProc = OpenProcess(ProcessQueryLimitedInformation, false, pid);
            if (hProc == IntPtr.Zero) continue;
            try
            {
                string path = QueryImagePath(hProc);
                if (path.EndsWith("\\eqgame.exe", StringComparison.OrdinalIgnoreCase))
                {
                    IntPtr hwnd = FindMainWindowForPid(pid);
                    string title = hwnd != IntPtr.Zero ? GetWindowTitle(hwnd) : "eqgame.exe";
                    result.Add(new GameProcessInfo(pid, path, hwnd, title));
                }
            }
            finally
            {
                CloseHandle(hProc);
            }
        }
        return result;
    }

    public static Win32ProcessMemory Open(GameProcessInfo info)
    {
        IntPtr handle = OpenProcess(ProcessVmRead | ProcessQueryInformation, false, info.Pid);
        if (handle == IntPtr.Zero)
        {
            int err = Marshal.GetLastWin32Error();
            if (err == 5)
                throw new AccessDeniedException("Access denied opening eqgame.exe (requires Administrator elevation).");
            throw new Win32Exception(err, $"Failed to open eqgame.exe (Win32 error {err}).");
        }

        try
        {
            ulong baseAddr = GetMainModuleBase(handle);
            return new Win32ProcessMemory(handle, info.Pid, baseAddr, info.ExePath, info.MainWindowHandle);
        }
        catch
        {
            CloseHandle(handle);
            throw;
        }
    }

    public bool IsProcessAlive()
    {
        if (_disposed || _handle == IntPtr.Zero) return false;
        return GetExitCodeProcess(_handle, out uint code) && code == 259; // STILL_ACTIVE
    }

    public bool TryRead(ulong address, Span<byte> buffer)
    {
        if (_disposed || _handle == IntPtr.Zero || buffer.IsEmpty)
            return false;

        unsafe
        {
            fixed (byte* p = buffer)
            {
                return ReadProcessMemory(_handle, (IntPtr)address, (IntPtr)p, (nuint)buffer.Length, out nuint read)
                       && read == (nuint)buffer.Length;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_handle != IntPtr.Zero)
        {
            CloseHandle(_handle);
            _handle = IntPtr.Zero;
        }
    }

    private static int[] GetAllPids()
    {
        int capacity = 1024;
        while (capacity <= 65536)
        {
            int[] pids = new int[capacity];
            if (!EnumProcesses(pids, pids.Length * sizeof(int), out int bytesReturned))
                return [];
            int count = bytesReturned / sizeof(int);
            if (count < capacity || capacity == 65536)
            {
                var result = new List<int>(count);
                for (int i = 0; i < count; i++)
                {
                    if (pids[i] != 0)
                        result.Add(pids[i]);
                }
                return [.. result];
            }
            capacity *= 2;
        }
        return [];
    }

    private static string QueryImagePath(IntPtr hProcess)
    {
        var sb = new StringBuilder(1024);
        int size = sb.Capacity;
        return QueryFullProcessImageNameW(hProcess, 0, sb, ref size) ? sb.ToString(0, size) : string.Empty;
    }

    private static ulong GetMainModuleBase(IntPtr hProcess)
    {
        IntPtr[] modules = new IntPtr[256];
        if (!EnumProcessModulesEx(hProcess, modules, modules.Length * IntPtr.Size, out int needed, ListModulesAll) || modules[0] == IntPtr.Zero)
        {
            int err = Marshal.GetLastWin32Error();
            if (err == 5)
                throw new AccessDeniedException("Access denied enumerating eqgame.exe modules.");
            throw new Win32Exception(err, $"EnumProcessModulesEx failed (Win32 error {err}).");
        }
        return (ulong)modules[0].ToInt64();
    }

    private static IntPtr FindMainWindowForPid(int targetPid)
    {
        const uint gwOwner = 4;
        IntPtr fallback = IntPtr.Zero;
        IntPtr topOwnerless = IntPtr.Zero;
        EnumWindows((hwnd, lParam) =>
        {
            if (!IsWindowVisible(hwnd)) return true;
            GetWindowThreadProcessId(hwnd, out uint pid);
            if ((int)pid == targetPid)
            {
                if (fallback == IntPtr.Zero) fallback = hwnd;
                if (GetWindow(hwnd, gwOwner) == IntPtr.Zero)
                {
                    topOwnerless = hwnd;
                    return false;
                }
            }
            return true;
        }, IntPtr.Zero);
        return topOwnerless != IntPtr.Zero ? topOwnerless : fallback;
    }

    private static string GetWindowTitle(IntPtr hwnd)
    {
        var sb = new StringBuilder(256);
        int len = GetWindowTextW(hwnd, sb, sb.Capacity);
        return len > 0 ? sb.ToString(0, len) : "eqgame.exe";
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress, IntPtr lpBuffer, nuint nSize, out nuint lpNumberOfBytesRead);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeProcess(IntPtr hProcess, out uint lpExitCode);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool EnumProcesses([Out] int[] lpidProcess, int cb, out int lpcbNeeded);

    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool EnumProcessModulesEx(IntPtr hProcess, [Out] IntPtr[] lphModule, int cb, out int lpcbNeeded, uint dwFilterFlag);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);
}
