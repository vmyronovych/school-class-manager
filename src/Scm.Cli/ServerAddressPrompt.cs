using System.Text.Json;
using Spectre.Console;

namespace Scm.Cli;

internal static class ServerAddressPrompt
{
    private sealed record Address(string Ip, string Interface, string Mac);

    internal static string Select(JsonElement links, JsonElement site)
    {
        var choices = links.EnumerateArray().SelectMany(link =>
            link.GetProperty("addr_info").EnumerateArray()
                .Where(a => a.GetProperty("family").GetString() == "inet" && a.GetProperty("scope").GetString() == "global")
                .Select(a => new Address(a.GetProperty("local").GetString()!, link.GetProperty("ifname").GetString()!,
                    link.GetProperty("address").GetString()!))).ToList();
        if (choices.Count == 0)
            throw new InvalidOperationException("VM ще не отримала IPv4-адреси. Перевірте підключення й DHCP.");

        Address? saved = null;
        if (site.TryGetProperty("address", out var savedAddress))
        {
            var ip = savedAddress.GetString();
            var nic = site.GetProperty("lan_interface").GetString();
            saved = choices.Find(a => a.Ip == ip && a.Interface == nic);
            if (saved is null)
                throw new InvalidOperationException($"Збережена адреса {ip} на {nic} відсутня у VM. Перевірте мережевий адаптер і резервування DHCP на маршрутизаторі класу.");
        }

        var preferred = saved;
        if (preferred is null && site.TryGetProperty("resolved_address", out var resolved))
            preferred = choices.Find(a => a.Ip == resolved.GetString());

        AnsiConsole.WriteLine("Звірте IP і MAC з резервуванням DHCP на маршрутизаторі класу.");

        return AnsiConsole.Prompt(new SelectionPrompt<Address>()
            .Title("Виберіть адресу сервера для учнівських ПК")
            .UseConverter(a => Markup.Escape($"{a.Ip}  ({a.Interface}, MAC {a.Mac})" +
                (a == saved ? " — збережена адреса сервера" : a == preferred ? " — адреса за доменним іменем сервера" : "")))
            .AddChoices(choices.OrderByDescending(a => a == preferred))).Ip;
    }
}
