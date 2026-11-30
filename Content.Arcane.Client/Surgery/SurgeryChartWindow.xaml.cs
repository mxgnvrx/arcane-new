using Content.Arcane.Shared.Surgery;
using Content.Client.Stylesheets;
using Content.Client.UserInterface.Controls;
using Content.Medical.Common.Body;
using Content.Medical.Common.Surgery;
using Content.Medical.Common.Surgery.Tools;
using Content.Medical.Common.Targeting;
using Content.Medical.Common.Wounds;
using Content.Medical.Shared.Body;
using Content.Medical.Shared.Surgery;
using Content.Medical.Shared.Surgery.Conditions;
using Content.Medical.Shared.Surgery.Steps;
using Content.Medical.Shared.Surgery.Steps.Parts;
using Content.Medical.Shared.Targeting;
using Content.Medical.Shared.Wounds;
using Content.Shared.ActionBlocker;
using Content.Shared.Body;
using Content.Shared.DoAfter;
using Robust.Client.Player;
using Robust.Shared.Profiling;
using Robust.Shared.Timing;

namespace Content.Arcane.Client.Surgery;

/// <summary>
/// Patient chart adapted from Arcane #483/#499/#570/#599. The window displays
/// replicated anatomy; step execution is still owned and validated by SurgerySystem.
/// </summary>
[GenerateTypedNameReferences]
public sealed partial class SurgeryChartWindow : FancyWindow
{
    // Some anatomy and tool states change without a UI message. Sample those states
    // at a stable rate instead of running all surgery conditions on every render frame.
    private const float RefreshInterval = 0.125f;
    private static readonly TimeSpan TargetSyncTimeout = TimeSpan.FromSeconds(1);

    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ProfManager _prof = default!;

    private readonly BodySystem _body;
    private readonly SurgerySystem _surgery;
    private readonly SpriteSystem _sprites;
    private readonly ActionBlockerSystem _actionBlocker;

    private EntityUid _patient;
    private ChartPart? _part;
    private EntProtoId? _expanded;
    private TargetBodyPart? _lastTarget;
    private (TargetBodyPart Target, TimeSpan Until)? _pendingTarget;
    private bool _nativeTargetUnavailable;
    private float _refreshElapsed;

    private readonly Dictionary<TargetBodyPart, ChartPart> _dollParts = new();
    private readonly List<EntityUid> _otherParts = new();
    private readonly List<EntityUid> _shownOtherParts = new();
    private readonly Dictionary<EntityUid, PartStatus> _partStatus = new();
    private readonly Dictionary<(TargetBodyPart, string), Texture> _textures = new();
    private readonly Dictionary<EntityUid, SurgeryChartStepInfo> _stepInfo = new();
    private readonly List<(EntProtoId Id, Entity<SurgeryComponent> Surgery)> _eligible = new();
    private readonly List<(EntProtoId Id, Entity<SurgeryComponent> Surgery)> _chain = new();
    private readonly HashSet<EntProtoId> _visited = new();
    private readonly HashSet<EntProtoId> _requirements = new();
    private readonly Dictionary<(EntityUid Surgery, EntProtoId Step), bool> _stepChecks = new();
    private readonly List<SurgeryChartOperation> _entries = new();
    private readonly List<SurgeryChartStep> _steps = new();
    private readonly List<SurgeryChartRow> _rows = new();
    private readonly List<(EntProtoId, SurgeryChartSection)> _layout = new();
    private (ChartPart, PartStatus)? _shownPart;

    public event Action<EntityUid?, EntProtoId?, EntProtoId?>? OnPlanChanged;

    public SurgeryChartWindow()
    {
        RobustXamlLoader.Load(this);
        IoCManager.InjectDependencies(this);
        _body = _entities.System<BodySystem>();
        _surgery = _entities.System<SurgerySystem>();
        _sprites = _entities.System<SpriteSystem>();
        _actionBlocker = _entities.System<ActionBlockerSystem>();
        Doll.OnPartPressed += SelectDollPart;
    }

    public void SetPatient(EntityUid patient)
    {
        _patient = patient;
        Refresh();
    }

