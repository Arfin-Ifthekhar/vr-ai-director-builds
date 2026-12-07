namespace VRAIDetector.Media;

internal enum HardwareEncoderVendor { Nvidia, Amd, Intel }

internal sealed record HardwareEncoderCandidate(string Id, string DisplayName, HardwareEncoderVendor Vendor, bool TextureInput);

internal sealed record HardwareEncoderAcquisition(HardwareEncoderCandidate Candidate, nint Handle);

internal sealed record HardwareEncoderProfile(
    IReadOnlyDictionary<string, string> Strings,
    IReadOnlyDictionary<string, long> Integers,
    IReadOnlyDictionary<string, bool> Booleans);

/// <summary>Tries only pinned OBS 33.0.1 hardware H.264 encoders in a fixed order.</summary>
internal static class HardwareEncoderSelection
{
    private static readonly HardwareEncoderCandidate[] Priority =
    [
        new("obs_nvenc_h264_tex", "NVIDIA NVENC H.264", HardwareEncoderVendor.Nvidia, true),
        new("jim_nvenc", "NVIDIA NVENC H.264", HardwareEncoderVendor.Nvidia, true),
        new("h264_texture_amf", "AMD AMF H.264", HardwareEncoderVendor.Amd, true),
        new("obs_qsv11_v2", "Intel Quick Sync H.264", HardwareEncoderVendor.Intel, true),
        new("obs_qsv11", "Intel Quick Sync H.264", HardwareEncoderVendor.Intel, true),
        new("h264_fallback_amf", "AMD AMF H.264 (system memory input)", HardwareEncoderVendor.Amd, false)
    ];

    internal static IReadOnlyList<HardwareEncoderCandidate> Registered(IEnumerable<string> ids, string? excludedId = null)
    {
        HashSet<string> registered = new(ids, StringComparer.Ordinal);
        return Priority.Where(candidate => candidate.Id != excludedId && registered.Contains(candidate.Id)).ToArray();
    }

    internal static HardwareEncoderProfile Profile(HardwareEncoderCandidate candidate, int bitrateKbps)
    {
        var strings = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["rate_control"] = candidate.Vendor == HardwareEncoderVendor.Nvidia && candidate.Id != "jim_nvenc" ? "cbr" : "CBR"
        };
        var integers = new Dictionary<string, long>(StringComparer.Ordinal)
        {
            ["bitrate"] = bitrateKbps,
            ["keyint_sec"] = 2
        };
        var booleans = new Dictionary<string, bool>(StringComparer.Ordinal);
        switch (candidate.Vendor)
        {
            case HardwareEncoderVendor.Nvidia:
                strings[candidate.Id == "jim_nvenc" ? "preset2" : "preset"] = "p4";
                strings["tune"] = "ll";
                strings["multipass"] = "disabled";
                integers["bf"] = 0;
                booleans["lookahead"] = false;
                break;
            case HardwareEncoderVendor.Amd:
                strings["preset"] = "balanced";
                integers["bf"] = 0;
                break;
            case HardwareEncoderVendor.Intel:
                strings["target_usage"] = "TU4";
                strings["latency"] = "ultra-low";
                integers["bframes"] = 0;
                break;
        }
        return new(strings, integers, booleans);
    }

    /// <summary>The caller retains the successful handle; every failed handle is released here.</summary>
    internal static HardwareEncoderAcquisition? Acquire(
        IEnumerable<string> ids,
        Func<HardwareEncoderCandidate, nint> create,
        Func<nint, bool> initialize,
        Action<nint> release,
        ICollection<string>? failedIds = null,
        string? excludedId = null)
    {
        foreach (HardwareEncoderCandidate candidate in Registered(ids, excludedId))
        {
            nint handle = create(candidate);
            if (handle == 0)
            {
                failedIds?.Add(candidate.Id);
                continue;
            }

            bool ready = false;
            try
            {
                ready = initialize(handle);
                if (ready) return new(candidate, handle);
                failedIds?.Add(candidate.Id);
            }
            finally
            {
                if (!ready) release(handle);
            }
        }
        return null;
    }

    /// <summary>Reinitialize a retained encoder after the final output stops; fall through to another hardware ID on failure.</summary>
    internal static HardwareEncoderAcquisition? Reacquire(
        HardwareEncoderAcquisition? current,
        bool anyOutputActive,
        IEnumerable<string> ids,
        Func<HardwareEncoderCandidate, nint> create,
        Func<nint, bool> initialize,
        Action<nint> release,
        ICollection<string>? failedIds = null)
    {
        if (current is null) return Acquire(ids, create, initialize, release, failedIds);
        // An active stream or recording proves the shared encoder is usable.
        // Do not create a second probe output around a live encoder.
        if (anyOutputActive) return current;
        if (initialize(current.Handle)) return current;
        release(current.Handle);
        failedIds?.Add(current.Candidate.Id);
        return Acquire(ids, create, initialize, release, failedIds, current.Candidate.Id);
    }
}
