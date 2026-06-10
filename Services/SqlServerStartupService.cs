using System.Diagnostics;
using System.Net.Sockets;
using Microsoft.Data.SqlClient;

namespace OOTafeProject.Services;

public sealed class SqlServerDatabaseProbeResult
{
    public required bool IsConnected { get; init; }

    public required IReadOnlyList<string> DatabaseNames { get; init; }

    public required bool HasActivitiesDb { get; init; }
}

public sealed class SqlServerStartupResult
{
    public required bool IsReady { get; init; }

    public required bool WasAlreadyRunning { get; init; }

    public required string Message { get; init; }
}

public static class SqlServerStartupService
{
    private const int SqlServerPort = 1433;
    private const int DockerDaemonTimeoutSeconds = 120;
    private const int SqlServerReadyTimeoutSeconds = 120;
    private const int PollIntervalMilliseconds = 2000;

    private static readonly string DefaultConnectionString =
        "Server=localhost,1433;Database=master;User Id=sa;Password=my_password123;TrustServerCertificate=True;Encrypt=False;Connection Timeout=3;";

    public static SqlServerStartupResult? LastResult { get; private set; }

    public static Task<bool> IsDockerDaemonReachableAsync(CancellationToken cancellationToken = default) =>
        IsDockerDaemonReadyAsync(cancellationToken);

    public static Task<bool> IsSqlServerRunningAsync(CancellationToken cancellationToken = default) =>
        IsSqlServerReadyAsync(cancellationToken);

    public static async Task<SqlServerDatabaseProbeResult> ProbeAccessibleDatabasesAsync(
        CancellationToken cancellationToken = default)
    {
        if (!await IsSqlServerReadyAsync(cancellationToken))
        {
            return new SqlServerDatabaseProbeResult
            {
                IsConnected = false,
                DatabaseNames = [],
                HasActivitiesDb = false
            };
        }

        try
        {
            await using SqlConnection connection = new(DefaultConnectionString);
            await connection.OpenAsync(cancellationToken);

            const string query = """
                SELECT name
                FROM sys.databases
                WHERE database_id > 4
                  AND state_desc = 'ONLINE'
                ORDER BY name;
                """;

            await using var command = new SqlCommand(query, connection);
            await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);

            var databaseNames = new List<string>();
            while (await reader.ReadAsync(cancellationToken))
            {
                string name = reader.GetString(0);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    databaseNames.Add(name);
                }
            }

