using System;
using System.Collections.ObjectModel;
using System.Linq;
using Gannet.Core.Settings;

namespace Gannet.Shell.ViewModels;

public sealed class ProfileRow
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Source { get; set; } = "";
    public bool IsActive { get; set; }
    public bool ReadOnly { get; set; }
    public string OptionsCount { get; set; } = "0";
}

// TASK 0.79 (F9): view model for the Profiles panel. Lists profiles with active
// indicator; switch produces a preview (counts) before applying.
public sealed class ProfilesViewModel
{
    private readonly ProfileStore _store;
    public ProfilesViewModel(ProfileStore store)
    {
        _store = store;
        Profiles = new ObservableCollection<ProfileRow>();
    }

    public ObservableCollection<ProfileRow> Profiles { get; }
    public string Status { get; set; } = "Ready.";
    public string Preview { get; set; } = "";

    public void Load()
    {
        Profiles.Clear();
        var active = _store.ActiveId();
        foreach (var p in _store.All())
            Profiles.Add(new ProfileRow
            {
                Id = p.Id, Name = p.Name, Description = p.Description, Source = p.Source,
                IsActive = p.Id == active, ReadOnly = p.ReadOnly,
                OptionsCount = p.Values.Count.ToString()
            });
        Status = $"{Profiles.Count} profiles; active: {active}";
    }

    public string PreviewSwitch(string toId)
    {
        var to = _store.Get(toId);
        if (to is null) return "Profile not found.";
        var from = _store.Get(_store.ActiveId());
        var activeName = from?.Name ?? "none";
        Preview = $"Switch {activeName} → {to.Name}: {to.Values.Count} options " +
                  "(LIVE/RESUME/FRESH/ADD-ONLY classified at switch).";
        Status = Preview;
        return Preview;
    }
}
