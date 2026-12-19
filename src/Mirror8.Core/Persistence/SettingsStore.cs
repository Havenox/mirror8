using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Mirror8.Core.Models;

namespace Mirror8.Core.Persistence;

/// <summary>
/// Persistência JSON atômica em camelCase com recuperação de arquivo corrompido (.bak) e debounce.
/// </summary>
public sealed class SettingsStore : IDisposable
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly string _filePath;
    private readonly Lock _ioLock = new();
    private Timer? _debounceTimer;
    private Mirror8Settings? _pendingSnapshot;
    private bool _disposed;

    public SettingsStore(string? filePath = null)
    {
        _filePath = string.IsNullOrWhiteSpace(filePath)
            ? GetDefaultSettingsPath()
            : filePath;
    }

    public string FilePath => _filePath;

    public static string GetDefaultSettingsPath()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, "Mirror8", "settings.json");
    }

    public Mirror8Settings Load()
    {
        lock (_ioLock)
        {
            EnsureDirectory();

            if (!File.Exists(_filePath))
            {
                return new Mirror8Settings().Normalize();
            }

            try
            {
                string json = File.ReadAllText(_filePath, Utf8NoBom);
                Mirror8Settings? parsed = JsonSerializer.Deserialize<Mirror8Settings>(json, SerializerOptions);
                return (parsed ?? new Mirror8Settings()).Normalize();
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                TryBackupCorruptFile();
                return new Mirror8Settings().Normalize();
            }
        }
    }

    public void Save(Mirror8Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        Mirror8Settings normalized = settings.Clone().Normalize();
        string json = JsonSerializer.Serialize(normalized, SerializerOptions);

        lock (_ioLock)
        {
            EnsureDirectory();
            string tempPath = _filePath + ".tmp";

            using (FileStream fs = new(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                byte[] bytes = Utf8NoBom.GetBytes(json);
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(flushToDisk: true);
            }

            File.Move(tempPath, _filePath, overwrite: true);
        }
    }

    public void ScheduleSave(Mirror8Settings settings, int debounceMs = 250)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (_disposed)
        {
            return;
        }

        Mirror8Settings snapshot = settings.Clone();
        int delay = Math.Max(10, debounceMs);

        lock (_ioLock)
        {
            _pendingSnapshot = snapshot;
            if (_debounceTimer is null)
            {
                _debounceTimer = new Timer(OnDebounceElapsed, null, delay, Timeout.Infinite);
            }
            else
            {
                _debounceTimer.Change(delay, Timeout.Infinite);
            }
        }
    }

    public void FlushPending()
    {
        Mirror8Settings? snapshot;
        lock (_ioLock)
        {
            snapshot = _pendingSnapshot;
            _pendingSnapshot = null;
            _debounceTimer?.Change(Timeout.Infinite, Timeout.Infinite);
        }

        if (snapshot is not null)
        {
            Save(snapshot);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        FlushPending();

        lock (_ioLock)
        {
            _debounceTimer?.Dispose();
            _debounceTimer = null;
        }
    }

    private void OnDebounceElapsed(object? state)
    {
        FlushPending();
    }

    private void EnsureDirectory()
    {
        string? directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }

    private void TryBackupCorruptFile()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return;
            }

            string stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture);
            string backupPath = $"{_filePath}.corrupt.{stamp}.bak";
            File.Move(_filePath, backupPath, overwrite: true);
        }
        catch (IOException)
        {
            // Se não for possível mover o arquivo corrompido, ainda retornamos defaults seguros.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