    public void SelectDollPart(TargetBodyPart target)
    {
        if (!_dollParts.TryGetValue(target == TargetBodyPart.Groin ? TargetBodyPart.Chest : target, out var part))
            return;

        _pendingTarget = (target, _timing.RealTime + TargetSyncTimeout);
        if (part.MissingSlot != null && _player.LocalEntity is { } surgeon &&
            _entities.TryGetComponent<TargetingComponent>(surgeon, out var targeting) && targeting.Target != target)
        {
            // No part entity can be put in the plan yet, but the display target is still a native HUD selection.
            _entities.EntityNetManager.SendSystemNetworkMessage(new ChangeTargetMessage(target));
        }

        SelectPart(part);
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        _refreshElapsed += args.DeltaSeconds;
        if (_refreshElapsed >= RefreshInterval)
            Refresh();
    }

    private void Refresh()
    {
        _refreshElapsed = 0;
        if (_entities.Deleted(_patient) ||
            _player.LocalEntity is not { } user || _entities.Deleted(user))
            return;

        using var sample = _prof.Group("Surgery chart refresh");
        var name = Name(_patient);
        if (PatientName.Text != name)
        {
            PatientName.Text = name;
            PatientName.ToolTip = name;
        }

        CollectParts();
        FollowTarget(user);
        if (!_nativeTargetUnavailable && !IsPresent(_part))
        {
            _expanded = null;
            _part = _dollParts.TryGetValue(TargetBodyPart.Chest, out var torso)
                ? torso
                : _otherParts.Count > 0 ? new ChartPart(_otherParts[0], null, null) : null;
        }

        Doll.Selected = _part?.Target;
        UpdateOtherParts();
        UpdatePartStatus();

        var warning = GetInteractionWarning(user);
        Warning.Visible = warning != null && _part != null;
        Warning.Text = warning ?? string.Empty;
        UpdateOperations(user, warning);
    }

    private void FollowTarget(EntityUid user)
    {
        if (!_entities.TryGetComponent<TargetingComponent>(user, out var targeting))
            return;

        var target = targeting.Target;
        if (_pendingTarget is { } pending)
        {
            if (target != pending.Target && _timing.RealTime < pending.Until)
                return;

            _pendingTarget = null;
            if (target == pending.Target)
            {
                _lastTarget = target;
                return; // Acknowledge our own selection without sending it back.
            }
        }

        if (target == _lastTarget && IsPresent(_part))
            return;

        var hadTarget = _lastTarget != null;
        _lastTarget = target;
        if (target == TargetBodyPart.Groin)
            target = TargetBodyPart.Chest; // New has one actual torso entity.
        if (!_dollParts.TryGetValue(target, out var part))
        {
            // A chart may suggest a fallback on first open, but never replace a later HUD
            // choice with a different anatomical target. Vacant real slots are in _dollParts.
            if (!hadTarget || _nativeTargetUnavailable)
                return;

            _nativeTargetUnavailable = true;
            _part = null;
            _expanded = null;
            // The BUI only clears the requesting surgeon's plan for this chart's patient.
            OnPlanChanged?.Invoke(null, null, null);
            return;
        }

        _nativeTargetUnavailable = false;
        // Any new server-replicated target from the HUD or hotkeys replaces the chart selection.
        if (_part != part)
        {
            _part = part;
            if (TryGetConfirmedPlan(user, part, out var operation))
                _expanded = operation;
            else
            {
                _expanded = null;
                // Another open chart should not steal the surgeon's active plan when
                // its passive display follows changes from the common HUD.
                if (_entities.TryGetComponent<ArcaneSurgeryPlanComponent>(user, out var current) &&
                    current.Patient == _patient)
                    SendPlan(part, null);
            }
        }
    }

    private bool TryGetConfirmedPlan(EntityUid surgeon, ChartPart part, out EntProtoId? operation)
    {
        operation = null;
        if (!_entities.TryGetComponent<ArcaneSurgeryPlanComponent>(surgeon, out var plan) ||
            plan.Patient != _patient || plan.Part != part.Entity)
            return false;

        ProtoId<OrganCategoryPrototype>? slot = null;
        if (plan.Surgery is { } surgery && _surgery.GetSingleton(surgery) is { } singleton &&
            _entities.TryGetComponent<SurgeryPartRemovedConditionComponent>(singleton, out var removal))
            slot = removal.Category;

        if (slot != part.MissingSlot)
            return false;

        operation = plan.Surgery;
        return true;
    }

