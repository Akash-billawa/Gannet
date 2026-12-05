using System.Net;
using Gannet.Core.Errors;
using Gannet.Core.I18n;

namespace Gannet.Shell.Services;

public sealed record ShellErrorPresentation(string Title, string Message, string ActionLabel, string? Details);

/// <summary>WP-M3a: canonical plain-English error presentation for Shell UI.</summary>
public static class ShellErrorPresenter
{
    public static ShellErrorPresentation Present(Exception? exception = null, HttpStatusCode? status = null,
        string? errorCode = null, ILocalizationService? localization = null, string? technicalDetails = null)
    {
        GannetErrorCode code;
        if (!string.IsNullOrWhiteSpace(errorCode)
            && Enum.TryParse(errorCode, ignoreCase: true, out GannetErrorCode parsed))
            code = parsed;
        else
            code = ErrorCatalog.Classify(exception ?? new InvalidOperationException(), status);

        var descriptor = ErrorCatalog.Get(code);
        var title = TryLocalize(localization, "Error." + code + ".Title", descriptor.Title);
        var message = TryLocalize(localization, "Error." + code + ".Message", descriptor.Message);
        var action = TryLocalize(localization, "UX." + descriptor.PrimaryAction, descriptor.PrimaryActionLabel);
        return new ShellErrorPresentation(title, message, action, technicalDetails);
    }

    private static string TryLocalize(ILocalizationService? localization, string key, string fallback)
    {
        if (localization is null) return fallback;
        try { return localization.GetString(key); }
        catch (KeyNotFoundException) { return fallback; }
    }
}
