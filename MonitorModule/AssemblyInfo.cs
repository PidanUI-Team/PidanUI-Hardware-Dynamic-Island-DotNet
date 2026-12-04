using System.Reflection;
using System.Runtime.Versioning;

// 版本在此集中维护；1.0.* 由编译器按构建时间填充 Build/Revision，便于升级识别。
[assembly: AssemblyVersion("1.0.*")]
[assembly: AssemblyFileVersion("1.0.*")]

// 采样实现依赖 Windows 系统 API，显式声明平台避免调用方误判。
[assembly: SupportedOSPlatform("windows")]
