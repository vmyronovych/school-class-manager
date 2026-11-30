using System.Runtime.InteropServices;
using System.Text.Json;

namespace Scm.Cli;

internal sealed partial class SetupHost
{
    private bool hyperV;
    internal static string? HostArchitecture => RuntimeInformation.OSArchitecture == Architecture.X64 ? "amd64" : null;
    internal const string DevelopmentPython = "python";

    internal static string SelectNetwork() => Host.PowerShell("network.ps1", true);

    partial void ConfigureVmStartup(string instance)
    {
        if (hyperV) Host.PowerShell("vm-start.ps1", false, ("SCM_INSTANCE", instance));
    }

    internal static void ConfigureDns(string realm, string address) =>
        Host.PowerShell("panel-dns.ps1", false, ("SCM_REALM", realm), ("SCM_ADDRESS", address));

    partial void InspectPlatform(bool listed)
    {
        Probe("Драйвер Multipass", "Перевірте драйвер у Multipass.", () =>
        {
            var driver = Read("multipass", "get", "local.driver");
            hyperV = driver == "hyperv";
            Add(hyperV ? "ok" : Existing ? "warn" : "error", "Драйвер Multipass", hyperV ? "Hyper-V." :
                $"Поточний драйвер — {driver}. Для нового сервера виберіть Hyper-V.");
        });
        Probe("Перевірки Windows", "Не вдалося прочитати параметри Windows.", () =>
        {
            var powershell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
            var source = "$ErrorActionPreference='Stop'\n[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)\n" + Host.Resource("check-host.ps1");
            var encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(source));
            var rows = JsonSerializer.Deserialize<Finding[]>(Read(powershell, "-NoProfile", "-NonInteractive", "-EncodedCommand", encoded))
                ?? throw new InvalidDataException("Порожній звіт.");
            foreach (var f in rows)
            {
                // Existing VMs on other drivers do not use the Hyper-V management commands.
                if (Existing && f.Level == "error" && (f.Name == "Мережа нової VM"
                    || (!hyperV && f.Name is "Hyper-V" or "Права адміністратора"))) Add("warn", f.Name, f.Detail);
                else findings.Add(f);
            }
        });
    }
}