    private bool IsPresent(ChartPart? part)
    {
        if (part is not { } selected)
            return false;

        return selected.Target is { } target
            ? _dollParts.TryGetValue(target, out var found) && found == selected
            : _otherParts.Contains(selected.Entity);
    }

    private void SelectPart(ChartPart part)
    {
        _nativeTargetUnavailable = false;
        if (_part == part)
        {
            // A visual fallback does not silently claim a plan. Clicking it explicitly does.
            SendPlan(part, _expanded);
            Refresh();
            return;
        }

        _expanded = null;
        _part = part;
        SendPlan(part, null);
        Refresh();
    }

    private void SendPlan(ChartPart part, EntProtoId? surgery, EntProtoId? step = null)
    {
        // A vacant slot uses its parent only for a specifically chosen reattachment.
        OnPlanChanged?.Invoke(part.MissingSlot == null || surgery != null ? part.Entity : null, surgery, step);
    }

    private void CollectParts()
    {
        _dollParts.Clear();
        _otherParts.Clear();
        _partStatus.Clear();

        foreach (var organ in _body.GetExternalOrgans(_patient))
        {
            if (!_entities.TryGetComponent<BodyPartComponent>(organ, out var bodyPart) ||
                _body.GetBody(organ) != _patient)
                continue;

            var target = _body.GetTargetBodyPart(bodyPart.PartType, bodyPart.Symmetry);
            var status = GetPartStatus(organ);
            _partStatus[organ] = status;
            if ((target == TargetBodyPart.Chest && bodyPart.PartType != BodyPartType.Torso) ||
                !_dollParts.TryAdd(target, new ChartPart(organ, target, null)))
                _otherParts.Add(organ);
        }

        // List only missing external slots that actually exist on this patient's body.
        foreach (var organ in _partStatus.Keys)
        {
            var bodyPart = _entities.GetComponent<BodyPartComponent>(organ);
            foreach (var (target, category, _) in SurgeryChartDoll.Slots)
            {
                var slot = new ProtoId<OrganCategoryPrototype>(category);
                if (_dollParts.ContainsKey(target) || !bodyPart.Slots.Contains(slot) ||
                    _body.GetOrgan(_patient, slot) != null)
                    continue;

                _dollParts.Add(target, new ChartPart(organ, target, slot));
            }
        }

        foreach (var (target, category, _) in SurgeryChartDoll.Slots)
        {
            if (!_dollParts.TryGetValue(target, out var part))
            {
                Doll.SetCell(target, null);
                continue;
            }

            var status = GetPartStatus(part);
            var severity = ((int) status.Severity).ToString();
            Doll.SetCell(target, new SurgeryChartDoll.Cell(
                GetTexture(target, category, severity),
                status.Bleeding ? GetTexture(target, category, "bleed") : null,
                status.Opened != OpenFlags.None,
                part.MissingSlot != null,
                status.Name));
        }
    }

    private void UpdateOtherParts()
    {
        var changed = _shownOtherParts.Count != _otherParts.Count;
        for (var i = 0; i < _otherParts.Count && !changed; i++)
            changed = _shownOtherParts[i] != _otherParts[i];

        if (changed)
        {
            OtherParts.DisposeAllChildren();
            _shownOtherParts.Clear();
            foreach (var part in _otherParts)
            {
                _shownOtherParts.Add(part);
                var button = new Button { Text = Name(part), ToggleMode = true };
                button.OnPressed += _ => SelectPart(new ChartPart(part, null, null));
                OtherParts.AddChild(button);
            }
        }

        for (var i = 0; i < _shownOtherParts.Count; i++)
        {
            if (OtherParts.GetChild(i) is Button button)
                button.Pressed = _part?.Entity == _shownOtherParts[i] && _part.Value.MissingSlot == null;
        }
    }

