using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace Minecraft.Client.Server;

/// <summary>
/// Starts the companion server binary next to the client and waits for it to
/// begin listening. The client still works without it if one is already
/// running, so a missing binary is not an error.
/// </summary>
internal static class ServerLauncher
{
    private const int StartupTimeoutMs = 4000;
    private const int PollIntervalMs = 250;

    /// <summary>
    /// Launch the server with an optional seed, or null when no server binary
    /// was found. Returns as soon as the process exits or the startup window
    /// elapses, whichever comes first.
    /// </summary>
    public static Process? Launch(string worldSeed)
    {
        var serverPath = ResolveServerPath();

        if (serverPath is null)
        {
            return null;
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = serverPath,
            WorkingDirectory = Path.GetDirectoryName(serverPath)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = false,
            RedirectStandardError = false,
        };

        // Pass seed via env var for the (already running or to-be-started) server.
        if (!string.IsNullOrWhiteSpace(worldSeed) && int.TryParse(worldSeed, out var seed))
        {
            startInfo.Environment["MINECRAFT_SEED"] = seed.ToString();
        }

        startInfo.Environment["MINECRAFT_HEADLESS"] = "1";

        var process = Process.Start(startInfo);

        if (process is null)
        {
            return null;
        }

        WaitForStartup(process);
        return process;
    }

    /// <summary>
    /// Wait for the server to generate the world and start listening. A server
    /// that was already running exits quickly, so this also serves as the
    /// "someone else has it" signal.
    /// </summary>
    private static void WaitForStartup(Process process)
    {
        var waited = 0;

        while (waited < StartupTimeoutMs && !process.HasExited)
        {
            Thread.Sleep(PollIntervalMs);
            waited += PollIntervalMs;
        }
    }

    private static string? ResolveServerPath()
    {
        var fromBuildOutput = Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "Minecraft.Server", "bin", "Debug", "net9.0", "Minecraft.Server.exe");

        if (File.Exists(fromBuildOutput))
        {
            return fromBuildOutput;
        }

        var besideClient = Path.Combine(AppContext.BaseDirectory, "Minecraft.Server.exe");
        return File.Exists(besideClient) ? besideClient : null;
    }
}
