using System.Diagnostics;
using System.Text;

namespace Scm.Cli;

internal static partial class Host
{
    internal static string PowerShell(string resource, bool capture, params (string Key, string Value)[] inputs)
    {
        // Use the system binary, with arguments passed as data via environment variables.
        var powershell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        var info = new ProcessStartInfo(powershell) { UseShellExecute = false, RedirectStandardOutput = capture };
        var source = "$ErrorActionPreference='Stop'\n[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)\n" + Resource(resource);
        foreach (var arg in new[] { "-NoProfile", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(source)) })
            info.ArgumentList.Add(arg);
        foreach (var input in inputs)
            info.Environment[input.Key] = input.Value;
        using var process = Process.Start(info) ?? throw new IOException(powershell);
        var result = capture ? process.StandardOutput.ReadToEnd() : "";
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new InvalidOperationException("Windows зупинила налаштування. Перегляньте повідомлення вище.");
        return result.Trim();
    }
}