            return new SqlServerDatabaseProbeResult
            {
                IsConnected = true,
                DatabaseNames = databaseNames,
                HasActivitiesDb = databaseNames.Any(name =>
                    string.Equals(name, "ActivitiesDb", StringComparison.OrdinalIgnoreCase))
            };
        }
        catch
        {
            return new SqlServerDatabaseProbeResult
            {
                IsConnected = false,
                DatabaseNames = [],
                HasActivitiesDb = false
            };
        }
    }

    public static async Task<bool> IsSqlServerDockerContainerRunningAsync(
        CancellationToken cancellationToken = default)
    {
        if (!await IsDockerDaemonReadyAsync(cancellationToken))
        {
            return false;
        }

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "docker",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            startInfo.ArgumentList.Add("ps");
            startInfo.ArgumentList.Add("--filter");
            startInfo.ArgumentList.Add("status=running");
            startInfo.ArgumentList.Add("--format");
            startInfo.ArgumentList.Add("{{.Names}}");

            using Process process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("Could not start the docker process.");

            string output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);

            if (process.ExitCode != 0)
            {
                return false;
            }

            return output
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .Any(name =>
                    name.Contains("sql", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("mssql", StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return false;
        }
    }

    /// Starts the Docker SQL Server only when localhost is not already ready.
    public static async Task<SqlServerStartupResult> EnsureRunningAsync(CancellationToken cancellationToken = default)
    {
        if (await IsSqlServerReadyAsync(cancellationToken))
        {
            LastResult = new SqlServerStartupResult
            {
                IsReady = true,
                WasAlreadyRunning = true,
                Message = "SQL Server is already running on localhost:1433."
            };

            return LastResult;
        }

        string? composeDirectory = FindDockerComposeDirectory();
        if (composeDirectory is null)
        {
            LastResult = new SqlServerStartupResult
            {
                IsReady = false,
                WasAlreadyRunning = false,
                Message = "docker-compose.yml was not found. Start SQL Server manually or run docker compose up -d."
            };

            return LastResult;
        }

        try
        {
            await EnsureDockerDaemonRunningAsync(cancellationToken);
            await RunDockerComposeUpAsync(composeDirectory, cancellationToken);
        }
        catch (Exception exception)
        {
            LastResult = new SqlServerStartupResult
            {
                IsReady = false,
                WasAlreadyRunning = false,
                Message = FormatStartupFailure(exception)
            };

            return LastResult;
        }

        bool isReady = await WaitForSqlServerReadyAsync(cancellationToken);
        LastResult = new SqlServerStartupResult
        {
            IsReady = isReady,
            WasAlreadyRunning = false,
            Message = isReady
                ? "SQL Server started successfully on localhost:1433."
                : "SQL Server container was started, but the database did not become ready in time. Try Fill Database again shortly."
        };

        return LastResult;
    }

    private static string FormatStartupFailure(Exception exception)
    {
        string message = exception.Message.Trim();

        if (message.Contains("Cannot connect to the Docker daemon", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("docker daemon", StringComparison.OrdinalIgnoreCase))
        {
            return
                "Docker Desktop is not running. Open Docker Desktop, wait until it finishes starting, then restart this app.";
        }

        if (message.Contains("docker compose", StringComparison.OrdinalIgnoreCase) &&
            message.Contains("not found", StringComparison.OrdinalIgnoreCase))
        {
            return "The docker command was not found. Install Docker Desktop, then restart this app.";
        }

        return $"Could not start SQL Server with Docker: {message}";
    }

    private static async Task EnsureDockerDaemonRunningAsync(CancellationToken cancellationToken)
    {
        if (await IsDockerDaemonReadyAsync(cancellationToken))
        {
            return;
        }

        if (!TryLaunchDockerDesktop())
        {
            throw new InvalidOperationException(
                "Docker Desktop is not running. Open Docker Desktop manually, wait until it is ready, then restart this app.");
        }

        DateTime deadline = DateTime.UtcNow.AddSeconds(DockerDaemonTimeoutSeconds);

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (await IsDockerDaemonReadyAsync(cancellationToken))
            {
                return;
            }

            await Task.Delay(PollIntervalMilliseconds, cancellationToken);
        }

        throw new InvalidOperationException(
            "Docker Desktop was launched, but the Docker daemon did not become ready in time. Open Docker Desktop, wait until it finishes starting, then restart this app.");
    }

    private static bool TryLaunchDockerDesktop()
    {
        try
        {
            if (OperatingSystem.IsMacOS())
            {
                RunDetachedProcess("open", "-a", "Docker");
                return true;
            }

            if (OperatingSystem.IsWindows())
            {
                string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                string dockerDesktopPath = Path.Combine(programFiles, "Docker", "Docker", "Docker Desktop.exe");

                if (File.Exists(dockerDesktopPath))
                {
                    RunDetachedProcess(dockerDesktopPath);
                    return true;
                }
            }

            return false;
        }
        catch
        {
            return false;
        }
    }

    private static void RunDetachedProcess(string fileName, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        Process.Start(startInfo);
    }

    private static async Task<bool> IsDockerDaemonReadyAsync(CancellationToken cancellationToken)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "docker",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            startInfo.ArgumentList.Add("info");

            using Process process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("Could not start the docker process.");

            Task waitTask = process.WaitForExitAsync(cancellationToken);
            Task timeoutTask = Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
            Task completedTask = await Task.WhenAny(waitTask, timeoutTask);

            if (completedTask != waitTask)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                    // Ignore cleanup failures.
                }

                return false;
            }

            return process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static string? FindDockerComposeDirectory()
    {
        foreach (string directory in GetCandidateDirectories())
        {
            if (File.Exists(Path.Combine(directory, "docker-compose.yml")))
            {
                return directory;
            }
        }

        return null;
    }

    private static IEnumerable<string> GetCandidateDirectories()
    {
        var directories = new List<string>();

        string currentDirectory = Directory.GetCurrentDirectory();
        if (!string.IsNullOrWhiteSpace(currentDirectory))
        {
            directories.Add(currentDirectory);
        }

        string baseDirectory = AppContext.BaseDirectory;
        if (!string.IsNullOrWhiteSpace(baseDirectory))
        {
            directories.Add(baseDirectory);

            DirectoryInfo? parent = Directory.GetParent(baseDirectory);
            for (int depth = 0; parent is not null && depth < 6; depth++)
            {
                directories.Add(parent.FullName);
                parent = parent.Parent;
            }
        }

        return directories.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static async Task RunDockerComposeUpAsync(string composeDirectory, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "docker",
            WorkingDirectory = composeDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        startInfo.ArgumentList.Add("compose");
        startInfo.ArgumentList.Add("up");
        startInfo.ArgumentList.Add("-d");

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start the docker process.");

        string standardOutput = await process.StandardOutput.ReadToEndAsync(cancellationToken);
        string standardError = await process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);

        if (process.ExitCode != 0)
        {
            string details = string.Join(
                " ",
                new[] { standardError, standardOutput }
                    .Where(text => !string.IsNullOrWhiteSpace(text))
                    .Select(text => text.Trim()));

            throw new InvalidOperationException(
                string.IsNullOrWhiteSpace(details)
                    ? $"docker compose up -d exited with code {process.ExitCode}."
                    : details);
        }
    }

    private static async Task<bool> WaitForSqlServerReadyAsync(CancellationToken cancellationToken)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(SqlServerReadyTimeoutSeconds);

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (await IsSqlServerReadyAsync(cancellationToken))
            {
                return true;
            }

            await Task.Delay(PollIntervalMilliseconds, cancellationToken);
        }

        return false;
    }

    private static async Task<bool> IsSqlServerReadyAsync(CancellationToken cancellationToken)
    {
        if (!await IsPortOpenAsync(cancellationToken))
        {
            return false;
        }

        try
        {
            await using SqlConnection connection = new(DefaultConnectionString);
            await connection.OpenAsync(cancellationToken);

            await using var command = new SqlCommand("SELECT 1;", connection);
            await command.ExecuteScalarAsync(cancellationToken);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<bool> IsPortOpenAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var client = new TcpClient();
            ValueTask connectTask = client.ConnectAsync("127.0.0.1", SqlServerPort, cancellationToken);
            Task connectAsTask = connectTask.AsTask();
            Task delayTask = Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);

            Task completedTask = await Task.WhenAny(connectAsTask, delayTask);
            if (completedTask != connectAsTask)
            {
                return false;
            }

            await connectAsTask;
            return client.Connected;
        }
        catch
        {
            return false;
        }
    }
}
