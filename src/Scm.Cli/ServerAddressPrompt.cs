using System.Text.Json;
using Spectre.Console;

namespace Scm.Cli;

internal static class ServerAddressPrompt
{
    private sealed record Address(string Ip, string Interface, string Mac);

    internal static string Select(JsonElement links, string savedSite)
    {
        var choices = links.EnumerateArray().SelectMany(link =>
            link.GetProperty("addr_info").EnumerateArray()
                .Where(a => a.GetProperty("family").GetString() == "inet" && a.GetProperty("scope").GetString() == "global")
                .Select(a => new Address(a.GetProperty("local").GetString()!, link.GetProperty("ifname").GetString()!,
                    link.GetProperty("address").GetString()!))).ToList();
        if (choices.Count == 0)
            throw new InvalidOperationException("VM ще не отримала IPv4-адреси. Перевірте підключення й DHCP.");

        Address? saved = null;
        if (savedSite.Length > 0)
        {
            using var site = JsonDocument.Parse(savedSite);
            var ip = site.RootElement.GetProperty("address").GetString();
            var nic = site.RootElement.GetProperty("lan_interface").GetString();
            saved = choices.Find(a => a.Ip == ip && a.Interface == nic);
            if (saved is null)
                throw new InvalidOperationException($"Збережена адреса {ip} на {nic} відсутня у VM. Перевірте мережевий адаптер і резервування DHCP на маршрутизаторі класу.");
        }

        AnsiConsole.WriteLine("Звірте IP і MAC з резервуванням DHCP на маршрутизаторі класу.");
        if (choices.Count > 1)
        {
            AnsiConsole.WriteLine("Якщо сумніваєтеся, перевірте адреси в PowerShell на учнівському ПК.");
            foreach (var choice in choices)
                AnsiConsole.WriteLine($"  Test-NetConnection {choice.Ip} -Port 22");
            AnsiConsole.WriteLine("TcpTestSucceeded: True означає, що ПК може підключитися до цієї адреси. Якщо доступні кілька адрес, звірте MAC на маршрутизаторі.");
        }

        return AnsiConsole.Prompt(new SelectionPrompt<Address>()
            .Title("Виберіть адресу сервера для учнівських ПК")
            .UseConverter(a => Markup.Escape($"{a.Ip}  ({a.Interface}, MAC {a.Mac})" +
                (a == saved ? " — збережена адреса сервера" : "")))
            .AddChoices(choices.OrderByDescending(a => a == saved))).Ip;
    }
}
