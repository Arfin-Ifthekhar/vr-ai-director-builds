namespace VRAIDetector.Core;

/// <summary>Microphone filters applied in this order when enabled.</summary>
public sealed record AudioProcessingPreferences
{
    public bool NoiseSuppression { get; init; }
    public bool NoiseGate { get; init; }
    public bool Compressor { get; init; }
    public bool Limiter { get; init; }
}
