using System.ComponentModel;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Text.Json;
using Spectre.Console;

namespace Scm.Cli;

internal sealed partial class SetupHost
{
    private sealed record Finding(string Level, string Name, string Detail);
    private readonly List<Finding> findings = [];
    internal bool Existing { get; private set; }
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

        InspectPlatform(listed);
    }

    internal void StartExistingVm(string instance)
    {
        if (Existing) Host.Run("multipass", false, "start", instance);
        ConfigureVmStartup(instance);
    }

    partial void ConfigureVmStartup(string instance);
    partial void InspectPlatform(bool listed);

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
