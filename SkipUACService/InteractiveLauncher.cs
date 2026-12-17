using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SkipUACService;

internal static class InteractiveLauncher
{
    public static bool TryLaunch(out string error)
    {
        ServiceSettings settings = ServiceSettings.Load();
        if (!settings.Enabled)
        {
            error = "免 UAC 启动服务未启用";
            return false;
        }
        if (string.IsNullOrWhiteSpace(settings.ExecutablePath) || !File.Exists(settings.ExecutablePath))
        {
            error = "未配置有效的灵动岛程序路径";
            return false;
        }

        int sessionId = NativeMethods.WTSGetActiveConsoleSessionId();
        if (sessionId == unchecked((int)0xFFFFFFFF))
        {
            error = "当前没有活动的控制台会话";
            return false;
        }
        if (!NativeMethods.WTSQueryUserToken(sessionId, out SafeAccessTokenHandle userToken))
        {
            error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
            return false;
        }

        using (userToken)
        {
            // WTS 返回的可能只是 UAC 筛选令牌，优先使用关联的完整管理员令牌。
            if (TryGetLinkedToken(userToken, out SafeAccessTokenHandle? linkedToken) && linkedToken is not null)
            {
                using (linkedToken)
                {
                    return StartProcess(linkedToken, settings.ExecutablePath, out error);
                }
            }
            return StartProcess(userToken, settings.ExecutablePath, out error);
        }
    }

    private static bool TryGetLinkedToken(SafeAccessTokenHandle token, out SafeAccessTokenHandle? linkedToken)
    {
        linkedToken = null;
        int size = GetTokenInformationLength(token);
        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (!NativeMethods.GetTokenInformation(token, NativeMethods.TokenLinkedToken, buffer, size, out _))
            {
                return false;
            }
            IntPtr handle = Marshal.ReadIntPtr(buffer);
            linkedToken = new SafeAccessTokenHandle((IntPtr)handle);
            return true;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static int GetTokenInformationLength(SafeAccessTokenHandle token)
    {
        NativeMethods.GetTokenInformation(token, NativeMethods.TokenLinkedToken, IntPtr.Zero, 0, out int size);
        return size;
    }

    private static bool StartProcess(SafeAccessTokenHandle token, string executable, out string error)
    {
        NativeMethods.StartupInfo startup = new()
        {
            cb = Marshal.SizeOf<NativeMethods.StartupInfo>(),
            lpDesktop = @"winsta0\default",
        };
        NativeMethods.ProcessInformation process = new();
        string commandLine = $"\"{executable}\"";
        IntPtr commandBuffer = Marshal.StringToHGlobalUni(commandLine);
        try
        {
            bool started = NativeMethods.CreateProcessAsUser(
                token, executable, commandBuffer, IntPtr.Zero, IntPtr.Zero, false,
                NativeMethods.CREATE_UNICODE_ENVIRONMENT, IntPtr.Zero,
                Path.GetDirectoryName(executable) ?? AppContext.BaseDirectory, ref startup, out process);
            if (!started)
            {
                error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
                return false;
            }
            NativeMethods.CloseHandle(process.hProcess);
            NativeMethods.CloseHandle(process.hThread);
            error = string.Empty;
            return true;
        }
        finally
        {
            Marshal.FreeHGlobal(commandBuffer);
        }
    }

    private static class NativeMethods
    {
        public const uint TokenLinkedToken = 19;
        public const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern int WTSGetActiveConsoleSessionId();

        [DllImport("wtsapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool WTSQueryUserToken(int sessionId, out SafeAccessTokenHandle token);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetTokenInformation(
            SafeAccessTokenHandle token, uint informationClass, IntPtr information,
            int informationLength, out int returnLength);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CreateProcessAsUser(
            SafeAccessTokenHandle token, string applicationName, IntPtr commandLine,
            IntPtr processAttributes, IntPtr threadAttributes, bool inheritHandles,
            uint creationFlags, IntPtr environment, string currentDirectory,
            ref StartupInfo startupInfo, out ProcessInformation processInformation);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseHandle(IntPtr handle);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct StartupInfo
        {
            public int cb;
            public string? lpReserved;
            public string? lpDesktop;
            public string? lpTitle;
            public int dwX;
            public int dwY;
            public int dwXSize;
            public int dwYSize;
            public int dwXCountChars;
            public int dwYCountChars;
            public int dwFillAttribute;
            public int dwFlags;
            public short wShowWindow;
            public short cbReserved2;
            public IntPtr lpReserved2;
            public IntPtr hStdInput;
            public IntPtr hStdOutput;
            public IntPtr hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct ProcessInformation
        {
            public IntPtr hProcess;
            public IntPtr hThread;
            public int dwProcessId;
            public int dwThreadId;
        }
    }
}
