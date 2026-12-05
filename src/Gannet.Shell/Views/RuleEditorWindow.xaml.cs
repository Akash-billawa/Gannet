using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Gannet.Core.Engine;
using Gannet.Core.Rules;

namespace Gannet.Shell.Views;

// TASK 0.83 (F18 / SLICE 5): modal editor for a single declarative Rule.
public partial class RuleEditorWindow : Window
{
    public static IReadOnlyList<RuleFact> AllFacts { get; } = Enum.GetValues<RuleFact>();
    public static IReadOnlyList<RuleOp> AllOps { get; } = Enum.GetValues<RuleOp>();
    public static IReadOnlyList<RuleAction> AllActions { get; } = Enum.GetValues<RuleAction>();
    public static IReadOnlyList<RuleScopeMode> AllWhenModes { get; } = Enum.GetValues<RuleScopeMode>();
    public static IReadOnlyList<TorrentAutonomyLevel> AllAutonomyLevels { get; } = Enum.GetValues<TorrentAutonomyLevel>();
    public static IReadOnlyList<string> CapOptionKeys { get; } = new[]
    {
        "max-overall-download-limit",
        "max-overall-upload-limit",
        "max-concurrent-downloads"
    };

    private static readonly IReadOnlySet<RuleFact> NumericFacts = new HashSet<RuleFact>
    {
        RuleFact.DownloadSpeed, RuleFact.UploadSpeed, RuleFact.ProgressPercent, RuleFact.Ratio,
        RuleFact.NumSeeders, RuleFact.NumConnections, RuleFact.ErrorCode,
        RuleFact.ActiveCount, RuleFact.TotalDownloadSpeed, RuleFact.TotalUploadSpeed
    };

    private static readonly IReadOnlySet<RuleFact> FloatFacts = new HashSet<RuleFact>
    {
        RuleFact.ProgressPercent, RuleFact.Ratio
    };

    private static readonly IReadOnlySet<RuleFact> TriFacts = new HashSet<RuleFact>
    {
        RuleFact.IsSeeder, RuleFact.IsPrivate, RuleFact.EngineRunning,
        RuleFact.Metered, RuleFact.OnBattery
    };

    private static readonly IReadOnlySet<RuleFact> StringFacts = new HashSet<RuleFact>
    {
        RuleFact.Status, RuleFact.Lane, RuleFact.HoldReason,
        RuleFact.AdapterType, RuleFact.ForegroundApp
    };

    private readonly RulesStoreFacade? _store;
    private readonly string _ruleId;
    private readonly ObservableCollection<PredicateRow> _predicates = new();

    public Rule? Result { get; private set; }

    public RuleEditorWindow(RulesStoreFacade? store = null, Rule? initial = null)
    {
        InitializeComponent();
        _store = store;

        WhenModeCombo.ItemsSource = AllWhenModes;
        ActionCombo.ItemsSource = AllActions;
        AutonomyCombo.ItemsSource = AllAutonomyLevels;
        CapOptionCombo.ItemsSource = CapOptionKeys;
        PredicatesList.ItemsSource = _predicates;

        var src = initial ?? CreateDefaultRule();
        _ruleId = string.IsNullOrWhiteSpace(src.Id) ? Guid.NewGuid().ToString("N") : src.Id;

        NameBox.Text = src.Name ?? "";
        OrderBox.Text = src.Order.ToString(CultureInfo.InvariantCulture);
        EnabledCheck.IsChecked = src.Enabled;

        var scope = src.Scope ?? new RuleScope();
        ApplyToAllCheck.IsChecked = scope.ApplyToAll;
        ScopeLaneBox.Text = scope.LaneId ?? "";
        ScopePrivateCombo.SelectedIndex = scope.IsPrivate switch
        {
            true => 1,
            false => 2,
            _ => 0
        };
        ScopeStatusBox.Text = scope.StatusEquals ?? "";

        WhenModeCombo.SelectedItem = src.When?.Mode ?? RuleScopeMode.All;
        if (src.When?.Predicates is { Count: > 0 } preds)
        {
            foreach (var p in preds)
                _predicates.Add(new PredicateRow(p.Fact, p.Op, p.Value));
        }
        else
        {
            _predicates.Add(new PredicateRow(RuleFact.Status, RuleOp.Eq, "active"));
        }

        var action = src.Then?.Action ?? RuleAction.Pause;
        ActionCombo.SelectedItem = action;
        AutonomyCombo.SelectedItem = src.Autonomy;

        var parameters = src.Then?.Parameters ?? new Dictionary<string, string>();
        if (action == RuleAction.ContributeGlobalCap)
        {
            var matchKey = CapOptionKeys.FirstOrDefault(k => parameters.ContainsKey(k)) ?? CapOptionKeys[1];
            CapOptionCombo.SelectedItem = matchKey;
            ParamValueBox.Text = parameters.TryGetValue(matchKey, out var v) ? v : "";
        }
        else if (action is RuleAction.SetTorrentDownloadLimit or RuleAction.SetTorrentUploadLimit)
        {
            CapOptionCombo.SelectedItem = CapOptionKeys[1];
            ParamValueBox.Text = parameters.TryGetValue("value", out var v) ? v : "";
        }
        else
        {
            CapOptionCombo.SelectedItem = CapOptionKeys[1];
            ParamValueBox.Text = "";
        }

        UpdateScopeEnabled();
        UpdateActionParametersVisibility();
        UpdateAddPredicateEnabled();
    }

