using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using OOTafeProject.ViewModels;
using OOTafeProject.Views;

namespace OOTafeProject;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            StartupSourceDiscovery startupSources = StartupLoader.DiscoverRootSources();
            var viewModel = new MainWindowViewModel(startupSources);
            var mainWindow = new MainWindow
            {
                DataContext = viewModel,
            };
            viewModel.Attach(mainWindow);
            desktop.MainWindow = mainWindow;
            StartupLoader.ApplyLatestReportToViewModel(viewModel);
            viewModel.BeginSqlServerStartup();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