    private void UpdatePartStatus()
    {
        var next = _part is { } selection ? (selection, GetPartStatus(selection)) : ((ChartPart, PartStatus)?) null;
        if (_shownPart == next)
            return;

        _shownPart = next;
        PartStates.DisposeAllChildren();
        if (next is not { } data)
        {
            PartName.Text = Loc.GetString("arcane-surgery-chart-no-part");
            PartName.ToolTip = null;
            PartSeverity.Text = string.Empty;
            PartBleeding.Text = string.Empty;
            return;
        }

        var status = data.Item2;
        PartName.Text = status.Name;
        PartName.ToolTip = status.Name;
        PartSeverity.Text = Loc.GetString("arcane-surgery-chart-integrity",
            ("severity", Loc.GetString($"arcane-surgery-chart-severity-{status.Severity.ToString().ToLowerInvariant()}")));
        PartBleeding.Text = Loc.GetString(status.Bleeding ? "arcane-surgery-chart-bleeding" : "arcane-surgery-chart-not-bleeding");
        PartBleeding.SetOnlyStyleClass(status.Bleeding ? StyleClass.StatusBad : StyleClass.LabelWeak);

        if (status.Opened.HasFlag(OpenFlags.Incision))
            AddState("arcane-surgery-chart-incision-open");
        if (status.Opened.HasFlag(OpenFlags.Retracted))
            AddState("arcane-surgery-chart-retracted");
        if (status.Opened.HasFlag(OpenFlags.Clamped))
            AddState("arcane-surgery-chart-clamped");
        if (status.Opened.HasFlag(OpenFlags.Sawed))
            AddState("arcane-surgery-chart-bones-sawed");
        if (status.Opened.HasFlag(OpenFlags.Cavity))
            AddState("arcane-surgery-chart-cavity-open");
    }

    private void AddState(LocId key)
    {
        PartStates.AddChild(new Label { Text = Loc.GetString(key), StyleClasses = { StyleClass.LabelWeak } });
    }

    private PartStatus GetPartStatus(ChartPart part)
    {
        if (part.MissingSlot != null)
        {
            var missingName = Loc.GetString($"arcane-surgery-chart-part-{part.Target!.Value.ToString().ToLowerInvariant()}");
            return new PartStatus(missingName, WoundableSeverity.Severed, false, OpenFlags.None);
        }

        return _partStatus[part.Entity];
    }

    private PartStatus GetPartStatus(EntityUid part)
    {
        var flags = OpenFlags.None;
        if (_entities.HasComponent<IncisionOpenComponent>(part))
            flags |= OpenFlags.Incision;
        if (_entities.HasComponent<SkinRetractedComponent>(part))
            flags |= OpenFlags.Retracted;
        if (_entities.HasComponent<BleedersClampedComponent>(part))
            flags |= OpenFlags.Clamped;
        if (_entities.HasComponent<BonesSawedComponent>(part))
            flags |= OpenFlags.Sawed;
        if (_entities.HasComponent<BonesOpenComponent>(part))
            flags |= OpenFlags.Cavity;

        _entities.TryGetComponent<WoundableComponent>(part, out var wounds);
        return new PartStatus(Name(part), wounds?.WoundableSeverity ?? WoundableSeverity.Healthy,
            wounds != null && wounds.Bleeds > 0, flags);
    }

    private string? GetInteractionWarning(EntityUid user)
    {
        if (!_actionBlocker.CanInteract(user, _patient) ||
            (_part is { } selected && !_actionBlocker.CanInteract(user, selected.Entity)))
            return Loc.GetString("arcane-surgery-chart-cannot-operate");
        if (!_surgery.IsLyingDown(_patient, user, showPopup: false))
            return Loc.GetString("surgery-error-laying");

        return null;
    }

