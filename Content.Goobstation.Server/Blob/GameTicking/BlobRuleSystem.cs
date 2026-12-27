// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Common.Blob;
/* // Arcane-Edit-Start: Capture orchestration moved to Content.Arcane.Server.
using Content.Goobstation.Shared.Blob.Components;
*/ // Arcane-Edit-End
using Content.Goobstation.Shared.GameTicking.Rules;
/* // Arcane-Edit-Start
using Content.Server.Audio;
using Content.Server.Chat.Managers;
using Content.Server.Chat.Systems;
using Content.Server.RoundEnd;
using Content.Server.Shuttles.Systems;
using Content.Shared.AlertLevel;
*/ // Arcane-Edit-End
using Content.Shared.Antag;
/* // Arcane-Edit-Start
using Content.Shared.Audio;
using Content.Shared.Destructible;
using Content.Shared.GameTicking;
*/ // Arcane-Edit-End
using Content.Shared.GameTicking.Components;
using Content.Shared.GameTicking.Rules;
/* // Arcane-Edit-Start
using Content.Shared.Station.Components;
using Content.Shared.Station.Systems;
using Content.Trauma.Common.GameTicking;
*/ // Arcane-Edit-End
using Robust.Shared.Player;

using Content.Goobstation.Server.Blob.StationEvents; // Arcane

namespace Content.Goobstation.Server.Blob.GameTicking;

public sealed partial class BlobRuleSystem : GameRuleSystem<BlobRuleComponent>
{
    // Arcane-Edit-Start: The Arcane capture owner uses this existing active-rule tick.
    /// <summary>
    /// Lets the Arcane capture owner use this rule's existing active tick.
    /// </summary>
    public event Action<Entity<BlobRuleComponent>>? ActiveCaptureTick;

    protected override void ActiveTick(EntityUid uid, BlobRuleComponent component, GameRuleComponent gameRule, float frameTime)
    {
        ActiveCaptureTick?.Invoke((uid, component));
    }
    // Arcane-Edit-End

    // Arcane-Start
    public void EnsureCaptureRule()
    {
        EntityUid? pending = null;
        foreach (var rule in GameTicker.GetAddedGameRules<BlobRuleComponent>())
        {
            var uid = rule.Owner;
            if (TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid))
                continue;

            if (HasComp<ActiveGameRuleComponent>(uid))
                return;

            if (MetaData(uid).EntityPrototype?.ID == BlobSpawnRule.BlobRule.Id)
                pending ??= uid;
        }

        if (pending is not { } existing)
            GameTicker.StartGameRule(BlobSpawnRule.BlobRule);
        else if (!HasComp<DelayedStartRuleComponent>(existing))
            GameTicker.StartGameRule((existing, null));
    }
    // Arcane-End

    public void MakeBlob(EntityUid player)
    {
        var comp = EnsureComp<BlobCarrierComponent>(player);
        comp.HasMind = HasComp<ActorComponent>(player);
        comp.TransformationDelay = 10 * 60; // 10min
    }

    /* // Arcane-Edit-Start: Defeat handling moved to the Arcane capture owner.
    [SubscribeLocalEvent]
    private void OnDestruction(Entity<BlobCoreComponent> ent, ref DestructionEventArgs args)
    {
        var query = EntityQueryEnumerator<BlobRuleComponent>();

        while (query.MoveNext(out var uid, out _))
        {
            _antagEvac.SpawnNewAntagIfBelowPercent(uid, TimeSpan.FromMinutes(5), true);
            break;
        }
    }
    */ // Arcane-Edit-End

    [SubscribeLocalEvent]
    private void AfterAntagSelected(EntityUid uid, BlobRuleComponent component, AfterAntagEntitySelectedEvent args)
    {
        MakeBlob(args.EntityUid);
    }
}
