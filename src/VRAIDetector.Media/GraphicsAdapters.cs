using System.Runtime.InteropServices;

namespace VRAIDetector.Media;

/// <summary>One graphics card as DXGI lists it. <see cref="Index"/> is the adapter number libobs takes.</summary>
internal readonly record struct GraphicsAdapter(uint Index, string Name, uint VendorId, ulong DedicatedMemory, bool Software)
{
    public override string ToString() => DedicatedMemory >= 1UL << 30
        ? $"{Name} ({DedicatedMemory / (double)(1UL << 30):0.#} GB, card {Index})"
        : $"{Name} (card {Index})";
}

/// <summary>Read-only DXGI adapter enumeration for startup evidence. Video startup uses adapter 0 once.</summary>
internal static class GraphicsAdapters
{
    private const uint SoftwareAdapterFlag = 2; // DXGI_ADAPTER_FLAG_SOFTWARE (Microsoft Basic Render Driver)
    private const int MaxAdapters = 16;

    /// <summary>Describe the baseline adapter even when DXGI enumeration fails.</summary>
    public static GraphicsAdapter Default(IReadOnlyList<GraphicsAdapter> adapters) =>
        adapters.FirstOrDefault(a => a.Index == 0, new GraphicsAdapter(0, "Default graphics card", 0, 0, false));

    /// <summary>The PC's graphics cards in Windows's order, or an empty list if DXGI can't be asked.</summary>
    public static IReadOnlyList<GraphicsAdapter> Enumerate()
    {
        if (!OperatingSystem.IsWindows()) return [];
        try { return EnumerateCore(); }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or SEHException) { return []; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct AdapterDesc1 // DXGI_ADAPTER_DESC1
    {
        public fixed char Description[128];
        public uint VendorId, DeviceId, SubSysId, Revision;
        public nuint DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
        public uint LuidLowPart;
        public int LuidHighPart;
        public uint Flags;
    }

    [DllImport("dxgi.dll", ExactSpelling = true)]
    private static extern int CreateDXGIFactory1(in Guid riid, out nint factory);

    private static readonly Guid IidDxgiFactory1 = new("770aae78-f26f-4dba-a829-253c83d1b387");

    private static unsafe IReadOnlyList<GraphicsAdapter> EnumerateCore()
    {
        var list = new List<GraphicsAdapter>();
        if (CreateDXGIFactory1(in IidDxgiFactory1, out nint factory) < 0 || factory == 0) return list;
        try
        {
            // IDXGIFactory1::EnumAdapters1 is vtable slot 12; IDXGIAdapter1::GetDesc1 is slot 10.
            var enumAdapters1 = (delegate* unmanaged<nint, uint, nint*, int>)(*(nint**)factory)[12];
            for (uint i = 0; i < MaxAdapters; i++)
            {
                nint adapter = 0;
                if (enumAdapters1(factory, i, &adapter) < 0 || adapter == 0) break; // DXGI_ERROR_NOT_FOUND ends the list
                try
                {
                    var getDesc1 = (delegate* unmanaged<nint, AdapterDesc1*, int>)(*(nint**)adapter)[10];
                    AdapterDesc1 desc;
                    if (getDesc1(adapter, &desc) >= 0)
                    {
                        string name = new string(desc.Description, 0, 128).Split('\0')[0].Trim();
                        list.Add(new(i, name.Length == 0 ? $"Graphics card {i}" : name, desc.VendorId, desc.DedicatedVideoMemory,
                            (desc.Flags & SoftwareAdapterFlag) != 0));
                    }
                    else list.Add(new(i, $"Graphics card {i}", 0, 0, false));
                }
                finally { Release(adapter); }
            }
        }
        finally { Release(factory); }
        return list;
    }

    private static unsafe void Release(nint unknown) => ((delegate* unmanaged<nint, uint>)(*(nint**)unknown)[2])(unknown);
}
