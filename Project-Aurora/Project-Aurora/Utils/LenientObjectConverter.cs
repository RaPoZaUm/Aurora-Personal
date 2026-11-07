using System;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AuroraRgb.Utils;

/// <summary>
/// Personal build: game-state sections that games sometimes send as a plain value instead of an object.
/// Dota 2's "previously" block uses <c>"map": true</c> to say a section changed, which made Aurora reject the
/// whole update. A non-object value now becomes the type's static <c>Default</c> instance (empty data).
/// </summary>
public sealed class LenientObjectConverter<T> : JsonConverter<T> where T : class
{
    private static readonly T? Fallback =
        typeof(T).GetField("Default", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) as T;

    public override bool HandleNull => true;

    public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.StartObject)
        {
            return JsonSerializer.Deserialize<T>(ref reader, options) ?? Fallback;
        }

        reader.Skip(); // true/false/number/string/array: no data for this section
        return Fallback;
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
    {
        JsonSerializer.Serialize(writer, value, options);
    }
}
