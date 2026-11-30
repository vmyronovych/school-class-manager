using System.Diagnostics;
using System.ComponentModel;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Scm.Cli;

internal sealed class SetupOptions : CommandSettings
{
    [CommandOption("--check"), Description("Перевірити передумови й завершити роботу.")]
    public bool CheckOnly { get; init; }

    [CommandOption("--instance <NAME>"), Description("Назва VM у Multipass.")]
    public string Instance { get; init; } = "school-server";
}

internal sealed class SetupCommand : Command<SetupOptions>
{
    private static string Ask(string title, string pattern, string? suggestion = null, string? configured = null)
    {
        var prompt = new TextPrompt<string>(title).Validate(x =>
        {
            if (!Regex.IsMatch(x, pattern, RegexOptions.CultureInvariant))
                return ValidationResult.Error("Перевірте формат значення.");
            if (configured is not null && !string.Equals(x, configured, StringComparison.OrdinalIgnoreCase))
                return ValidationResult.Error(Markup.Escape($"У конфігурації сервера вказано {configured}. Натисніть Enter, щоб прийняти це ім’я."));
            return ValidationResult.Success();
        });
        suggestion = configured ?? suggestion;
        if (suggestion is not null) prompt.DefaultValue(suggestion);
        return AnsiConsole.Prompt(prompt);
    }

    private static string Mp(bool capture, params string[] args) => Host.Run("multipass", capture, args);

