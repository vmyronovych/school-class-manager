using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Spectre.Console;

namespace Scm.Cli;

internal sealed partial class SetupHost
{
    internal static string? HostArchitecture => RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : null;
    internal const string DevelopmentPython = "python3";

    internal static string SelectNetwork()
    {
        using var networks = JsonDocument.Parse(Host.Run("multipass", true, "networks", "--format", "json"));
        var names = networks.RootElement.GetProperty("list").EnumerateArray().Select(n => n.GetProperty("name").GetString()!);
        return AnsiConsole.Prompt(new SelectionPrompt<string>().Title("Мережа шкільного класу").AddChoices(names));
    }

    internal static void ConfigureDns(string realm, string address) =>
        Host.Run("/usr/bin/sudo", false, "-p",
            "Щоб налаштувати DNS, введіть пароль для входу на Mac під іменем «%p». Введення приховано: ",
            "/bin/sh", "-c", Host.Resource("panel-dns.sh"), "panel-dns", realm, address);

    partial void InspectPlatform(bool listed)
    {
        Probe("Мережа", "Перевірте активне підключення.", () =>
        {
            var active = NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up
                && n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211
                && n.GetIPProperties().UnicastAddresses.Any(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork));
            var names = string.Join(", ", active.Select(n => n.Name));
            Add(names.Length > 0 ? "ok" : "warn", "Мережа", names.Length > 0 ? $"Активні інтерфейси IPv4: {names}." : "Перевірте підключення до мережі класу.");
        }, false);
        Probe("Сон від мережі", "Перевірте налаштування живлення macOS.", () =>
        {
            var power = Read("/usr/bin/pmset", "-g", "custom");
            var ac = Regex.Match(power, @"(?m)^AC Power:\s*\n((?:[ \t]+[^\n]*(?:\n|$))*)");
            var value = Regex.Match(ac.Groups[1].Value, @"(?m)^\s*sleep\s+(\d+)\b");
            Add(value.Success && value.Groups[1].Value == "0" ? "ok" : "warn", "Сон від мережі",
                !value.Success ? "Перевірте таймер сну в macOS." : value.Groups[1].Value == "0" ? "Таймер сну вимкнено." : $"Сон через {value.Groups[1].Value} хв. Вимкніть його на час роботи сервера.");
        }, false);
        Probe("Диск хоста", "Перевірте запас місця для диска VM.", () =>
        {
            var disk = new DriveInfo("/System/Volumes/Data");
            var gib = disk.AvailableFreeSpace >> 30;
            Add(gib < 64 ? "warn" : "ok", "Диск хоста", $"На томі даних macOS вільно {gib} ГіБ. Якщо сховище Multipass перенесено, перевірте його том окремо.");
        }, false);
        if (listed && !Existing)
            Probe("Мережі Multipass", "Перевірте доступні мережі для нової VM.", () =>
            {
                using var networks = JsonDocument.Parse(Read("multipass", "networks", "--format", "json"));
                bool available = networks.RootElement.GetProperty("list").GetArrayLength() > 0;
                Add(available ? "ok" : "error", "Мережі Multipass", available ? "Є мережа для вибору." : "Підключіть мережевий адаптер для VM.");
            });
    }
}
