using Content.Client.Materials.UI;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Power.Components;
using Content.Shared.Lathe;
using Content.Shared.Materials;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed class MaterialEjectionUiTest : InteractionTest
{
    private static readonly ProtoId<MaterialPrototype> SteelMaterial = "Steel";

    [Test]
    public async Task EjectionRequiresAnOpenMaterialInterface()
    {
        await SpawnTarget("Autolathe");
        var storage = Server.System<SharedMaterialStorageSystem>();
        var sheetVolume = 0;
        await Server.WaitAssertion(() =>
        {
            sheetVolume = storage.GetSheetVolume(ProtoMan.Index(SteelMaterial));
            Assert.That(sheetVolume, Is.Positive);
            Assert.That(storage.TryChangeMaterialAmount(STarget!.Value, SteelMaterial, 2 * sheetVolume), Is.True);
            SEntMan.RemoveComponent<ApcPowerReceiverComponent>(STarget.Value);
            SUiSys.OpenUi(STarget.Value, LatheUiKey.Key, SPlayer);
            Assert.That(SUiSys.IsUiOpen(STarget.Value, LatheUiKey.Key, SPlayer), Is.True);
        });

        await Pair.RunUntilSynced();
        Assert.That(TryGetBui(LatheUiKey.Key, out _), Is.True);

        await ClickEject();
        await AssertAmount(sheetVolume);

        await Server.WaitAssertion(() =>
        {
            SUiSys.CloseUi(STarget!.Value, LatheUiKey.Key, SPlayer);
            Assert.That(SUiSys.IsUiOpen(STarget.Value, LatheUiKey.Key, SPlayer), Is.False);
        });

        // The client has not received the server's closure yet; the stale click reaches server validation.
        await ClickEject();
        await AssertAmount(sheetVolume);

        async Task ClickEject()
        {
            await Client.WaitAssertion(() =>
            {
                Assert.That(CUiSys.IsUiOpen(CTarget!.Value, LatheUiKey.Key, CPlayer), Is.True);
                UiMan.GetUIController<MaterialStorageUIController>()
                    .SendLatheEjectMessage(CTarget.Value, LatheUiKey.Key, SteelMaterial, 1);
            });
            await RunTicks(15);
        }

        Task AssertAmount(int amount) => Server.WaitAssertion(() =>
            Assert.That(storage.GetMaterialAmount(STarget!.Value, SteelMaterial), Is.EqualTo(amount)));
    }
}
