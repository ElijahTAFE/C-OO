using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OOTafeProject.Services;

namespace OOTafeProject;

public sealed class StartupSourceDiscovery
{
    public required string RootDirectory { get; init; }

    public required IReadOnlyList<string> SourceFiles { get; init; }
}

public sealed class StartupInfrastructureReport
{
    public required bool DockerReachable { get; init; }

    public required bool SqlRunning { get; init; }

    public required string RootDirectory { get; init; }

    public required IReadOnlyList<StartupCheckResult> Results { get; init; }

    public string BuildStatusSummary()
    {
        if (Results.Count == 0)
        {
            return "Startup checks did not produce any results.";
        }

        return string.Join(
            Environment.NewLine,
            Results.Select(result => result.FormatLine()));
    }

    public string BuildDatabaseStatusMessage()
    {
        StartupCheckResult? sqlResult = Results.FirstOrDefault(result => result.Key == "sql");
        if (sqlResult is null)
        {
            return SqlRunning
                ? "SQL Server is running."
                : "SQL Server is not running.";
        }

        return sqlResult.Message;
    }

    public string BuildLoadedFilesMessage()
    {
        StartupCheckResult? csvResult = Results.FirstOrDefault(result => result.Key == "csv");
        StartupCheckResult? sqlResult = Results.FirstOrDefault(result => result.Key == "sql-scripts");

        if (csvResult is null && sqlResult is null)
        {
            return $"Project root: {RootDirectory}";
        }

        return string.Join(
            " | ",
            new[] { csvResult?.Message, sqlResult?.Message }
                .Where(message => !string.IsNullOrWhiteSpace(message)));
    }
}

public sealed class StartupCheckResult
{
    public required string Key { get; init; }

    public required bool Success { get; init; }

    public required bool IsCritical { get; init; }

    public required string Message { get; init; }

    public string FormatLine()
    {
        string prefix = Success ? "OK" : IsCritical ? "!!" : "--";
        return $"  {prefix}  {Message}";
    }
}

public static class StartupLoader
{
    private const int AsciiLineDelayMs = 75;
    private const int ProgressStepDelayMs = 140;
    private const int ProgressStepCount = 45;
    private const int ProgressLabelWidth = 34;

    private const string StartupChecksTitle = "Startup checks:";

    private static readonly string[] PinnedResultDisplayOrder =
    [
        "docker",
        "sql",
        "docker-container",
        "csv",
        "sql-scripts"
    ];

    private static readonly string[] CyclingCheckMessages =
    [
        "Checking Docker...",
        "Scanning project root for .csv and .sql files...",
        "Checking SQL Server...",
        "Counting accessible SQL databases...",
        "Checking Docker SQL container..."
    ];

