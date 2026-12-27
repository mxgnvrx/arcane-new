using Content.Goobstation.Shared.GPS;
using Content.Goobstation.Shared.GPS.Components;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.CCVar;
using Content.Shared.Mech;
using Content.Shared.Mech.EntitySystems;
using Content.Shared.Mech.Equipment.Components;
using Content.Shared.Timing.Systems;
using Content.Shared.UserInterface;
using Robust.Shared.Configuration;
using Robust.Shared.Prototypes;
using ClientInstrumentSystem = Content.Client.Instruments.InstrumentSystem;
using ServerInstrumentComponent = Content.Server.Instruments.InstrumentComponent;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed class DeviceInputValidationTest : InteractionTest
{
    private static readonly EntProtoId Gps = "HandheldGPSBasic";
    private static readonly EntProtoId Mech = "MechHonker";
    private static readonly EntProtoId Horn = "MechEquipmentHorn";

    [Test]
    public async Task InvalidDeviceInputsDoNotChangeState()
    {
        await Server.WaitAssertion(() =>
        {
            var gps = SEntMan.SpawnAttachedTo(Gps, MapData.GridCoords);
            var component = SComp<GPSComponent>(gps);
            var limit = Server.ResolveDependency<IConfigurationManager>().GetCVar(CCVars.MaxNameLength);
            var validName = new string('\u042f', limit);
            var legacyName = validName + "1";
            component.GpsName = legacyName;

            SEntMan.EventBus.RaiseLocalEvent(gps, new GpsSetGpsNameMessage(legacyName + "2"));
            Assert.That(component.GpsName, Is.EqualTo(legacyName));

            SEntMan.EventBus.RaiseLocalEvent(gps, new GpsSetGpsNameMessage(validName));
            Assert.That(component.GpsName, Is.EqualTo(validName));

            SEntMan.EventBus.RaiseLocalEvent(gps, new GpsSetGpsNameMessage(string.Empty));
            Assert.That(component.GpsName, Is.Empty);

            var mech = SEntMan.SpawnAttachedTo(Mech, MapData.GridCoords);
            var horn = SEntMan.SpawnAttachedTo(Horn, MapData.GridCoords);
            SEntMan.System<SharedMechSystem>().InsertEquipment(mech, horn);
            Assert.That(SComp<MechEquipmentComponent>(horn).EquipmentOwner, Is.EqualTo(mech));
            var delay = SEntMan.System<UseDelaySystem>();

            foreach (var index in new[] { -1, int.MaxValue })
            {
                SEntMan.EventBus.RaiseLocalEvent(horn,
                    new MechEquipmentUiMessageRelayEvent(new MechSoundboardPlayMessage(SEntMan.GetNetEntity(horn), index)));
                Assert.That(delay.IsDelayed(horn), Is.False);
            }
        });

        var instrument = await Spawn("AcousticGuitarInstrument", PlayerCoords);
        var serverInstrument = ToServer(instrument);
        var clientInstrument = ToClient(instrument);
        var activatable = SEntMan.System<ActivatableUISystem>();
        await Server.WaitPost(() => activatable.SetCurrentSingleUser(serverInstrument, SPlayer));
        await Client.WaitPost(() => CEntMan.System<ClientInstrumentSystem>().SetMinVolume(clientInstrument, 127));
        await Pair.ReallyBeIdle(5);
        await Server.WaitAssertion(() => Assert.That(SComp<ServerInstrumentComponent>(serverInstrument).MinVolume, Is.EqualTo(127)));

        // A control message arriving after the player released the instrument must not change its setting.
        await Server.WaitPost(() => activatable.SetCurrentSingleUser(serverInstrument, null));
        await Client.WaitPost(() => CEntMan.System<ClientInstrumentSystem>().SetMinVolume(clientInstrument, 0));
        await Pair.ReallyBeIdle(5);
        await Server.WaitAssertion(() => Assert.That(SComp<ServerInstrumentComponent>(serverInstrument).MinVolume, Is.EqualTo(127)));
    }
}
