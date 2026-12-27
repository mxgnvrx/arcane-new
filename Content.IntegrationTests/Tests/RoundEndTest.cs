using Content.IntegrationTests.Fixtures;
using Content.Server.GameTicking;
using Content.Server.RoundEnd;
using Content.Shared.CCVar;
using Content.Shared.GameTicking;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
// Arcane-Start
using System.Linq;
using Content.Server.Voting;
using Content.Server.Voting.Managers;
using Content.Shared.Voting;
using Robust.Shared.Timing;
// Arcane-End

namespace Content.IntegrationTests.Tests
{
    [TestFixture]
    public sealed partial class RoundEndTest : GameTest
    {
        private sealed partial class RoundEndTestSystem : EntitySystem
        {
            public int RoundCount;

            public override void Initialize()
            {
                base.Initialize();
                SubscribeLocalEvent<RoundEndSystemChangedEvent>(OnRoundEnd);
            }

            private void OnRoundEnd(RoundEndSystemChangedEvent ev)
            {
                RoundCount += 1;
            }
        }


        public override PoolSettings PoolSettings => new PoolSettings
        {
            DummyTicker = false,
            Connected = true,
            Dirty = true
        };

        [Test]
        public async Task Test()
        {
            var pair = Pair;

            var server = pair.Server;

            var config = server.ResolveDependency<IConfigurationManager>();
            var sysManager = server.ResolveDependency<IEntitySystemManager>();
            var ticker = sysManager.GetEntitySystem<ServerGameTicker>();
            var roundEndSystem = sysManager.GetEntitySystem<RoundEndSystem>();
            // Arcane-Start
            var votes = server.ResolveDependency<IVoteManager>();
            IVoteHandle restartVote = null!;
            // Arcane-End
            var sys = server.System<RoundEndTestSystem>();
            sys.RoundCount = 0;

            await server.WaitAssertion(() =>
            {
                config.SetCVar(CCVars.GameLobbyEnabled, true);
                config.SetCVar(CCVars.EmergencyShuttleMinTransitTime, 1f);
                config.SetCVar(CCVars.EmergencyShuttleDockTime, 1f);
                config.SetCVar(CCVars.RoundRestartTime, 1f);

                roundEndSystem.DefaultCooldownDuration = TimeSpan.FromMilliseconds(100);
                roundEndSystem.DefaultCountdownDuration = TimeSpan.FromMilliseconds(300);
            });

            await server.WaitAssertion(() =>
            {

                // Press the shuttle call button
                roundEndSystem.RequestRoundEnd();
                Assert.Multiple(() =>
                {
                    Assert.That(roundEndSystem.ExpectedCountdownEnd, Is.Not.Null, "Shuttle was called, but countdown time was not set");
                    Assert.That(roundEndSystem.CanCallOrRecall(), Is.False, "Started the shuttle, but didn't have to wait cooldown to press cancel button");
                });
                // Check that we can't recall the shuttle yet
                roundEndSystem.CancelRoundEndCountdown();
                Assert.That(roundEndSystem.ExpectedCountdownEnd, Is.Not.Null, "Shuttle was cancelled, even though the button was on cooldown");
            });

            await WaitForEvent(); // Wait for Cooldown

            await server.WaitAssertion(() =>
            {
                Assert.Multiple(() =>
                {
                    Assert.That(roundEndSystem.CanCallOrRecall(), Is.True, "We waited a while, but the cooldown is not expired");
                    Assert.That(roundEndSystem.ExpectedCountdownEnd, Is.Not.Null, "We were waiting for the cooldown, but the round also ended");
                });
                // Recall the shuttle, which should trigger the cooldown again
                roundEndSystem.CancelRoundEndCountdown();
                Assert.Multiple(() =>
                {
                    Assert.That(roundEndSystem.ExpectedCountdownEnd, Is.Null, "Recalled shuttle, but countdown has not ended");
                    Assert.That(roundEndSystem.CanCallOrRecall(), Is.False, "Recalled shuttle, but cooldown has not been enabled");
                });
            });

            await WaitForEvent(); // Wait for Cooldown

            await server.WaitAssertion(() =>
            {
                Assert.That(roundEndSystem.CanCallOrRecall(), Is.True, "We waited a while, but the cooldown is not expired");
                // Arcane-Start: Leave a real, passing restart ballot open when the round ends normally.
                var existing = votes.ActiveVotes.Select(vote => vote.Id).ToHashSet();
                var voteTimer = config.GetCVar(CCVars.VoteTimerRestart);
                try
                {
                    config.SetCVar(CCVars.VoteTimerRestart, 3600);
                    votes.CreateStandardVote(null, StandardVoteType.Restart);
                }
                finally
                {
                    config.SetCVar(CCVars.VoteTimerRestart, voteTimer);
                }
                restartVote = votes.ActiveVotes.Single(vote => !existing.Contains(vote.Id));
                restartVote.CastVote(pair.Player!, 0);
                // Arcane-End
                // Press the shuttle call button
                roundEndSystem.RequestRoundEnd();
            });

            await WaitForEvent(); // Wait for Cooldown

            await server.WaitAssertion(() =>
            {
                Assert.Multiple(() =>
                {
                    Assert.That(roundEndSystem.CanCallOrRecall(), Is.True, "We waited a while, but the cooldown is not expired");
                    Assert.That(roundEndSystem.ExpectedCountdownEnd, Is.Not.Null, "The countdown ended, but we just wanted the cooldown to end");
                });
            });

            await WaitForEvent(); // Wait for countdown to end round

            await CheckRunLevel(GameRunLevel.PostRound);
            // Arcane-Start
            await server.WaitAssertion(() =>
            {
                votes.Update();
                Assert.That(restartVote.Cancelled, Is.True, "A restart ballot must be cancelled when its round ends");
            });
            // Arcane-End

            await WaitForEvent(); // Wait for Restart

            await CheckRunLevel(GameRunLevel.PreRoundLobby);

            Task CheckRunLevel(GameRunLevel level)
            {
                return server.WaitAssertion(() =>
                {
                    Assert.That(ticker.RunLevel, Is.EqualTo(level));
                });
            }

            async Task WaitForEvent()
            {
                const int maxTicks = 60;
                var currentCount = sys.RoundCount;
                for (var i = 0; i < maxTicks; i++)
                {
                    if (currentCount != sys.RoundCount)
                        return;

                    await pair.RunTicksSync(1);
                }

                throw new TimeoutException("Event took too long to trigger");
            }

            // Need to clean self up
            await server.WaitAssertion(() =>
            {
                config.SetCVar(CCVars.GameLobbyEnabled, false);
                config.SetCVar(CCVars.EmergencyShuttleMinTransitTime, CCVars.EmergencyShuttleMinTransitTime.DefaultValue);
                config.SetCVar(CCVars.EmergencyShuttleDockTime, CCVars.EmergencyShuttleDockTime.DefaultValue);
                config.SetCVar(CCVars.RoundRestartTime, CCVars.RoundRestartTime.DefaultValue);

                roundEndSystem.DefaultCooldownDuration = TimeSpan.FromSeconds(30);
                roundEndSystem.DefaultCountdownDuration = TimeSpan.FromMinutes(4);
                // Arcane-Edit-Start: The lobby must not advance the round's auto-call clock.
                var timing = server.ResolveDependency<IGameTiming>();
                var autoCallTime = config.GetCVar(CCVars.EmergencyShuttleAutoCallTime);
                var extensionTime = config.GetCVar(CCVars.EmergencyShuttleAutoCallExtensionTime);
                try
                {
                    config.SetCVar(CCVars.EmergencyShuttleAutoCallTime, 2);
                    config.SetCVar(CCVars.EmergencyShuttleAutoCallExtensionTime, 1);
                    var lobbyBaseline = timing.CurTime - TimeSpan.FromMinutes(3);
                    roundEndSystem.AutoCallStartTime = lobbyBaseline;
                    roundEndSystem.Update(0f);
                    Assert.That(roundEndSystem.ExpectedCountdownEnd, Is.Null);
                    Assert.That(roundEndSystem.AutoCallStartTime, Is.EqualTo(lobbyBaseline));

                    ticker.StartRound(force: true);
                    Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
                    Assert.That(roundEndSystem.AutoCallStartTime, Is.EqualTo(timing.CurTime));

                    // The initial interval is still in effect after a long lobby.
                    var roundBaseline = timing.CurTime - TimeSpan.FromSeconds(90);
                    roundEndSystem.AutoCallStartTime = roundBaseline;
                    roundEndSystem.Update(0f);
                    Assert.That(roundEndSystem.ExpectedCountdownEnd, Is.Null);
                    Assert.That(roundEndSystem.AutoCallStartTime, Is.EqualTo(roundBaseline));
                }
                finally
                {
                    config.SetCVar(CCVars.EmergencyShuttleAutoCallTime, autoCallTime);
                    config.SetCVar(CCVars.EmergencyShuttleAutoCallExtensionTime, extensionTime);
                    roundEndSystem.AutoCallStartTime = timing.CurTime;
                }
                // Arcane-Edit-End
            });
        }
    }
}