    public static void Show()
    {
        bool useAnimatedConsole = !Console.IsOutputRedirected;

        if (useAnimatedConsole)
        {
            Console.Clear();
            Console.CursorVisible = false;
        }

        const string asciiArt = """
⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⣠⣤⣤⣤⣀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀
⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⣴⡟⠁⠀⠉⢿⣦⡀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀
⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⢸⡿⠀⠀⠀⠀⠀⠻⣧⡀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀
⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⣿⡇⠀⢀⠀⠀⠀⠀⢻⡇⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀
⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⣿⡇⠀⣼⣰⢷⡤⠀⠈⣿⡀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀
⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⢹⣇⠀⠉⣿⠈⢻⡀⠀⢸⣧⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀
⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⢸⣿⠀⠀⢹⡀⠀⢷⡀⠘⣿⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀
⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⢻⣧⠀⠘⣧⠀⢸⡇⠀⢻⡇⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⣤⣤⠶⠾⠿⢷⣦⣄⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀
⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠈⣿⡆⠀⠘⣦⠀⣇⠀⠘⣿⣤⣶⡶⠶⠛⠛⠛⠛⠶⠶⣤⣾⠋⠀⠀⠀⠀⠀⠈⢻⣦⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀
⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠘⣿⣄⠀⠘⣦⣿⠀⠀⠋⠁⠀⠀⠀⠀⠀⠀⠀⠀⠀⢨⡟⠀⠀⠀⠀⠀⠀⠀⢸⣿⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀
⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠈⢿⣦⠀⠛⠃⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⣸⠁⠀⠀⠀⠀⠀⠀⠀⢸⡿⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀
⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⣀⠀⠀⠀⠀⠀⠀⢠⣿⠏⠁⠀⢀⡴⠃⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⡏⠀⠀⠀⠀⠀⠀⠀⢰⡿⠁⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀
⠀⠀⠀⠀⠀⠀⠀⢠⠶⠛⠉⢀⣄⠀⠀⠀⢀⣿⠃⠀⠀⡴⠋⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⢷⠀⠀⠀⠀⠀⠀⣴⡟⠁⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀
⠀⠀⠀⠀⠀⠀⠀⣀⣠⡶⠟⠋⠁⠀⠀⠀⣼⡇⠀⢠⡟⠁⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠘⢷⣄⣀⣀⣠⠿⣿⡆⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀
⠀⠀⠀⠀⠀⠀⠀⠋⠁⠀⠀⠀⠀⣀⣤⣤⣿⠀⠀⣸⠁⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠉⠉⠉⠀⠀⢻⡇⠀⠀⠀⠀⢠⣄⠀⢶⣄⠀⠀⠀⠀⠀⠀⠀
⠀⠀⠀⠀⠀⠀⠀⠀⢀⣤⣾⠿⠟⠛⠋⠹⢿⠀⠀⣿⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⢸⣿⡀⠀⠀⠀⠀⠘⢷⡄⠙⣧⡀⠀⠀⠀⠀⠀
⠀⠀⠀⠀⠀⠀⢀⣴⠟⠋⠁⠀⠀⠀⠀⠘⢸⡀⠀⠿⠀⠀⠀⣠⣤⣤⣄⣄⠀⠀⠀⠀⠀⠀⠀⣠⣤⣤⣀⡀⠀⠀⠀⢸⡟⠻⣿⣦⡀⠀⠀⠀⠙⢾⠋⠁⠀⠀⠀⠀⠀
⠀⠀⠀⠀⣠⣾⠟⠁⠀⠀⠀⠀⠀⠀⠀⠀⠈⣇⠀⠀⠀⠀⣴⡏⠁⠀⠀⠹⣷⠀⠀⠀⠀⣠⡿⠋⠀⠀⠈⣷⠀⠀⠀⣾⠃⠀⠀⠉⠻⣦⡀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀
⠀⠀⠀⣴⠟⠁⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠹⡆⠀⠀⠀⠘⢷⣄⡀⣀⣠⣿⠀⠀⠀⠀⠻⣧⣄⣀⣠⣴⠿⠁⠀⢠⡟⠀⠀⠀⠀⠀⠙⢿⣄⠀⠀⠀⠀⠀⠀⠀⠀⠀
⠀⠀⣾⡏⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⢠⡽⣦⡀⣀⠀⠀⠉⠉⠉⠉⠀⢀⣀⣀⡀⠀⠉⠉⠉⠁⠀⠀⠀⣠⡿⠀⠀⠀⠀⠀⠀⠀⠈⢻⣧⡀⠀⠀⠀⠀⠀⠀⠀
⠀⢰⣿⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠸⠃⠈⢿⣿⣧⣄⠀⠀⠰⣦⣀⣭⡿⣟⣍⣀⣿⠆⠀⠀⡀⣠⣼⣿⠁⠀⠀⠀⠀⠀⠀⠀⢀⣤⣽⣷⣤⣤⠀⠀⠀⠀⠀
⠀⢀⣿⡆⠀⠀⠀⢀⣀⠀⠀⠀⠀⠀⠀⢀⣴⠖⠋⠁⠈⠻⣿⣿⣿⣶⣶⣤⡉⠉⠀⠈⠉⢉⣀⣤⣶⣶⣿⣿⣿⠃⠀⠀⠀⠀⢀⡴⠋⠀⠀⠀⠀⠀⠉⠻⣷⣄⠀⠀⠀
⠀⣼⡏⣿⠀⢀⣤⠽⠖⠒⠒⠲⣤⣤⡾⠋⠀⠀⠀⠀⠀⠈⠈⠙⢿⣿⣿⣿⣿⣿⣾⣷⣿⣿⣿⣿⣿⣿⣿⡿⠃⠀⠀⣀⣤⠶⠋⠀⠀⠀⠀⠀⠀⠀⠀⠀⠈⢻⣧⠀⠀
⢰⣿⠁⢹⠀⠈⠀⠀⠀⠀⠀⠀⠀⣿⠷⠦⠄⠀⠀⠀⠀⠀⠀⠀⠘⠛⠛⠿⣿⣿⣿⣿⣿⣿⣿⣿⡿⠟⠉⢀⣠⠶⠋⠉⠁⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⢹⣧⠀
⣸⡇⠀⠀⠀⠀⠀⠀⠀⢰⡇⠀⠀⣿⡀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⢸⣿⠀⠉⠉⠛⠋⠉⠙⢧⠀⠀⢸⠁⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⣿⡆
⣿⡇⠀⠀⠈⠆⠀⠀⣠⠟⠀⠀⠀⢸⣇⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⢸⢿⠀⠀⠀⠀⠀⠀⠀⠈⠱⣄⣸⡇⠠⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⣻⡇
⢻⣧⠀⠀⠀⠀⠀⣸⣥⣄⡀⠀⠀⣾⣿⡄⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⢸⢸⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⢹⡇⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⣴⠂⠀⠀⠀⠀⠀⠀⣿⡇
⢸⣿⣦⠀⠀⠀⠚⠉⠀⠈⠉⠻⣾⣿⡏⢻⣄⡀⠀⠀⠀⠀⠀⠀⠀⠀⠠⣟⢘⠀⠀⠀⠀⠀⠀⠀⠀⢀⣴⠟⢳⡄⠀⠀⠀⠀⠀⠀⠀⠀⠐⡟⠀⠀⠀⠀⠀⠀⢀⣿⠁
⢸⡏⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠉⠻⣇⠈⠻⠷⠦⠤⣄⣀⣀⣀⣀⣠⣿⣿⣄⠀⠀⠀⠀⠀⣠⡾⠋⠄⠀⠈⢳⡀⠀⠀⠀⠀⠀⠀⠀⣸⠃⠀⠀⠀⠀⠀⠀⣸⠟⠀
⢸⣿⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠘⣧⣔⠢⠤⠤⠀⠀⠈⠉⠉⠉⢤⠀⠙⠓⠦⠤⣤⣼⠋⠀⠀⠀⠀⠀⠀⠹⣦⠀⠀⠀⠀⠀⢰⠏⠀⠀⠀⠀⠀⢀⣼⡟⠀⠀
⠀⢻⣷⣖⠦⠄⣀⠀⠀⠀⠀⠀⠀⠀⠀⠀⣷⠈⢳⡀⠈⠛⢦⣀⡀⠀⠀⠘⢷⠀⠀⠀⢀⣼⠃⠀⠀⠀⠀⠀⠀⠀⠀⠈⠳⡄⠀⠀⣠⠏⠀⠀⠀⠀⣀⣴⡿⠋⠀⠀⠀
⠀⠀⠙⠻⣦⡀⠈⠛⠆⠀⠀⠀⣠⣤⡤⠀⠿⣤⣀⡙⠢⠀⠀⠈⠙⠃⣠⣤⠾⠓⠛⠛⢿⣿⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⢿⡴⠞⠁⢀⣠⣤⠖⢛⣿⠉⠀⠀⠀⠀⠀
⠀⠀⠀⠀⠈⠙⢷⣤⡁⠀⣴⠞⠁⠀⠀⠀⠀⠈⠙⠿⣷⣄⣀⣠⠶⠞⠋⠀⠀⠀⠀⠀⠀⢻⡆⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⢀⣤⠶⠞⠋⠁⠀⢀⣾⠟⠀⠀⠀⠀⠀⠀
⠀⠀⠀⠀⠀⠀⠀⠉⠻⣷⡷⠀⠀⠀⠀⠀⠀⠀⠀⠀⢙⣧⡉⠁⠀⠀⠀⠀⠀⠀⠀⠀⠀⠈⠢⣤⣀⣀⠀⠀⠈⠂⢀⣤⠾⠋⠀⠀⠀⠀⠀⣠⡾⠃⠀⠀⠀⠀⠀⠀⠀
⠀⠀⠀⠀⠀⠀⠀⠀⠀⠸⣿⡀⠀⠀⠀⠀⠀⠀⠀⠀⢹⣿⡇⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠉⠉⠉⠉⠉⠉⠉⠁⠀⠀⢀⣠⠎⣠⡾⠟⠁⠀⠀⠀⠀⠀⠀⠀⠀
⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⢹⣧⠀⣦⠀⠀⠀⠀⠀⠀⠀⣿⣇⢠⣄⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⣀⠀⠀⠀⠀⠀⠀⠀⠀⠤⢐⣯⣶⡾⠋⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀
⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠘⢿⣄⠸⣆⠀⠀⠲⣆⠀⠀⢸⣿⣶⣮⣉⡙⠓⠒⠒⠒⠒⠒⠈⠉⠁⠀⠀⠀⠀⠀⢀⣶⣶⡿⠟⠋⠁⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀
⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠛⠷⠾⠷⣦⣾⠟⠻⠟⠛⠁⠀⠈⠛⠛⢿⣶⣤⣤⣤⣀⣀⠀⠀⠀⠀⠀⠀⠀⣨⣾⠟⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀
⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠉⠉⠉⠙⠛⠛⠛⠻⠿⠿⠿⠿⠛⠁⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀
⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⡀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀
""";

        string[] loadingFrames =
        [
            "Starting system   ",
            "Starting system.  ",
            "Starting system.. ",
            "Starting system..."
        ];

        string[] asciiLines = asciiArt.Split(Environment.NewLine);
        int contentWidth = Math.Max(
            asciiLines.Length == 0 ? 0 : asciiLines.Max(asciiLine => asciiLine.Length),
            ProgressLabelWidth + ProgressStepCount + 10);
        string linePrefix = useAnimatedConsole
            ? BuildHorizontalCenterPrefix(contentWidth)
            : string.Empty;

        if (useAnimatedConsole)
        {
            WriteVerticalCenterPadding(asciiLines.Length);

            Console.ForegroundColor = ConsoleColor.Green;

            foreach (string line in asciiLines)
            {
                Console.WriteLine($"{linePrefix}{line}");
                Thread.Sleep(AsciiLineDelayMs);
            }

            Console.ResetColor();
            Console.WriteLine();
        }

        RunStartupChecksWithProgressBar(loadingFrames, setLatestReport: true, linePrefix);

        if (useAnimatedConsole)
        {
            Console.CursorVisible = true;
        }
    }

