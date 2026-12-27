using Robust.Shared.Configuration;

namespace Content.Arcane.Common.CCVar;

public sealed partial class ArcaneCVars
{
    /// <summary>Allow the MalfAi game rule, including manual starts.</summary>
    public static readonly CVarDef<bool> MalfAiEnabled =
        CVarDef.Create("arcane.malf_ai_enabled", false, CVar.SERVERONLY);

    /// <summary>Opt-in experimental pre-finale territorial occupation. Requires MalfAiEnabled.</summary>
    public static readonly CVarDef<bool> MalfAiOccupationEnabled =
        CVarDef.Create("arcane.malf_ai_occupation_enabled", false, CVar.SERVERONLY);

    /// <summary>Allow Secret+ to try MalfAi in place of a lone Traitor primary. Requires MalfAiEnabled.</summary>
    public static readonly CVarDef<bool> MalfAiSecretPlusEnabled =
        CVarDef.Create("arcane.malf_ai_secret_plus_enabled", false, CVar.SERVERONLY);

    /// <summary>
    /// Allows the new server to upgrade a restored copy of the old Arcane database.
    /// Enable only for the first isolated start after restoring the old database.
    /// </summary>
    public static readonly CVarDef<bool> AllowLegacySharedDatabaseUpgrade =
        CVarDef.Create("database.arcane_allow_legacy_upgrade", false, CVar.SERVERONLY);

    /// <summary>
    /// Restart the server at the end of a round once <see cref="RoundsToRestart"/> rounds have been played.
    /// </summary>
    public static readonly CVarDef<bool> RestartServerOnRoundEnd =
        CVarDef.Create("game.restart_server_on_round_end", false, CVar.SERVERONLY | CVar.ARCHIVE);

    /// <summary>
    /// How many rounds the server plays before restarting at a round end.
    /// </summary>
    public static readonly CVarDef<int> RoundsToRestart =
        CVarDef.Create("game.rounds_to_restart", 8, CVar.SERVERONLY | CVar.ARCHIVE);

    /// <summary>
    /// NPCs further than this from every player stop thinking.
    /// </summary>
    public static readonly CVarDef<int> NpcSleepRange =
        CVarDef.Create("npc.sleep_range", 40, CVar.SERVERONLY);

    /// <summary>
    /// Whether players may create and enter infinity dorms. Disabling this keeps exits available.
    /// </summary>
    public static readonly CVarDef<bool> InfinityDormsEnabled =
        CVarDef.Create("infinity_dorms.enabled", true, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    /// How many infinity dorms one player can have at once.
    /// </summary>
    public static readonly CVarDef<int> MaxUserInfinityDorms =
        CVarDef.Create("infinity_dorms.max_per_user", 2, CVar.SERVER | CVar.REPLICATED);
}
