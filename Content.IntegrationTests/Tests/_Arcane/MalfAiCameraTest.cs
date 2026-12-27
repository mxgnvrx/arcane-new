#nullable enable
using Content.Server.SurveillanceCamera;
using Content.Shared.ActionBlocker;
using Content.Shared.Damage.Components;
using Content.Shared.DeviceNetwork.Components;
using Content.Shared.DeviceNetwork.Events;
using Content.Shared.Mind;
using Content.Shared.Power.EntitySystems;
using Content.Shared.SurveillanceCamera;
using Content.Shared.SurveillanceCamera.Components;
using Content.Shared.UserInterface;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed partial class MalfAiTest
{
    [TestCase(true)]
    [TestCase(false)]
    public async Task BlackoutBlocksNewCameraViewersOnlyDuringPulse(bool closeBeforePulse)
    {
        await WinWithBlackout();
        NetEntity cameraNet = default;
        NetEntity monitorNet = default;
        NetEntity viewerNet = default;
        var second = await Server.AddDummySession();
        await RunTicksSync(5);
        EntityUid viewer = default;
        EntityUid monitor = default;
        EntityUid other = default;
        const SurveillanceCameraMonitorUiKey key = SurveillanceCameraMonitorUiKey.Key;

        bool Open(EntityUid actor) => SEntMan.System<ActivatableUISystem>()
            .InteractUI(actor, monitor, SComp<ActivatableUIComponent>(monitor));

        void Close() => SEntMan.System<SharedUserInterfaceSystem>().CloseUi(monitor, key, viewer);
        void AssertViewing(bool expected)
        {
            var viewers = SComp<SurveillanceCameraComponent>(_camera).ActivePvsViewers;
            Assert.That(viewers, expected ? Does.Contain(viewer) : Does.Not.Contain(viewer));
        }

        void ReceiveConnection()
        {
            const string address = "camera";
            SComp<SurveillanceCameraMonitorComponent>(monitor).NextCameraAddress = address;
            var payload = new SurveillanceCameraConnectPayload { Sender = _camera, SenderAddress = address };
            var packet = new DeviceNetworkPacketEvent<SurveillanceCameraConnectPayload>(
                0, null, 0, address, (_camera, SComp<DeviceNetworkComponent>(_camera)), payload);
            SEntMan.EventBus.RaiseLocalEvent(monitor, ref packet);
        }

        await Server.WaitAssertion(() =>
        {
            viewer = SpawnAtCenter("MobHuman");
            // Both viewers must remain conscious throughout two pulses on the vacuum test map.
            SEntMan.AddComponent<GodmodeComponent>(viewer);
            var minds = SEntMan.System<SharedMindSystem>();
            minds.TransferTo(_mind, viewer);
            other = SpawnInSector("MobHuman", 2);
            SEntMan.AddComponent<GodmodeComponent>(other);
            minds.TransferTo(minds.GetOrCreateMind(second.UserId).Owner, other);
            monitor = SpawnInSector("ComputerSurveillanceCameraMonitor", 1);
            cameraNet = SEntMan.GetNetEntity(_camera);
            monitorNet = SEntMan.GetNetEntity(monitor);
            viewerNet = SEntMan.GetNetEntity(viewer);
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(monitor, false);
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Open(viewer), Is.True);
            Assert.That(SComp<SurveillanceCameraMonitorComponent>(monitor).Viewers, Does.Contain(viewer));
            ReceiveConnection();
            Assert.That(SComp<SurveillanceCameraMonitorComponent>(monitor).ActiveCamera, Is.Null);
            AssertViewing(false);
        });

        await RunSeconds(10);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Open(other), Is.True);
            Assert.That(SEntMan.System<SharedUserInterfaceSystem>().IsUiOpen(monitor, key, viewer), Is.True);
            ReceiveConnection();
            AssertViewing(true);
            Assert.That(SComp<SurveillanceCameraComponent>(_camera).ActivePvsViewers, Does.Contain(other));
            if (closeBeforePulse)
                Close();
            AssertViewing(!closeBeforePulse);
        });

        await RunSeconds(13);
        await Server.WaitAssertion(() =>
        {
            var ui = SEntMan.System<SharedUserInterfaceSystem>();
            Assert.That(ui.IsUiOpen(monitor, key, other), Is.True);
            AssertViewing(!closeBeforePulse);
            if (!closeBeforePulse)
                Close();
            Assert.That(SComp<SurveillanceCameraMonitorComponent>(monitor).ActiveCamera, Is.EqualTo(_camera));
            Assert.That(SEntMan.System<ActionBlockerSystem>().CanInteract(viewer, monitor), Is.True);
            Assert.That(Open(viewer), Is.False);
            Assert.That(ui.IsUiOpen(monitor, key, viewer), Is.False);
            Assert.That(SComp<SurveillanceCameraMonitorComponent>(monitor).Viewers, Does.Not.Contain(viewer));
            AssertViewing(false);
            Assert.That(ui.IsUiOpen(monitor, key, other), Is.True);
            Assert.That(ui.TryGetUiState<SurveillanceCameraMonitorUiState>(monitor, key, out var state), Is.True);
            Assert.That(state!.ActiveCamera, Is.EqualTo(SEntMan.GetNetEntity(_camera)));
            Assert.That(SComp<SurveillanceCameraComponent>(_camera).ActivePvsViewers, Does.Contain(other));
        });

        await RunSeconds(1.5f);
        await Client.WaitAssertion(() =>
        {
            var camera = CEntMan.GetEntity(cameraNet);
            Assert.That(CEntMan.HasComponent<SurveillanceCameraComponent>(camera), Is.True);
            Assert.That(CComp<MetaDataComponent>(camera).Flags.HasFlag(MetaDataFlags.Detached), Is.False);
            var ui = CEntMan.System<SharedUserInterfaceSystem>();
            Assert.That(ui.IsUiOpen(CEntMan.GetEntity(monitorNet), key, CEntMan.GetEntity(viewerNet)), Is.False);
        });
        await RunSeconds(8.5f);
        await Server.WaitAssertion(() =>
        {
            var attempt = new SurveillanceCameraConnectAttemptEvent();
            SEntMan.EventBus.RaiseLocalEvent(_camera, ref attempt);
            Assert.That(attempt.Cancelled, Is.False);
            Assert.That(SEntMan.System<ActionBlockerSystem>().CanInteract(viewer, monitor), Is.True);
            Assert.That(Open(viewer), Is.True);
            AssertViewing(true);
            Close();
            SEntMan.System<SharedUserInterfaceSystem>().CloseUi(monitor, key, other);
            AssertViewing(false);
        });
    }
}