    public static StartupInfrastructureReport? LatestReport { get; private set; }

    /// Runs all the startup checks first, then builds one report the UI can reuse.
    public static StartupInfrastructureReport RunInfrastructureChecks()
    {
        StartupCheckState state = BeginStartupChecks();
        WaitForStartupChecks(state);
        CollectCompletedChecks(state);
        StartupInfrastructureReport report = BuildReportFromState(state);
        LatestReport = report;
        return report;
    }

    public static void ReportInfrastructureStatus()
    {
        Console.WriteLine();
        RunStartupChecksWithProgressBar(
            [
                "Running startup checks   ",
                "Running startup checks.  ",
                "Running startup checks.. ",
                "Running startup checks..."
            ],
            setLatestReport: true);
    }

    public static void WarnIfDockerUnavailable()
    {
        ReportInfrastructureStatus();
    }

    /// Pushes the last startup report into the main screen once the window is ready.
    public static void ApplyLatestReportToViewModel(ViewModels.MainWindowViewModel viewModel)
    {
        if (LatestReport is null)
        {
            return;
        }

        viewModel.StatusMessage = LatestReport.BuildStatusSummary();
        viewModel.LoadedFilesMessage = LatestReport.BuildLoadedFilesMessage();
        viewModel.DatabaseStatusMessage = LatestReport.BuildDatabaseStatusMessage();
    }

