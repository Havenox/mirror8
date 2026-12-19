namespace Mirror8.Core.Models;

/// <summary>
/// Representa um endpoint de renderização enumerado dinamicamente no Windows.
/// </summary>
public sealed record AudioDeviceInfo(
    string Id,
    string FriendlyName,
    bool IsDefault,
    bool IsActive);
