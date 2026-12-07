using System.Text.Json;
using System.Text.Json.Serialization;

namespace VRAIDetector.Services;

public static class Serialization
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };
}
