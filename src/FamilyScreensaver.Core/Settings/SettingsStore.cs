using System.Text.Json;
using System.Text.Json.Serialization;
using FamilyScreensaver.Core.Diagnostics;

namespace FamilyScreensaver.Core.Settings;

/// <summary>Loads and saves <see cref="AppSettings"/> as JSON. Loading never throws.</summary>
public sealed class SettingsStore
{
    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public SettingsStore(string filePath)
    {
        if (!Path.IsPathFullyQualified(filePath))
            throw new ArgumentException("Settings path must be absolute.", nameof(filePath));
        FilePath = filePath;
    }

    public string FilePath { get; }

    /// <summary>
    /// Returns the saved settings, or defaults when the file is missing or unreadable. A file that is not
    /// valid JSON is copied to <c>settings.json.bad</c> so the user's edits aren't silently lost.
    /// </summary>
    public AppSettings Load()
    {
        if (!File.Exists(FilePath))
            return Defaults();

        try
        {
            string json = File.ReadAllText(FilePath);
            AppSettings settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            settings.Upgrade();
            settings.Normalize();
            return settings;
        }
        catch (JsonException ex)
        {
            Log.Warn($"Settings file '{FilePath}' is not valid; using defaults.", ex);
            TryBackUpBadFile();
            return Defaults();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Log.Warn($"Could not read settings file '{FilePath}'; using defaults.", ex);
            return Defaults();
        }
    }

    /// <summary>Saves a normalized copy atomically (temp file + rename). Throws on I/O failure.</summary>
    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        AppSettings copy = settings.Clone();
        copy.Normalize();
        copy.Version = AppSettings.CurrentVersion;

        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        string tempPath = FilePath + ".tmp";
        File.WriteAllText(tempPath, JsonSerializer.Serialize(copy, JsonOptions));
        File.Move(tempPath, FilePath, overwrite: true);
    }

    private static AppSettings Defaults()
    {
        var settings = new AppSettings();
        settings.Normalize();
        return settings;
    }

    private void TryBackUpBadFile()
    {
        try
        {
            File.Copy(FilePath, FilePath + ".bad", overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("Could not back up the invalid settings file.", ex);
        }
    }
}
