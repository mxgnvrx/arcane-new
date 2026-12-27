// SPDX-License-Identifier: AGPL-3.0-or-later

/* // Arcane-Edit-Start: Trauma #4315 removed this rule's replacement antagonist helper.
using Content.Trauma.Common.GameTicking;
*/ // Arcane-Edit-End
using Robust.Shared.Prototypes;

namespace Content.Server.GameTicking.Rules;

public sealed partial class ServerRevolutionaryRuleSystem
{
    /* // Arcane-Edit-Start: Trauma #4315 removed this rule's replacement antagonist helper.
    [Dependency] private CommonNewAntagOrEvacSystem _antagEvac = default!;
    */ // Arcane-Edit-End

    private static readonly EntProtoId ErtSecurity = "SpawnHECURoundEnd";
}
