using Content.Client.UserInterface.Systems.Bwoink;
using Content.Shared.Administration;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed class AHelpWindowStabilityTest : GameTest
{
    [Test]
    public async Task MessageDoesNotReopenAnAlreadyOpenWindow()
    {
        await Client.WaitAssertion(() =>
        {
            var owner = new NetUserId(Guid.NewGuid());
            using var handler = new UserAHelpUIHandler(owner);
            var opened = 0;
            handler.OnOpen += () => opened++;
            handler.ToggleWindow();
            Assert.That(opened, Is.EqualTo(1));

            handler.Receive(new SharedBwoinkSystem.BwoinkTextMessage(owner, SharedBwoinkSystem.SystemUserId,
                "Incoming AHelp message", playSound: false));
            Assert.That(opened, Is.EqualTo(1), "An incoming line must not reopen the same window.");

            handler.Close();
            handler.Receive(new SharedBwoinkSystem.BwoinkTextMessage(owner, SharedBwoinkSystem.SystemUserId,
                "Next AHelp message", playSound: false));
            Assert.That(handler.IsOpen, Is.True);
            Assert.That(opened, Is.EqualTo(2));
        });
    }
}