    public static void WriteInfrastructureReportToConsole(
        StartupInfrastructureReport report,
        bool showProgressAnimation)
    {
        if (Console.IsOutputRedirected)
        {
            WriteStartupChecksHeader();
            Console.WriteLine();
            PrintAllPinnedResults(report);
            WriteInfrastructureWarnings(report);
            Console.Out.Flush();
            return;
        }

        if (showProgressAnimation)
        {
            RunStartupChecksWithProgressBar(
                [
                    "Running startup checks   ",
                    "Running startup checks.  ",
                    "Running startup checks.. ",
                    "Running startup checks..."
                ],
                setLatestReport: false);
            return;
        }

        WriteStartupChecksHeader();
        Console.WriteLine();
        PrintAllPinnedResults(report);
        WriteInfrastructureWarnings(report);
        Console.Out.Flush();
    }

    private static void RunStartupChecksWithProgressBar(
        string[] loadingFrames,
        bool setLatestReport,
        string linePrefix = "")
    {
        StartupCheckState state = BeginStartupChecks();
        WriteStartupChecksHeader(linePrefix);
        Console.WriteLine();

        bool isFirstStatusPaint = true;

        for (int step = 0; step < ProgressStepCount; step++)
        {
            string progressLabel = step == 0
                ? "Initializing startup checks..."
                : loadingFrames[step % loadingFrames.Length];

            WriteStatusBlock(step, progressLabel, isFirstStatusPaint, linePrefix);
            isFirstStatusPaint = false;
            Thread.Sleep(ProgressStepDelayMs);
        }

        WaitForStartupChecks(state);
        CollectCompletedChecks(state);
        StartupInfrastructureReport report = BuildReportFromState(state);
        if (setLatestReport)
        {
            LatestReport = report;
        }

        WriteStatusBlock(ProgressStepCount, "System ready.", isFirstStatusPaint, linePrefix);
        PrintAllPinnedResults(report, linePrefix);
        Console.WriteLine();
        WriteInfrastructureWarnings(report, linePrefix);
        Console.Out.Flush();
    }