    private static Rule CreateDefaultRule()
        => new(
            Id: Guid.NewGuid().ToString("N"),
            Name: "New Rule",
            Enabled: true,
            Order: 0,
            Scope: new RuleScope(),
            When: RuleWhen.All(new RulePredicate(RuleFact.Status, RuleOp.Eq, "active")),
            Then: new RuleThen(RuleAction.Pause),
            Autonomy: TorrentAutonomyLevel.AskFirst);

    private void OnApplyToAllChanged(object sender, RoutedEventArgs e) => UpdateScopeEnabled();

    private void UpdateScopeEnabled()
    {
        var narrow = ApplyToAllCheck.IsChecked != true;
        ScopeLaneBox.IsEnabled = narrow;
        ScopePrivateCombo.IsEnabled = narrow;
        ScopeStatusBox.IsEnabled = narrow;
    }

    private void OnActionChanged(object sender, SelectionChangedEventArgs e) => UpdateActionParametersVisibility();

    private void UpdateActionParametersVisibility()
    {
        var action = ActionCombo.SelectedItem is RuleAction a ? a : RuleAction.Pause;
        var needsValue = action is RuleAction.SetTorrentDownloadLimit
            or RuleAction.SetTorrentUploadLimit
            or RuleAction.ContributeGlobalCap;
        var isGlobalCap = action == RuleAction.ContributeGlobalCap;

        CapOptionPanel.Visibility = isGlobalCap ? Visibility.Visible : Visibility.Collapsed;
        CapOptionCombo.IsEnabled = isGlobalCap;
        ParamValuePanel.Visibility = needsValue ? Visibility.Visible : Visibility.Collapsed;
        ParamValueBox.IsEnabled = needsValue;
    }

    private void UpdateAddPredicateEnabled()
        => AddPredicateButton.IsEnabled = _predicates.Count < RuleBounds.MaxPredicatesPerRule;

    private void OnAddPredicate(object sender, RoutedEventArgs e)
    {
        if (_predicates.Count >= RuleBounds.MaxPredicatesPerRule)
        {
            ValidationText.Text = $"At most {RuleBounds.MaxPredicatesPerRule} predicates are allowed per rule.";
            return;
        }
        _predicates.Add(new PredicateRow(RuleFact.Status, RuleOp.Eq, "active"));
        UpdateAddPredicateEnabled();
    }

