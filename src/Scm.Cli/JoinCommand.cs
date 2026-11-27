using System.ComponentModel;
using System.Text.Json;
using System.Text.RegularExpressions;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Scm.Cli;

internal sealed class JoinOptions : CommandSettings
{
    [CommandOption("--kit <PATH>"), Description("Папка з файлом school.json. Початкове значення — поточна папка.")]
    public string Kit { get; init; } = ".";
}

internal sealed class JoinCommand : Command<JoinOptions>
{
    public override int Execute(CommandContext context, JoinOptions settings, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitOperatingSystem)
            throw new PlatformNotSupportedException("Команда join призначена для учнівського ПК з Windows x64.");
        var kit = Path.GetFullPath(settings.Kit);
        using var profile = JsonDocument.Parse(File.ReadAllText(Path.Combine(kit, "school.json")));
        string Field(string name) => profile.RootElement.GetProperty(name).GetString() ?? throw new InvalidDataException(name);
        var msi = Field("msi");
        if (!Regex.IsMatch(msi, @"^ScmAgent-\d+\.\d+\.\d+-x64\.msi$") ||
            Host.Hash(Path.Combine(kit, msi)) != Field("agentSha256") ||
            Host.Hash(Path.Combine(kit, "school-ca.cer")) != Field("caSha256"))
            throw new InvalidDataException("Комплект учнівського ПК пошкоджено. Отримайте його в адміністратора.");
        AnsiConsole.WriteLine($"Комп’ютер {Environment.MachineName}, домен {Field("realm")}, сервер {Field("address")}. Відбиток SHA-256 сертифіката: {Field("caSha256")}");
        if (!AnsiConsole.Confirm("Це комплект від адміністратора вашої школи. Приєднати цей ПК?", false)) return 1;
        Host.PowerShell("join.ps1", false, ("SCM_KIT", kit));
        return 0;
    }
}
