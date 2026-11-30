using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Spectre.Console;

namespace Scm.Cli;

internal static class PanelDns
{
    internal static bool Configure(string realm, string host, IPAddress server, CancellationToken cancellationToken)
    {
        if (Resolves(host, server, cancellationToken)) return true;

        AnsiConsole.WriteLine($"Цей комп’ютер не отримав адресу {server} для {host} через DNS.");
        if (!AnsiConsole.Confirm($"Спрямувати DNS-запити для {realm} до {server} на цьому комп’ютері?", false))
            return false;

        SetupHost.ConfigureDns(realm, server.ToString());

        var elapsed = Stopwatch.StartNew();
        do
        {
            if (Resolves(host, server, cancellationToken))
                return true;
            Task.Delay(500, cancellationToken).GetAwaiter().GetResult();
        } while (elapsed.Elapsed < TimeSpan.FromSeconds(10));
        throw new InvalidOperationException($"Сервер налаштовано, але цей комп’ютер досі не отримує адресу {server} для {host}. Перевірте з’єднання з мережею школи та чинні правила DNS.");
    }

    private static bool Resolves(string host, IPAddress server, CancellationToken cancellationToken)
    {
        using var lookup = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        lookup.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            return Dns.GetHostAddressesAsync(host, AddressFamily.InterNetwork, lookup.Token)
                .GetAwaiter().GetResult().Contains(server);
        }
        catch (SocketException) { return false; }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return false; }
    }
}