    private static void PrintAllPinnedResults(StartupInfrastructureReport report, string linePrefix = "")
    {
        Dictionary<string, StartupCheckResult> resultsByKey = report.Results
            .ToDictionary(result => result.Key, StringComparer.Ordinal);

        foreach (string key in PinnedResultDisplayOrder)
        {
            if (resultsByKey.TryGetValue(key, out StartupCheckResult? result))
            {
                WritePinnedCheckLine(result, linePrefix);
            }
        }
    }

    private static int GetConsoleContentWidth()
    {
        try
        {
            int width = Console.WindowWidth;
            return width > 0 ? width : 80;
        }
        catch
        {
            return 80;
        }
    }

    private static int GetConsoleContentHeight()
    {
        try
        {
            int height = Console.WindowHeight;
            return height > 0 ? height : 24;
        }
        catch
        {
            return 24;
        }
    }

    private static string BuildHorizontalCenterPrefix(int contentWidth)
    {
        int consoleWidth = GetConsoleContentWidth();
        int leftPad = Math.Max(0, (consoleWidth - contentWidth) / 2);
        return new string(' ', leftPad);
    }

    private static void WriteVerticalCenterPadding(int asciiLineCount)
    {
        const int reservedLinesBelowAscii = 12;
        int topMargin = Math.Max(0, (GetConsoleContentHeight() - asciiLineCount - reservedLinesBelowAscii) / 2);

        for (int line = 0; line < topMargin; line++)
        {
            Console.WriteLine();
        }
    }

