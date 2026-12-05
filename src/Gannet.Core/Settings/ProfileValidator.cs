using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Gannet.Core.Overrides;

namespace Gannet.Core.Settings;

// TASK 0.79 (F9 / P-79-07): schema validation for imported profiles. Versioned
// schema; malformed JSON produces a specific error; unknown options are surfaced
// as Warn (the option is ignored at apply time), never a crash.
public sealed record ValidationResult(bool Valid, string? Error, IReadOnlyList<string> Warnings);

public sealed class ProfileValidator
{
    public ValidationResult Validate(string json)
    {
        Profile parsed;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("schema_version", out var sv) || sv.GetInt32() != ProfileStore.CurrentSchemaVersion)
                return new ValidationResult(false, "schema_version missing or unsupported", Array.Empty<string>());
            var id = root.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
            var name = root.TryGetProperty("name", out var nEl) ? nEl.GetString() : null;
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name))
                return new ValidationResult(false, "id and name are required", Array.Empty<string>());
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            if (root.TryGetProperty("values", out var vEl) && vEl.ValueKind == JsonValueKind.Object)
                foreach (var p in vEl.EnumerateObject())
                    values[p.Name] = p.Value.GetString() ?? "";
            parsed = new Profile(id!, name!, root.TryGetProperty("description", out var d) ? d.GetString() ?? "" : "",
                ProfileStore.CurrentSchemaVersion, values, "import", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
        }
        catch (JsonException ex)
        {
            return new ValidationResult(false, "malformed JSON: " + ex.Message, Array.Empty<string>());
        }
        catch (Exception ex)
        {
            return new ValidationResult(false, "invalid profile: " + ex.Message, Array.Empty<string>());
        }

        var warnings = new List<string>();
        foreach (var key in parsed.Values.Keys)
            if (!OptionClassification.AllGlobalOptions.Contains(key, StringComparer.Ordinal)
                && !OptionClassification.AllFeatureOptions.Contains(key, StringComparer.Ordinal))
                warnings.Add("unknown option: " + key);
        return new ValidationResult(true, null, warnings);
    }

    public Profile? ToProfile(string json)
    {
        var v = Validate(json);
        if (!v.Valid) return null;
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in root.GetProperty("values").EnumerateObject())
            values[p.Name] = p.Value.GetString() ?? "";
        return new Profile(root.GetProperty("id").GetString()!, root.GetProperty("name").GetString()!,
            root.TryGetProperty("description", out var d) ? d.GetString() ?? "" : "",
            ProfileStore.CurrentSchemaVersion, values, "import", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
    }
}
