using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OOTafeProject.Models;
using OOTafeProject.Services;

namespace OOTafeProject.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    private static readonly CultureInfo AustralianCulture = CultureInfo.GetCultureInfo("en-AU");
    private static readonly IBrush DefaultStatusBrush = new SolidColorBrush(Color.Parse("#304354"));
    private static readonly IBrush ErrorStatusBrush = new SolidColorBrush(Color.Parse("#B55252"));
    private const string CsvImportFailedMessage = "Csv import failed";

    private readonly ActivityCsvService _csvService = new();
    private readonly ActivityDatabaseService _databaseService = new();
    private readonly ActivityValidationService _validationService = new();
    private readonly ActivityAnalyticsService _analyticsService = new();
    private readonly ActivitySchedule _schedule = new();
    private readonly List<Activity> _csvActivities = [];
    private readonly List<Activity> _databaseActivities = [];
    private readonly List<Activity> _manualActivities = [];
    private readonly string _sourceRootDirectory;
    private bool _suppressSourceAutoLoad;
    private Window? _owner;
    private string? _fitnessFilePath;
    private string? _entertainmentFilePath;

    public MainWindowViewModel()
        : this(StartupLoader.DiscoverRootSources())
    {
    }

    public MainWindowViewModel(StartupSourceDiscovery startupSources)
    {
        _sourceRootDirectory = startupSources.RootDirectory;
        NewDateStartTime = DateTime.Today.AddHours(18).ToString("dd/MM/yyyy HH:mm", AustralianCulture);
        NewCost = "0";
        NewMinParticipants = "2";
        NewLocation = "Sydney Park";
        DatabaseCommandText = "GetAllActivities";
        DatabaseConnectionString =
            "Server=localhost,1433;Database=ActivitiesDb;User Id=sa;Password=my_password123;TrustServerCertificate=True;Encrypt=False;";
        LoadedFilesMessage = "CSV files and database rows have not been loaded yet.";
        StatusMessage = "Starting SQL Server...";
        InitialiseRootSourceFiles(startupSources.SourceFiles);
    }

    public void BeginSqlServerStartup()
    {
        _ = InitializeSqlServerAsync();
    }

    private async Task InitializeSqlServerAsync()
    {
        SqlServerStartupResult result = await SqlServerStartupService.EnsureRunningAsync();

        StatusMessage = result.IsReady
            ? $"{result.Message} Load CSV files or click Fill Database to populate the grid."
            : result.Message;
    }

    public IReadOnlyList<ActivityType> AvailableActivityTypes { get; } = Enum.GetValues<ActivityType>();

    public ObservableCollection<ActivityGridRow> ActivityRows { get; } = [];

    public ObservableCollection<string> RootSourceFiles { get; } = [];

    public ObservableCollection<string> AvailableFilterDates { get; } = [];

    [ObservableProperty]
    private ActivityType _selectedActivityType = ActivityType.Fitness;

    [ObservableProperty]
    private string _newDateStartTime = string.Empty;

    [ObservableProperty]
    private string _newTitle = string.Empty;

    [ObservableProperty]
    private string _newCost = string.Empty;

    [ObservableProperty]
    private string _newLocation = string.Empty;

    [ObservableProperty]
    private string _newMinParticipants = string.Empty;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private string? _selectedStartFilterDate;

    [ObservableProperty]
    private string? _selectedEndFilterDate;

    [ObservableProperty]
    private string _loadedFilesMessage = "No CSV files loaded yet.";

    [ObservableProperty]
    private string _currentSourceDisplay = "No file selected";

    [ObservableProperty]
    private string? _selectedRootSourceFile;

    [ObservableProperty]
    private string _databaseConnectionString = string.Empty;

    [ObservableProperty]
    private string _databaseCommandText = string.Empty;

    [ObservableProperty]
    private bool _useStoredProcedure = true;

    [ObservableProperty]
    private string _databaseStatusMessage = "No database data loaded yet.";

    [ObservableProperty]
    private string _statusMessage = "Load activity data to begin.";

    [ObservableProperty]
    private IBrush _statusMessageBrush = DefaultStatusBrush;

    [ObservableProperty]
    private string _totalActivitiesText = "0";

    [ObservableProperty]
    private string _totalCostText = "$0.00";

    [ObservableProperty]
    private string _averageCostText = "$0.00";

    [ObservableProperty]
    private string _freeActivitiesText = "0";

    [ObservableProperty]
    private string _mostExpensiveActivityText = "N/A";

    [ObservableProperty]
    private string _comparisonResultText = "No date comparison has been run.";

    [ObservableProperty]
    private ActivityGridRow? _selectedActivityRow;

    public bool IsFitnessSelected => SelectedActivityType == ActivityType.Fitness;

    public bool IsEntertainmentSelected => SelectedActivityType == ActivityType.Entertainment;

    public bool SelectedRowIsDatabaseActivity =>
        string.Equals(SelectedActivityRow?.Source, "Database", StringComparison.OrdinalIgnoreCase);

    public bool SelectedRowIsCsvActivity =>
        string.Equals(SelectedActivityRow?.Source, "CSV", StringComparison.OrdinalIgnoreCase);

    public void Attach(Window owner)
    {
        _owner = owner;
    }

    partial void OnSelectedActivityTypeChanged(ActivityType value)
    {
        OnPropertyChanged(nameof(IsFitnessSelected));
        OnPropertyChanged(nameof(IsEntertainmentSelected));
    }

    partial void OnSelectedRootSourceFileChanged(string? value)
    {
        CurrentSourceDisplay = string.IsNullOrWhiteSpace(value) ? "No file selected" : value;

        if (_suppressSourceAutoLoad || string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        string extension = Path.GetExtension(value).ToLowerInvariant();
        if (extension == ".csv")
        {
            _ = LoadCsvSourceFromRootAsync(Path.Combine(_sourceRootDirectory, value));
            return;
        }

        if (extension == ".sql")
        {
            StatusMessage = $"'{value}' is selected. Click Load Selected to execute the setup script and load database rows.";
        }
    }

    partial void OnSelectedActivityRowChanged(ActivityGridRow? value)
    {
        OnPropertyChanged(nameof(SelectedRowIsDatabaseActivity));
        OnPropertyChanged(nameof(SelectedRowIsCsvActivity));

        if (value is null)
        {
            return;
        }

        Activity? selectedActivity = FindActivityById(value.ActivityId);
        if (selectedActivity is null)
        {
            return;
        }

        PopulateEntryForm(selectedActivity);
        StatusMessage = $"Loaded activity ID {selectedActivity.ActivityId} into the entry form.";
    }

    partial void OnStatusMessageChanged(string value)
    {
        StatusMessageBrush = string.Equals(value, CsvImportFailedMessage, StringComparison.Ordinal)
            ? ErrorStatusBrush
            : DefaultStatusBrush;
    }

    [RelayCommand]
    private async Task LoadBundledSamplesAsync()
    {
        await FillAllCsvAsync();
    }

    [RelayCommand]
    private async Task StartDockerSqlServerAsync()
    {
        StatusMessage = "Starting SQL Server from Docker (docker compose up -d)...";
        SqlServerStartupResult result = await SqlServerStartupService.EnsureRunningAsync();
        StatusMessage = result.Message;
        DatabaseStatusMessage = result.IsReady
            ? "Docker SQL Server is ready on localhost:1433."
            : "Docker SQL Server is not ready.";
    }

    [RelayCommand]
    private async Task CreateDatabaseFromDockerAsync()
    {
        StatusMessage = "Ensuring Docker SQL Server is running before creating the database...";
        SqlServerStartupResult dockerResult = await SqlServerStartupService.EnsureRunningAsync();
        if (!dockerResult.IsReady)
        {
            StatusMessage = dockerResult.Message;
            DatabaseStatusMessage = "Cannot create the database until Docker SQL Server is ready.";
            return;
        }

        await SetupDatabaseAsync();
    }

    [RelayCommand]
    private async Task LoadDatabaseFromDockerAsync()
    {
        StatusMessage = "Ensuring Docker SQL Server is running before loading database records...";
        SqlServerStartupResult dockerResult = await SqlServerStartupService.EnsureRunningAsync();
        if (!dockerResult.IsReady)
        {
            StatusMessage = dockerResult.Message;
            DatabaseStatusMessage = "Cannot load database records until Docker SQL Server is ready.";
            return;
        }

        await LoadDatabaseActivitiesAsync();
    }

    [RelayCommand]
    private async Task ConnectDatabaseAsync()
    {
        if (!EnsureDatabaseConnectionConfigured())
        {
            return;
        }

        try
        {
            string connectionMessage = await _databaseService.ConnectAsync(DatabaseConnectionString);
            DatabaseStatusMessage = connectionMessage;
            StatusMessage = "Database connection successful.";
        }
        catch (Exception exception)
        {
            DatabaseStatusMessage = "Database connection failed.";
            StatusMessage = exception.Message;
        }
    }

    [RelayCommand]
    private async Task LoadCsvAsync()
    {
        string? selectedPath = await PickOpenFileAsync("Select an activities CSV file");
        if (string.IsNullOrWhiteSpace(selectedPath))
        {
            return;
        }

        await LoadCsvSourceFromRootAsync(selectedPath);
    }

    [RelayCommand]
    private async Task FillFitnessCsvAsync()
    {
        string? path = ResolveCsvPath("FitnessActivities.CSV");
        if (path is null)
        {
            StatusMessage = "Fitness CSV file was not found in the project root or application folder.";
            return;
        }

        _fitnessFilePath = path;
        await ReloadCsvActivitiesAsync();
    }

    [RelayCommand]
    private async Task FillEntertainmentCsvAsync()
    {
        string? path = ResolveCsvPath("EntertainmentActivities.CSV");
        if (path is null)
        {
            StatusMessage = "Entertainment CSV file was not found in the project root or application folder.";
            return;
        }

        _entertainmentFilePath = path;
        await ReloadCsvActivitiesAsync();
    }

    [RelayCommand]
    private async Task FillAllCsvAsync()
    {
        string? fitnessPath = ResolveCsvPath("FitnessActivities.CSV");
        string? entertainmentPath = ResolveCsvPath("EntertainmentActivities.CSV");

        if (fitnessPath is null && entertainmentPath is null)
        {
            StatusMessage = "No CSV files were found in the project root or application folder.";
            return;
        }

        if (fitnessPath is not null)
        {
            _fitnessFilePath = fitnessPath;
        }

        if (entertainmentPath is not null)
        {
            _entertainmentFilePath = entertainmentPath;
        }

        await ReloadCsvActivitiesAsync();
    }

    [RelayCommand]
    private async Task LoadFitnessCsvAsync()
    {
        string? selectedPath = await PickOpenFileAsync("Select the fitness activities CSV");
        if (string.IsNullOrWhiteSpace(selectedPath))
        {
            return;
        }

        _fitnessFilePath = selectedPath;
        await ReloadCsvActivitiesAsync();
    }

    [RelayCommand]
    private async Task LoadEntertainmentCsvAsync()
    {
        string? selectedPath = await PickOpenFileAsync("Select the entertainment activities CSV");
        if (string.IsNullOrWhiteSpace(selectedPath))
        {
            return;
        }

        _entertainmentFilePath = selectedPath;
        await ReloadCsvActivitiesAsync();
    }

    [RelayCommand]
    private async Task SetupDatabaseAsync()
    {
        if (!EnsureDatabaseConnectionConfigured())
        {
            return;
        }

        string? scriptPath = ResolveSetupScriptPath();
        if (scriptPath is null)
        {
            StatusMessage = "DB_Script.sql was not found in the project root or application folder.";
            return;
        }

        try
        {
            string executionMessage = await _databaseService.ExecuteSetupScriptAsync(
                DatabaseConnectionString,
                scriptPath);

            DatabaseStatusMessage = "Database setup completed.";
            StatusMessage = executionMessage;
        }
        catch (Exception exception)
        {
            DatabaseStatusMessage = "SQL script execution failed.";
            StatusMessage = exception.Message;
        }
    }

    [RelayCommand]
    private async Task LoadSelectedSourceAsync()
    {
        if (string.IsNullOrWhiteSpace(SelectedRootSourceFile))
        {
            StatusMessage = "Select a .csv or .sql file from the source dropdown first.";
            return;
        }

        string selectedPath = Path.Combine(_sourceRootDirectory, SelectedRootSourceFile);
        string extension = Path.GetExtension(selectedPath).ToLowerInvariant();

        if (extension == ".csv")
        {
            await LoadCsvSourceFromRootAsync(selectedPath);
            return;
        }

        if (extension == ".sql")
        {
            if (!EnsureDatabaseConnectionConfigured())
            {
                return;
            }

            try
            {
                string executionMessage = await _databaseService.ExecuteSetupScriptAsync(
                    DatabaseConnectionString,
                    selectedPath);

                IReadOnlyList<Activity> loadedActivities = await _databaseService.LoadActivitiesAsync(
                    DatabaseConnectionString,
                    "GetAllActivities",
                    true);

                _databaseActivities.Clear();
                _databaseActivities.AddRange(loadedActivities);
                RebuildSchedule();
                UpdateLoadedFilesMessage();
                DatabaseStatusMessage = $"Database rows loaded: {_databaseActivities.Count}";
                ComparisonResultText = "Showing all loaded activities.";
                StatusMessage = executionMessage;
            }
            catch (Exception exception)
            {
                DatabaseStatusMessage = "SQL script execution failed.";
                StatusMessage = exception.Message;
            }
            return;
        }

        StatusMessage = $"'{SelectedRootSourceFile}' is not a supported source type.";
    }

    [RelayCommand]
    private async Task LoadDatabaseActivitiesAsync()
    {
        if (string.IsNullOrWhiteSpace(DatabaseConnectionString))
        {
            StatusMessage = "Enter a SQL Server connection string before loading database activities.";
            return;
        }

        if (string.IsNullOrWhiteSpace(DatabaseCommandText))
        {
            StatusMessage = "Enter a stored procedure name or SQL query before loading database activities.";
            return;
        }

        try
        {
            _databaseActivities.Clear();
            IReadOnlyList<Activity> loadedActivities = await _databaseService.LoadActivitiesAsync(
                DatabaseConnectionString,
                DatabaseCommandText,
                UseStoredProcedure);

            _databaseActivities.AddRange(loadedActivities);
            RebuildSchedule();
            DatabaseStatusMessage = $"Database rows loaded: {_databaseActivities.Count}";
            StatusMessage = $"Imported {_databaseActivities.Count} activities from the database.";
            ComparisonResultText = "Showing all loaded activities.";
            UpdateLoadedFilesMessage();
        }
        catch (Exception exception)
        {
            DatabaseStatusMessage = "Database load failed.";
            StatusMessage = exception.Message;
        }
    }

    [RelayCommand]
    private async Task RefreshSourcesAsync()
    {
        RefreshRootSourceFiles();

        bool hasCsvSource = !string.IsNullOrWhiteSpace(_fitnessFilePath) || !string.IsNullOrWhiteSpace(_entertainmentFilePath);
        bool hasDatabaseSource = _databaseActivities.Count > 0;

        if (!hasCsvSource && !hasDatabaseSource)
        {
            StatusMessage = "There is nothing to refresh yet.";
            return;
        }

        try
        {
            if (hasCsvSource)
            {
                await ReloadCsvActivitiesAsync();
            }

            if (hasDatabaseSource)
            {
                IReadOnlyList<Activity> loadedActivities = await _databaseService.LoadActivitiesAsync(
                    DatabaseConnectionString,
                    DatabaseCommandText,
                    UseStoredProcedure);

                _databaseActivities.Clear();
                _databaseActivities.AddRange(loadedActivities);
            }

            RebuildSchedule();
            UpdateLoadedFilesMessage();
            ComparisonResultText = "Showing all loaded activities.";
            if (hasDatabaseSource)
            {
                DatabaseStatusMessage = $"Database rows loaded: {_databaseActivities.Count}";
            }

            StatusMessage = "Loaded sources refreshed successfully.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"Refresh failed: {exception.Message}";
        }
    }

    [RelayCommand]
    private void ClearDatabaseActivities()
    {
        _databaseActivities.Clear();
        SelectedActivityRow = null;
        OnPropertyChanged(nameof(SelectedRowIsCsvActivity));
        DatabaseStatusMessage = "Database data cleared.";
        RebuildSchedule();
        UpdateLoadedFilesMessage();
        StatusMessage = "Database activities removed from the display.";
    }

    [RelayCommand]
    private void ClearCsvActivities()
    {
        _csvActivities.Clear();
        _fitnessFilePath = null;
        _entertainmentFilePath = null;
        SelectedActivityRow = null;
        OnPropertyChanged(nameof(SelectedRowIsCsvActivity));
        RebuildSchedule();
        UpdateLoadedFilesMessage();
        StatusMessage = "CSV activities removed from the display.";
    }

    [RelayCommand]
    private void AddCsvActivity()
    {
        if (!TryBuildActivityFromInput(out Activity? activity, out string errorMessage))
        {
            StatusMessage = errorMessage;
            return;
        }

        Activity createdActivity = activity!;
        createdActivity.SourceLabel = "CSV";

        if (!EnsureCsvFileLoadedForType(createdActivity.ActivityType))
        {
            return;
        }

        IReadOnlyList<string> validationErrors = _validationService.Validate(createdActivity, _schedule.Activities);
        if (validationErrors.Count > 0)
        {
            StatusMessage = string.Join(Environment.NewLine, validationErrors);
            return;
        }

        _csvActivities.Add(createdActivity);
        PersistCsvActivities();
        RebuildSchedule();
        UpdateLoadedFilesMessage();
        ResetEntryForm();
        StatusMessage = $"CSV {createdActivity.ActivityType.ToString().ToLowerInvariant()} activity '{createdActivity.Title}' added successfully.";
    }

    [RelayCommand]
    private void UpdateSelectedCsvActivity()
    {
        if (!SelectedRowIsCsvActivity || SelectedActivityRow is null)
        {
            StatusMessage = "Select a CSV row before attempting a CSV update.";
            return;
        }

        Activity? existingActivity = FindActivityById(SelectedActivityRow.ActivityId);
        if (existingActivity is null)
        {
            StatusMessage = "The selected CSV activity could not be found.";
            return;
        }

        if (!TryBuildActivityFromInput(out Activity? activity, out string errorMessage))
        {
            StatusMessage = errorMessage;
            return;
        }

        Activity updatedActivity = activity!;
        updatedActivity.ActivityId = existingActivity.ActivityId;
        updatedActivity.SourceLabel = "CSV";

        if (!EnsureCsvFileLoadedForType(updatedActivity.ActivityType))
        {
            return;
        }

        IReadOnlyList<string> validationErrors = _validationService.Validate(updatedActivity, _schedule.Activities);
        if (validationErrors.Count > 0)
        {
            StatusMessage = string.Join(Environment.NewLine, validationErrors);
            return;
        }

        int existingIndex = _csvActivities.FindIndex(activityItem => activityItem.ActivityId == existingActivity.ActivityId);
        if (existingIndex < 0)
        {
            StatusMessage = "The selected CSV activity is no longer available.";
            return;
        }

        _csvActivities[existingIndex] = updatedActivity;
        PersistCsvActivities();
        RebuildSchedule();
        UpdateLoadedFilesMessage();
        StatusMessage = $"CSV activity ID {updatedActivity.ActivityId} updated successfully.";
    }

    [RelayCommand]
    private void DeleteSelectedCsvActivity()
    {
        if (!SelectedRowIsCsvActivity || SelectedActivityRow is null)
        {
            StatusMessage = "Select a CSV row before attempting a CSV delete.";
            return;
        }

        int selectedActivityId = SelectedActivityRow.ActivityId;
        int removedCount = _csvActivities.RemoveAll(activity => activity.ActivityId == selectedActivityId);
        if (removedCount == 0)
        {
            StatusMessage = "The selected CSV activity is no longer available.";
            return;
        }

        PersistCsvActivities();
        RebuildSchedule();
        UpdateLoadedFilesMessage();
        ResetEntryForm();
        StatusMessage = $"CSV activity ID {selectedActivityId} deleted successfully.";
    }

    [RelayCommand]
    private async Task AddActivityAsync()
    {
        if (!EnsureDatabaseConnectionConfigured())
        {
            return;
        }

        if (!TryBuildActivityFromInput(out Activity? activity, out string errorMessage))
        {
            StatusMessage = errorMessage;
            return;
        }

        Activity createdActivity = activity!;
        IReadOnlyList<string> validationErrors = _validationService.Validate(createdActivity, _schedule.Activities);
        if (validationErrors.Count > 0)
        {
            StatusMessage = string.Join(Environment.NewLine, validationErrors);
            return;
        }

        try
        {
            await _databaseService.AddActivityAsync(DatabaseConnectionString, createdActivity);

            // Legacy Part 2 file-based operation retained for assessor review:
            // _manualActivities.Add(createdActivity);
            // RebuildSchedule();

            await ReloadDatabaseActivitiesAfterMutationAsync(
                $"{createdActivity.ActivityType} activity '{createdActivity.Title}' inserted into the database.");
            ResetEntryForm();
        }
        catch (Exception exception)
        {
            StatusMessage = $"Database insert failed: {exception.Message}";
        }
    }

    [RelayCommand]
    private async Task UpdateSelectedDatabaseActivityAsync()
    {
        if (!EnsureDatabaseConnectionConfigured())
        {
            return;
        }

        if (!SelectedRowIsDatabaseActivity || SelectedActivityRow is null)
        {
            StatusMessage = "Select a database row before attempting an update.";
            return;
        }

        if (!TryBuildActivityFromInput(out Activity? activity, out string errorMessage))
        {
            StatusMessage = errorMessage;
            return;
        }

        Activity updatedActivity = activity!;
        updatedActivity.ActivityId = SelectedActivityRow.ActivityId;
        updatedActivity.SourceLabel = "Database";

        IReadOnlyList<string> validationErrors = _validationService.Validate(updatedActivity, _schedule.Activities);
        if (validationErrors.Count > 0)
        {
            StatusMessage = string.Join(Environment.NewLine, validationErrors);
            return;
        }

        try
        {
            await _databaseService.UpdateActivityAsync(DatabaseConnectionString, updatedActivity);
            await ReloadDatabaseActivitiesAfterMutationAsync(
                $"Database activity ID {updatedActivity.ActivityId} updated successfully.");
        }
        catch (Exception exception)
        {
            StatusMessage = $"Database update failed: {exception.Message}";
        }
    }

    [RelayCommand]
    private async Task DeleteSelectedDatabaseActivityAsync()
    {
        if (!EnsureDatabaseConnectionConfigured())
        {
            return;
        }

        if (!SelectedRowIsDatabaseActivity || SelectedActivityRow is null)
        {
            StatusMessage = "Select a database row before attempting a delete.";
            return;
        }

        int activityId = SelectedActivityRow.ActivityId;

        try
        {
            await _databaseService.DeleteActivityAsync(DatabaseConnectionString, activityId);
            await ReloadDatabaseActivitiesAfterMutationAsync($"Database activity ID {activityId} deleted successfully.");
            ResetEntryForm();
        }
        catch (Exception exception)
        {
            StatusMessage = $"Database delete failed: {exception.Message}";
        }
    }

    [RelayCommand]
    private void ApplyDateFilter()
    {
        if (string.IsNullOrWhiteSpace(SelectedStartFilterDate) || string.IsNullOrWhiteSpace(SelectedEndFilterDate))
        {
            StatusMessage = "Choose both a start date and an end date before filtering.";
            return;
        }

        if (!TryParseDate(SelectedStartFilterDate, out DateTime startDate))
        {
            StatusMessage = "Choose a valid start date from the dropdown.";
            return;
        }

        if (!TryParseDate(SelectedEndFilterDate, out DateTime endDate))
        {
            StatusMessage = "Choose a valid end date from the dropdown.";
            return;
        }

        if (startDate.Date > endDate.Date)
        {
            StatusMessage = "The start date must be earlier than or equal to the end date.";
            return;
        }

        IReadOnlyList<Activity> filteredActivities = _analyticsService.FilterByDateRange(
            _schedule.Activities,
            startDate,
            endDate);

        PopulateGrid(filteredActivities);
        ComparisonResultText =
            $"{filteredActivities.Count} activities found from {startDate:dd/MM/yyyy} to {endDate:dd/MM/yyyy}.";
        StatusMessage = "Date range filter completed successfully.";
    }

    [RelayCommand]
    private void ClearDateFilter()
    {
        PopulateGrid(_schedule.Activities);
        ComparisonResultText = "Showing all loaded activities.";
        StatusMessage = "Date range filter cleared.";
    }

    [RelayCommand]
    private void SearchActivities()
    {
        string query = SearchText.Trim();
        if (string.IsNullOrWhiteSpace(query))
        {
            PopulateGrid(_schedule.Activities);
            ComparisonResultText = "Showing all loaded activities.";
            StatusMessage = "Enter a name or date to search.";
            return;
        }

        List<Activity> filteredActivities = _schedule.Activities
            .Where(activity => ActivityMatchesSearch(activity, query))
            .ToList();

        PopulateGrid(filteredActivities);
        ComparisonResultText = $"{filteredActivities.Count} activities match '{query}'.";
        StatusMessage = filteredActivities.Count == 0
            ? $"No activities matched '{query}'."
            : $"Found {filteredActivities.Count} matching activities.";
    }

    [RelayCommand]
    private void ClearSearch()
    {
        SearchText = string.Empty;
        PopulateGrid(_schedule.Activities);
        ComparisonResultText = "Showing all loaded activities.";
        StatusMessage = "Search cleared.";
    }

    [RelayCommand]
    private async Task ExportCombinedCsvAsync()
    {
        if (_schedule.Activities.Count == 0)
        {
            StatusMessage = "Load or add activities before exporting a CSV file.";
            return;
        }

        string? outputPath = await PickSaveFileAsync("Export combined activity CSV");
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            return;
        }

        _csvService.ExportCombinedActivities(outputPath, _schedule.Activities);
        StatusMessage = $"Combined CSV exported to {outputPath}.";
    }

    [RelayCommand]
    private void ResetEntryForm()
    {
        SelectedActivityRow = null;
        NewTitle = string.Empty;
        NewCost = "0";
        NewDateStartTime = DateTime.Today.AddHours(18).ToString("dd/MM/yyyy HH:mm", AustralianCulture);
        NewLocation = "Sydney Park";
        NewMinParticipants = "2";
    }

    private static string? ResolveCsvPath(string fileName, string sourceRootDirectory)
    {
        string rootPath = Path.Combine(sourceRootDirectory, fileName);
        if (File.Exists(rootPath))
        {
            return rootPath;
        }

        string bundledPath = Path.Combine(AppContext.BaseDirectory, fileName);
        return File.Exists(bundledPath) ? bundledPath : null;
    }

    private string? ResolveCsvPath(string fileName) => ResolveCsvPath(fileName, _sourceRootDirectory);

    private string? ResolveSetupScriptPath()
    {
        string rootPath = Path.Combine(_sourceRootDirectory, "DB_Script.sql");
        if (File.Exists(rootPath))
        {
            return rootPath;
        }

        string bundledPath = Path.Combine(AppContext.BaseDirectory, "DB_Script.sql");
        return File.Exists(bundledPath) ? bundledPath : null;
    }

    private async Task ReloadCsvActivitiesAsync()
    {
        try
        {
            _csvActivities.Clear();

            if (!string.IsNullOrWhiteSpace(_fitnessFilePath))
            {
                _csvActivities.AddRange(_csvService.LoadFitnessActivities(_fitnessFilePath));
            }

            if (!string.IsNullOrWhiteSpace(_entertainmentFilePath))
            {
                _csvActivities.AddRange(_csvService.LoadEntertainmentActivities(_entertainmentFilePath));
            }

            RebuildSchedule();
            UpdateLoadedFilesMessage();

            StatusMessage =
                $"Imported {_csvActivities.Count} activities from the selected CSV file(s).";
            ComparisonResultText = "Showing all loaded activities.";
        }
        catch (Exception)
        {
            StatusMessage = CsvImportFailedMessage;
        }

        await Task.CompletedTask;
    }

    private void RebuildSchedule()
    {
        List<Activity> mergedActivities = _csvActivities
            .Concat(_databaseActivities)
            .Concat(_manualActivities)
            .OrderBy(activity => activity.DateStartTime)
            .ThenBy(activity => activity.Title)
            .ToList();

        EnsureUniqueActivityIds(mergedActivities);

        _schedule.ReplaceAll(mergedActivities);
        RefreshAvailableFilterDates();
        ApplyCurrentSearch();
        UpdateSummary();
    }

    private void RefreshAvailableFilterDates()
    {
        string? previousStartDate = SelectedStartFilterDate;
        string? previousEndDate = SelectedEndFilterDate;

        AvailableFilterDates.Clear();

        List<string> dates = _schedule.Activities
            .Select(activity => activity.DateStartTime.Date)
            .Distinct()
            .OrderBy(date => date)
            .Select(date => date.ToString("dd/MM/yyyy", AustralianCulture))
            .ToList();

        foreach (string date in dates)
        {
            AvailableFilterDates.Add(date);
        }

        if (AvailableFilterDates.Count == 0)
        {
            SelectedStartFilterDate = null;
            SelectedEndFilterDate = null;
            return;
        }

        SelectedStartFilterDate = !string.IsNullOrWhiteSpace(previousStartDate) &&
                                  AvailableFilterDates.Contains(previousStartDate)
            ? previousStartDate
            : AvailableFilterDates[0];

        SelectedEndFilterDate = !string.IsNullOrWhiteSpace(previousEndDate) &&
                                AvailableFilterDates.Contains(previousEndDate)
            ? previousEndDate
            : AvailableFilterDates[^1];
    }

    private void PopulateGrid(IEnumerable<Activity> activities)
    {
        ActivityRows.Clear();

        foreach (Activity activity in activities)
        {
            ActivityRows.Add(ToGridRow(activity));
        }
    }

    private void ApplyCurrentSearch()
    {
        string query = SearchText.Trim();
        if (string.IsNullOrWhiteSpace(query))
        {
            PopulateGrid(_schedule.Activities);
            return;
        }

        PopulateGrid(_schedule.Activities.Where(activity => ActivityMatchesSearch(activity, query)));
    }

    private void UpdateSummary()
    {
        ActivitySummary summary = _analyticsService.BuildSummary(_schedule.Activities);
        TotalActivitiesText = summary.TotalActivities.ToString();
        TotalCostText = summary.TotalCost.ToString("C", AustralianCulture);
        AverageCostText = summary.AverageCost.ToString("C", AustralianCulture);
        FreeActivitiesText = summary.FreeActivities.ToString();
        MostExpensiveActivityText = summary.MostExpensiveTitle;
    }

    private void UpdateLoadedFilesMessage()
    {
        string fitnessName = string.IsNullOrWhiteSpace(_fitnessFilePath)
            ? "Not loaded"
            : Path.GetFileName(_fitnessFilePath);
        string entertainmentName = string.IsNullOrWhiteSpace(_entertainmentFilePath)
            ? "Not loaded"
            : Path.GetFileName(_entertainmentFilePath);
        string databaseSummary = _databaseActivities.Count == 0
            ? "DB: Not loaded"
            : $"DB: {_databaseActivities.Count} rows";

        LoadedFilesMessage = $"Fitness CSV: {fitnessName} | Entertainment CSV: {entertainmentName} | {databaseSummary}";
        CurrentSourceDisplay = $"CSV: {fitnessName}, {entertainmentName} | {databaseSummary}";
    }

    private void RefreshRootSourceFiles()
    {
        StartupSourceDiscovery startupSources = StartupLoader.DiscoverRootSources(_sourceRootDirectory);
        InitialiseRootSourceFiles(startupSources.SourceFiles);
    }

    private async Task LoadCsvSourceFromRootAsync(string selectedPath)
    {
        if (!_csvService.TryDetectActivityCsvKind(selectedPath, out ActivityCsvKind csvKind))
        {
            StatusMessage = File.Exists(selectedPath) && new FileInfo(selectedPath).Length == 0
                ? $"'{Path.GetFileName(selectedPath)}' is empty."
                : $"'{Path.GetFileName(selectedPath)}' does not match the supported activity CSV format.";
            return;
        }

        if (csvKind == ActivityCsvKind.Fitness)
        {
            _fitnessFilePath = selectedPath;
        }
        else
        {
            _entertainmentFilePath = selectedPath;
        }

        await ReloadCsvActivitiesAsync();
    }

    private bool EnsureCsvFileLoadedForType(ActivityType activityType)
    {
        bool fileLoaded = activityType switch
        {
            ActivityType.Fitness => !string.IsNullOrWhiteSpace(_fitnessFilePath),
            ActivityType.Entertainment => !string.IsNullOrWhiteSpace(_entertainmentFilePath),
            _ => false
        };

        if (fileLoaded)
        {
            return true;
        }

        StatusMessage = activityType == ActivityType.Fitness
            ? "Load a fitness CSV file before adding or updating fitness CSV records."
            : "Load an entertainment CSV file before adding or updating entertainment CSV records.";
        return false;
    }

    private bool EnsureDatabaseConnectionConfigured()
    {
        if (!string.IsNullOrWhiteSpace(DatabaseConnectionString))
        {
            return true;
        }

        StatusMessage = "Enter a SQL Server connection string before running database operations.";
        return false;
    }

    private async Task ReloadDatabaseActivitiesAfterMutationAsync(string successMessage)
    {
        DatabaseCommandText = "GetAllActivities";
        UseStoredProcedure = true;

        _databaseActivities.Clear();
        IReadOnlyList<Activity> loadedActivities = await _databaseService.LoadActivitiesAsync(
            DatabaseConnectionString,
            DatabaseCommandText,
            UseStoredProcedure);

        _databaseActivities.AddRange(loadedActivities);
        RebuildSchedule();
        UpdateLoadedFilesMessage();
        ComparisonResultText = "Showing all loaded activities.";
        DatabaseStatusMessage = $"Database rows loaded: {_databaseActivities.Count}";
        StatusMessage = successMessage;
    }

    private void PersistCsvActivities()
    {
        if (!string.IsNullOrWhiteSpace(_fitnessFilePath))
        {
            _csvService.SaveFitnessActivities(
                _fitnessFilePath,
                _csvActivities.OfType<FitnessActivity>());
        }

        if (!string.IsNullOrWhiteSpace(_entertainmentFilePath))
        {
            _csvService.SaveEntertainmentActivities(
                _entertainmentFilePath,
                _csvActivities.OfType<EntertainmentActivity>());
        }
    }

    private Activity? FindActivityById(int activityId)
    {
        return _schedule.Activities.FirstOrDefault(activity => activity.ActivityId == activityId);
    }

    private void PopulateEntryForm(Activity activity)
    {
        SelectedActivityType = activity.ActivityType;
        NewDateStartTime = activity.DateStartTime.ToString("dd/MM/yyyy HH:mm", AustralianCulture);
        NewTitle = activity.Title;
        NewCost = activity.Cost.ToString("0.##", AustralianCulture);
        NewLocation = activity is FitnessActivity fitnessActivity ? fitnessActivity.Location : string.Empty;
        NewMinParticipants = activity is EntertainmentActivity entertainmentActivity
            ? entertainmentActivity.MinParticipants.ToString(AustralianCulture)
            : "2";
    }

    private static void EnsureUniqueActivityIds(IList<Activity> activities)
    {
        var usedIds = new HashSet<int>();
        int nextAvailableId = activities
            .Where(activity => activity.ActivityId > 0)
            .Select(activity => activity.ActivityId)
            .DefaultIfEmpty(0)
            .Max() + 1;

        foreach (Activity activity in activities)
        {
            if (activity.ActivityId > 0 && usedIds.Add(activity.ActivityId))
            {
                continue;
            }

            while (!usedIds.Add(nextAvailableId))
            {
                nextAvailableId++;
            }

            activity.ActivityId = nextAvailableId;
            nextAvailableId++;
        }
    }

    private bool TryBuildActivityFromInput(out Activity? activity, out string errorMessage)
    {
        activity = null;
        errorMessage = string.Empty;

        if (!TryParseDateTime(NewDateStartTime, out DateTime parsedDateTime))
        {
            errorMessage = "Enter the date and time using dd/MM/yyyy HH:mm.";
            return false;
        }

        if (!TryParseCost(NewCost, out decimal parsedCost))
        {
            errorMessage = "Enter a valid numeric cost.";
            return false;
        }

        int nextActivityId = _schedule.GetNextActivityId();

        if (SelectedActivityType == ActivityType.Fitness)
        {
            activity = new FitnessActivity(
                nextActivityId,
                parsedDateTime,
                NewTitle.Trim(),
                parsedCost,
                NewLocation.Trim());
            return true;
        }

        if (!int.TryParse(NewMinParticipants, out int parsedMinParticipants))
        {
            errorMessage = "Enter a whole number for minimum participants.";
            return false;
        }

        activity = new EntertainmentActivity(
            nextActivityId,
            parsedDateTime,
            NewTitle.Trim(),
            parsedCost,
            parsedMinParticipants);
        return true;
    }

    private static bool TryParseDateTime(string rawValue, out DateTime parsedDateTime)
    {
        string[] acceptedFormats =
        [
            "d/MM/yyyy H:mm",
            "d/MM/yyyy HH:mm",
            "dd/MM/yyyy H:mm",
            "dd/MM/yyyy HH:mm"
        ];

        return DateTime.TryParseExact(rawValue, acceptedFormats, AustralianCulture, DateTimeStyles.None, out parsedDateTime)
               || DateTime.TryParse(rawValue, AustralianCulture, DateTimeStyles.None, out parsedDateTime);
    }

    private static bool TryParseDate(string rawValue, out DateTime parsedDate)
    {
        string[] acceptedFormats =
        [
            "d/MM/yyyy",
            "dd/MM/yyyy"
        ];

        return DateTime.TryParseExact(rawValue, acceptedFormats, AustralianCulture, DateTimeStyles.None, out parsedDate)
               || DateTime.TryParse(rawValue, AustralianCulture, DateTimeStyles.None, out parsedDate);
    }

    private static bool TryParseCost(string rawValue, out decimal parsedCost)
    {
        return decimal.TryParse(rawValue, NumberStyles.Number, AustralianCulture, out parsedCost)
               || decimal.TryParse(rawValue, NumberStyles.Number, CultureInfo.InvariantCulture, out parsedCost);
    }

    private static bool ActivityMatchesSearch(Activity activity, string query)
    {
        if (activity.Title.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string formattedDateTime = activity.DateStartTime.ToString("dd/MM/yyyy HH:mm", AustralianCulture);
        if (formattedDateTime.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return TryParseDate(query, out DateTime parsedDate) &&
               activity.DateStartTime.Date == parsedDate.Date;
    }

    private static ActivityGridRow ToGridRow(Activity activity)
    {
        return new ActivityGridRow
        {
            ActivityId = activity.ActivityId,
            ActivityType = activity.ActivityType.ToString(),
            Source = activity.SourceLabel,
            DateStartTime = activity.DateStartTime.ToString("dd/MM/yyyy HH:mm", AustralianCulture),
            Title = activity.Title,
            Cost = activity.Cost,
            Location = activity is FitnessActivity fitness ? fitness.Location : string.Empty,
            MinParticipants = activity is EntertainmentActivity entertainment ? entertainment.MinParticipants : null
        };
    }

    private async Task<string?> PickOpenFileAsync(string title)
    {
        IStorageProvider? storageProvider = GetStorageProvider();
        if (storageProvider is null)
        {
            StatusMessage = "The file picker is not available.";
            return null;
        }

        IReadOnlyList<IStorageFile> files = await storageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("CSV files") { Patterns = ["*.csv", "*.CSV"] }
            ]
        });

        return files.Count == 0 ? null : files[0].TryGetLocalPath();
    }

    private async Task<string?> PickSaveFileAsync(string title)
    {
        IStorageProvider? storageProvider = GetStorageProvider();
        if (storageProvider is null)
        {
            StatusMessage = "The save dialog is not available.";
            return null;
        }

        IStorageFile? file = await storageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = "CombinedActivities.csv",
            DefaultExtension = "csv",
            FileTypeChoices =
            [
                new FilePickerFileType("CSV files") { Patterns = ["*.csv"] }
            ]
        });

        return file?.TryGetLocalPath();
    }

    private void InitialiseRootSourceFiles(IReadOnlyList<string> sourceFiles)
    {
        _suppressSourceAutoLoad = true;
        RootSourceFiles.Clear();
        foreach (string sourceFile in sourceFiles)
        {
            RootSourceFiles.Add(sourceFile);
        }

        if (RootSourceFiles.Count == 0)
        {
            SelectedRootSourceFile = null;
            _suppressSourceAutoLoad = false;
            return;
        }

        if (string.IsNullOrWhiteSpace(SelectedRootSourceFile) || !RootSourceFiles.Contains(SelectedRootSourceFile))
        {
            SelectedRootSourceFile = RootSourceFiles[0];
        }

        _suppressSourceAutoLoad = false;
    }

    private IStorageProvider? GetStorageProvider()
    {
        return _owner is null ? null : TopLevel.GetTopLevel(_owner)?.StorageProvider;
    }
}
