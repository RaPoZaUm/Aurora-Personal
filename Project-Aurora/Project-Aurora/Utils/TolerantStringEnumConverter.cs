using System;
using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AuroraRgb.Utils;

/// <summary>
/// Personal build: like JsonStringEnumConverter, but a value the enum doesn't know (e.g. Dota 2 sending a team
/// while spectating) becomes the enum's default instead of failing the whole game-state update, which left
/// every Dota layer without data (black keys). Each unknown value is logged once so it can be added properly.
/// </summary>
public sealed class TolerantStringEnumConverter<T> : JsonConverter<T> where T : struct, Enum
{
    private static readonly ConcurrentDictionary<string, bool> Reported = new();

    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
            {
                var text = reader.GetString();
                if (text != null && Enum.TryParse<T>(text, true, out var parsed))
                {
                    return parsed;
                }

                ReportUnknown(text);
                return default;
            }
            case JsonTokenType.Number when reader.TryGetInt32(out var number):
                return (T)Enum.ToObject(typeof(T), number);
            default:
                ReportUnknown(reader.TokenType.ToString());
                return default;
        }
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.ToString());
    }

    private static void ReportUnknown(string? value)
    {
        var key = value ?? "<null>";
        if (Reported.TryAdd(key, true))
        {
            Global.logger.Warning("[Game data] Unknown {Type} value '{Value}' treated as {Default}",
                typeof(T).Name, key, default(T));
        }
    }
}
