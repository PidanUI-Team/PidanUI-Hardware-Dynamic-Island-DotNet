using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SkipUACService;

internal static partial class InteractiveLauncher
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
            linkedToken = new SafeAccessTokenHandle(handle);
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

    private static unsafe bool StartProcess(SafeAccessTokenHandle token, string executable, out string error)
    {
        IntPtr application = Marshal.StringToHGlobalUni(executable);
        IntPtr commandLine = Marshal.StringToHGlobalUni($"\"{executable}\"");
        IntPtr workingDirectory = Marshal.StringToHGlobalUni(
            Path.GetDirectoryName(executable) ?? AppContext.BaseDirectory);
        IntPtr desktop = Marshal.StringToHGlobalUni(@"winsta0\default");
        NativeMethods.StartupInfo startup = new()
        {
            cb = sizeof(NativeMethods.StartupInfo),
            lpDesktop = (char*)desktop,
        };
        NativeMethods.ProcessInformation process = new();
        try
        {
            bool started = NativeMethods.CreateProcessAsUser(
                token, (char*)application, (char*)commandLine, IntPtr.Zero, IntPtr.Zero, false,
                NativeMethods.CreateUnicodeEnvironment, IntPtr.Zero, (char*)workingDirectory,
                ref startup, out process);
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
            Marshal.FreeHGlobal(application);
            Marshal.FreeHGlobal(commandLine);
            Marshal.FreeHGlobal(workingDirectory);
            Marshal.FreeHGlobal(desktop);
        }
    }

    private static unsafe partial class NativeMethods
    {
        public const uint TokenLinkedToken = 19;
        public const uint CreateUnicodeEnvironment = 0x00000400;

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
        internal static partial int WTSGetActiveConsoleSessionId();

        [LibraryImport("wtsapi32.dll", SetLastError = true)]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool WTSQueryUserToken(int sessionId, out SafeAccessTokenHandle token);

        [LibraryImport("advapi32.dll", SetLastError = true)]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool GetTokenInformation(
            SafeAccessTokenHandle token, uint informationClass, IntPtr information,
            int informationLength, out int returnLength);

        [LibraryImport("advapi32.dll", EntryPoint = "CreateProcessAsUserW", SetLastError = true,
            StringMarshalling = StringMarshalling.Utf16)]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool CreateProcessAsUser(
            SafeAccessTokenHandle token, char* applicationName, char* commandLine,
            IntPtr processAttributes, IntPtr threadAttributes, [MarshalAs(UnmanagedType.Bool)] bool inheritHandles,
            uint creationFlags, IntPtr environment, char* currentDirectory,
            ref StartupInfo startupInfo, out ProcessInformation processInformation);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool CloseHandle(IntPtr handle);

        [StructLayout(LayoutKind.Sequential)]
        internal struct StartupInfo
        {
            public int cb;
            public char* lpReserved;
            public char* lpDesktop;
            public char* lpTitle;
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
        internal struct ProcessInformation
        {
            public IntPtr hProcess;
            public IntPtr hThread;
            public int dwProcessId;
            public int dwThreadId;
        }
    }
}
