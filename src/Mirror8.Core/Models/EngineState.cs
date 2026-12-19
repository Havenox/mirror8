namespace Mirror8.Core.Models;

/// <summary>
/// Estado operacional do motor de espelhamento.
/// </summary>
public enum EngineState
{
    Stopped,
    Paused,
    IdleSilence,
    Mirroring,
    Error,
}

/// <summary>
/// Snapshot imutável publicado pelo motor de áudio para a UI.
/// </summary>
public sealed record EngineStatusSnapshot(
    EngineState State,
    string? ActiveSourceId,
    string ActiveSourceName,
    int ActiveDestinationCount,
    int ConfiguredEnabledCount,
    int SampleRate,
    bool IsPaused,
    string? LastError)
{
    public static EngineStatusSnapshot Stopped => new(
        EngineState.Stopped,
        ActiveSourceId: null,
        ActiveSourceName: string.Empty,
        ActiveDestinationCount: 0,
        ConfiguredEnabledCount: 0,
        SampleRate: 48000,
        IsPaused: false,
        LastError: null);
}
