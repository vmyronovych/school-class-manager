using System.ComponentModel;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Spectre.Console;

namespace Scm.Cli;

internal sealed class SetupChecks
{
    private sealed record Finding(string Level, string Name, string Detail);
    private readonly List<Finding> findings = [];
    internal bool Existing { get; private set; }
    internal bool HyperV { get; private set; }
    internal bool Blocked => findings.Exists(f => f.Level == "error");
    internal bool HasWarnings => findings.Exists(f => f.Level == "warn");

    private void Add(string level, string name, string detail) => findings.Add(new(level, name, detail));

    // Each probe is independent. A missing tool or unavailable OS API must not hide other results.
    private void Probe(string name, string failure, Action check, bool required = true)
    {
        try { check(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or Win32Exception or JsonException or KeyNotFoundException or TimeoutException or NetworkInformationException)
        {
            Add(required ? "error" : "warn", name, failure + " " + ex.Message);
        }
    }

    internal static string? HostArchitecture => (OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(), RuntimeInformation.OSArchitecture) switch
    {
        (true, _, Architecture.X64) => "amd64",
        (_, true, Architecture.Arm64) => "arm64",
        _ => null
    };

    internal void InspectBundle(string bundle, string digest, string windowsCli, string arch)
    {
        bool compatible = arch == HostArchitecture && HostArchitecture is not null;
        Add(compatible ? "ok" : "error", "Комплект для хоста", compatible ? arch : "Візьміть комплект win-x64 для Windows x64 або osx-arm64 для Mac з Apple silicon.");
        Probe("Серверний архів", "Розпакуйте повний комплект.", () =>
        {
            bool valid = digest.Length == 64 && Host.Hash(bundle) == digest;
            Add(valid ? "ok" : "error", "Серверний архів", valid ? "SHA-256 збігається." : "Контрольна сума відрізняється. Розпакуйте комплект знову.");
        });
        bool exe = File.Exists(windowsCli);
        Add(exe ? "ok" : "error", "CLI для учнівського ПК", exe ? "scm.exe є в комплекті." : "Бракує scm.exe. Розпакуйте комплект повністю.");
    }

    internal void InspectHost(string instance)
    {
        if (HostArchitecture is null)
            Add("error", "Платформа хоста", "Для розгортання VM потрібен Windows x64 або Mac з Apple silicon.");
        bool listed = false;
        Probe("Multipass", "Установіть Multipass, перевірте його службу й доступ до неї.", () =>
        {
            using var list = JsonDocument.Parse(Read("multipass", "list", "--format", "json"));
            Existing = list.RootElement.GetProperty("list").EnumerateArray().Any(vm => vm.GetProperty("name").GetString() == instance);
            listed = true;
            Add("ok", "Multipass", Existing ? $"VM {instance} уже є." : $"VM {instance} ще не створено.");
            if (!Existing && instance != "school-server") Add("error", "Назва VM", "Для нової VM використайте school-server.");
        });

        if (OperatingSystem.IsWindows())
        {
            Probe("Драйвер Multipass", "Перевірте драйвер у Multipass.", () =>
            {
                var driver = Read("multipass", "get", "local.driver");
                HyperV = driver == "hyperv";
                Add(HyperV ? "ok" : Existing ? "warn" : "error", "Драйвер Multipass", HyperV ? "Hyper-V." :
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
                        || (!HyperV && f.Name is "Hyper-V" or "Права адміністратора"))) Add("warn", f.Name, f.Detail);
                    else findings.Add(f);
                }
            });
        }
        else if (OperatingSystem.IsMacOS())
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

    internal void Print()
    {
        var table = new Table().AddColumn("Стан").AddColumn("Перевірка").AddColumn("Результат");
        foreach (var f in findings)
            table.AddRow(f.Level switch { "error" => "[red]Блокує[/]", "warn" => "[yellow]Увага[/]", _ => "[green]Готово[/]" },
                Markup.Escape(f.Name), Markup.Escape(f.Detail));
        AnsiConsole.Write(table);
        if (Blocked) AnsiConsole.WriteLine("Усуньте блокувальні проблеми та повторіть scm setup.");
    }

    private static string Read(string tool, params string[] args)
    {
        var info = new ProcessStartInfo(tool) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new IOException(tool);
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(30000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("Перевірка тривала понад 30 секунд.");
        }
        if (process.ExitCode != 0)
            throw new InvalidOperationException(stderr.GetAwaiter().GetResult().Trim() is { Length: > 0 } message ? message : $"Код {process.ExitCode}.");
        return stdout.GetAwaiter().GetResult().Trim();
    }
}
