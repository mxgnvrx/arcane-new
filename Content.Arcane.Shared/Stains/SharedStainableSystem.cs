using Content.Shared.FixedPoint;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Fluids;
using Content.Shared.Inventory;
using Content.Shared.Slippery;
using Content.Arcane.Shared.WashingMachine.Events;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;
using Content.Arcane.Shared.Stains.Components;
using Content.Shared.Verbs;
using Content.Shared.DoAfter;
using Content.Shared.Popups;
using Robust.Shared.Utility;

namespace Content.Arcane.Shared.Stains;

public abstract partial class SharedStainableSystem : EntitySystem
{
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] protected SharedSolutionContainerSystem Solution = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private SharedPuddleSystem _puddle = default!;
    [Dependency] private SharedPopupSystem _popup = default!;

    private static readonly FixedPoint2 BleachCleanCost = FixedPoint2.New(5f);
    private static readonly FixedPoint2 WaterCleanCost = FixedPoint2.New(15f);
    private static readonly FixedPoint2 DirtApplicationEfficiency = FixedPoint2.New(0.5f);

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<StainableComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<StainableComponent, SolutionChangedEvent>(OnSolutionChanged);

        SubscribeLocalEvent<StainableComponent, InventoryRelayedEvent<StainSlippedEvent>>(OnSlipped);
        SubscribeLocalEvent<StainableComponent, InventoryRelayedEvent<StainSpilledOnEvent>>(OnSpilledOn);

        SubscribeLocalEvent<StainableComponent, WashingMachineIsBeingWashed>(OnWashed);

        SubscribeLocalEvent<StainableComponent, GetVerbsEvent<Verb>>(AddWringVerb);
        SubscribeLocalEvent<StainableComponent, WringStainDoAfterEvent>(OnWringDoAfter);
    }

    private void OnMapInit(Entity<StainableComponent> ent, ref MapInitEvent args)
    {
        if (string.IsNullOrEmpty(ent.Comp.SolutionId))
            return;

        if (!Solution.TryGetSolution(ent.Owner, ent.Comp.SolutionId, out var solution))
            return;

        solution.Value.Comp.Solution.CanReact = false;
        UpdateVisuals(ent, solution.Value);
    }

    private void OnSolutionChanged(Entity<StainableComponent> ent, ref SolutionChangedEvent args)
    {
        if (args.Solution.Comp.Id == ent.Comp.SolutionId)
            UpdateVisuals(ent, args.Solution);
    }

    private void OnSlipped(Entity<StainableComponent> ent, ref InventoryRelayedEvent<StainSlippedEvent> args)
    {
        if (IsStainBlocked(ent))
            return;

        if (!Solution.TryGetSolution(ent.Owner, ent.Comp.SolutionId, out var target))
            return;

        var source = args.Args.Source.Comp.Solution;
        CleanStains(target.Value, source);
        TransferStain(target.Value, source, ent.Comp.StainVolume);
        StainForensics(ent, target.Value);
    }

    private void OnSpilledOn(Entity<StainableComponent> ent, ref InventoryRelayedEvent<StainSpilledOnEvent> args)
    {
        if (IsStainBlocked(ent))
            return;

        if (!Solution.TryGetSolution(ent.Owner, ent.Comp.SolutionId, out var target))
            return;

        CleanStains(target.Value, args.Args.Solution);
        TransferStain(target.Value, args.Args.Solution, ent.Comp.StainVolume);

        StainForensics(ent, target.Value);
    }

    private void TransferStain(Entity<SolutionComponent> target, Solution source, FixedPoint2 amount)
    {
        var transferAmount = FixedPoint2.Min(amount * DirtApplicationEfficiency, target.Comp.Solution.AvailableVolume);
        var taken = source.SplitSolution(transferAmount);

        for (var i = taken.Contents.Count - 1; i >= 0; i--)
        {
            var entry = taken.Contents[i];

            if (entry.Reagent.Prototype != "Water" && entry.Reagent.Prototype != "Bleach")
                continue;

            source.AddReagent(entry.Reagent, entry.Quantity);
            taken.RemoveReagent(entry.Reagent, entry.Quantity);
        }

        // Transfer the remaining reagents to the target
        if (taken.Volume > 0)
        {
            Solution.TryAddSolution(target, taken);
        }
    }

    private void CleanStains(Entity<SolutionComponent> target, Solution source)
    {
        CleanStainWith(target, source, "Bleach", BleachCleanCost);
        CleanStainWith(target, source, "Water", WaterCleanCost);
    }

    private void CleanStainWith(Entity<SolutionComponent> target, Solution source, ProtoId<ReagentPrototype> reagent, FixedPoint2 costPerUnit)
    {
        var stainVolume = target.Comp.Solution.Volume;
        if (stainVolume <= 0)
            return;

        var available = source.GetTotalPrototypeQuantity(reagent);
        if (available <= 0)
            return;

        var dirtRemoved = FixedPoint2.Min(stainVolume, available / costPerUnit);
        if (dirtRemoved <= 0)
            return;

        source.RemoveReagent(new ReagentId(reagent.Id, null), dirtRemoved * costPerUnit, ignoreReagentData: true);
        Solution.SplitSolution(target, dirtRemoved);
    }

    private bool IsStainBlocked(Entity<StainableComponent> item)
    {
        if (!_container.TryGetContainingContainer(item.Owner, out var container))
            return false;
        var wearer = container.Owner;

        if (!TryComp<InventoryComponent>(wearer, out var inventory))
            return false;

        // Get the flags of the slot the item is currently in
        if (!_inventory.TryGetSlot(wearer, container.ID, out var slotDef, inventory))
            return false;

        var inSlotFlag = slotDef.SlotFlags;

        foreach (var slot in inventory.Slots)
        {
            if (!_inventory.TryGetSlotEntity(wearer, slot.Name, out var slotItem, inventory))
                continue;

            if (TryComp<StainBlockerComponent>(slotItem, out var blocker))
            {
                if ((blocker.Slots & inSlotFlag) != 0)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private void OnWashed(Entity<StainableComponent> ent, ref WashingMachineIsBeingWashed args)
    {
        if (!Solution.TryGetSolution(ent.Owner, ent.Comp.SolutionId, out var solution))
            return;

        WashingForensics(ent, solution.Value, args.WashingMachine);
        Solution.RemoveAllSolution(solution.Value);
    }

    protected virtual void StainForensics(Entity<StainableComponent> ent, Entity<SolutionComponent> solution)
    {
    }

    protected virtual void WashingForensics(Entity<StainableComponent> ent, Entity<SolutionComponent> solution, EntityUid washingMachine)
    {
    }

    private void UpdateVisuals(Entity<StainableComponent> ent, Entity<SolutionComponent> solution)
    {
        if (!TerminatingOrDeleted(ent.Owner))
            _appearance.SetData(ent.Owner, StainVisuals.Color, solution.Comp.Solution.GetColor(_prototypes));
    }

    private void AddWringVerb(Entity<StainableComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        if (args.Using != ent.Owner)
            return;
        if (!args.CanAccess || !args.CanInteract)
            return;
        if (!Solution.TryGetSolution(ent.Owner, ent.Comp.SolutionId, out _, out var stainSolution) || stainSolution.Volume <= 0)
            return;

        var user = args.User;
        var verb = new Verb
        {
            Text = Loc.GetString("stain-verb-wring"),
            Icon = new SpriteSpecifier.Texture(new("/Textures/Interface/VerbIcons/bubbles.svg.192dpi.png")),
            Act = () =>
            {
                var doAfterArgs = new DoAfterArgs(EntityManager, user, ent.Comp.CleanseDelay, new WringStainDoAfterEvent(), ent.Owner, target: ent.Owner)
                {
                    BreakOnMove = true,
                    BreakOnDamage = true,
                    NeedHand = true,
                    DuplicateCondition = DuplicateConditions.SameTool | DuplicateConditions.SameTarget
                };
                _doAfter.TryStartDoAfter(doAfterArgs);
            },
        };
        args.Verbs.Add(verb);
    }

    private void OnWringDoAfter(Entity<StainableComponent> ent, ref WringStainDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled)
            return;

        args.Handled = true;

        if (!Solution.TryGetSolution(ent.Owner, ent.Comp.SolutionId, out var stainSoln, out var stainSolution))
            return;

        if (stainSolution.Volume <= 0)
            return;

        var puddleSolution = Solution.SplitSolution(stainSoln.Value, stainSolution.Volume);

        if (!_puddle.TrySpillAt(args.User, puddleSolution, out _))
        {
            Solution.AddSolution(stainSoln.Value, puddleSolution);
            return;
        }

        _popup.PopupEntity(Loc.GetString("stain-verb-wring-success", ("item", ent.Owner)), args.User, args.User);
    }
}
