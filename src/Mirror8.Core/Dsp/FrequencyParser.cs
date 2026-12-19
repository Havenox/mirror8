using System.Globalization;
using Mirror8.Core.Models;

namespace Mirror8.Core.Dsp;

/// <summary>
/// Parser e formatador de frequências editáveis na UI (ex.: "230", "3.5k", "3,5 kHz").
/// </summary>
public static class FrequencyParser
{
    public static bool TryParseHz(string? input, out float frequencyHz)
    {
        frequencyHz = 0f;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        string text = input.Trim().ToLowerInvariant();
        if (text.EndsWith("hz", StringComparison.Ordinal))
        {
            text = text[..^2].Trim();
        }

        bool isKilo = false;
        if (text.EndsWith('k'))
        {
            isKilo = true;
            text = text[..^1].Trim();
        }

        text = text.Replace(',', '.');
        if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) ||
            !float.IsFinite(parsed) ||
            parsed <= 0f)
        {
            return false;
        }

        float value = isKilo ? parsed * 1000f : parsed;
        frequencyHz = Math.Clamp(value, EqBandConfig.MinFrequencyHz, EqBandConfig.MaxFrequencyHz);
        return true;
    }

    public static string FormatShort(float frequencyHz)
    {
        float safe = float.IsFinite(frequencyHz)
            ? Math.Clamp(frequencyHz, EqBandConfig.MinFrequencyHz, EqBandConfig.MaxFrequencyHz)
            : 1000f;

        if (safe >= 10000f)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{MathF.Round(safe / 1000f):0}k");
        }

        if (safe >= 1000f)
        {
            float k = safe / 1000f;
            return MathF.Abs(k - MathF.Round(k)) < 0.05f
                ? string.Create(CultureInfo.InvariantCulture, $"{MathF.Round(k):0}k")
                : string.Create(CultureInfo.InvariantCulture, $"{k:0.0}k");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{MathF.Round(safe):0}");
    }
}