    private static int RunFromCheckout(string version, string architecture, string instance)
    {
        var root = new DirectoryInfo(Environment.CurrentDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "deploy", "dev-setup.py")))
            root = root.Parent;
        if (root is null)
            throw new InvalidOperationException("Запустіть команду з клону репозиторію School Class Manager.");

        var archive = Path.Combine(root.FullName, "out", $"scm-{version}-{architecture}.tar.gz");
        if (!File.Exists(archive) || !File.Exists(archive + ".sha256"))
            throw new FileNotFoundException($"Для встановлення потрібні {archive} та файл .sha256 поруч. Як зібрати архів, описано в docs/development.md.");

        AnsiConsole.WriteLine($"Готую комплект для встановлення з {Path.GetFileName(archive)}.");
        var python = SetupHost.DevelopmentPython;
        var start = new ProcessStartInfo(python) { UseShellExecute = false };
        foreach (var arg in new[] { Path.Combine(root.FullName, "deploy", "dev-setup.py"), archive, "--instance", instance })
            start.ArgumentList.Add(arg);
        try
        {
            using var process = Process.Start(start) ?? throw new IOException(python);
            process.WaitForExit();
            return process.ExitCode;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 2)
        {
            throw new InvalidOperationException($"Для підготовки комплекту встановіть Python 3.11 або новіший. Команда {python} має бути доступна в терміналі.", ex);
        }
    }

    public override int Execute(CommandContext context, SetupOptions settings, CancellationToken cancellationToken)
    {
        var instance = settings.Instance;
        if (!Regex.IsMatch(instance, @"^[a-z][a-z0-9-]{0,60}[a-z0-9]$") || instance == "primary")
            throw new ArgumentException("Укажіть назву окремої VM у Multipass.");
        var arch = Host.Metadata("BundleArchitecture");
        var digest = Host.Metadata("BundleHash");
        var version = typeof(SetupCommand).Assembly.GetName().Version!.ToString(3);
        var bundle = Path.Combine(AppContext.BaseDirectory, $"scm-{version}-{arch}.tar.gz");
        var windowsCli = Path.Combine(AppContext.BaseDirectory, "scm.exe");
        var checks = new SetupHost();
        bool sourceBuild = arch.Length == 0 && digest.Length == 0 && Host.Metadata("AgentHash").Length == 0;
        if (sourceBuild && !settings.CheckOnly && SetupHost.HostArchitecture is string hostArch)
            return RunFromCheckout(version, hostArch, instance);
        if (!sourceBuild)
            checks.InspectBundle(bundle, digest, windowsCli, arch);
        checks.InspectHost(instance);
        checks.Print();
        if (checks.Blocked) return 1;
        if (settings.CheckOnly) return 0;
        if (checks.HasWarnings && !AnsiConsole.Confirm("Продовжити з попередженнями?", false)) return 1;
        if (!checks.Existing)
        {
            if (instance != "school-server") throw new InvalidOperationException("Для нового сервера використайте назву school-server.");
            if (!AnsiConsole.Confirm("Створити Ubuntu VM для школи?", false)) return 1;
            var network = SetupHost.SelectNetwork();
            var disk = AnsiConsole.Prompt(new TextPrompt<int>("Обсяг диска VM у ГіБ").DefaultValue(64).Validate(n => n >= 16));
            Mp(false, "launch", "24.04", "--name", instance, "--network", network, "--cpus", "2", "--memory", "4G",
                "--disk", FormattableString.Invariant($"{disk}G"));
        }
        checks.StartExistingVm(instance);

        string Guest(bool capture, params string[] args) => Mp(capture, ["exec", instance, "--", .. args]);
        if (Guest(true, "hostname", "-s") != "school-server" || Guest(true, "dpkg", "--print-architecture") != arch)
            throw new InvalidOperationException("Перевірте ім’я хоста school-server та архітектуру комплекту.");
        using var links = JsonDocument.Parse(Guest(true, "ip", "-j", "address"));
        using var siteInfo = JsonDocument.Parse(Guest(true, "sudo", "python3", "-c", Host.Resource("inspect-site.py")));
        var site = siteInfo.RootElement;
        var provisioned = site.GetProperty("provisioned").GetBoolean();
        var address = ServerAddressPrompt.Select(links.RootElement, site);
        string? Stored(string key) => site.TryGetProperty(key, out var property) ? property.GetString() : null;
        var configuredRealm = Stored("realm")?.ToLowerInvariant();
        var configuredDomain = Stored("domain")?.ToUpperInvariant();
        if (provisioned)
            AnsiConsole.WriteLine($"На сервері вже налаштовано домен {configuredRealm} ({configuredDomain}). Натискайте Enter, щоб прийняти його імена.");
        var realm = Ask("Повне ім’я шкільного домену", @"^(?=.{1,240}$)(?:[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?\.)+[a-zA-Z][a-zA-Z0-9-]*$",
            configured: configuredRealm).ToLowerInvariant();
        var domain = Ask("Коротке ім’я домену", "^[A-Za-z][A-Za-z0-9-]{0,14}$", "SCHOOL", configuredDomain).ToUpperInvariant();

        bool ValidDns(string? value) => IPAddress.TryParse(value, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork
            && ip.ToString() == value && !IPAddress.IsLoopback(ip) && value != "0.0.0.0" && value != address;
        var configuredDns = Stored("dns_forwarder");
        var dnsPrompt = new TextPrompt<string>("IPv4-адреса чинного сервера DNS школи");
        if (ValidDns(configuredDns))
            dnsPrompt.DefaultValue(configuredDns!);
        var dns = AnsiConsole.Prompt(dnsPrompt.Validate(x =>
        {
            if (!ValidDns(x)) return ValidationResult.Error("Укажіть IPv4-адресу зовнішнього для домену сервера DNS.");
            if (ValidDns(configuredDns) && configuredDns != x)
                return ValidationResult.Error($"Поточна конфігурація використовує {configuredDns}. Натисніть Enter, щоб прийняти цю адресу.");
            return ValidationResult.Success();
        }));
        AnsiConsole.WriteLine("Administrator керує доменом. Для роботи з учнями у вебпанелі вчитель входить під власним логіном.");
        AnsiConsole.WriteLine("Укажіть логін чинного вчителя або виберіть вільний. Для вільного логіна майстер після підтвердження попросить задати пароль і створить обліковий запис.");
        var teacher = Ask("Логін учителя для входу у вебпанель", @"^[a-z][a-z0-9._-]{0,19}$", provisioned ? Stored("teacher") : "teacher01");
        var action = provisioned ? $"Продовжити налаштування панелі для домену {realm}?" : $"Налаштувати домен {realm} на цій VM?";
        if (!AnsiConsole.Confirm(Markup.Escape($"Адресу {address} закріплено за VM. {action}"), false)) return 1;

        var remote = Guest(true, "mktemp", "-d", "/tmp/scm-setup.XXXXXXXXXX");
        if (!Regex.IsMatch(remote, "^/tmp/scm-setup[.][A-Za-z0-9]{10}$")) throw new InvalidDataException("Невідомий шлях у VM.");
        var local = Directory.CreateTempSubdirectory("scm-setup-");
        string kit;
        string caHash;
        try
        {
            var script = Path.Combine(local.FullName, "setup.py");
            File.WriteAllText(script, Host.Resource("setup.py"));
            Mp(false, "transfer", bundle, $"{instance}:{remote}/release.tar.gz");
            Mp(false, "transfer", script, $"{instance}:{remote}/setup.py");
            Guest(false, "sudo", "python3", remote + "/setup.py", remote + "/release.tar.gz", digest, realm, domain, address, dns, teacher);
            var share = $"/var/lib/samba/sysvol/{realm}/scripts/scm";
            var msi = $"ScmAgent-{version}-x64.msi";
            Guest(false, "sudo", "install", "-m", "0644", share + "/" + msi, remote + "/" + msi);
            Guest(false, "sudo", "openssl", "x509", "-in", "/etc/scm-panel/lab-ca.crt", "-outform", "der", "-out", remote + "/school-ca.cer");
            Guest(false, "sudo", "chmod", "0644", remote + "/school-ca.cer");
            Guest(false, "curl", "--noproxy", "*", "--fail", "--silent", "--show-error", "--max-time", "10",
                "-o", remote + "/public.cer", $"http://{address}:8080/school-ca.cer");
            Guest(false, "cmp", remote + "/school-ca.cer", remote + "/public.cer");
            Guest(false, "sudo", "curl", "--noproxy", "*", "--fail", "--silent", "--show-error", "--max-time", "10",
                "--cacert", "/etc/scm-panel/lab-ca.crt", $"https://{address}:8443/healthz");
            Mp(false, "transfer", $"{instance}:{remote}/{msi}", Path.Combine(local.FullName, msi));
            Mp(false, "transfer", $"{instance}:{remote}/school-ca.cer", Path.Combine(local.FullName, "school-ca.cer"));
            if (Host.Hash(Path.Combine(local.FullName, msi)) != Host.Metadata("AgentHash"))
                throw new InvalidDataException("Сервер видав інший інсталятор агента.");
            kit = Directory.CreateDirectory(Path.Combine(Environment.CurrentDirectory, $"school-{realm}-{Guid.NewGuid():N}")).FullName;
            File.Copy(Path.Combine(local.FullName, msi), Path.Combine(kit, msi));
            File.Copy(Path.Combine(local.FullName, "school-ca.cer"), Path.Combine(kit, "school-ca.cer"));
            caHash = Host.Hash(Path.Combine(local.FullName, "school-ca.cer"));
            File.WriteAllText(Path.Combine(kit, "school.json"), JsonSerializer.Serialize(new { realm, domain, address,
                caSha256 = caHash, agentSha256 = Host.Metadata("AgentHash"), msi }));
            File.Copy(windowsCli, Path.Combine(kit, "scm.exe"));
            var archive = Path.Combine(local.FullName, "scm-workstation.zip");
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
                foreach (var file in new[] { "scm.exe", msi, "school.json", "school-ca.cer" })
                    zip.CreateEntryFromFile(Path.Combine(kit, file), file, CompressionLevel.Fastest);
            Mp(false, "transfer", archive, $"{instance}:{remote}/scm-workstation.zip");
            var release = Guest(true, "readlink", "-f", "/opt/scm-panel/current");
            var stagedKit = release + "/.workstation-" + Guid.NewGuid().ToString("N");
            Guest(false, "sudo", "install", "-m", "0640", "-g", "scm", remote + "/scm-workstation.zip", stagedKit);
            Guest(false, "sudo", "mv", "-fT", stagedKit, release + "/scm-workstation.zip");
        }
        finally
        {
            local.Delete(true);
            Guest(false, "rm", "-rf", "--", remote);
        }
        var panel = new Uri($"https://school-server.{realm}:8443");
        var dnsResult = "Перевірку не завершено";
        try
        {
            dnsResult = PanelDns.Configure(realm, panel.Host, IPAddress.Parse(address), cancellationToken)
                ? $"Підтверджено адресу {address}"
                : "Адресу не підтверджено. Налаштування DNS пропущено.";
        }
        finally
        {
            PrintSummary(panel, realm, domain, instance, address, teacher, kit, dnsResult, caHash);
        }
        return 0;
    }

    private static void PrintSummary(Uri panel, string realm, string domain, string instance, string address,
        string teacher, string kit, string dnsResult, string caHash)
    {
        var table = new Table().RoundedBorder().Title("[bold]Підсумок налаштування[/]")
            .AddColumn("Параметр").AddColumn("Результат");
        var url = Markup.Escape(panel.AbsoluteUri);
        table.AddRow("Вебпанель", $"[link={url}][cyan underline]{url}[/][/]");
        table.AddRow("Стан панелі", "Відповідає у віртуальній машині");
        table.AddRow("Логін учителя", Markup.Escape(teacher));
        table.AddRow("Домен", Markup.Escape($"{realm} ({domain})"));
        table.AddRow("Сервер (VM)", Markup.Escape($"{instance} · {address}"));
        table.AddRow("DNS на цьому комп’ютері", Markup.Escape(dnsResult));
        var certificateUrl = $"http://{address}:8080/school-ca.cer";
        var joinUrl = $"https://{address}:8443/devices/add";
        table.AddRow("Кореневий сертифікат школи", $"[link={certificateUrl}]{certificateUrl}[/]");
        table.AddRow("SHA-256 сертифіката", caHash);
        table.AddRow("Комплект учнівського ПК", Markup.Escape(kit));
        table.AddRow("Додати учнівський ПК", $"[link={joinUrl}]{joinUrl}[/]");
        AnsiConsole.WriteLine();
        AnsiConsole.Write(table);
    }
}
