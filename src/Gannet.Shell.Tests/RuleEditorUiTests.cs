using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Gannet.Core.Caps;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.Rules;
using Gannet.Shell.ViewModels;
using Gannet.Shell.Views;
using Xunit;

namespace Gannet.Shell.Tests;

// TASK 0.83 (F18 / SLICE 5): RuleEditorWindow, RulesPanel editing/persistence,
// WindowsEnvironmentFactProvider caching, and locale coverage tests.
public sealed class RuleEditorUiTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public RuleEditorUiTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "rules083-ui-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    [SkippableFact]
    public void RuleEditorWindow_And_RulesPanel_HaveRequiredControlsStylesAndPersistenceCalls()
    {
        var editorXaml = ReadRepoFile("src", "Gannet.Shell", "Views", "RuleEditorWindow.xaml");
        var editorCs = ReadRepoFile("src", "Gannet.Shell", "Views", "RuleEditorWindow.xaml.cs");
        var panelXaml = ReadRepoFile("src", "Gannet.Shell", "Views", "RulesPanel.xaml");
        var panelCs = ReadRepoFile("src", "Gannet.Shell", "Views", "RulesPanel.xaml.cs");

        foreach (var style in new[]
        {
            "DialogWindowStyle", "GlassStageStyle", "DialogPrimaryButtonStyle",
            "DialogSecondaryButtonStyle", "GlassSectionCardStyle", "InvertedCardStyle",
            "ModalFooterBrush", "ModalCloseButtonStyle"
        })
        {
            Assert.Contains(style, editorXaml, StringComparison.Ordinal);
        }

        foreach (var automationId in new[]
        {
            "RuleEditorName", "RuleEditorOrder", "RuleEditorEnabled",
            "RuleEditorApplyToAll", "RuleEditorScopeLane", "RuleEditorScopePrivate", "RuleEditorScopeStatus",
            "RuleEditorWhenMode", "RuleEditorAddPredicate", "RuleEditorPredicates",
            "RuleEditorPredicateFact", "RuleEditorPredicateOp", "RuleEditorPredicateValue", "RuleEditorRemovePredicate",
            "RuleEditorAction", "RuleEditorAutonomy", "RuleEditorCapOption", "RuleEditorParamValue",
            "RuleEditorValidation", "RuleEditorSave", "RuleEditorCancel"
        })
        {
            Assert.Contains($"AutomationProperties.AutomationId=\"{automationId}\"", editorXaml, StringComparison.Ordinal);
        }

        Assert.Contains("AutomationProperties.AutomationId=\"RulesAddRule\"", panelXaml, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.AutomationId=\"RulesEditRule\"", panelXaml, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.AutomationId=\"RulesDeleteRule\"", panelXaml, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.AutomationId=\"RulesRowEnabled\"", panelXaml, StringComparison.Ordinal);
        Assert.Contains("SelectionMode=\"Single\"", panelXaml, StringComparison.Ordinal);

        Assert.DoesNotContain("no in-app editor", panelCs, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("_service.SetMasterEnabled", panelCs, StringComparison.Ordinal);
        Assert.Contains("_service.SetDryRun", panelCs, StringComparison.Ordinal);
        Assert.Contains("_vm.Reload(_service.Store.Load())", panelCs, StringComparison.Ordinal);
        Assert.Contains("store.Validate(", editorCs, StringComparison.Ordinal);
        Assert.Contains("_store.TrySave(", editorCs, StringComparison.Ordinal);
    }

    [SkippableFact]
    public void RulesServiceStore_AddEditDeleteRoundTrip_AndViewModelShowsRealAction()
    {
        using var journal = new TorrentJournal(Path.Combine(_dir, "rt.db"));
        var resolver = new CapResolver(journal);
        var service = new RulesService(_dir, journal, resolver, () => null);

        var rule1 = new Rule(
            Id: "r-wifi",
            Name: "Throttle on Wi-Fi",
            Enabled: true,
            Order: 1,
            Scope: new RuleScope(ApplyToAll: false, LaneId: "bulk", IsPrivate: false, StatusEquals: "active"),
            When: RuleWhen.All(
                new RulePredicate(RuleFact.AdapterType, RuleOp.Eq, "wifi"),
                new RulePredicate(RuleFact.Metered, RuleOp.Eq, "true")),
            Then: new RuleThen(RuleAction.ContributeGlobalCap,
                new Dictionary<string, string> { ["max-overall-upload-limit"] = "250000" }),
            Autonomy: TorrentAutonomyLevel.AskFirst);

        var initial = new Ruleset(1, true, false, new[] { rule1 });
        Assert.Empty(service.Store.Validate(initial));
        Assert.True(service.Store.TrySave(initial));

        var vm = new RulesPanelViewModel(service.Store.Load());
        var row = Assert.Single(vm.Rows);
        Assert.Equal("ContributeGlobalCap", row.ActionKind);
        Assert.NotNull(vm.FindById("r-wifi"));

        // Edit rule
        var edited = rule1 with
        {
            Name = "Pause on Battery",
            Enabled = false,
            Then = new RuleThen(RuleAction.Pause)
        };
        Assert.True(service.Store.TrySave(vm.Current with { Rules = new[] { edited } }));
        vm.Reload(service.Store.Load());
        var editedRow = Assert.Single(vm.Rows);
        Assert.Equal("Pause", editedRow.ActionKind);
        Assert.Equal("Pause on Battery", editedRow.Name);
        Assert.False(editedRow.Enabled);

        // Delete rule
        Assert.True(service.Store.TrySave(vm.Current with { Rules = Array.Empty<Rule>() }));
        vm.Reload(service.Store.Load());
        Assert.Empty(vm.Rows);
        Assert.Null(vm.FindById("r-wifi"));
    }

    [SkippableFact]
    public void RuleEditorValidation_RejectsInvalidOpValueAndCount_WithLinterMessages()
    {
        using var journal = new TorrentJournal(Path.Combine(_dir, "val.db"));
        var resolver = new CapResolver(journal);
        var service = new RulesService(_dir, journal, resolver, () => null);

        // Bad op for numeric fact + bad bool value
        var badOpRule = new Rule(
            "bad-op", "Bad op", true, 0, new RuleScope(),
            RuleWhen.All(
                new RulePredicate(RuleFact.DownloadSpeed, RuleOp.In, "100,200"),
                new RulePredicate(RuleFact.Metered, RuleOp.Eq, "maybe")),
            new RuleThen(RuleAction.Pause));
        var opErrors = RuleEditorWindow.ValidateCandidate(
            badOpRule, new Ruleset(1, true, false, new[] { badOpRule }), service.Store);
        Assert.Contains(opErrors, e => e.Contains("invalid_op:DownloadSpeed:In", StringComparison.Ordinal));
        Assert.Contains(opErrors, e => e.Contains("invalid_bool:Metered:maybe", StringComparison.Ordinal));

        // Bad predicate count (> 12) + over-length name (> 120)
        var tooManyPredicates = Enumerable.Range(0, RuleBounds.MaxPredicatesPerRule + 1)
            .Select(_ => new RulePredicate(RuleFact.Status, RuleOp.Eq, "active"))
            .ToArray();
        var badCountRule = new Rule(
            "bad-count", new string('x', RuleBounds.MaxNameChars + 1), true, 0, new RuleScope(),
            RuleWhen.All(tooManyPredicates),
            new RuleThen(RuleAction.ContributeGlobalCap,
                new Dictionary<string, string> { ["max-overall-upload-limit"] = "0" }));
        var countErrors = RuleEditorWindow.ValidateCandidate(
            badCountRule, new Ruleset(1, true, false, new[] { badCountRule }), service.Store);
        Assert.Contains(countErrors, e => e.Contains("predicates>max:bad-count", StringComparison.Ordinal));
        Assert.Contains(countErrors, e => e.Contains("name>chars:bad-count", StringComparison.Ordinal));
        Assert.Contains(countErrors, e => e.Contains("invalid_cap_value", StringComparison.Ordinal));
    }

    [SkippableFact]
    public void RulesService_MasterAndDryRun_PersistToRulesJson()
    {
        using var journal = new TorrentJournal(Path.Combine(_dir, "persist.db"));
        var resolver = new CapResolver(journal);
        var service = new RulesService(_dir, journal, resolver, () => null);

        Assert.True(service.SetMasterEnabled(false));
        Assert.True(service.SetDryRun(true));

        var reloaded = new RulesService(_dir, journal, resolver, () => null).Store.Load();
        Assert.False(reloaded.MasterEnabled);
        Assert.True(reloaded.DryRun);
        Assert.True(File.Exists(Path.Combine(_dir, "rules.json")));
    }

    [SkippableFact]
    public void RulesHost_ReadsEnvironmentProviderOncePerSnapshot_AndProviderCachesFiveSeconds()
    {
        int providerCalls = 0;
        var provider = new WindowsEnvironmentFactProvider(
            cacheDuration: TimeSpan.FromSeconds(5),
            probeOverride: () =>
            {
                providerCalls++;
                return new EnvironmentFactSnapshot(0, 0, 0, TriBool.Unknown,
                    AdapterType: "wifi", Metered: TriBool.True, OnBattery: TriBool.False, ForegroundApp: "code");
            });

        var obs = new[]
        {
            new DownloadManager.RulesPollObservation("g1", new Dictionary<string, string> { ["status"] = "active" }, false, true, null, 2, true),
            new DownloadManager.RulesPollObservation("g2", new Dictionary<string, string> { ["status"] = "active" }, false, true, null, 2, true),
            new DownloadManager.RulesPollObservation("g3", new Dictionary<string, string> { ["status"] = "paused" }, false, true, null, 2, true)
        };

        var snap1 = RulesHost.BuildSnapshot(obs, T0, envProvider: provider);
        Assert.Equal(1, providerCalls);
        Assert.Equal(2, snap1.Environment.ActiveCount);
        Assert.Equal(TriBool.True, snap1.Environment.EngineRunning);
        Assert.Equal("wifi", snap1.Environment.AdapterType);
        Assert.Equal(TriBool.True, snap1.Environment.Metered);
        Assert.Equal(TriBool.False, snap1.Environment.OnBattery);
        Assert.Equal("code", snap1.Environment.ForegroundApp);

        // Within 5 s cache window -> probeOverride is NOT invoked again.
        _ = RulesHost.BuildSnapshot(obs, T0.AddSeconds(4), envProvider: provider);
        Assert.Equal(1, providerCalls);

        // At 5 s boundary -> cache expires, probeOverride invoked once more.
        _ = RulesHost.BuildSnapshot(obs, T0.AddSeconds(5), envProvider: provider);
        Assert.Equal(2, providerCalls);
    }

    [SkippableFact]
    public void RulesUiLocalizationKeys_ExistInAllFiveLocales()
    {
        var editorXaml = ReadRepoFile("src", "Gannet.Shell", "Views", "RuleEditorWindow.xaml");
        var panelXaml = ReadRepoFile("src", "Gannet.Shell", "Views", "RulesPanel.xaml");

        var keys = Regex.Matches(editorXaml + "\n" + panelXaml, @"loc\.([A-Za-z0-9_.-]+)")
            .Select(m => m.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(k => k, StringComparer.Ordinal)
            .ToList();

        Assert.NotEmpty(keys);

        foreach (var locale in new[] { "en", "es", "de", "fr", "ru" })
        {
            var json = ReadRepoFile("local", $"{locale}.json");
            using var doc = JsonDocument.Parse(json);
            foreach (var key in keys)
            {
                Assert.True(doc.RootElement.TryGetProperty(key, out var val),
                    $"Missing loc key '{key}' in local/{locale}.json");
                Assert.False(string.IsNullOrWhiteSpace(val.GetString()),
                    $"Blank loc key '{key}' in local/{locale}.json");
            }
        }
    }

    private static string ReadRepoFile(params string[] parts)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var candidate = Path.Combine(new[] { d.FullName }.Concat(parts).ToArray());
            if (File.Exists(candidate)) return File.ReadAllText(candidate);
        }
        if (parts.Length > 0 && parts[0] == "docs")
            throw Xunit.Sdk.SkipException.ForSkip("Internal documentation not present in this checkout: " + string.Join("/", parts));
        throw new FileNotFoundException("repo file not found: " + string.Join("/", parts));
    }
}
