using Content.Arcane.Shared.Surgery;

namespace Content.Arcane.Client.Surgery;

/// <summary>
/// Display the Arcane chart on the existing surgery UI and use its server-owned operation plan.
/// </summary>
public sealed class ArcaneSurgeryBui(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    protected override void Open()
    {
        base.Open();

        var window = this.CreateWindow<SurgeryChartWindow>();
        window.OnPlanChanged += (part, surgery, step) =>
            SendMessage(new ArcaneSurgeryPlanBuiMsg(part is { } selected ? EntMan.GetNetEntity(selected) : NetEntity.Invalid, surgery, step));
        window.SetPatient(Owner);
    }
}
