using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gannet.Core.Models;

/// <summary>
/// Serializes the URL history with tracker credentials protected (D-027).
///
/// On write every history entry is encrypted through <see cref="TrackerSecret"/>
/// (Windows DPAPI, current user) so the stored JSON never carries a plaintext
/// tracker passkey. On read the entries are decrypted back into their runtime
/// form, so an authenticated tracker keeps working after a restart.
///
/// A legacy plaintext entry is protected on the next write; the caller
/// (AppSettings.Load) triggers that write explicitly so the migration does
/// not wait for an unrelated settings change.
/// </summary>
public sealed class TrackerSecretListConverter : JsonConverter<List<string>>
{
    public override List<string>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return new List<string>();
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            throw new JsonException("UrlHistory must be a JSON array.");
        }
        // Read the array manually: passing `options` back into Deserialize here
        // re-enters this converter and overflows the stack.
        var result = new List<string>();
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndArray) return result;
            if (reader.TokenType != JsonTokenType.String) continue;
            var value = reader.GetString();
            result.Add(value is null ? string.Empty : TrackerSecret.UnprotectUrl(value));
        }
        return result;
    }

    public override void Write(Utf8JsonWriter writer, List<string> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var entry in value)
        {
            writer.WriteStringValue(TrackerSecret.ProtectUrl(entry));
        }
        writer.WriteEndArray();
    }
}
