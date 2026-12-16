using System.Diagnostics;
using System.Security.Cryptography;
using Pr8Context = pr9_TRPO.Models.Pr8Context;

namespace Checks;

// Для проверки сохранности сессий полностью перезапускаем процесс Kestrel.
internal sealed class TestServer(string connectionString) : IDisposable
{
    private readonly string key = Convert.ToHexString(RandomNumberGenerator.GetBytes(48));
    private Process? process;
    public HttpClient Client { get; private set; } = null!;

    public async Task RestartAsync()
    {
        Stop();
        var startInfo = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            WorkingDirectory = AppContext.BaseDirectory,
            ArgumentList =
            {
                typeof(Pr8Context).Assembly.Location,
                "--urls", "http://127.0.0.1:0"
            }
        };
        startInfo.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        startInfo.Environment["ConnectionStrings__DefaultConnection"] = connectionString;
        startInfo.Environment["Jwt__Key"] = key;
        startInfo.Environment["Logging__LogLevel__Default"] = "Warning";
        startInfo.Environment["Logging__LogLevel__Microsoft.Hosting.Lifetime"] = "Information";
        startInfo.Environment.Remove("ASPNETCORE_HTTPS_PORT");
        startInfo.Environment.Remove("ASPNETCORE_HTTPS_PORTS");

        var started = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
        process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) =>
        {
            const string label = "Now listening on: ";
            if (e.Data is not { } line) return;
            var index = line.IndexOf(label, StringComparison.Ordinal);
            if (index >= 0)
                started.TrySetResult(new Uri(line[(index + label.Length)..].Trim() + "/api/v1/"));
        };
        process.Exited += (_, _) => started.TrySetException(
            new InvalidOperationException("API не запустился. Проверьте тестовую БД и Admin__Password."));
        process.Start();
        process.BeginOutputReadLine();
        Client = new HttpClient { BaseAddress = await started.Task.WaitAsync(TimeSpan.FromSeconds(30)) };
    }

    private void Stop()
    {
        Client?.Dispose();
        if (process is null) return;
        if (!process.HasExited)
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
        }
        process.Dispose();
        process = null;
    }

    public void Dispose() => Stop();
}
