namespace Gannet.Core.AppConfiguration;

public interface ISettingsService
{
    Task<AppSettingsModel> LoadAsync(CancellationToken ct = default);
    IReadOnlyList<SettingsValidationNotice> LastNotices { get; }
    Task SaveAsync(AppSettingsModel settings, CancellationToken ct = default);
    Task ResetToSafeDefaultsAsync(CancellationToken ct = default);
    AppSettingsModel Clamp(AppSettingsModel settings);
}