    private void UpdateOperations(EntityUid user, string? warning)
    {
        _eligible.Clear();
        _requirements.Clear();
        _stepChecks.Clear();
        _entries.Clear();
        _steps.Clear();

        if (_part is not { } selection)
        {
            Empty.Text = Loc.GetString(_nativeTargetUnavailable
                ? "arcane-surgery-chart-target-unavailable"
                : "arcane-surgery-chart-select-part");
            Empty.Visible = true;
            Operations.Visible = false;
            return;
        }

        var part = selection.Entity;
        var predicates = 0;
        foreach (var id in _surgery.AllSurgeries)
        {
            if (!TryGetSurgery(id, out var surgery))
                continue;

            if (selection.MissingSlot is { } slot &&
                (!_entities.TryGetComponent<SurgeryPartRemovedConditionComponent>(surgery, out var removal) ||
                 removal.Category != slot))
                continue;

            var ev = new SurgeryValidEvent(_patient, part, user);
            _entities.EventBus.RaiseLocalEvent(surgery, ref ev);
            predicates++;
            if (!ev.Cancelled)
                _eligible.Add((id, surgery));
        }

        _prof.WriteValue("Surgery chart eligibility predicates", predicates);

        var ignoreOrder = new SurgeryIgnorePreviousStepsEvent();
        _entities.EventBus.RaiseLocalEvent(user, ref ignoreOrder);
        if (!ignoreOrder.Handled)
        {
            foreach (var (_, surgery) in _eligible)
            {
                var requirement = surgery.Comp.Requirement;
                while (requirement is { } dependency && _requirements.Add(dependency) &&
                       TryGetSurgery(dependency, out var required))
                    requirement = required.Comp.Requirement;
            }
        }

        var active = GetActiveStep(user, part);
        var expandedValid = false;
        foreach (var (id, surgery) in _eligible)
        {
            if (_requirements.Contains(id) && _expanded != id)
                continue; // Requirements normally appear as steps of the legible higher-level operation.

            BuildChain(id, surgery);
            var next = _surgery.GetNextStep(_patient, part, surgery, user);
            if (surgery.Comp.Priority > 0 && next == null)
                continue; // Nothing to close.

            var anyOrder = next is { Step: < 0 };
            var (done, total, ownDone) = CountProgress(part, anyOrder);
            var section = surgery.Comp.Priority > 0 ? SurgeryChartSection.Closing :
                ownDone > 0 && next != null ? SurgeryChartSection.Started :
                _chain.Count > 2 ? SurgeryChartSection.Cavity : SurgeryChartSection.Incision;
            EntProtoId? chosenStep = null;
            if (anyOrder && _expanded == id &&
                TryGetConfirmedPlan(user, selection, out var operation) && operation == id &&
                _entities.TryGetComponent<ArcaneSurgeryPlanComponent>(user, out var plan) && plan.Step is { } selectedStep &&
                surgery.Comp.Steps.Contains(selectedStep) && !StepComplete(part, surgery, selectedStep))
                chosenStep = selectedStep;

            var step = chosenStep is { } chosen ? GetStepInfo(chosen) :
                next is { Step: >= 0 } found ? GetStepInfo(found.Surgery.Comp.Steps[found.Step]) : null;
            _entries.Add(new SurgeryChartOperation(id, Name(surgery), surgery.Comp.Priority, section,
                done, total, step, anyOrder && step == null));

            if (_expanded != id)
                continue;

            expandedValid = true;
            CollectSteps(user, part, next, warning, active, chosenStep);
        }

        if (!expandedValid && _expanded != null)
        {
            _expanded = null;
            SendPlan(selection, null);
        }

        Operations.Visible = _entries.Count > 0;
        Empty.Visible = _entries.Count == 0;
        Empty.Text = Loc.GetString("arcane-surgery-chart-no-operations");
        _entries.Sort(static (first, second) =>
        {
            var section = first.Section.CompareTo(second.Section);
            if (section != 0)
                return section;
            var priority = first.Priority.CompareTo(second.Priority);
            return priority == 0 ? string.Compare(first.Name, second.Name, StringComparison.CurrentCulture) : priority;
        });

        var layoutChanged = _layout.Count != _entries.Count;
        for (var i = 0; i < _entries.Count && !layoutChanged; i++)
            layoutChanged = _layout[i] != (_entries[i].Id, _entries[i].Section);
        if (layoutChanged)
            RebuildOperationControls();

        for (var i = 0; i < _entries.Count; i++)
        {
            var entry = _entries[i];
            var row = _rows[i];
            var expanded = _expanded == entry.Id;
            row.SetOperation(entry, expanded);
            if (expanded)
                row.SetSteps(_steps);
        }
    }

