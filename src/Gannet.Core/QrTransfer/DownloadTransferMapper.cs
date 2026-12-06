using System.Globalization;
using System.Text.Json;
using Gannet.Core.Security;

namespace Gannet.Core.QrTransfer;

/// <summary>
/// Maps, serializes, parses, and strictly validates portable download transfer payloads.
/// </summary>
public static class DownloadTransferMapper
{
    public const string PayloadKind = "gannet.download-list";
    public const int PayloadVersion = 1;

    private const int MaxUserAgentLength = 512;
    private const int MaxAuthUserLength = 256;
    private const int MaxAuthPassLength = 512;
    private const int MaxCookieNameLength = 256;
    private const int MaxCookieValueLength = 4096;
    private const int MaxCookieDomainLength = 256;
    private const int MaxCookiePathLength = 512;
    private const int MaxCookiesPerItem = 50;
    private const int MaxDescriptionLength = 512;
    private const int Sha256HexLength = 64;
    private const int MinConnections = 1;
    private const int MaxConnections = 32;

    private const string OmissionAuthExcluded = "Authentication information not included";
    private const string OmissionCookiesExcluded = "Cookies not included";
    private const string OmissionUserAgentExcluded = "User-Agent header not included";
    private const string WarningSensitiveCredentials = "Transfer contains sensitive credentials";

    private static readonly JsonSerializerOptions CamelCaseOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly JsonDocumentOptions StrictJsonOptions = new()
    {
        MaxDepth = 32,
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow
    };

    /// <summary>
    /// Validates, sanitizes, annotates omissions/sensitivity, and serializes items into a portable JSON payload.
    /// </summary>
    public static string CreatePayloadJson(IEnumerable<DownloadTransferItem> items, DateTimeOffset createdUtc)
    {
        if (items is null)
        {
            throw new QrTransferException("ERR_NO_ITEMS", "Items collection cannot be null or empty.");
        }

        var rawItems = items as IReadOnlyList<DownloadTransferItem> ?? items.ToList();
        if (rawItems.Count == 0)
        {
            throw new QrTransferException("ERR_NO_ITEMS", "At least one download item is required.");
        }

        if (rawItems.Count > QrTransferConstants.MaxTransferItems)
        {
            throw new QrTransferException(
                "ERR_TOO_MANY_ITEMS",
                $"Item count ({rawItems.Count}) exceeds maximum {QrTransferConstants.MaxTransferItems}.");
        }

        var urlGuard = new UrlGuard();
        var filenameSanitizer = new FilenameSanitizer();
        var exportContext = new UrlValidationContext(UrlSourceKind.UserTypedDirect, AllowFtp: false);
        var mappedItems = new List<DownloadTransferItem>(rawItems.Count);

        bool anyAuth = false;
        bool anyCookies = false;
        bool anyUserAgent = false;

        for (int i = 0; i < rawItems.Count; i++)
        {
            DownloadTransferItem item = rawItems[i];
            if (item is null)
            {
                throw new QrTransferException("ERR_INVALID_ITEM", $"Item at index {i} cannot be null.");
            }

            if (!IsSupportedKind(item.Kind))
            {
                throw new QrTransferException(
                    "ERR_UNSUPPORTED_TYPE",
                    $"Item {i} has unsupported kind '{item.Kind}'.");
            }

            if (!TryValidateItemLimits(item, out string? limitReason))
            {
                throw new QrTransferException("ERR_ITEM_LIMIT", $"Item {i} exceeds field limits: {limitReason}");
            }

            UrlValidationResult urlResult = urlGuard.Validate(item.Url, exportContext);
            if (!urlResult.IsAllowed || urlResult.NormalizedUri is null)
            {
                throw new QrTransferException(
                    "ERR_INVALID_ITEM_URL",
                    $"Item {i} URL failed validation ({urlResult.ErrorCode}).");
            }

            SanitizedFilenameResult sanitizedFile = filenameSanitizer.Sanitize(item.FileName);
            IReadOnlyList<DownloadTransferCookie> normalizedCookies = NormalizeCookies(item.Cookies);

            (bool hasAuth, bool hasCookies, bool hasUserAgent) = InspectSensitivity(item, normalizedCookies);
            bool hasSensitiveData = hasAuth || hasCookies || hasUserAgent;

            anyAuth |= hasAuth;
            anyCookies |= hasCookies;
            anyUserAgent |= hasUserAgent;

            var omissions = new List<string>();
            if (item.Omissions is not null)
            {
                foreach (string note in item.Omissions)
                {
                    if (!string.IsNullOrWhiteSpace(note))
                    {
                        AddDistinct(omissions, note);
                    }
                }
            }

            foreach (string applied in sanitizedFile.AppliedSanitizations)
            {
                AddDistinct(omissions, applied);
            }

            if (!hasAuth)
            {
                AddDistinct(omissions, OmissionAuthExcluded);
            }

            if (!hasCookies)
            {
                AddDistinct(omissions, OmissionCookiesExcluded);
            }

            if (!hasUserAgent)
            {
                AddDistinct(omissions, OmissionUserAgentExcluded);
            }

            mappedItems.Add(item with
            {
                Kind = item.Kind.ToLowerInvariant(),
                Url = urlResult.NormalizedUri.AbsoluteUri,
                FileName = sanitizedFile.SafeFileName,
                Cookies = normalizedCookies,
                Omissions = omissions.AsReadOnly(),
                HasSensitiveData = hasSensitiveData,
                IsImportable = true,
                ErrorCode = null,
                Reason = null,
                Warnings = Array.Empty<string>(),
                SafeFileName = sanitizedFile.SafeFileName,
                NormalizedUrl = urlResult.NormalizedUri.AbsoluteUri
            });
        }

        var globalOmissions = new List<string>();
        if (!anyAuth)
        {
            globalOmissions.Add(OmissionAuthExcluded);
        }

        if (!anyCookies)
        {
            globalOmissions.Add(OmissionCookiesExcluded);
        }

        if (!anyUserAgent)
        {
            globalOmissions.Add(OmissionUserAgentExcluded);
        }

        var payload = new DownloadTransferPayload
        {
            Kind = PayloadKind,
            Version = PayloadVersion,
            CreatedUtc = createdUtc.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            GlobalOmissions = globalOmissions.AsReadOnly(),
            Items = mappedItems.AsReadOnly()
        };

        return JsonSerializer.Serialize(payload, CamelCaseOptions);
    }

