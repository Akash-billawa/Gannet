using System.Net.Http.Headers;
using System.Text.Json;
using Gannet.Core.Networking;
using Gannet.Core.Persistence;
using Gannet.Core.Security;

namespace Gannet.Core.Updates;

public sealed class UpdateClient : IUpdateClient
{
    private const string StateFileName = "update_state.json";
    private readonly UpdateVerifier _verifier;
    private readonly IAtomicJsonStore _store;
    private readonly TimeProvider _time;
    private readonly HttpClient _client;
    private readonly bool _ownsClient;
    private readonly RedirectExecutor _redirects;
    private readonly ISafeFileGuard _guard;
    private UpdatePolicyState _policy = UpdatePolicyState.Default;

    public UpdateClient(UpdateVerifier verifier, IAtomicJsonStore store, HttpClient? client = null,
        TimeProvider? timeProvider = null, ISafeFileGuard? guard = null)
        : this(verifier, store, client, timeProvider, guard, null) { }

    internal UpdateClient(UpdateVerifier verifier, IAtomicJsonStore store, HttpClient? client,
        TimeProvider? timeProvider, ISafeFileGuard? guard, UpdatePolicyState? initialPolicy)
    {
        _verifier = verifier;
        _store = store;
        _time = timeProvider ?? TimeProvider.System;
        _ownsClient = client is null;
        _client = client ?? new HttpClient(TlsPolicyFactory.CreateHardenedHandler(new UrlGuard(),
            new UrlValidationContext(UrlSourceKind.UserTypedDirect)), disposeHandler: true);
        _redirects = new RedirectExecutor(new RedirectPolicy(), new EphemeralSessionHeaderStore());
        _guard = guard ?? new SafeFileGuard();
        if (initialPolicy is not null) _policy = initialPolicy;
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        var loaded = await _store.LoadAsync<UpdatePolicyState>(StateFileName, ct).ConfigureAwait(false);
        if (loaded.Status == StoreLoadStatus.Valid && loaded.Value is not null) _policy = loaded.Value;
    }

    public bool ShouldRunScheduledCheck(DateTimeOffset nowUtc)
    {
        if (!_policy.AutoCheckEnabled) return false;
        if (_policy.LastCheckedUtc is null) return true;
        return nowUtc - _policy.LastCheckedUtc.Value >= TimeSpan.FromDays(_policy.CheckIntervalDays);
    }

    public async Task SnoozeUpdateAsync(SemanticVersion version, TimeSpan? duration = null,
        CancellationToken ct = default)
    {
        _policy = _policy with
        {
            SnoozedVersion = version.ToString(),
            SnoozeUntilUtc = _time.GetUtcNow() + (duration ?? TimeSpan.FromDays(7))
        };
        await PersistAsync(ct).ConfigureAwait(false);
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(Uri manifestUrl, string currentVersion,
        bool isManualCheck = false, CancellationToken ct = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, manifestUrl);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Headers.TryAddWithoutValidation("User-Agent",
                "Gannet-Updater/" + (SemanticVersion.TryParse(currentVersion, out var v) ? v.ToString() : "0.0.0"));

            using var response = await _redirects.SendAsync(_client, request, Guid.NewGuid(), ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return new UpdateCheckResult(UpdateCheckOutcome.Failed, null, "ERR_SERVER_UNAVAILABLE",
                    "The update service is unavailable.");
            var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var envelope = JsonSerializer.Deserialize<SignedUpdateEnvelope>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });
            if (envelope is null)
                return new UpdateCheckResult(UpdateCheckOutcome.Failed, null, "ERR_UPDATE_SIGNATURE_INVALID",
                    "The update description could not be read.");

            var result = await _verifier.VerifyAsync(envelope, currentVersion, "stable", ct).ConfigureAwait(false);
            var now = _time.GetUtcNow();
            if (result.Outcome == UpdateCheckOutcome.UpdateAvailable && !isManualCheck
                && string.Equals(_policy.SnoozedVersion, result.Manifest?.Version, StringComparison.OrdinalIgnoreCase)
                && _policy.SnoozeUntilUtc is { } until && now < until)
                result = result with { Outcome = UpdateCheckOutcome.Snoozed };

            _policy = _policy with { LastCheckedUtc = now };
            await PersistAsync(ct).ConfigureAwait(false);
            return result;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception)
        {
            return new UpdateCheckResult(UpdateCheckOutcome.Failed, null, "ERR_SERVER_UNAVAILABLE",
                "The update service is unavailable.");
        }
    }

    public async Task<StagedUpdateResult> DownloadAndStageUpdateAsync(UpdateManifest manifest, Uri installerUri,
        string stagingRoot, CancellationToken ct = default)
    {
        Directory.CreateDirectory(stagingRoot);
        var finalPath = _guard.ValidatePathWithinRoot(stagingRoot,
            Path.Combine(stagingRoot, "update-" + manifest.Version + ".exe"));
        var stagedPart = finalPath + ".rdmpart";
        TryDelete(stagedPart);
        try
        {
            using var response = await _client.GetAsync(installerUri, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await using (var output = new FileStream(stagedPart, FileMode.Create, FileAccess.Write, FileShare.None,
                64 * 1024, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await using var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                var buffer = new byte[64 * 1024];
                long total = 0;
                while (true)
                {
                    var read = await input.ReadAsync(buffer, ct).ConfigureAwait(false);
                    if (read == 0) break;
                    total += read;
                    if (total > manifest.InstallerSizeBytes) break;
                    await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                }
                await output.FlushAsync(ct).ConfigureAwait(false);
            }
            var verified = await _verifier.VerifyStagedInstallerAsync(manifest, stagedPart, stagingRoot, ct)
                .ConfigureAwait(false);
            if (!verified.IsSuccess) { TryDelete(stagedPart); return verified; }
            _guard.SafeAtomicMove(stagingRoot, stagedPart, finalPath, overwrite: true);
            return new StagedUpdateResult(true, finalPath, null, null);
        }
        catch (OperationCanceledException) { TryDelete(stagedPart); throw; }
        catch (Exception ex)
        {
            TryDelete(stagedPart);
            return new StagedUpdateResult(false, null, "ERR_SERVER_UNAVAILABLE", ex.Message);
        }
    }

    private Task PersistAsync(CancellationToken ct)
        => _store.SaveAsync(StateFileName, "update-state", 1, _policy, ct);

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
