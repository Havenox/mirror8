using System.Text.Json;
using Mirror8.Core.Models;
using Mirror8.Core.Persistence;

namespace Mirror8.Core.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _settingsPath;

    public SettingsStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"mirror8-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _settingsPath = Path.Combine(_tempDir, "settings.json");
    }

    [Fact]
    public void SaveAndLoad_RoundTripsCamelCaseAndClampsInvalidValues()
    {
        using SettingsStore store = new(_settingsPath);

        Mirror8Settings settings = new()
        {
            StartWithWindows = true,
            FollowWindowsDefaultSource = false,
            SelectedSourceDeviceId = "{source-id}",
            MirroringPaused = true,
            Destinations =
            {
                ["{dest-id}"] = new DestinationProfile
                {
                    Enabled = true,
                    FriendlyNameSnapshot = "Saída Teste",
                    Volume = 2.5f,          // será clampado para 1.0
                    SyncMasterVolume = false,
                    BoostEnabled = true,
                    BoostDb = 30.0f,        // será clampado para 18.0
                    SoftLimiterEnabled = true,
                    EqEnabled = true,
                    EqBands =
                    [
                        new EqBandConfig { FrequencyHz = 5f, GainDb = 25f, QFactor = 99f },
                    ],
                },
            },
        };

        store.Save(settings);

        // Valida JSON em camelCase e ausência do arquivo temporário .tmp
        Assert.False(File.Exists(_settingsPath + ".tmp"));
        string rawJson = File.ReadAllText(_settingsPath);
        using JsonDocument doc = JsonDocument.Parse(rawJson);
        Assert.True(doc.RootElement.TryGetProperty("schemaVersion", out _));
        Assert.True(doc.RootElement.TryGetProperty("startWithWindows", out _));
        Assert.True(doc.RootElement.TryGetProperty("mirroringPaused", out _));
        Assert.True(doc.RootElement.TryGetProperty("destinations", out JsonElement dests));
        Assert.True(dests.GetProperty("{dest-id}").TryGetProperty("boostEnabled", out _));

        Mirror8Settings loaded = store.Load();
        Assert.True(loaded.StartWithWindows);
        Assert.False(loaded.FollowWindowsDefaultSource);
        Assert.True(loaded.MirroringPaused);
        Assert.Equal("{source-id}", loaded.SelectedSourceDeviceId);

        DestinationProfile profile = loaded.Destinations["{dest-id}"];
        Assert.Equal(1.0f, profile.Volume);
        Assert.Equal(18.0f, profile.BoostDb);
        Assert.Equal(DestinationProfile.BandCount, profile.EqBands.Length);
        Assert.Equal(20f, profile.EqBands[0].FrequencyHz);
        Assert.Equal(12f, profile.EqBands[0].GainDb);
        Assert.Equal(10f, profile.EqBands[0].QFactor);
    }

    [Fact]
    public void Load_WhenFileIsCorrupt_CreatesBackupAndReturnsDefaults()
    {
        File.WriteAllText(_settingsPath, "{ json-invalido ::: ");

        using SettingsStore store = new(_settingsPath);
        Mirror8Settings loaded = store.Load();

        Assert.Equal(Mirror8Settings.CurrentSchemaVersion, loaded.SchemaVersion);
        Assert.Empty(loaded.Destinations);
        Assert.False(File.Exists(_settingsPath));

        string[] backups = Directory.GetFiles(_tempDir, "settings.json.corrupt.*.bak");
        Assert.Single(backups);
    }

    [Fact]
    public void ScheduleSave_FlushPending_WritesLatestSnapshot()
    {
        using SettingsStore store = new(_settingsPath);
        Mirror8Settings settings = new() { MirroringPaused = true };

        store.ScheduleSave(settings, debounceMs: 5000);
        store.FlushPending();

        Mirror8Settings loaded = store.Load();
        Assert.True(loaded.MirroringPaused);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }
}