    /// <summary>
    /// Parses a portable download transfer JSON payload and performs strict non-throwing per-item validation.
    /// </summary>
    public static DownloadTransferPayload ParsePayload(string payloadJson)
    {
        if (string.IsNullOrWhiteSpace(payloadJson))
        {
            throw new QrTransferException("ERR_INVALID_PAYLOAD_JSON", "Payload JSON cannot be null or empty.");
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(payloadJson, StrictJsonOptions);
        }
        catch (JsonException ex)
        {
            throw new QrTransferException("ERR_INVALID_PAYLOAD_JSON", $"Payload is not valid JSON: {ex.Message}");
        }

        using (doc)
        {
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new QrTransferException("ERR_INVALID_PAYLOAD_JSON", "Payload root must be a JSON object.");
            }

            if (!root.TryGetProperty("kind", out JsonElement kindEl) ||
                kindEl.ValueKind != JsonValueKind.String ||
                !string.Equals(kindEl.GetString(), PayloadKind, StringComparison.Ordinal))
            {
                throw new QrTransferException("ERR_INVALID_PAYLOAD_JSON", $"Payload kind must be '{PayloadKind}'.");
            }

            if (!root.TryGetProperty("version", out JsonElement versionEl) ||
                versionEl.ValueKind != JsonValueKind.Number ||
                !versionEl.TryGetInt32(out int version) ||
                version != PayloadVersion)
            {
                throw new QrTransferException("ERR_INVALID_PAYLOAD_JSON", $"Payload version must be {PayloadVersion}.");
            }

            if (!root.TryGetProperty("items", out JsonElement itemsEl) ||
                itemsEl.ValueKind != JsonValueKind.Array)
            {
                throw new QrTransferException("ERR_INVALID_PAYLOAD_JSON", "Payload 'items' must be a JSON array.");
            }

            int itemCount = itemsEl.GetArrayLength();
            if (itemCount > QrTransferConstants.MaxTransferItems)
            {
                throw new QrTransferException(
                    "ERR_TOO_MANY_ITEMS",
                    $"Item count ({itemCount}) exceeds maximum {QrTransferConstants.MaxTransferItems}.");
            }

            string createdUtc = root.TryGetProperty("createdUtc", out JsonElement createdEl) &&
                                createdEl.ValueKind == JsonValueKind.String
                ? createdEl.GetString() ?? ""
                : "";

            IReadOnlyList<string> globalOmissions = ParseStringList(root, "globalOmissions");

            var urlGuard = new UrlGuard();
            var filenameSanitizer = new FilenameSanitizer();
            var importContext = new UrlValidationContext(UrlSourceKind.ManifestOrGrabber, AllowFtp: false);
            var parsedItems = new List<DownloadTransferItem>(itemCount);

            foreach (JsonElement itemEl in itemsEl.EnumerateArray())
            {
                parsedItems.Add(ValidateImportedItem(itemEl, urlGuard, importContext, filenameSanitizer));
            }

            return new DownloadTransferPayload
            {
                Kind = PayloadKind,
                Version = PayloadVersion,
                CreatedUtc = createdUtc,
                GlobalOmissions = globalOmissions,
                Items = parsedItems.AsReadOnly()
            };
        }
    }

    /// <summary>
    /// Returns true if any item in the payload carries sensitive credentials or headers.
    /// </summary>
    public static bool ContainsSensitiveData(DownloadTransferPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        if (payload.Items is null)
        {
            return false;
        }

        foreach (DownloadTransferItem item in payload.Items)
        {
            if (item is null)
            {
                continue;
            }

            if (item.HasSensitiveData)
            {
                return true;
            }

            (bool hasAuth, bool hasCookies, bool hasUserAgent) = InspectSensitivity(item, item.Cookies);
            if (hasAuth || hasCookies || hasUserAgent)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Builds per-item validation results from a parsed <see cref="DownloadTransferPayload"/>.
    /// </summary>
    public static IReadOnlyList<DownloadTransferValidationResult> Validate(DownloadTransferPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        if (payload.Items is null || payload.Items.Count == 0)
        {
            return Array.Empty<DownloadTransferValidationResult>();
        }

        var results = new DownloadTransferValidationResult[payload.Items.Count];
        for (int i = 0; i < payload.Items.Count; i++)
        {
            DownloadTransferItem item = payload.Items[i];
            results[i] = new DownloadTransferValidationResult
            {
                IsValid = item.IsImportable,
                ErrorCode = item.ErrorCode,
                Reason = item.Reason,
                SafeFileName = item.SafeFileName,
                NormalizedUrl = item.NormalizedUrl,
                Warnings = item.Warnings ?? Array.Empty<string>()
            };
        }

        return Array.AsReadOnly(results);
    }

    private static DownloadTransferItem ValidateImportedItem(
        JsonElement itemEl,
        UrlGuard urlGuard,
        UrlValidationContext importContext,
        FilenameSanitizer filenameSanitizer)
    {
        if (itemEl.ValueKind != JsonValueKind.Object)
        {
            return new DownloadTransferItem
            {
                IsImportable = false,
                ErrorCode = "ERR_INVALID_ITEM",
                Reason = "Item must be a JSON object.",
                SafeFileName = "",
                NormalizedUrl = "",
                Warnings = Array.Empty<string>()
            };
        }

        DownloadTransferItem? raw;
        try
        {
            raw = itemEl.Deserialize<DownloadTransferItem>(CamelCaseOptions);
        }
        catch (JsonException)
        {
            return new DownloadTransferItem
            {
                IsImportable = false,
                ErrorCode = "ERR_INVALID_ITEM",
                Reason = "Item JSON schema is invalid.",
                SafeFileName = "",
                NormalizedUrl = "",
                Warnings = Array.Empty<string>()
            };
        }

        if (raw is null)
        {
            return new DownloadTransferItem
            {
                IsImportable = false,
                ErrorCode = "ERR_INVALID_ITEM",
                Reason = "Item could not be deserialized.",
                SafeFileName = "",
                NormalizedUrl = "",
                Warnings = Array.Empty<string>()
            };
        }

        string kind = raw.Kind ?? "";
        string url = raw.Url ?? "";
        string originalFileName = raw.FileName ?? "";
        IReadOnlyList<DownloadTransferCookie> cookies = NormalizeCookies(raw.Cookies);
        IReadOnlyList<string> omissions = raw.Omissions ?? Array.Empty<string>();
        var warnings = new List<string>();

        (bool hasAuth, bool hasCookies, bool hasUserAgent) = InspectSensitivity(raw, cookies);
        bool hasSensitiveData = hasAuth || hasCookies || hasUserAgent;
        if (hasSensitiveData)
        {
            warnings.Add(WarningSensitiveCredentials);
        }

        string safeFileName = "";
        if (originalFileName.Length <= FilenameSanitizer.MaxFileNameLength)
        {
            SanitizedFilenameResult sanitized = filenameSanitizer.Sanitize(originalFileName);
            safeFileName = sanitized.SafeFileName;
            if (sanitized.AppliedSanitizations.Count > 0)
            {
                warnings.Add($"Filename sanitized: {string.Join(", ", sanitized.AppliedSanitizations)}.");
            }
            else if (sanitized.WasModified)
            {
                warnings.Add("Filename was empty and defaulted to 'download'.");
            }
        }

        bool isImportable = true;
        string? errorCode = null;
        string? reason = null;
        string normalizedUrl = "";

        if (!IsSupportedKind(kind))
        {
            isImportable = false;
            errorCode = "ERR_UNSUPPORTED_TYPE";
            reason = $"Unsupported download kind '{kind}'.";
        }
        else if (!TryValidateItemLimits(raw, out string? limitReason))
        {
            isImportable = false;
            errorCode = "ERR_ITEM_LIMIT";
            reason = limitReason;
        }
        else
        {
            UrlValidationResult urlResult = urlGuard.Validate(url, importContext);
            if (!urlResult.IsAllowed || urlResult.NormalizedUri is null)
            {
                isImportable = false;
                errorCode = "ERR_UNSAFE_URL";
                reason = $"URL rejected ({urlResult.ErrorCode}): {urlResult.Reason}";
            }
            else
            {
                normalizedUrl = urlResult.NormalizedUri.AbsoluteUri;
            }
        }

        return raw with
        {
            Kind = kind,
            Url = url,
            FileName = originalFileName,
            Cookies = cookies,
            Omissions = omissions,
            HasSensitiveData = hasSensitiveData,
            IsImportable = isImportable,
            ErrorCode = errorCode,
            Reason = reason,
            Warnings = warnings.AsReadOnly(),
            SafeFileName = safeFileName,
            NormalizedUrl = normalizedUrl
        };
    }

    private static bool TryValidateItemLimits(DownloadTransferItem item, out string? reason)
    {
        if (item.Url is { Length: > UrlGuard.MaxUrlLength })
        {
            reason = $"Url exceeds maximum length of {UrlGuard.MaxUrlLength}.";
            return false;
        }

        if (item.FileName is { Length: > FilenameSanitizer.MaxFileNameLength })
        {
            reason = $"FileName exceeds maximum length of {FilenameSanitizer.MaxFileNameLength}.";
            return false;
        }

        if (item.UserAgent is { Length: > MaxUserAgentLength })
        {
            reason = $"UserAgent exceeds maximum length of {MaxUserAgentLength}.";
            return false;
        }

        if (item.AuthUser is { Length: > MaxAuthUserLength })
        {
            reason = $"AuthUser exceeds maximum length of {MaxAuthUserLength}.";
            return false;
        }

        if (item.AuthPass is { Length: > MaxAuthPassLength })
        {
            reason = $"AuthPass exceeds maximum length of {MaxAuthPassLength}.";
            return false;
        }

        if (item.Referrer is { Length: > UrlGuard.MaxUrlLength })
        {
            reason = $"Referrer exceeds maximum length of {UrlGuard.MaxUrlLength}.";
            return false;
        }

        if (item.SourceUrl is { Length: > UrlGuard.MaxUrlLength })
        {
            reason = $"SourceUrl exceeds maximum length of {UrlGuard.MaxUrlLength}.";
            return false;
        }

        if (item.Description is { Length: > MaxDescriptionLength })
        {
            reason = $"Description exceeds maximum length of {MaxDescriptionLength}.";
            return false;
        }

        if (item.ExpectedSha256 is not null && !IsHexSha256(item.ExpectedSha256))
        {
            reason = $"ExpectedSha256 must be {Sha256HexLength} hexadecimal characters or null.";
            return false;
        }

        if (item.Connections is < MinConnections or > MaxConnections)
        {
            reason = $"Connections must be between {MinConnections} and {MaxConnections}.";
            return false;
        }

        if (item.SpeedLimitKbPerSec is < 0)
        {
            reason = "SpeedLimitKbPerSec must be greater than or equal to 0.";
            return false;
        }

        if (item.Cookies is { Count: > MaxCookiesPerItem })
        {
            reason = $"Cookies count exceeds maximum of {MaxCookiesPerItem}.";
            return false;
        }

        if (item.Cookies is not null)
        {
            for (int i = 0; i < item.Cookies.Count; i++)
            {
                DownloadTransferCookie cookie = item.Cookies[i];
                if (cookie is null)
                {
                    reason = $"Cookie at index {i} cannot be null.";
                    return false;
                }

                if (cookie.Name is { Length: > MaxCookieNameLength })
                {
                    reason = $"Cookie name at index {i} exceeds maximum length of {MaxCookieNameLength}.";
                    return false;
                }

                if (cookie.Value is { Length: > MaxCookieValueLength })
                {
                    reason = $"Cookie value at index {i} exceeds maximum length of {MaxCookieValueLength}.";
                    return false;
                }

                if (cookie.Domain is { Length: > MaxCookieDomainLength })
                {
                    reason = $"Cookie domain at index {i} exceeds maximum length of {MaxCookieDomainLength}.";
                    return false;
                }

                if (cookie.Path is { Length: > MaxCookiePathLength })
                {
                    reason = $"Cookie path at index {i} exceeds maximum length of {MaxCookiePathLength}.";
                    return false;
                }
            }
        }

        reason = null;
        return true;
    }

    private static (bool HasAuth, bool HasCookies, bool HasUserAgent) InspectSensitivity(
        DownloadTransferItem item,
        IReadOnlyList<DownloadTransferCookie>? cookies)
    {
        bool hasAuth = !string.IsNullOrEmpty(item.AuthPass) || !string.IsNullOrEmpty(item.AuthUser);
        bool hasCookies = false;
        if (cookies is not null)
        {
            foreach (DownloadTransferCookie cookie in cookies)
            {
                if (cookie is not null && !string.IsNullOrEmpty(cookie.Value))
                {
                    hasCookies = true;
                    break;
                }
            }
        }

        bool hasUserAgent = !string.IsNullOrEmpty(item.UserAgent);
        return (hasAuth, hasCookies, hasUserAgent);
    }

    private static IReadOnlyList<DownloadTransferCookie> NormalizeCookies(IReadOnlyList<DownloadTransferCookie>? cookies)
    {
        if (cookies is null || cookies.Count == 0)
        {
            return Array.Empty<DownloadTransferCookie>();
        }

        var result = new DownloadTransferCookie[cookies.Count];
        for (int i = 0; i < cookies.Count; i++)
        {
            DownloadTransferCookie c = cookies[i];
            result[i] = c is null
                ? null!
                : c with
                {
                    Name = c.Name ?? "",
                    Value = c.Value ?? "",
                    Domain = c.Domain ?? "",
                    Path = c.Path ?? "/"
                };
        }

        return Array.AsReadOnly(result);
    }

    private static bool IsSupportedKind(string? kind) =>
        string.Equals(kind, "http", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(kind, "https", StringComparison.OrdinalIgnoreCase);

    private static bool IsHexSha256(string value)
    {
        if (value.Length != Sha256HexLength)
        {
            return false;
        }

        foreach (char c in value)
        {
            if (c is not ((>= '0' and <= '9') or (>= 'a' and <= 'f') or (>= 'A' and <= 'F')))
            {
                return false;
            }
        }

        return true;
    }

    private static IReadOnlyList<string> ParseStringList(JsonElement obj, string propertyName)
    {
        if (!obj.TryGetProperty(propertyName, out JsonElement el) || el.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<string>();
        }

        var list = new List<string>(el.GetArrayLength());
        foreach (JsonElement entry in el.EnumerateArray())
        {
            if (entry.ValueKind == JsonValueKind.String)
            {
                string? value = entry.GetString();
                if (!string.IsNullOrEmpty(value))
                {
                    list.Add(value);
                }
            }
        }

        return list.Count == 0 ? Array.Empty<string>() : list.AsReadOnly();
    }

    private static void AddDistinct(List<string> list, string value)
    {
        if (!list.Contains(value, StringComparer.Ordinal))
        {
            list.Add(value);
        }
    }
}