    private void OnRemovePredicate(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is PredicateRow row)
        {
            _predicates.Remove(row);
            UpdateAddPredicateEnabled();
        }
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(OrderBox.Text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var order))
        {
            ValidationText.Text = "Order must be an integer.";
            return;
        }

        var applyToAll = ApplyToAllCheck.IsChecked == true;
        var lane = string.IsNullOrWhiteSpace(ScopeLaneBox.Text) ? null : ScopeLaneBox.Text.Trim();
        bool? isPrivate = ScopePrivateCombo.SelectedIndex switch
        {
            1 => true,
            2 => false,
            _ => null
        };
        var statusEquals = string.IsNullOrWhiteSpace(ScopeStatusBox.Text) ? null : ScopeStatusBox.Text.Trim();
        var scope = applyToAll
            ? new RuleScope(ApplyToAll: true)
            : new RuleScope(ApplyToAll: false, LaneId: lane, IsPrivate: isPrivate, StatusEquals: statusEquals);

        var mode = WhenModeCombo.SelectedItem is RuleScopeMode m ? m : RuleScopeMode.All;
        var predicates = _predicates
            .Select(p => new RulePredicate(p.Fact, p.Op, p.Value?.Trim() ?? ""))
            .ToList();
        var when = new RuleWhen(mode, predicates);

        var action = ActionCombo.SelectedItem is RuleAction a ? a : RuleAction.Pause;
        var parameters = new Dictionary<string, string>();
        var rawParam = ParamValueBox.Text?.Trim() ?? "";
        if (action == RuleAction.ContributeGlobalCap)
        {
            var capOption = CapOptionCombo.SelectedItem as string ?? CapOptionKeys[1];
            parameters[capOption] = rawParam;
        }
        else if (action is RuleAction.SetTorrentDownloadLimit or RuleAction.SetTorrentUploadLimit)
        {
            parameters["value"] = rawParam;
        }

        var autonomy = AutonomyCombo.SelectedItem is TorrentAutonomyLevel lvl ? lvl : TorrentAutonomyLevel.AskFirst;
        var candidate = new Rule(
            Id: _ruleId,
            Name: NameBox.Text?.Trim() ?? "",
            Enabled: EnabledCheck.IsChecked == true,
            Order: order,
            Scope: scope,
            When: when,
            Then: new RuleThen(action, parameters),
            Autonomy: autonomy);

        var baseRuleset = _store?.Load() ?? Ruleset.Empty;
        var updatedList = baseRuleset.Rules.ToList();
        var existingIndex = updatedList.FindIndex(r => string.Equals(r.Id, candidate.Id, StringComparison.Ordinal));
        if (existingIndex >= 0) updatedList[existingIndex] = candidate;
        else updatedList.Add(candidate);
        var nextRuleset = baseRuleset with { Rules = updatedList };

        var errors = ValidateCandidate(candidate, nextRuleset, _store);
        if (errors.Count > 0)
        {
            ValidationText.Text = string.Join(" | ", errors);
            return;
        }

        if (_store is not null && !_store.TrySave(nextRuleset))
        {
            ValidationText.Text = "Could not save rule to store.";
            return;
        }

        ValidationText.Text = "";
        Result = candidate;
        try
        {
            DialogResult = true;
        }
        catch (InvalidOperationException)
        {
            Close();
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        Result = null;
        if (!System.Windows.Interop.ComponentDispatcher.IsThreadModal)
            Close();
    }

    public static IReadOnlyList<string> ValidateCandidate(
        Rule candidate,
        Ruleset resultingRuleset,
        RulesStoreFacade? store = null)
    {
        var errors = new List<string>();

        if (candidate.When is null || candidate.When.Predicates.Count == 0)
        {
            errors.Add("predicates_empty:at_least_one_required");
        }
        else
        {
            foreach (var p in candidate.When.Predicates)
            {
                if (string.IsNullOrWhiteSpace(p.Value))
                {
                    errors.Add($"predicate_value_empty:{p.Fact}");
                    continue;
                }

                if (NumericFacts.Contains(p.Fact))
                {
                    if (p.Op is RuleOp.In or RuleOp.NotIn)
                        errors.Add($"invalid_op:{p.Fact}:{p.Op}");
                    else if (FloatFacts.Contains(p.Fact))
                    {
                        if (!double.TryParse(p.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                            errors.Add($"invalid_number:{p.Fact}:{p.Value}");
                    }
                    else if (!long.TryParse(p.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                    {
                        errors.Add($"invalid_integer:{p.Fact}:{p.Value}");
                    }
                }
                else if (TriFacts.Contains(p.Fact))
                {
                    if (p.Op is not (RuleOp.Eq or RuleOp.Ne))
                        errors.Add($"invalid_op:{p.Fact}:{p.Op}");
                    var lower = p.Value.Trim().ToLowerInvariant();
                    if (lower is not ("true" or "false" or "1" or "0" or "yes" or "no"))
                        errors.Add($"invalid_bool:{p.Fact}:{p.Value}");
                }
                else if (StringFacts.Contains(p.Fact))
                {
                    if (p.Op is not (RuleOp.Eq or RuleOp.Ne or RuleOp.In or RuleOp.NotIn))
                        errors.Add($"invalid_op:{p.Fact}:{p.Op}");
                }
            }
        }

        if (candidate.Then is not null)
        {
            if (candidate.Then.Action is RuleAction.SetTorrentDownloadLimit or RuleAction.SetTorrentUploadLimit)
            {
                if (!candidate.Then.Parameters.TryGetValue("value", out var rawVal)
                    || !long.TryParse(rawVal, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                    || parsed < 0)
                {
                    errors.Add("invalid_limit_value:must_be_non_negative_integer");
                }
            }
            else if (candidate.Then.Action == RuleAction.ContributeGlobalCap)
            {
                var matchedKey = CapOptionKeys.FirstOrDefault(k => candidate.Then.Parameters.ContainsKey(k));
                if (matchedKey is null)
                {
                    errors.Add("invalid_cap_option");
                }
                else if (!long.TryParse(candidate.Then.Parameters[matchedKey], NumberStyles.Integer, CultureInfo.InvariantCulture, out var capVal)
                         || capVal <= 0)
                {
                    errors.Add("invalid_cap_value:must_be_positive_integer");
                }
            }
        }

        if (store is not null)
        {
            errors.AddRange(store.Validate(resultingRuleset));
        }

        return errors;
    }

    public sealed class PredicateRow : INotifyPropertyChanged
    {
        private RuleFact _fact;
        private RuleOp _op;
        private string _value;

        public PredicateRow(RuleFact fact, RuleOp op, string value)
        {
            _fact = fact;
            _op = op;
            _value = value;
        }

        public RuleFact Fact
        {
            get => _fact;
            set { if (_fact != value) { _fact = value; OnPropertyChanged(nameof(Fact)); } }
        }

        public RuleOp Op
        {
            get => _op;
            set { if (_op != value) { _op = value; OnPropertyChanged(nameof(Op)); } }
        }

        public string Value
        {
            get => _value;
            set { if (!string.Equals(_value, value, StringComparison.Ordinal)) { _value = value; OnPropertyChanged(nameof(Value)); } }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged(string name)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
