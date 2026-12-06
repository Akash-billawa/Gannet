using System.Text;
using System.Text.Json;

namespace Gannet.Core.Updates;

public static class UpdateKeys
{
    // JSON shape: {"keys":{"stable":"<base64 32-byte public key>"}}
    public static IReadOnlyDictionary<string, byte[]> Load(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new Dictionary<string, byte[]>();

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return new Dictionary<string, byte[]>();

            if (!doc.RootElement.TryGetProperty("keys", out var keysElement) ||
                keysElement.ValueKind != JsonValueKind.Object)
                return new Dictionary<string, byte[]>();

            var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (var entry in keysElement.EnumerateObject())
            {
                if (entry.Value.ValueKind != JsonValueKind.String)
                    continue;

                var value = entry.Value.GetString();
                if (string.IsNullOrWhiteSpace(value))
                    continue;

                byte[] decoded;
                try
                {
                    decoded = Convert.FromBase64String(value);
                }
                catch (FormatException)
                {
                    continue;
                }

                if (decoded.Length != 32)
                    continue;

                result[entry.Name] = decoded;
            }

            return result;
        }
        catch
        {
            return new Dictionary<string, byte[]>();
        }
    }

    public static string ToJson(IReadOnlyDictionary<string, byte[]> keys)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("keys");
            if (keys is not null)
            {
                foreach (var entry in keys.OrderBy(static kv => kv.Key, StringComparer.Ordinal))
                {
                    writer.WriteString(entry.Key, Convert.ToBase64String(entry.Value));
                }
            }
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
