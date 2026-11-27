using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace Scm.Cli;

internal static class Host
{
    internal static string Metadata(string key) =>
        typeof(Host).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == key).Value!;

    internal static string Resource(string name)
    {
        using var stream = typeof(Host).Assembly.GetManifestResourceStream("Scm.Cli.Assets." + name)
            ?? throw new InvalidOperationException(name);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    internal static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    internal static string Run(string tool, bool capture, params string[] args)
    {
        var info = new ProcessStartInfo(tool) { UseShellExecute = false, RedirectStandardOutput = capture };
        foreach (var arg in args)
            info.ArgumentList.Add(arg);
        Process started;
        try
        {
            started = Process.Start(info) ?? throw new IOException(tool);
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 2 && tool == "multipass")
        {
            throw new InvalidOperationException("Установіть Multipass і відкрийте термінал знову.", ex);
        }
        using var process = started;
        var result = capture ? process.StandardOutput.ReadToEnd() : "";
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"Команда {tool} завершилася з кодом {process.ExitCode}. Перегляньте повідомлення вище.");
        return result.Trim();
    }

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
