namespace Scm.Cli;

internal sealed partial class SetupHost
{
    internal static string? HostArchitecture => null;
    internal const string DevelopmentPython = "python3";

    internal static string SelectNetwork() => throw new PlatformNotSupportedException();
    internal static void ConfigureDns(string realm, string address) => throw new PlatformNotSupportedException();
}
