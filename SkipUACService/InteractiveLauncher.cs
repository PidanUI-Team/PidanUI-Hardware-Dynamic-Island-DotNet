using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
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
        nint buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (!NativeMethods.GetTokenInformation(token, NativeMethods.TokenLinkedToken, buffer, size, out _))
            {
                return false;
            }
            nint handle = Marshal.ReadIntPtr(buffer);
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
        NativeMethods.GetTokenInformation(token, NativeMethods.TokenLinkedToken, nint.Zero, 0, out int size);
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
        string workingDirectory = Path.GetDirectoryName(executable) ?? AppContext.BaseDirectory;

        bool started = NativeMethods.CreateProcessAsUser(
            token, executable, commandLine, nint.Zero, nint.Zero, false,
            NativeMethods.CreateUnicodeEnvironment, nint.Zero, workingDirectory,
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

    private static partial class NativeMethods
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
            SafeAccessTokenHandle token, uint informationClass, nint information,
            int informationLength, out int returnLength);

        // STARTUPINFO 含字符串字段，这里保留运行时封送，避免手写指针管理。
#pragma warning disable SYSLIB1054
        [DllImport("advapi32.dll", EntryPoint = "CreateProcessAsUserW", SetLastError = true,
            CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CreateProcessAsUser(
            SafeAccessTokenHandle token, string applicationName, string commandLine,
            nint processAttributes, nint threadAttributes, [MarshalAs(UnmanagedType.Bool)] bool inheritHandles,
            uint creationFlags, nint environment, string currentDirectory,
            ref StartupInfo startupInfo, out ProcessInformation processInformation);
#pragma warning restore SYSLIB1054

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool CloseHandle(nint handle);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct StartupInfo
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
            public nint lpReserved2;
            public nint hStdInput;
            public nint hStdOutput;
            public nint hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct ProcessInformation
        {
            public nint hProcess;
            public nint hThread;
            public int dwProcessId;
            public int dwThreadId;
        }
    }
}
