using Content.Shared.NPC.Prototypes;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Arcane.Shared.Surgery;

/// <summary>
/// Marks a torso operation that requires Experimental Surgery research.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class ArcaneBiowareSurgeryComponent : Component
{
    [DataField]
    public bool IpcOnly;
}

/// <summary>
/// Last known research access for the surgeon's own client. Only the server decides whether they can operate.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(SurgeryBiowareSystem))]
public sealed partial class ArcaneBiowareAccessComponent : Component
{
    [AutoNetworkedField]
    public bool Unlocked;

    public override bool SendOnlyToOwner => true;
}

/// <summary>
/// Identifies which surgeons may use this research server to unlock bioware.
/// </summary>
[RegisterComponent]
public sealed partial class ArcaneBiowareResearchServerComponent : Component
{
    [DataField(required: true)]
    public ProtoId<NpcFactionPrototype> Faction;

    /// <summary>
    /// The surgeon must hold a job on the station owning this server.
    /// </summary>
    [DataField]
    public bool StationCrew;
}

[RegisterComponent, NetworkedComponent]
public sealed partial class ArcaneBiowareOrgansIncisedComponent : Component;

[RegisterComponent, NetworkedComponent]
public sealed partial class ArcaneReinforcedVesselsComponent : Component;

[RegisterComponent, NetworkedComponent]
public sealed partial class ArcaneSplicedNervesComponent : Component;

[RegisterComponent, NetworkedComponent]
public sealed partial class ArcaneGroundedNervesComponent : Component;
