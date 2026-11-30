using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;

namespace Scm.Cli;

internal static partial class Host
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
}
