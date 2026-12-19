using System.Diagnostics.CodeAnalysis;
using Mirror8.Core.Models;

namespace Mirror8.Core.Abstractions;

/// <summary>
/// Contrato do motor de áudio em tempo real consumido pela UI e por testes.
/// </summary>
public interface IAudioEngine : IDisposable
{
    EngineStatusSnapshot Status { get; }

    bool IsPaused { get; }

    event EventHandler<EngineStatusSnapshot>? StatusChanged;

    event EventHandler<IReadOnlyList<AudioDeviceInfo>>? DevicesChanged;

    event EventHandler<string>? WarningRaised;

    void Start(Mirror8Settings settings);

    [SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "Contrato canônico especificado em AGENTS.md e na arquitetura do Mirror 8.")]
    void Stop();

    IReadOnlyList<AudioDeviceInfo> GetRenderDevices();

    void ReloadDevices();

    void ApplySettings(Mirror8Settings settings);

    void UpdateDestinationProfile(string deviceId, DestinationProfile profile);

    void SetPaused(bool paused);

    void DisableAllDestinations();

    bool TrySetDefaultOutputDevice(string deviceId);
}