    private static StartupInfrastructureReport BuildReportFromState(StartupCheckState state)
    {
        return new StartupInfrastructureReport
        {
            DockerReachable = state.DockerReachable,
            SqlRunning = state.SqlRunning,
            RootDirectory = state.RootSources?.RootDirectory ?? ResolveSourceRootDirectory(),
            Results = state.PinnedResults.ToList()
        };
    }

    private static StartupCheckState BeginStartupChecks()
    {
        var state = new StartupCheckState();

        state.DockerTask = Task.Run(async () =>
        {
            try
            {
                state.DockerReachable = await SqlServerStartupService.IsDockerDaemonReachableAsync();
            }
            catch
            {
                state.DockerReachable = false;
            }
        });

        state.SqlTask = Task.Run(async () =>
        {
            try
            {
                state.SqlRunning = await SqlServerStartupService.IsSqlServerRunningAsync();
            }
            catch
            {
                state.SqlRunning = false;
            }
        });

        state.DockerContainerTask = Task.Run(async () =>
        {
            try
            {
                state.DockerSqlContainerRunning =
                    await SqlServerStartupService.IsSqlServerDockerContainerRunningAsync();
            }
            catch
            {
                state.DockerSqlContainerRunning = false;
            }
        });

        state.RootSourcesTask = Task.Run(() =>
        {
            try
            {
                state.RootSources = DiscoverRootSources();
            }
            catch
            {
                state.RootSources = new StartupSourceDiscovery
                {
                    RootDirectory = ResolveSourceRootDirectory(),
                    SourceFiles = []
                };
            }
        });

        state.DatabaseProbeTask = Task.Run(async () =>
        {
            try
            {
                state.DatabaseProbe = await SqlServerStartupService.ProbeAccessibleDatabasesAsync();
            }
            catch
            {
                state.DatabaseProbe = new SqlServerDatabaseProbeResult
                {
                    IsConnected = false,
                    DatabaseNames = [],
                    HasActivitiesDb = false
                };
            }
        });

        return state;
    }

    private static void WaitForStartupChecks(StartupCheckState state)
    {
        Task.WaitAll(
        [
            state.DockerTask,
            state.SqlTask,
            state.DockerContainerTask,
            state.RootSourcesTask,
            state.DatabaseProbeTask
        ]);
    }

    private static string GetCyclingCheckMessage(int step)
    {
        int index = step * CyclingCheckMessages.Length / ProgressStepCount;
        index = Math.Clamp(index, 0, CyclingCheckMessages.Length - 1);
        return CyclingCheckMessages[index];
    }

    private static void CollectCompletedChecks(StartupCheckState state)
    {
        if (state.DockerTask.IsFaulted)
        {
            TryPinCheck(
                state,
                "docker",
                false,
                string.Empty,
                "Docker probe failed. Start Docker Desktop, wait until it is ready, then restart this application.",
                isCritical: true);
        }
        else if (state.DockerTask.IsCompleted)
        {
            TryPinCheck(
                state,
                "docker",
                state.DockerReachable,
                "Docker is running.",
                "Docker is not running. Start Docker Desktop, wait until it is ready, then restart this application.",
                isCritical: true);
        }

        if (state.SqlTask.IsFaulted)
        {
            TryPinCheck(
                state,
                "sql",
                false,
                string.Empty,
                "SQL Server probe failed. From the project folder run 'docker compose up -d', then restart this application.",
                isCritical: true);
        }
        else if (state.SqlTask.IsCompleted)
        {
            if (!state.SqlRunning)
            {
                TryPinCheck(
                    state,
                    "sql",
                    false,
                    string.Empty,
                    "SQL Server is not running on localhost:1433. From the project folder run 'docker compose up -d', then restart this application.",
                    isCritical: true);
            }
            else if (state.DatabaseProbeTask.IsCompleted)
            {
                PinSqlDatabaseAccess(state);
            }
        }

        if (state.DockerContainerTask.IsFaulted &&
            state.DockerTask.IsCompleted &&
            state.DockerReachable)
        {
            TryPinCheck(
                state,
                "docker-container",
                false,
                string.Empty,
                "Docker SQL container probe failed.",
                isCritical: false);
        }
        else if (state.DockerContainerTask.IsCompleted &&
            state.DockerTask.IsCompleted &&
            state.DockerReachable)
        {
            TryPinCheck(
                state,
                "docker-container",
                state.DockerSqlContainerRunning,
                "SQL Server Docker container is running.",
                "Docker is running, but no SQL Server container was found.",
                isCritical: false);
        }

        if (state.RootSourcesTask.IsFaulted)
        {
            TryPinCheck(
                state,
                "csv",
                false,
                string.Empty,
                $"Project root scan failed for '{ResolveSourceRootDirectory()}'.",
                isCritical: false);
            TryPinCheck(
                state,
                "sql-scripts",
                false,
                string.Empty,
                $"Project root scan failed for '{ResolveSourceRootDirectory()}'.",
                isCritical: false);
        }
        else if (state.RootSourcesTask.IsCompleted)
        {
            PinProjectRootFiles(state);
        }
    }

