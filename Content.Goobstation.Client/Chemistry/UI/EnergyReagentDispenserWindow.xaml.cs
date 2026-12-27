// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Client.Stylesheets;
using Content.Client.UserInterface.Controls;
using Content.Goobstation.Shared.Chemistry;
using Content.Shared.Chemistry;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.FixedPoint;
using Content.Shared.Power.Components;
using Content.Shared.Power.EntitySystems;
using Robust.Shared.Collections;
using Robust.Shared.Timing;
using static Robust.Client.UserInterface.Controls.BoxContainer;
using Content.Client.UserInterface.Motion; // Arcane

namespace Content.Goobstation.Client.Chemistry.UI;

[GenerateTypedNameReferences]
public sealed partial class EnergyReagentDispenserWindow : FancyWindow
{
    [Dependency] private IEntityManager _ent = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    private SharedBatterySystem _battery = default!;
    private SharedSolutionContainerSystem _solution = default!;

    public event Action? OnEjectBeaker;
    public event Action? OnClearBeaker;
    public event Action<int>? OnSetAmount;
    public event Action<ProtoId<ReagentPrototype>>? OnDispenseReagent;

    private EnergyReagentDispenserComponent _comp = default!;
    private BatteryComponent _batteryComp = default!;
    private Entity<BatteryComponent?> _batteryEnt = default!;
    private EntityUid? _beaker;
    private FixedPoint2 _lastVolume = -1;
    private int _lastContentsHash;
    private float _batteryCharge = -1;
    private int _selectedAmount = -1;
    // Arcane-Start
    private HashSet<ProtoId<ReagentPrototype>> _displayedReagents = [];
    private FixedPoint2 _cardAmount = -1;
    private float _cardEnergyMultiplier;
    private float _highestAffordableCost = float.NegativeInfinity;
    private float _lowestUnaffordableCost = float.PositiveInfinity;
    // Arcane-End

    public EnergyReagentDispenserWindow()
    {
        RobustXamlLoader.Load(this);
        IoCManager.InjectDependencies(this);

        _battery = _ent.System<SharedBatterySystem>();
        _solution = _ent.System<SharedSolutionContainerSystem>();

        EjectButton.OnPressed += _ => OnEjectBeaker?.Invoke();
        ClearButton.OnPressed += _ => OnClearBeaker?.Invoke();
        AmountGrid.OnButtonPressed += s => OnSetAmount?.Invoke(int.Parse(s));
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        Update();
    }

    public void SetOwner(EntityUid uid, EnergyReagentDispenserComponent comp)
    {
        _comp = comp;
        _batteryComp = _ent.GetComponent<BatteryComponent>(uid);
        _batteryEnt = (uid, _batteryComp);

        SetupReagentsList();
        Update();
    }

    private void SetupReagentsList()
    {
        ReagentList.Children.Clear();

        foreach (var (id, cost) in _comp.Reagents.OrderBy(pair => _proto.Index(pair.Key).LocalizedName, StringComparer.Ordinal)) // Arcane-Edit: Prototype order > localized name order
        {
            var card = new EnergyReagentCardControl(_proto.Index(id), cost);
            card.OnPressed += id => OnDispenseReagent?.Invoke(id);
            ReagentList.Children.Add(card);
        }

        _cardAmount = -1; // Arcane-Edit: UpdateCardStates() > invalidate _cardAmount
    }

    private void UpdateBatteryPercent()
    {
        var max = _batteryComp.MaxCharge;
        var batteryPercent = max > 0
            ? _batteryCharge * 100 / max
            : 0;

        BatteryStatusLabel.Text = $"{_batteryCharge,3:F0}/{max,3:F0} ({batteryPercent,3:F0}%)";
        BatteryStatusLabel.StyleClasses.Clear();
        BatteryStatusLabel.StyleClasses.Add(batteryPercent switch
        {
            > 60 => "Good",
            > 30 => "Caution",
            _ => "Danger",
        });
    }

    private void BeakerChanged()
    {
        _displayedReagents.Clear(); // Arcane
        View.SetEntity(_beaker);

        var empty = _beaker == null;
        NoContainer.Visible = empty;
        ClearButton.Disabled = empty;
        EjectButton.Disabled = empty;
        ContainerReagents.Visible = !empty;
        if (_beaker is not { } beaker)
        {
            ContainerInfoName.Text = string.Empty;
            ContainerInfoFill.Text = string.Empty;
            ContainerReagents.RemoveAllChildren();
            return;
        }

        if (_ent.TryGetComponent<MetaDataComponent>(beaker, out var meta))
            ContainerInfoName.Text = meta.EntityName;
    }

    private FixedPoint2? UpdateContents(EntityUid beaker) // Arcane-Edit: void > FixedPoint2?
    {
        if (!_solution.TryGetFitsInDispenser(beaker, out _, out var sol))
            return null; // Arcane-Edit: return > return null

        OnChanged(ref _lastVolume, sol.Volume, () => VolumeChanged(sol));

        var contents = new ValueList<(string, FixedPoint2)>();
        foreach (var quantity in sol.Contents)
        {
            contents.Add((quantity.Reagent.Prototype, quantity.Quantity));
        }
        var contentsHash = contents.GetHashCode();
        OnChanged(ref _lastContentsHash, contentsHash, () => SolutionChanged(sol));
        return sol.AvailableVolume; // Arcane
    }

