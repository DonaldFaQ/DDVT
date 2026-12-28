using System.Reflection;

namespace DDVT.Toolset;

internal static class DdvtVersion
{
    internal static Version Value { get; } = typeof(DdvtVersion).Assembly.GetName().Version
        ?? throw new InvalidOperationException("The DDVT assembly version is unavailable.");
    internal static string Display => Value.ToString(3);
    internal static string ProductName => "DDVT-Toolset " + Display;
}