    private static void PinSqlDatabaseAccess(StartupCheckState state)
    {
        if (state.DatabaseProbe?.IsConnected == true)
        {
            int databaseCount = state.DatabaseProbe.DatabaseNames.Count;
            string message = databaseCount == 0
                ? "SQL Server is running. 0 accessible user databases were found."
                : $"SQL Server is running. {databaseCount} accessible database(s): {string.Join(", ", state.DatabaseProbe.DatabaseNames)}.";

            TryPinCheck(state, "sql", true, message, string.Empty, isCritical: false);
            return;
        }

        TryPinCheck(
            state,
            "sql",
            false,
            string.Empty,
            "SQL Server is running, but the application could not list accessible databases.",
            isCritical: true);
    }

    private static void PinProjectRootFiles(StartupCheckState state)
    {
        string rootDirectory = state.RootSources?.RootDirectory ?? ResolveSourceRootDirectory();

        IReadOnlyList<string> csvFiles = state.RootSources?.SourceFiles
            .Where(file => file.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
            .ToList() ?? [];

        IReadOnlyList<string> sqlFiles = state.RootSources?.SourceFiles
            .Where(file => file.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
            .ToList() ?? [];

        if (csvFiles.Count > 0)
        {
            TryPinCheck(
                state,
                "csv",
                true,
                $"Found {csvFiles.Count} .csv file(s) in project root: {string.Join(", ", csvFiles)}.",
                string.Empty,
                isCritical: false);
        }
        else
        {
            TryPinCheck(
                state,
                "csv",
                false,
                string.Empty,
                $"No .csv files were found in project root '{rootDirectory}'.",
                isCritical: false);
        }

        if (sqlFiles.Count > 0)
        {
            TryPinCheck(
                state,
                "sql-scripts",
                true,
                $"Found {sqlFiles.Count} .sql file(s) in project root: {string.Join(", ", sqlFiles)}.",
                string.Empty,
                isCritical: false);
        }
        else
        {
            TryPinCheck(
                state,
                "sql-scripts",
                false,
                string.Empty,
                $"No .sql files were found in project root '{rootDirectory}'.",
                isCritical: false);
        }
    }

    private static void TryPinCheck(
        StartupCheckState state,
        string key,
        bool success,
        string successMessage,
        string failureMessage,
        bool isCritical)
    {
        if (state.PinnedResults.Any(result => result.Key == key))
        {
            return;
        }

        state.PinnedResults.Add(new StartupCheckResult
        {
            Key = key,
            Success = success,
            Message = success ? successMessage : failureMessage,
            IsCritical = isCritical
        });
    }

    private static void WriteStartupChecksHeader(string linePrefix = "")
    {
        Console.WriteLine($"{linePrefix}{StartupChecksTitle}");
    }

    private static string FormatProgressLine(int step, string label)
    {
        int percent = step * 100 / ProgressStepCount;
        string bar = new string('#', step) + new string('-', ProgressStepCount - step);
        string trimmedLabel = label.Length > ProgressLabelWidth
            ? label[..ProgressLabelWidth]
            : label;

        return $"{trimmedLabel,-ProgressLabelWidth} [{bar}] {percent,3}%";
    }

    private static void WriteStatusBlock(int step, string progressLabel, bool isFirstPaint, string linePrefix = "")
    {
        string progressLine = $"{linePrefix}{FormatProgressLine(step, progressLabel)}";
        string cyclingLine = $"{linePrefix}  ..  {GetCyclingCheckMessage(step)}";

        if (isFirstPaint || Console.IsOutputRedirected)
        {
            Console.WriteLine(progressLine);
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine(cyclingLine);
            Console.ResetColor();
            return;
        }

        Console.Write("\x1b[2A");
        Console.Write($"\x1b[2K\r{progressLine}");
        Console.WriteLine();
        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.Write($"\x1b[2K\r{cyclingLine}");
        Console.ResetColor();
        Console.WriteLine();
    }

    private static void WritePinnedCheckLine(StartupCheckResult result, string linePrefix = "")
    {
        if (result.Success)
        {
            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine($"{linePrefix}  OK  {result.Message}");
        }
        else if (result.IsCritical)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"{linePrefix}  !!  {result.Message}");
        }
        else
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine($"{linePrefix}  --  {result.Message}");
        }