    private void RebuildOperationControls()
    {
        // Do not reset hover and scroll on routine anatomy or hand updates. Only
        // rebuild controls when the chart's section or operation order changes.
        Operations.DisposeAllChildren();
        _layout.Clear();
        _rows.Clear();
        SurgeryChartSection? current = null;
        foreach (var entry in _entries)
        {
            if (current != entry.Section)
            {
                current = entry.Section;
                Operations.AddChild(new Label
                {
                    Text = Loc.GetString($"arcane-surgery-chart-section-{entry.Section.ToString().ToLowerInvariant()}"),
                    StyleClasses = { StyleClass.LabelSubText },
                });
            }

            var row = new SurgeryChartRow();
            var id = entry.Id;
            row.Header.OnPressed += _ => SelectOperation(id);
            row.OnStepSelected += SelectStep;
            _rows.Add(row);
            _layout.Add((entry.Id, entry.Section));
            Operations.AddChild(row);
        }
    }

    public void SelectOperation(EntProtoId id)
    {
        if (_part is not { } part || !_entries.Exists(entry => entry.Id == id))
            return;

        _expanded = _expanded == id ? (EntProtoId?) null : id;
        SendPlan(part, _expanded);
        Refresh();
    }

    private void SelectStep(SurgeryChartStep step)
    {
        if (_part is not { } part || _expanded != step.Surgery || !step.Selectable || !_steps.Contains(step))
            return;

        SendPlan(part, step.Surgery, step.Info.Id);
    }

    private (int Done, int Total, int OwnDone) CountProgress(EntityUid part, bool anyOrder)
    {
        var done = 0;
        var total = 0;
        var own = 0;
        var inOrder = true;
        foreach (var (_, surgery) in _chain)
        {
            own = 0;
            foreach (var step in surgery.Comp.Steps)
            {
                // A later check can already pass; do not count it as completed while
                // earlier requirements still need doing (e.g. an empty implant cavity).
                if (inOrder || anyOrder)
                {
                    if (StepComplete(part, surgery, step))
                        own++;
                    else
                        inOrder = false;
                }
                total++;
            }
            done += own;
        }

        return (done, total, own);
    }

    private void CollectSteps(EntityUid user, EntityUid part, (Entity<SurgeryComponent> Surgery, int Step)? next,
        string? warning, SurgeryDoAfterEvent? active, EntProtoId? chosenStep)
    {
        var waiting = false;
        foreach (var (id, surgery) in _chain)
        {
            for (var i = 0; i < surgery.Comp.Steps.Count; i++)
            {
                var step = surgery.Comp.Steps[i];
                if (GetStepInfo(step) is not { } info || _surgery.GetSingleton(step) is not { } stepEntity)
                    continue;

                var status = SurgeryChartStepStatus.Locked;
                if (active?.Surgery == id && active.Step == step)
                    status = SurgeryChartStepStatus.Active;
                else if (StepComplete(part, surgery, step))
                    status = waiting ? SurgeryChartStepStatus.Satisfied : SurgeryChartStepStatus.Complete;
                else if (next is { } found && found.Surgery.Owner == surgery.Owner &&
                         (found.Step < 0 || found.Step == i))
                    status = SurgeryChartStepStatus.Next;

                waiting |= status is SurgeryChartStepStatus.Active or SurgeryChartStepStatus.Next;
                string? reason = null;
                if (status == SurgeryChartStepStatus.Next)
                {
                    reason = warning ??
                        (active == null ? null : Loc.GetString("arcane-surgery-chart-step-active"));
                    if (reason == null &&
                        !_surgery.CanPerformStepWithHeld(user, _patient, part, stepEntity, false, out reason))
                        reason ??= Loc.GetString("surgery-ui-window-steps-error-tools");
                }

                var anyOrder = next is { Step: < 0 } unordered && unordered.Surgery.Owner == surgery.Owner;
                _steps.Add(new SurgeryChartStep(id, info, Name(surgery), status, reason,
                    anyOrder && status == SurgeryChartStepStatus.Next && reason == null, anyOrder && chosenStep == step));
            }
        }
    }

