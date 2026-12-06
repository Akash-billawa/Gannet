using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Gannet.Core.Schedules;
using Xunit;

namespace Gannet.Shell.Tests;

// TASK 0.82 (F19 / SLICE 3): ScheduleWindowEditor + SchedulePanel edit/delete/add tests.
public sealed class ScheduleEditorUiTests
{
    [SkippableFact]
    public void ScheduleWindowEditor_XamlAndCodeBehind_HaveRequiredFieldsStylesAndValidation()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "ScheduleWindowEditor.xaml");
        var cs = ReadRepoFile("src", "Gannet.Shell", "Views", "ScheduleWindowEditor.xaml.cs");

        foreach (var style in new[]
        {
            "DialogWindowStyle", "GlassStageStyle", "DialogPrimaryButtonStyle",
            "DialogSecondaryButtonStyle", "GlassSectionCardStyle", "InvertedCardStyle",
            "ModalFooterBrush", "ModalCloseButtonStyle"
        })
        {
            Assert.Contains(style, xaml, StringComparison.Ordinal);
        }

        foreach (var automationId in new[]
        {
            "SchedEditorName", "SchedEditorEnabled", "SchedEditorAllDay",
            "SchedEditorDayMon", "SchedEditorDayTue", "SchedEditorDayWed",
            "SchedEditorDayThu", "SchedEditorDayFri", "SchedEditorDaySat", "SchedEditorDaySun",
            "SchedEditorStart", "SchedEditorEnd",
            "SchedEditorDownloadLimit", "SchedEditorUploadLimit", "SchedEditorMaxConcurrent",
            "SchedEditorSave", "SchedEditorCancel", "SchedEditorValidation"
        })
        {
            Assert.Contains($"AutomationProperties.AutomationId=\"{automationId}\"", xaml, StringComparison.Ordinal);
        }

        Assert.Contains("MaxLength=\"120\"", xaml, StringComparison.Ordinal);
        Assert.Contains("ScheduleValidator.Validate", cs, StringComparison.Ordinal);
        Assert.Contains("public ScheduleWindow? Result", cs, StringComparison.Ordinal);
        Assert.Contains("DialogResult = true;", cs, StringComparison.Ordinal);
    }

    [SkippableFact]
    public void SchedulePanel_XamlAndCodeBehind_HaveEditDeleteButtonsSingleSelectionAndNoStub()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "SchedulePanel.xaml");
        var cs = ReadRepoFile("src", "Gannet.Shell", "Views", "SchedulePanel.xaml.cs");

        Assert.Contains("AutomationProperties.AutomationId=\"SchedAddWindow\"", xaml, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.AutomationId=\"SchedEditWindow\"", xaml, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.AutomationId=\"SchedDeleteWindow\"", xaml, StringComparison.Ordinal);
        Assert.Contains("SelectionMode=\"Single\"", xaml, StringComparison.Ordinal);

        Assert.DoesNotContain("Editor: add window (create/edit affordance - use store to persist).", cs, StringComparison.Ordinal);
        Assert.Contains("OnAddWindow", cs, StringComparison.Ordinal);
        Assert.Contains("OnEditWindow", cs, StringComparison.Ordinal);
        Assert.Contains("OnDeleteWindow", cs, StringComparison.Ordinal);
        Assert.Contains("new ScheduleWindowEditor(", cs, StringComparison.Ordinal);
        Assert.Contains("_engine.Evaluate(\"panel_edit\")", cs, StringComparison.Ordinal);
        Assert.Contains("_store.TrySave(doc)", cs, StringComparison.Ordinal);
    }

    [SkippableFact]
    public void ScheduleStore_CreateSaveEditReloadRoundTrip_PreservesAllWindowFields()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gannet-sched-rt-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "schedules.json");
            var store = new ScheduleStore(path);
            var id = Guid.NewGuid().ToString("N");

            var created = new ScheduleWindow
            {
                Id = id,
                Name = "Workday Throttle",
                Enabled = true,
                AllDay = false,
                Days = ScheduleDays.Monday | ScheduleDays.Wednesday | ScheduleDays.Friday,
                StartLocal = "09:15",
                EndLocal = "17:45",
                DownloadLimit = 2_500_000,
                UploadLimit = 512_000,
                MaxConcurrent = 4
            };

            var doc = new ScheduleDocument { MasterEnabled = true, Windows = { created } };
            Assert.True(store.TrySave(doc));

            var reloadedDoc = new ScheduleStore(path).Load();
            Assert.True(reloadedDoc.MasterEnabled);
            Assert.Single(reloadedDoc.Windows);

            var w = reloadedDoc.Windows[0];
            Assert.Equal(id, w.Id);
            Assert.Equal("Workday Throttle", w.Name);
            Assert.True(w.Enabled);
            Assert.False(w.AllDay);
            Assert.Equal(ScheduleDays.Monday | ScheduleDays.Wednesday | ScheduleDays.Friday, w.Days);
            Assert.Equal("09:15", w.StartLocal);
            Assert.Equal("17:45", w.EndLocal);
            Assert.Equal(2_500_000, w.DownloadLimit);
            Assert.Equal(512_000, w.UploadLimit);
            Assert.Equal(4, w.MaxConcurrent);

            // Edit clone and replace in list
            var edited = w.Clone();
            edited.Name = "Evening Cap";
            edited.Enabled = false;
            edited.DownloadLimit = 1_000_000;
            edited.MaxConcurrent = 2;
            reloadedDoc.Windows[0] = edited;
            Assert.True(store.TrySave(reloadedDoc));

            var afterEdit = new ScheduleStore(path).Load();
            Assert.Single(afterEdit.Windows);
            Assert.Equal(id, afterEdit.Windows[0].Id);
            Assert.Equal("Evening Cap", afterEdit.Windows[0].Name);
            Assert.False(afterEdit.Windows[0].Enabled);
            Assert.Equal(1_000_000, afterEdit.Windows[0].DownloadLimit);
            Assert.Equal(2, afterEdit.Windows[0].MaxConcurrent);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [SkippableFact]
    public void ScheduleValidator_RejectsEqualStartEndWithoutAllDay_AndAcceptsWithAllDay()
    {
        var invalidDoc = new ScheduleDocument
        {
            Windows =
            {
                new ScheduleWindow
                {
                    Id = "win-equal",
                    Name = "Invalid Equal",
                    Enabled = true,
                    AllDay = false,
                    StartLocal = "09:00",
                    EndLocal = "09:00",
                    Days = ScheduleDays.Monday
                }
            }
        };

        var errors = ScheduleValidator.Validate(invalidDoc);
        Assert.Contains(errors, e => e.LinterClass == "SCHEDULE_EQUAL_TIMES");

        invalidDoc.Windows[0].AllDay = true;
        Assert.Empty(ScheduleValidator.Validate(invalidDoc));
    }

    [SkippableFact]
    public void ScheduleStore_DeleteWindowRoundTrip_RemovesOnlySelectedWindow()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gannet-sched-del-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "schedules.json");
            var store = new ScheduleStore(path);
            var doc = new ScheduleDocument
            {
                MasterEnabled = true,
                Windows =
                {
                    new ScheduleWindow
                    {
                        Id = "win-a", Name = "Alpha", Enabled = true,
                        StartLocal = "08:00", EndLocal = "12:00",
                        Days = ScheduleDays.Monday, DownloadLimit = 100_000
                    },
                    new ScheduleWindow
                    {
                        Id = "win-b", Name = "Beta", Enabled = true,
                        StartLocal = "13:00", EndLocal = "18:00",
                        Days = ScheduleDays.Tuesday, UploadLimit = 50_000
                    }
                }
            };
            Assert.True(store.TrySave(doc));

            var loaded = store.Load();
            Assert.Equal(1, loaded.Windows.RemoveAll(w => w.Id == "win-a"));
            Assert.True(store.TrySave(loaded));

            var reloaded = new ScheduleStore(path).Load();
            Assert.Single(reloaded.Windows);
            Assert.Equal("win-b", reloaded.Windows[0].Id);
            Assert.Equal("Beta", reloaded.Windows[0].Name);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [SkippableFact]
    public void ScheduleUiLocalizationKeys_ExistInAllFiveLocales()
    {
        var editorXaml = ReadRepoFile("src", "Gannet.Shell", "Views", "ScheduleWindowEditor.xaml");
        var panelXaml = ReadRepoFile("src", "Gannet.Shell", "Views", "SchedulePanel.xaml");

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