        Console.ResetColor();
    }

    private static void WriteInfrastructureWarnings(StartupInfrastructureReport report, string linePrefix = "")
    {
        if (report.DockerReachable && report.SqlRunning)
        {
            return;
        }

        Console.WriteLine();
        Console.ForegroundColor = ConsoleColor.Red;

        if (!report.DockerReachable)
        {
            Console.WriteLine($"{linePrefix}WARNING: Docker is not running.");
            Console.WriteLine($"{linePrefix}Start Docker Desktop, wait until it finishes starting, then restart this application.");
        }

        if (!report.SqlRunning)
        {
            Console.WriteLine($"{linePrefix}WARNING: SQL Server is not running on localhost:1433.");
            Console.WriteLine($"{linePrefix}From the project folder run 'docker compose up -d', or start SQL Server manually, then restart this application.");
        }

        Console.ResetColor();
    }

    private sealed class StartupCheckState
    {
        public List<StartupCheckResult> PinnedResults { get; } = [];

        public Task DockerTask { get; set; } = Task.CompletedTask;

        public Task SqlTask { get; set; } = Task.CompletedTask;

        public Task DockerContainerTask { get; set; } = Task.CompletedTask;

        public Task RootSourcesTask { get; set; } = Task.CompletedTask;

        public Task DatabaseProbeTask { get; set; } = Task.CompletedTask;

        public bool DockerReachable { get; set; }

        public bool SqlRunning { get; set; }

        public bool DockerSqlContainerRunning { get; set; }

        public StartupSourceDiscovery? RootSources { get; set; }

        public SqlServerDatabaseProbeResult? DatabaseProbe { get; set; }
    }

    public static StartupSourceDiscovery DiscoverRootSources()
    {
        return DiscoverRootSources(ResolveSourceRootDirectory());
    }

    /// Scans the chosen folder for the CSV and SQL files the app knows how to use.
    public static StartupSourceDiscovery DiscoverRootSources(string rootDirectory)
    {
        List<string> sourceFiles = Directory.Exists(rootDirectory)
            ? Directory.GetFiles(rootDirectory)
                .Where(path =>
                    path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) ||
                    path.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
                .Select(Path.GetFileName)
                .Where(fileName => !string.IsNullOrWhiteSpace(fileName))
                .OrderBy(fileName => fileName, StringComparer.OrdinalIgnoreCase)
                .Cast<string>()
                .ToList()
            : [];

        return new StartupSourceDiscovery
        {
            RootDirectory = rootDirectory,
            SourceFiles = sourceFiles
        };
    }

    private static string ResolveSourceRootDirectory()
    {
        string currentDirectory = Directory.GetCurrentDirectory();
        if (File.Exists(Path.Combine(currentDirectory, "OOTafeProject.csproj")))
        {
            return currentDirectory;
        }

        return AppContext.BaseDirectory;
    }
}
