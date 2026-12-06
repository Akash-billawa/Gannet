using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gannet.Core.Journal;

// TASK 0.72 (Phase A): redacted-by-default exporter. Raw export requires an
// explicit opt-in confirmation flag; the default path can never leak a secret.
public sealed class JournalExporter
{
    public sealed record ExportResult(string Json, bool WasRedacted, int EventCount);

    public ExportResult Export(IReadOnlyList<JournalEvent> events, bool rawConfirmed = false)
    {
        var wasRedacted = !rawConfirmed;
        var lines = events.Select(e =>
        {
            var evidenceNode = RedactNode(e.evidence_json, rawConfirmed);
            var obj = new JsonObject
            {
                ["event_id"] = e.event_id, ["schema_version"] = e.schema_version, ["ts_utc"] = e.ts_utc,
                ["torrent_id"] = e.torrent_id, ["gid"] = e.gid, ["kind"] = e.kind,
                ["actor"] = e.actor, ["autonomy"] = e.autonomy, ["evidence"] = evidenceNode
            };
            return obj.ToJsonString();
        });
        return new ExportResult("[" + string.Join("," + Environment.NewLine, lines) + "]", wasRedacted, events.Count);
    }

    private static JsonNode? RedactNode(string json, bool rawConfirmed)
    {
        JsonNode? node;
        try { node = JsonNode.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json); }
        catch { node = new JsonObject(); }
        if (rawConfirmed || node is null) return node;
        return RedactNodeCore(node);
    }

    private static JsonNode? RedactNodeCore(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            foreach (var key in obj.Select(kvp => kvp.Key).ToList())
            {
                var child = obj[key];
                if (keyContainsSecret(key)) { obj[key] = JsonValue.Create("[REDACTED]"); continue; }
                obj[key] = RedactNodeCore(child);
            }
            return obj;
        }
        if (node is JsonArray arr)
        {
            for (var i = 0; i < arr.Count; i++) arr[i] = RedactNodeCore(arr[i]);
            return arr;
        }
        if (node is JsonValue v && v.TryGetValue<string>(out var s))
            return JsonValue.Create(JournalRedactor.Redact(s));
        return node;
    }

    private static bool keyContainsSecret(string key)
    {
        foreach (var k in new[] { "key", "passkey", "token", "auth", "secret", "password", "pwd", "pass" })
            if (key.Contains(k, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    // Byte-scan proof: returns true when no secret marker survives in the text.
    public static bool ContainsNoSecrets(string text)
    {
        if (string.IsNullOrEmpty(text)) return true;
        foreach (var marker in new[] { "passkey", "token=", "key=", "[REDACTED-IP]", "?passkey", "&" })
            if (text.Contains(marker, StringComparison.OrdinalIgnoreCase) && marker != "[REDACTED-IP]")
                return false;
        // A '?' inside a URL query would indicate an unredacted query string.
        return !text.Contains("announce?", StringComparison.OrdinalIgnoreCase);
    }
}
