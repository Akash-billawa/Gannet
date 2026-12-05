using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gannet.Core.Schedules;

/// <summary>
/// Persists <see cref="ScheduleDays"/> as the day-name array earlier builds already
/// wrote (<c>["Monday","Friday"]</c>) while still reading an integer mask, a
/// comma-separated string, or a single day name. schedule.json files written by
/// the previous day-list model therefore load unchanged and stay human-readable.
/// </summary>
public sealed class ScheduleDaysJsonConverter : JsonConverter<ScheduleDays>
{
    private static readonly ScheduleDays[] SingleDays =
    {
        ScheduleDays.Monday, ScheduleDays.Tuesday, ScheduleDays.Wednesday, ScheduleDays.Thursday,
        ScheduleDays.Friday, ScheduleDays.Saturday, ScheduleDays.Sunday
    };

    public override ScheduleDays Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Number:
                return (ScheduleDays)reader.GetInt32();
            case JsonTokenType.Null:
                return ScheduleDays.None;
            case JsonTokenType.StartArray:
                var mask = ScheduleDays.None;
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                    if (reader.TokenType == JsonTokenType.String) mask |= Parse(reader.GetString());
                return mask;
            case JsonTokenType.String:
                return Parse(reader.GetString());
            default:
                return ScheduleDays.None;
        }
    }

    public override void Write(Utf8JsonWriter writer, ScheduleDays value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var day in SingleDays)
            if ((value & day) == day) writer.WriteStringValue(day.ToString());
        writer.WriteEndArray();
    }

    private static ScheduleDays Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return ScheduleDays.None;
        var mask = ScheduleDays.None;
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (int.TryParse(part, out var numeric)) mask |= (ScheduleDays)numeric;
            else if (Enum.TryParse<ScheduleDays>(part, ignoreCase: true, out var parsed)) mask |= parsed;
        }
        return mask;
    }
}