    private bool StepComplete(EntityUid part, EntityUid surgery, EntProtoId step)
    {
        if (_stepChecks.TryGetValue((surgery, step), out var complete))
            return complete;
        complete = _surgery.IsStepComplete(_patient, part, step, surgery);
        _stepChecks.Add((surgery, step), complete);
        return complete;
    }

    private SurgeryDoAfterEvent? GetActiveStep(EntityUid user, EntityUid part)
    {
        if (!_entities.TryGetComponent<DoAfterComponent>(user, out var doAfter))
            return null;

        foreach (var attempt in doAfter.DoAfters.Values)
        {
            if (!attempt.Completed && !attempt.Cancelled &&
                attempt.Args.EventTarget == _patient && attempt.Args.Target == part &&
                attempt.Args.Event is SurgeryDoAfterEvent surgery)
                return surgery;
        }

        return null;
    }

    private void BuildChain(EntProtoId id, Entity<SurgeryComponent> surgery)
    {
        _visited.Clear();
        _chain.Clear();
        while (_visited.Add(id))
        {
            _chain.Add((id, surgery));
            if (surgery.Comp.Requirement is not { } required || !TryGetSurgery(required, out surgery))
                break;
            id = required;
        }

        _chain.Reverse();
    }

    private bool TryGetSurgery(EntProtoId id, out Entity<SurgeryComponent> surgery)
    {
        if (_surgery.GetSingleton(id) is { } singleton &&
            _entities.TryGetComponent<SurgeryComponent>(singleton, out var component))
        {
            surgery = (singleton, component);
            return true;
        }

        surgery = default;
        return false;
    }

    private SurgeryChartStepInfo? GetStepInfo(EntProtoId id)
    {
        if (_surgery.GetSingleton(id) is not { } step)
            return null;

        if (_stepInfo.TryGetValue(step, out var info))
            return info;

        string? toolName = null;
        if (_entities.TryGetComponent<SurgeryStepComponent>(step, out var spec) && spec.Tool != null)
        {
            foreach (var (key, tool) in spec.Tool)
            {
                if (tool.Component is not BaseSurgeryToolComponent required)
                    continue;
                var name = Loc.TryGetString($"arcane-surgery-chart-tool-{key.ToLowerInvariant()}", out var localized)
                    ? localized
                    : required.ToolName;
                toolName = toolName == null
                    ? name
                    : Loc.GetString("arcane-surgery-chart-tool-list", ("first", toolName), ("second", name));
            }
        }

        if (toolName == null &&
            _entities.TryGetComponent<ArcaneEngineeringSurgeryStepComponent>(step, out var engineering) &&
            _prototypes.TryIndex(engineering.Quality, out var quality))
        {
            toolName = Loc.GetString(quality.ToolName);
        }

        _entities.TryGetComponent<SpriteComponent>(step, out var sprite);
        info = new SurgeryChartStepInfo(id, Name(step),
            toolName ?? Loc.GetString("arcane-surgery-chart-no-tool"), sprite?.Icon?.Default);
        _stepInfo.Add(step, info);
        return info;
    }

    private Texture GetTexture(TargetBodyPart target, string category, string state)
    {
        if (_textures.TryGetValue((target, state), out var texture))
            return texture;

        var path = new ResPath($"/Textures/_Shitmed/Interface/Targeting/Status/{category.ToLowerInvariant()}.rsi");
        texture = _sprites.Frame0(new SpriteSpecifier.Rsi(path, state));
        _textures.Add((target, state), texture);
        return texture;
    }

    private new string Name(EntityUid uid)
        => _entities.TryGetComponent<MetaDataComponent>(uid, out var meta) ? meta.EntityName : string.Empty;

    private readonly record struct ChartPart(EntityUid Entity, TargetBodyPart? Target,
        ProtoId<OrganCategoryPrototype>? MissingSlot);
    private readonly record struct PartStatus(string Name, WoundableSeverity Severity, bool Bleeding, OpenFlags Opened);

    [Flags]
    private enum OpenFlags : byte { None = 0, Incision = 1, Retracted = 2, Clamped = 4, Sawed = 8, Cavity = 16 }
}
