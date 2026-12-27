using Content.Shared.Materials;
using Robust.Client.UserInterface.Controllers;

namespace Content.Client.Materials.UI;

public sealed class MaterialStorageUIController : UIController
{
    public void SendLatheEjectMessage(EntityUid uid, Enum key, string material, int sheetsToEject) // Arcane-Edit: No interface key > Enum key
    {
        EntityManager.System<SharedUserInterfaceSystem>().ClientSendUiMessage(uid, key, new EjectMaterialMessage(material, sheetsToEject)); // Arcane-Edit: Unbound event > Validated BUI message
    }
}