    private void VolumeChanged(Solution sol)
    {
        ContainerInfoFill.Text = $"{sol.Volume} / {sol.MaxVolume}";
    }

    private void SolutionChanged(Solution sol)
    {
        ContainerReagents.RemoveAllChildren();
        // Arcane-Start
        var currentReagents = new HashSet<ProtoId<ReagentPrototype>>();
        var rowIndex = 0;
        // Arcane-End
        foreach (var pair in sol.Contents)
        {
            var id = pair.Reagent.Prototype;
            currentReagents.Add(id); // Arcane
            var localizedName = _proto.Resolve(id, out var proto)
                ? proto.LocalizedName
                : $"??? {id} ???";

            var nameLabel = new Label { Text = $"{localizedName}: " };
            var quantityLabel = new Label
            {
                Text = Loc.GetString("reagent-dispenser-window-quantity-label-text", ("quantity", pair.Quantity)),
                StyleClasses = { StyleNano.StyleClassLabelSecondaryColor },
            };

            var row = new BoxContainer // Arcane-Edit: anonymous rebuilt row > tracked row with new-item motion
            {
                Orientation = LayoutOrientation.Horizontal,
                Children =
                {
                    nameLabel,
                    quantityLabel
                }
            };
            // Arcane-Start
            ContainerReagents.Children.Add(row);
            if (!_displayedReagents.Contains(id))
                UserInterfaceManager.GetUIController<UiMotionUIController>().AnimateListItemDeferred(row, rowIndex);
            rowIndex++;
            // Arcane-End
        }
        _displayedReagents = currentReagents; // Arcane
    }

    delegate void Changed();

    private void OnChanged<T>(ref T cached, T value, Changed changed)
    where
        T: notnull, IEquatable<T>
    {
        if (cached.Equals(value))
            return;

        cached = value;
        changed();
    }

    private void OnChanged<T>(ref T? cached, T? value, Changed changed)
    where
        T: struct, IEquatable<T>
    {
        if (EqualityComparer<T?>.Default.Equals(cached, value))
            return;

        cached = value;
        changed();
    }

    private void Update()
    {
        // Arcane-Edit-Start: Refresh cards once after calculating the current state
        OnChanged(ref _selectedAmount, _comp.DispenseAmount, () =>
            AmountGrid.Selected = _selectedAmount.ToString());
        // Arcane-Edit-End

        OnChanged(ref _beaker, _comp.Beaker, BeakerChanged);
        // Arcane-Edit-Start: Match the amount that actually fits in the beaker
        var requested = FixedPoint2.New(_selectedAmount);
        var available = _beaker is { } beaker ? UpdateContents(beaker) : null;
        var amount = FixedPoint2.Min(requested, available ?? requested);
        // Arcane-Edit-End

        var oldCharge = _batteryCharge;
        _batteryCharge = _battery.GetCharge(_batteryEnt);

        // dont care if 1000J becomes 1000.1
        // Arcane-Edit-Start: Refresh labels separately from affordability
        if ((int) oldCharge != (int) _batteryCharge)
            UpdateBatteryPercent();
        // Arcane-Edit-End

        // Arcane-Start
        // Fractional energy costs can cross an affordability threshold within one joule.
        if (_cardAmount != amount || _cardEnergyMultiplier != _comp.EnergyCostMultiplier ||
            _batteryCharge < _highestAffordableCost || _batteryCharge >= _lowestUnaffordableCost)
            UpdateCardStates(amount);
        // Arcane-End
    }

    private void UpdateCardStates(FixedPoint2 amount) // Arcane-Edit: UpdateCardStates() > UpdateCardStates(FixedPoint2 amount)
    {
        // Arcane-Start
        var costChanged = _cardAmount != amount || _cardEnergyMultiplier != _comp.EnergyCostMultiplier;
        _cardAmount = amount;
        _cardEnergyMultiplier = _comp.EnergyCostMultiplier;
        _highestAffordableCost = float.NegativeInfinity;
        _lowestUnaffordableCost = float.PositiveInfinity;
        // Arcane-End

        foreach (var child in ReagentList.Children)
        {
            if (child is not EnergyReagentCardControl card)
                continue;

            // Arcane-Edit-Start: Use the authoritative cost formula for the preview
            var totalCost = EnergyReagentDispenserSystem.GetEnergyCost(card.EnergyCost, amount, _cardEnergyMultiplier);
            var disabled = totalCost > _batteryCharge;
            if (costChanged)
            {
                var costPerUnit = EnergyReagentDispenserSystem.GetEnergyCost(card.EnergyCost, FixedPoint2.New(1), _cardEnergyMultiplier);
                card.SetCost(totalCost, costPerUnit);
            }
            card.SetDisabled(disabled, "Insufficient energy");
            // Arcane-Edit-End

            // Arcane-Start
            if (disabled)
                _lowestUnaffordableCost = Math.Min(_lowestUnaffordableCost, totalCost);
            else
                _highestAffordableCost = Math.Max(_highestAffordableCost, totalCost);
            // Arcane-End
        }
    }
}
