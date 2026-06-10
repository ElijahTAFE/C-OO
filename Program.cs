using Avalonia;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace OOTafeProject;

sealed class Program
{
    private const string StartupAnimationOnlyArgument = "--startup-animation-only";

    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Contains(StartupAnimationOnlyArgument, StringComparer.OrdinalIgnoreCase))
        {
            StartupLoader.Show();
            return;
        }

        Environment.SetEnvironmentVariable("AVALONIA_TELEMETRY_OPTOUT", "1");
        TryRunStartupAnimationInSeparateTerminal();
        StartupInfrastructureReport startupReport = StartupLoader.RunInfrastructureChecks();
        if (!Console.IsOutputRedirected)
        {
            StartupLoader.WriteInfrastructureReportToConsole(startupReport, showProgressAnimation: false);
        }

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("Application startup failed.");
            Console.Error.WriteLine(exception);
            throw;
        }
    }

    // Avalonia uses this method to configure and start the desktop application.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new AvaloniaNativePlatformOptions
            {
                RenderingMode =
                [
                    AvaloniaNativeRenderingMode.Metal,
                    AvaloniaNativeRenderingMode.OpenGl,
                    AvaloniaNativeRenderingMode.Software
                ]
            })
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace();

    private static void TryRunStartupAnimationInSeparateTerminal()
    {
        try
        {
            if (OperatingSystem.IsMacOS())
            {
                RunStartupAnimationInMacTerminal();
                return;
            }

            if (OperatingSystem.IsWindows())
            {
                RunStartupAnimationInWindowsTerminal();
            }
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("Startup animation terminal launch failed.");
            Console.Error.WriteLine(exception);
        }
    }

    private static void RunStartupAnimationInMacTerminal()
    {
        (string signalPath, string scriptPath) = CreateStartupSignalPaths(".command");
        string scriptContents = $$"""
#!/bin/zsh
{{BuildAnimationCommand(quoteForWindows: false)}}
EXIT_CODE=$?
touch {{QuoteForShell(signalPath)}}
/usr/bin/osascript -e 'tell application "Terminal" to close front window' saving no >/dev/null 2>&1
exit $EXIT_CODE
""";

        File.WriteAllText(scriptPath, scriptContents);
        RunProcess("/bin/chmod", "+x", scriptPath);
        RunProcess("/usr/bin/open", "-a", "Terminal", scriptPath);

        WaitForStartupAnimation(signalPath, scriptPath);
    }

    private static void RunStartupAnimationInWindowsTerminal()
    {
        (string signalPath, string scriptPath) = CreateStartupSignalPaths(".bat");
        string animationCommand = BuildAnimationCommand(quoteForWindows: true);
        string scriptContents = $"""
@echo off
{animationCommand}
set EXIT_CODE=%ERRORLEVEL%
copy /y nul {QuoteForCmd(signalPath)} >nul
exit /b %EXIT_CODE%
""";

        File.WriteAllText(scriptPath, scriptContents);

        string comSpec = Environment.GetEnvironmentVariable("COMSPEC") ?? "cmd.exe";
        RunProcess(comSpec, "/c", $"start \"OOTafe Startup\" cmd /c {QuoteForCmd(scriptPath)}");

        WaitForStartupAnimation(signalPath, scriptPath);
    }

    private static (string SignalPath, string ScriptPath) CreateStartupSignalPaths(string scriptExtension)
    {
        string tempDirectory = Path.Combine(Path.GetTempPath(), "ootafe-startup");
        Directory.CreateDirectory(tempDirectory);

        string id = Guid.NewGuid().ToString("N");
        string signalPath = Path.Combine(tempDirectory, $"startup-{id}.done");
        string scriptPath = Path.Combine(tempDirectory, $"startup-{id}{scriptExtension}");
        return (signalPath, scriptPath);
    }

    private static void WaitForStartupAnimation(string signalPath, string scriptPath)
    {
        WaitForSignal(signalPath, TimeSpan.FromSeconds(20));
        TryDeleteFile(signalPath);
        TryDeleteFile(scriptPath);
    }

    private static string BuildAnimationCommand(bool quoteForWindows)
    {
        string? processPath = Environment.ProcessPath;
        string assemblyPath = Path.Combine(AppContext.BaseDirectory, "OOTafeProject.dll");
        string appHostPath = Path.Combine(AppContext.BaseDirectory, "OOTafeProject.exe");
        string appHostPathWithoutExtension = Path.Combine(AppContext.BaseDirectory, "OOTafeProject");

        string Quote(string value) => quoteForWindows ? QuoteForCmd(value) : QuoteForShell(value);

        if (!string.IsNullOrWhiteSpace(processPath) &&
            !string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            return $"{Quote(processPath)} {StartupAnimationOnlyArgument}";
        }

        if (File.Exists(appHostPath))
        {
            return $"{Quote(appHostPath)} {StartupAnimationOnlyArgument}";
        }

        if (File.Exists(appHostPathWithoutExtension))
        {
            return $"{Quote(appHostPathWithoutExtension)} {StartupAnimationOnlyArgument}";
        }

        return $"{Quote(processPath ?? "dotnet")} exec {Quote(assemblyPath)} {StartupAnimationOnlyArgument}";
    }

    private static void WaitForSignal(string signalPath, TimeSpan timeout)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();

        while (stopwatch.Elapsed < timeout)
        {
            if (File.Exists(signalPath))
            {
                return;
            }

            Thread.Sleep(100);
        }
    }

    private static void RunProcess(string fileName, params string[] arguments)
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

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Could not start process {fileName}.");

        process.WaitForExit();
    }

    private static string QuoteForShell(string value)
    {
        return "'" + value.Replace("'", "'\"'\"'") + "'";
    }

    private static string QuoteForCmd(string value)
    {
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Cleanup failure should not block application startup.
        }
    }
}
