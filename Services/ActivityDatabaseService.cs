using System.Data;
using Microsoft.Data.SqlClient;
using OOTafeProject.Models;

namespace OOTafeProject.Services;

public sealed class ActivityDatabaseService
{
    /// Runs the setup script in batches and skips recreating the database if it is already there.
    public async Task<string> ExecuteSetupScriptAsync(
        string connectionString,
        string scriptPath,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(scriptPath))
        {
            throw new InvalidOperationException($"The SQL setup script '{scriptPath}' could not be found.");
        }

        string scriptText = await File.ReadAllTextAsync(scriptPath, cancellationToken);
        string targetDatabaseName = GetTargetDatabaseName(connectionString);

        try
        {
            string masterConnectionString = BuildMasterConnectionString(connectionString);

            if (await IsDatabaseReadyAsync(masterConnectionString, targetDatabaseName, cancellationToken))
            {
                return $"{targetDatabaseName} is already configured. Loaded existing records instead of rerunning the setup script.";
            }

            bool databaseExists = await DatabaseExistsAsync(
                masterConnectionString,
                targetDatabaseName,
                cancellationToken);

            IReadOnlyList<string> scriptBatches = SplitSqlBatches(scriptText);
            await using SqlConnection connection = await OpenConnectionAsync(masterConnectionString, cancellationToken);

            foreach (string batch in scriptBatches)
            {
                if (databaseExists && IsCreateDatabaseBatch(batch))
                {
                    continue;
                }

                await using var command = new SqlCommand(batch, connection)
                {
                    CommandType = CommandType.Text
                };

                await command.ExecuteNonQueryAsync(cancellationToken);

                if (IsCreateDatabaseBatch(batch))
                {
                    databaseExists = true;
                }
            }

            return $"{Path.GetFileName(scriptPath)} executed successfully.";
        }
        catch (SqlException exception)
        {
            throw new InvalidOperationException(DescribeSetupFailure(scriptPath, exception), exception);
        }
    }

    public static string DescribeSetupFailure(string scriptPath, Exception exception)
    {
        List<string> messages = [];
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (!string.IsNullOrWhiteSpace(current.Message))
            {
                messages.Add(current.Message.Trim());
            }
        }

        string combined = string.Join(" ", messages.Distinct(StringComparer.OrdinalIgnoreCase));
        string baseMessage =
            $"Could not execute the SQL setup script '{Path.GetFileName(scriptPath)}'. {combined}";

        if (IsConnectionFailure(combined))
        {
            return
                $"{baseMessage} Start SQL Server on localhost:1433 first. From the project folder run: docker compose up -d";
        }

        if (combined.Contains("already exists", StringComparison.OrdinalIgnoreCase))
        {
            return
                $"{baseMessage} The database objects already exist. If setup is incomplete, drop ActivitiesDb in SQL Server and run setup again.";
        }

        return baseMessage;
    }

    public static string DescribeDatabaseFailure(string operation, Exception exception)
    {
        List<string> messages = [];
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (!string.IsNullOrWhiteSpace(current.Message))
            {
                messages.Add(current.Message.Trim());
            }
        }

        string combined = string.Join(" ", messages.Distinct(StringComparer.OrdinalIgnoreCase));
        string baseMessage = $"Database {operation} failed. {combined}";

        if (IsConnectionFailure(combined))
        {
            return
                $"{baseMessage} Start SQL Server on localhost:1433 first. From the project folder run: docker compose up -d";
        }

        if (combined.Contains("Cannot open database", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("Invalid object name", StringComparison.OrdinalIgnoreCase))
        {
            return
                $"{baseMessage} Run database setup first by selecting DB_Script.sql and clicking Load Selected, or click Fill Database.";
        }

        return baseMessage;
    }

    /// Loads activity rows from SQL and maps them back into the app models.
    public async Task<IReadOnlyList<Activity>> LoadActivitiesAsync(
        string connectionString,
        string commandText,
        bool useStoredProcedure,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using SqlConnection connection = await OpenConnectionAsync(connectionString, cancellationToken);
            await using var command = new SqlCommand(commandText, connection)
            {
                CommandType = useStoredProcedure ? CommandType.StoredProcedure : CommandType.Text
            };

            return await ReadActivitiesAsync(command, cancellationToken);
        }
        catch (SqlException exception)
        {
            throw new InvalidOperationException(DescribeDatabaseFailure("load", exception), exception);
        }
    }

    public async Task<string> ConnectAsync(
        string connectionString,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using SqlConnection connection = await OpenConnectionAsync(connectionString, cancellationToken);
            string databaseName = string.IsNullOrWhiteSpace(connection.Database) ? "database" : connection.Database;
            return $"Connected to {databaseName}.";
        }
        catch (SqlException exception)
        {
            throw new InvalidOperationException(DescribeDatabaseFailure("connection", exception), exception);
        }
    }

    private static bool IsCreateDatabaseBatch(string batch)
    {
        string trimmed = batch.TrimStart();
        return trimmed.StartsWith("CREATE DATABASE", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsConnectionFailure(string message) =>
        message.Contains("Connection refused", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("network-related", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("server was not found", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("Could not open a connection", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("Login failed", StringComparison.OrdinalIgnoreCase);

    private static async Task<bool> DatabaseExistsAsync(
        string masterConnectionString,
        string databaseName,
        CancellationToken cancellationToken)
    {
        await using SqlConnection connection = await OpenConnectionAsync(masterConnectionString, cancellationToken);

        await using var databaseExistsCommand = new SqlCommand(
            "SELECT COUNT(*) FROM sys.databases WHERE name = @DatabaseName;",
            connection);
        databaseExistsCommand.Parameters.AddWithValue("@DatabaseName", databaseName);

        int databaseCount = Convert.ToInt32(await databaseExistsCommand.ExecuteScalarAsync(cancellationToken));
        return databaseCount > 0;
    }

    public async Task<IReadOnlyList<Activity>> SearchActivitiesByDateAsync(
        string connectionString,
        DateTime searchDate,
        DateComparisonMode comparisonMode,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using SqlConnection connection = await OpenConnectionAsync(connectionString, cancellationToken);
            await using var command = new SqlCommand("SearchActivitiesByDate", connection)
            {
                CommandType = CommandType.StoredProcedure
            };

            command.Parameters.AddWithValue("@SearchDate", searchDate.Date);
            command.Parameters.AddWithValue("@Operator", comparisonMode.ToString().ToLowerInvariant());

            return await ReadActivitiesAsync(command, cancellationToken);
        }
        catch (SqlException exception)
        {
            throw new InvalidOperationException(
                "Could not search the database by date. Confirm the SearchActivitiesByDate stored procedure exists.",
                exception);
        }
    }

    public async Task AddActivityAsync(
        string connectionString,
        Activity activity,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using SqlConnection connection = await OpenConnectionAsync(connectionString, cancellationToken);
            await using SqlCommand command = CreateInsertCommand(connection, activity);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        catch (SqlException exception)
        {
            throw new InvalidOperationException(
                "Could not insert the activity into the database. Review the stored procedure inputs and database constraints.",
                exception);
        }
    }

    public async Task UpdateActivityAsync(
        string connectionString,
        Activity activity,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using SqlConnection connection = await OpenConnectionAsync(connectionString, cancellationToken);
            await using SqlCommand command = CreateUpdateCommand(connection, activity);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        catch (SqlException exception)
        {
            throw new InvalidOperationException(
                "Could not update the database activity. Review the selected activity ID and stored procedure inputs.",
                exception);
        }
    }

    public async Task DeleteActivityAsync(
        string connectionString,
        int activityId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using SqlConnection connection = await OpenConnectionAsync(connectionString, cancellationToken);
            await using var command = new SqlCommand("DeleteActivity", connection)
            {
                CommandType = CommandType.StoredProcedure
            };

            command.Parameters.AddWithValue("@ActivityID", activityId);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        catch (SqlException exception)
        {
            throw new InvalidOperationException(
                "Could not delete the activity from the database. Confirm the record still exists and the DeleteActivity stored procedure is installed.",
                exception);
        }
    }

    public Activity MapActivityRecord(IDataRecord record)
    {
        int activityId = GetRequiredInt(record, "ActivityID");
        DateTime dateStartTime = GetRequiredDateTime(record, "DateStartTime");
        string title = GetRequiredString(record, "Title");
        decimal cost = GetRequiredDecimal(record, "Cost");
        string? activityType = GetOptionalString(record, "ActivityType");
        string? location = GetOptionalString(record, "Location");
        int? minParticipants = GetOptionalInt(record, "MinParticipants");

        Activity activity = activityType?.Trim().ToLowerInvariant() switch
        {
            "fitness" => new FitnessActivity(activityId, dateStartTime, title, cost, location ?? string.Empty),
            "entertainment" => new EntertainmentActivity(activityId, dateStartTime, title, cost, minParticipants ?? 0),
            _ when !string.IsNullOrWhiteSpace(location) => new FitnessActivity(activityId, dateStartTime, title, cost, location),
            _ => new EntertainmentActivity(activityId, dateStartTime, title, cost, minParticipants ?? 0)
        };

        activity.SourceLabel = "Database";
        return activity;
    }

    /// Breaks a SQL script into batches so each GO section can run on its own.
    public static IReadOnlyList<string> SplitSqlBatches(string scriptText)
    {
        if (string.IsNullOrWhiteSpace(scriptText))
        {
            return [];
        }

        var batches = new List<string>();
        var currentBatch = new List<string>();

        foreach (string line in scriptText.Replace("\r\n", "\n").Split('\n'))
        {
            if (string.Equals(line.Trim(), "GO", StringComparison.OrdinalIgnoreCase))
            {
                AddBatchIfPresent(currentBatch, batches);
                currentBatch.Clear();
                continue;
            }

            currentBatch.Add(line);
        }

        AddBatchIfPresent(currentBatch, batches);
        return batches;
    }

    private static async Task<SqlConnection> OpenConnectionAsync(string connectionString, CancellationToken cancellationToken)
    {
        var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    private static async Task<bool> IsDatabaseReadyAsync(
        string masterConnectionString,
        string databaseName,
        CancellationToken cancellationToken)
    {
        await using SqlConnection connection = await OpenConnectionAsync(masterConnectionString, cancellationToken);

        await using var databaseExistsCommand = new SqlCommand(
            "SELECT COUNT(*) FROM sys.databases WHERE name = @DatabaseName;",
            connection);
        databaseExistsCommand.Parameters.AddWithValue("@DatabaseName", databaseName);

        int databaseCount = Convert.ToInt32(await databaseExistsCommand.ExecuteScalarAsync(cancellationToken));
        if (databaseCount == 0)
        {
            return false;
        }

        await using var procedureExistsCommand = new SqlCommand(
            $"SELECT COUNT(*) FROM [{databaseName}].sys.objects WHERE type = 'P' AND name = 'GetAllActivities';",
            connection);

        int procedureCount = Convert.ToInt32(await procedureExistsCommand.ExecuteScalarAsync(cancellationToken));
        return procedureCount > 0;
    }

    private static string BuildMasterConnectionString(string connectionString)
    {
        var builder = new SqlConnectionStringBuilder(connectionString)
        {
            InitialCatalog = "master"
        };

        return builder.ConnectionString;
    }

    private static string GetTargetDatabaseName(string connectionString)
    {
        var builder = new SqlConnectionStringBuilder(connectionString);
        return string.IsNullOrWhiteSpace(builder.InitialCatalog) ? "ActivitiesDb" : builder.InitialCatalog;
    }

    private static void AddBatchIfPresent(List<string> currentBatch, List<string> batches)
    {
        string batchText = string.Join(Environment.NewLine, currentBatch).Trim();
        if (!string.IsNullOrWhiteSpace(batchText))
        {
            batches.Add(batchText);
        }
    }

    private async Task<IReadOnlyList<Activity>> ReadActivitiesAsync(SqlCommand command, CancellationToken cancellationToken)
    {
        var activities = new List<Activity>();

        await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            activities.Add(MapActivityRecord(reader));
        }

        return activities;
    }

    private static SqlCommand CreateInsertCommand(SqlConnection connection, Activity activity)
    {
        var command = new SqlCommand(activity is FitnessActivity ? "AddFitnessActivity" : "AddEntertainmentActivity", connection)
        {
            CommandType = CommandType.StoredProcedure
        };

        AddSharedParameters(command, activity);

        if (activity is FitnessActivity fitnessActivity)
        {
            command.Parameters.AddWithValue("@Location", fitnessActivity.Location);
        }
        else if (activity is EntertainmentActivity entertainmentActivity)
        {
            command.Parameters.AddWithValue("@MinParticipants", entertainmentActivity.MinParticipants);
        }

        return command;
    }

    private static SqlCommand CreateUpdateCommand(SqlConnection connection, Activity activity)
    {
        var command = new SqlCommand("UpdateActivityWithTypeCheck", connection)
        {
            CommandType = CommandType.StoredProcedure
        };

        command.Parameters.AddWithValue("@ActivityID", activity.ActivityId);
        command.Parameters.AddWithValue("@NewDateStartTime", activity.DateStartTime);
        command.Parameters.Add("@NewTitle", SqlDbType.NVarChar, 50).Value = activity.Title;

        var costParameter = command.Parameters.Add("@NewCost", SqlDbType.Decimal);
        costParameter.Precision = 10;
        costParameter.Scale = 2;
        costParameter.Value = activity.Cost;

        command.Parameters.Add("@NewType", SqlDbType.NVarChar, 20).Value = activity.ActivityType.ToString();
        command.Parameters.Add("@Location", SqlDbType.NVarChar, 100).Value =
            activity is FitnessActivity fitnessActivity ? fitnessActivity.Location : DBNull.Value;
        command.Parameters.Add("@MinParticipants", SqlDbType.Int).Value =
            activity is EntertainmentActivity entertainmentActivity ? entertainmentActivity.MinParticipants : DBNull.Value;

        return command;
    }

    private static void AddSharedParameters(SqlCommand command, Activity activity)
    {
        command.Parameters.AddWithValue("@DateStartTime", activity.DateStartTime);
        command.Parameters.Add("@Title", SqlDbType.NVarChar, 50).Value = activity.Title;

        var costParameter = command.Parameters.Add("@Cost", SqlDbType.Decimal);
        costParameter.Precision = 10;
        costParameter.Scale = 2;
        costParameter.Value = activity.Cost;
    }

    private static bool HasColumn(IDataRecord record, string columnName)
    {
        for (int index = 0; index < record.FieldCount; index++)
        {
            if (string.Equals(record.GetName(index), columnName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string GetRequiredString(IDataRecord record, string columnName)
    {
        int ordinal = record.GetOrdinal(columnName);
        return record.IsDBNull(ordinal) ? string.Empty : record.GetString(ordinal);
    }

    private static string? GetOptionalString(IDataRecord record, string columnName)
    {
        if (!HasColumn(record, columnName))
        {
            return null;
        }

        int ordinal = record.GetOrdinal(columnName);
        return record.IsDBNull(ordinal) ? null : Convert.ToString(record.GetValue(ordinal));
    }

    private static int GetRequiredInt(IDataRecord record, string columnName)
    {
        int ordinal = record.GetOrdinal(columnName);
        return Convert.ToInt32(record.GetValue(ordinal));
    }

    private static int? GetOptionalInt(IDataRecord record, string columnName)
    {
        if (!HasColumn(record, columnName))
        {
            return null;
        }

        int ordinal = record.GetOrdinal(columnName);
        return record.IsDBNull(ordinal) ? null : Convert.ToInt32(record.GetValue(ordinal));
    }

    private static DateTime GetRequiredDateTime(IDataRecord record, string columnName)
    {
        int ordinal = record.GetOrdinal(columnName);
        return Convert.ToDateTime(record.GetValue(ordinal));
    }

    private static decimal GetRequiredDecimal(IDataRecord record, string columnName)
    {
        int ordinal = record.GetOrdinal(columnName);
        return Convert.ToDecimal(record.GetValue(ordinal));
    }
}
