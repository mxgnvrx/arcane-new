using System.Linq;
using System.Threading.Tasks;
using Content.Server.Administration.Managers;
using Content.Server.Database;
using Content.Server.EUI;
using Content.Shared.Administration;
using Content.Shared.Eui;
using Robust.Server.Player;
using Robust.Shared.Network;
using DbAdminRank = Content.Server.Database.AdminRank;
using static Content.Shared.Administration.PermissionsEuiMsg;
// Arcane-Start
using Content.Arcane.Common.ServerProtection;
using Content.Server.Chat.Managers;
// Arcane-End


namespace Content.Server.Administration.UI
{
    public sealed partial class PermissionsEui : BaseEui
    {
        [Dependency] private IPlayerManager _playerManager = default!;
        [Dependency] private IServerDbManager _db = default!;
        [Dependency] private IAdminManager _adminManager = default!;
        [Dependency] private ILogManager _logManager = default!;
        // Arcane-Start
        [Dependency] private IChatManager _chat = default!;
        [Dependency] private IEntityManager _entityManager = default!;
        // Arcane-End

        private readonly ISawmill _sawmill;
        private bool _isLoading;
        // Arcane-Start
        private bool _viewClosed;
        private uint _permissionRevision;
        // Arcane-End

        private readonly List<(Admin a, string? lastUserName)> _admins = new List<(Admin, string? lastUserName)>();
        private readonly List<DbAdminRank> _adminRanks = new();

        public PermissionsEui()
        {
            IoCManager.InjectDependencies(this);
            _sawmill = _logManager.GetSawmill("admin.perms");
        }

        public override void Opened()
        {
            base.Opened();

            StateDirty();
            LoadFromDb();
            _adminManager.OnPermsChanged += AdminManagerOnPermsChanged;
        }

        public override void Closed()
        {
            base.Closed();
            _viewClosed = true; // Arcane

            _adminManager.OnPermsChanged -= AdminManagerOnPermsChanged;
        }

        private void AdminManagerOnPermsChanged(AdminPermsChangedEventArgs obj)
        {
            // Arcane-Edit-Start: Invalidate pending operations when the actor's permissions change.
            if (obj.Player != Player)
                return;

            _permissionRevision++;
            if (!UserAdminFlagCheck(AdminFlags.Permissions))
            // Arcane-Edit-End
            {
                Close();
            }
        }

        public override EuiStateBase GetNewState()
        {
            if (_isLoading || !CanUseView()) // Arcane-Edit: Loading check > Also verify current permission before disclosure
            {
                return new PermissionsEuiState
                {
                    IsLoading = true
                };
            }

            return new PermissionsEuiState
            {
                Admins = _admins.Select(p => new PermissionsEuiState.AdminData
                {
                    PosFlags = AdminFlagsHelper.NamesToFlags(p.a.Flags.Where(f => !f.Negative).Select(f => f.Flag)),
                    NegFlags = AdminFlagsHelper.NamesToFlags(p.a.Flags.Where(f => f.Negative).Select(f => f.Flag)),
                    Title = p.a.Title,
                    RankId = p.a.AdminRankId,
                    UserId = new NetUserId(p.a.UserId),
                    UserName = p.lastUserName,
                    Suspended = p.a.Suspended,
                }).ToArray(),

                AdminRanks = _adminRanks.ToDictionary(a => a.Id, a => new PermissionsEuiState.AdminRankData
                {
                    Flags = AdminFlagsHelper.NamesToFlags(a.Flags.Select(p => p.Flag)),
                    Name = a.Name
                })
            };
        }

        public override async void HandleMessage(EuiMessageBase msg)
        {
            base.HandleMessage(msg);

            // Arcane-Start
            var permissionRevision = _permissionRevision;
            if (!CanChangePermissions(permissionRevision))
                return;
            // Arcane-End

            switch (msg)
            {
                case AddAdmin ca:
                {
                    await HandleCreateAdmin(ca, permissionRevision); // Arcane-Edit: Message > Message and permission revision
                    break;
                }

                case UpdateAdmin ua:
                {
                    await HandleUpdateAdmin(ua, permissionRevision); // Arcane-Edit: Message > Message and permission revision
                    break;
                }

                case RemoveAdmin ra:
                {
                    await HandleRemoveAdmin(ra, permissionRevision); // Arcane-Edit: Message > Message and permission revision
                    break;
                }

                case AddAdminRank ar:
                {
                    await HandleAddAdminRank(ar, permissionRevision); // Arcane-Edit: Message > Message and permission revision
                    break;
                }

                case UpdateAdminRank ur:
                {
                    await HandleUpdateAdminRank(ur, permissionRevision); // Arcane-Edit: Message > Message and permission revision
                    break;
                }

                case RemoveAdminRank ra:
                {
                    await HandleRemoveAdminRank(ra, permissionRevision); // Arcane-Edit: Message > Message and permission revision
                    break;
                }
            }

            if (CanUseView()) // Arcane-Edit: Shutdown check > Current session and permission
            {
                LoadFromDb();
            }
        }

        private async Task HandleRemoveAdminRank(RemoveAdminRank rr, uint permissionRevision) // Arcane-Edit: Message > Message and permission revision
        {
            var rank = await _db.GetAdminRankAsync(rr.Id);
            if (rank == null || !CanChangePermissions(permissionRevision)) // Arcane-Edit: Missing rank > Also reject stale permission revision
            {
                return;
            }

            if (!CanTouchRank(rank))
            {
                _sawmill.Warning($"{Player} tried to remove higher-ranked admin rank {rank.Name}");
                return;
            }

            await _db.RemoveAdminRankAsync(rr.Id);

            // Arcane-Start: one rank-wide change is one protection action, whatever the number of its admins
            if (rank.Flags.Count > 0)
                RaisePermissionsReduced(rank.Name, "remove-rank");
            // Arcane-End

            _adminManager.ReloadAdminsWithRank(rr.Id);
        }

        private async Task HandleUpdateAdminRank(UpdateAdminRank ur, uint permissionRevision) // Arcane-Edit: Message > Message and permission revision
        {
            var rank = await _db.GetAdminRankAsync(ur.Id);
            if (rank == null || !CanChangePermissions(permissionRevision)) // Arcane-Edit: Missing rank > Also reject stale permission revision
            {
                return;
            }

            if (!CanTouchRank(rank))
            {
                _sawmill.Warning($"{Player} tried to update higher-ranked admin rank {rank.Name}");
                return;
            }

            if (!UserAdminFlagCheck(ur.Flags))
            {
                _sawmill.Warning($"{Player} tried to give a rank permissions above their authorization.");
                return;
            }

            var oldRankFlags = AdminFlagsHelper.NamesToFlags(rank.Flags.Select(f => f.Flag)); // Arcane

            rank.Flags = GenRankFlagList(ur.Flags);
            rank.Name = ur.Name;

            await _db.UpdateAdminRankAsync(rank);

            var flagText = string.Join(' ', AdminFlagsHelper.FlagsToNames(ur.Flags).Select(f => $"+{f}"));
            _sawmill.Info($"{Player} updated admin rank {rank.Name}/{flagText}.");

            // Arcane-Start
            if ((oldRankFlags & ~ur.Flags) != 0)
                RaisePermissionsReduced(rank.Name, "update-rank-restrict");
            // Arcane-End

            _adminManager.ReloadAdminsWithRank(ur.Id);
        }

        private async Task HandleAddAdminRank(AddAdminRank ar, uint permissionRevision) // Arcane-Edit: Message > Message and permission revision
        {
            // Arcane-Start
            if (!CanChangePermissions(permissionRevision))
                return;
            // Arcane-End

            if (!UserAdminFlagCheck(ar.Flags))
            {
                _sawmill.Warning($"{Player} tried to give a rank permissions above their authorization.");
                return;
            }

            var rank = new DbAdminRank
            {
                Name = ar.Name,
                Flags = GenRankFlagList(ar.Flags)
            };

            await _db.AddAdminRankAsync(rank);

            var flagText = string.Join(' ', AdminFlagsHelper.FlagsToNames(ar.Flags).Select(f => $"+{f}"));
            _sawmill.Info($"{Player} added admin rank {rank.Name}/{flagText}.");
        }

        private async Task HandleRemoveAdmin(RemoveAdmin ra, uint permissionRevision) // Arcane-Edit: Message > Message and permission revision
        {
            var admin = await _db.GetAdminDataForAsync(ra.UserId);
            // Arcane-Edit-Start
            if (admin == null || !CanChangePermissions(permissionRevision))
                return;
            // Arcane-Edit-End

            if (!CanTouchAdmin(admin))
            {
                _sawmill.Warning($"{Player} tried to remove higher-ranked admin {ra.UserId.ToString()}");
                return;
            }

            await _db.RemoveAdminAsync(ra.UserId);

            var record = await _db.GetPlayerRecordByUserId(ra.UserId);
            _sawmill.Info($"{Player} removed admin {record?.LastSeenUserName ?? ra.UserId.ToString()}");
            RaisePermissionsReduced(record?.LastSeenUserName ?? ra.UserId.ToString(), "remove-admin"); // Arcane

            if (_playerManager.TryGetSessionById(ra.UserId, out var player))
            {
                _adminManager.ReloadAdmin(player);
            }
        }

        private async Task HandleUpdateAdmin(UpdateAdmin ua, uint permissionRevision) // Arcane-Edit: Message > Message and permission revision
        {
            if (!CheckCreatePerms(ua.PosFlags, ua.NegFlags))
            {
                return;
            }

            // Arcane-Edit-Start: Read the target before the proposed rank, then validate both without another await.
            var admin = await _db.GetAdminDataForAsync(ua.UserId);
            if (admin == null)
                return;

            var newRank = ua.RankId is { } rankId ? await _db.GetAdminRankAsync(rankId) : null;
            if (!CanChangePermissions(permissionRevision) || !CheckCreatePerms(ua.PosFlags, ua.NegFlags) ||
                !CanAssignRank(ua.RankId, newRank))
                return;

            var rankName = newRank?.Name;
            // Arcane-Edit-End

            if (!CanTouchAdmin(admin))
            {
                _sawmill.Warning($"{Player} tried to modify higher-ranked admin {ua.UserId.ToString()}");
                return;
            }

            var permissionReduction = IsPermissionReduction(admin, ua, newRank); // Arcane

            admin.Title = ua.Title;
            admin.AdminRankId = ua.RankId;
            admin.Flags = GenAdminFlagList(ua.PosFlags, ua.NegFlags);
            admin.Suspended = ua.Suspended;

            await _db.UpdateAdminAsync(admin);

            var playerRecord = await _db.GetPlayerRecordByUserId(ua.UserId);
            var name = playerRecord?.LastSeenUserName ?? ua.UserId.ToString();
            var title = ua.Title ?? "<no title>";
            var flags = AdminFlagsHelper.PosNegFlagsText(ua.PosFlags, ua.NegFlags);

            _sawmill.Info($"{Player} updated admin {name} to {title}/{rankName}/{flags}");

            // Arcane-Start
            if (permissionReduction)
                RaisePermissionsReduced(name, "update-admin-restrict");
            // Arcane-End

            if (_playerManager.TryGetSessionById(ua.UserId, out var player))
            {
                _adminManager.ReloadAdmin(player);
            }
        }

        private async Task HandleCreateAdmin(AddAdmin ca, uint permissionRevision) // Arcane-Edit: Message > Message and permission revision
        {
            if (!CheckCreatePerms(ca.PosFlags, ca.NegFlags))
            {
                return;
            }

            string name;
            NetUserId userId;
            if (Guid.TryParse(ca.UserNameOrId, out var guid))
            {
                userId = new NetUserId(guid);
                var playerRecord = await _db.GetPlayerRecordByUserId(userId);
                if (playerRecord == null)
                {
                    name = userId.ToString();
                }
                else
                {
                    name = playerRecord.LastSeenUserName;
                }
            }
            else
            {
                // Username entered, resolve user ID from DB.
                var dbPlayer = await _db.GetPlayerRecordByUserName(ca.UserNameOrId);
                if (dbPlayer == null)
                {
                    // username not in DB.
                    // TODO: Notify user.
                    _sawmill.Warning($"{Player} tried to add admin with unknown username {ca.UserNameOrId}.");
                    return;
                }

                userId = dbPlayer.UserId;
                name = ca.UserNameOrId;
            }

            var existing = await _db.GetAdminDataForAsync(userId);
            if (existing != null)
            {
                // Already exists.
                return;
            }

            // Arcane-Edit-Start: Revalidate the actor after all asynchronous reads.
            var rank = ca.RankId is { } rankId ? await _db.GetAdminRankAsync(rankId) : null;
            if (!CanChangePermissions(permissionRevision) || !CheckCreatePerms(ca.PosFlags, ca.NegFlags) ||
                !CanAssignRank(ca.RankId, rank))
                return;

            var rankName = rank?.Name ?? "<no rank>";
            // Arcane-Edit-End

            var admin = new Admin
            {
                Flags = GenAdminFlagList(ca.PosFlags, ca.NegFlags),
                AdminRankId = ca.RankId,
                UserId = userId.UserId,
                Title = ca.Title,
                Suspended = ca.Suspended,
            };

            await _db.AddAdminAsync(admin);

            var title = ca.Title ?? "<no title>";
            var flags = AdminFlagsHelper.PosNegFlagsText(ca.PosFlags, ca.NegFlags);

            _sawmill.Info($"{Player} added admin {name} as {title}/{rankName}/{flags}");

            if (_playerManager.TryGetSessionById(userId, out var player))
            {
                _adminManager.ReloadAdmin(player);
            }
        }

        // Arcane-Start
        private void RaisePermissionsReduced(string targetName, string action)
        {
            var ev = new AdminPermissionsReducedEvent(Player.UserId, Player.Name, targetName, action);
            _entityManager.EventBus.RaiseEvent(EventSource.Local, ref ev);
        }

        /// <summary>
        /// Compares the effective permissions before and after, rank included, the same way AdminManager computes them.
        /// </summary>
        private static bool IsPermissionReduction(Admin oldAdmin, UpdateAdmin update, DbAdminRank? newRank)
        {
            if (update.Suspended && !oldAdmin.Suspended)
                return true;

            var oldFlags = AdminManager.GetEffectiveFlags(oldAdmin.AdminRank, oldAdmin.Flags);
            var newFlags = AdminManager.GetEffectiveFlags(newRank, GenAdminFlagList(update.PosFlags, update.NegFlags));
            return (oldFlags & ~newFlags) != 0;
        }
        // Arcane-End

        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
        private bool CheckCreatePerms(AdminFlags posFlags, AdminFlags negFlags)
        {
            if ((posFlags & negFlags) != 0)
            {
                // Can't have overlapping pos and neg flags.
                // Just deny the entire message.
                return false;
            }

            if (!UserAdminFlagCheck(posFlags))
            {
                // Can't create an admin with higher perms than yourself, obviously.
                _sawmill.Warning($"{Player} tried to grant admin powers above their authorization.");
                _chat.SendAdminAlert(Loc.GetString("admin-action-protection-rank-escalation", ("admin", Player.Name))); // Arcane
                return false;
            }

            return true;
        }

        // Arcane-Edit-Start: Validate the rank snapshot read by the caller at the final authorization check.
        private bool CanAssignRank(int? rankId, DbAdminRank? rank)
        {
            if (rankId == null)
                return true;

            if (rank == null)
            {
                _sawmill.Warning($"{Player} tried to assign nonexistent admin rank.");
                return false;
            }

            if (!CanTouchRank(rank))
            {
                _sawmill.Warning($"{Player} tried to assign admin rank above their authorization.");
                return false;
            }

            return true;
        }
        // Arcane-Edit-End

        private async void LoadFromDb()
        {
            // Arcane-Start
            if (!CanUseView())
                return;
            // Arcane-End

            StateDirty();
            _isLoading = true;
            var (admins, ranks) = await _db.GetAllAdminAndRanksAsync();
            // Arcane-Start
            if (!CanUseView())
                return;
            // Arcane-End

            _admins.Clear();
            _admins.AddRange(admins);
            _adminRanks.Clear();
            _adminRanks.AddRange(ranks);

            _isLoading = false;
            StateDirty();
        }

        private static List<AdminFlag> GenAdminFlagList(AdminFlags posFlags, AdminFlags negFlags)
        {
            var posFlagList = AdminFlagsHelper.FlagsToNames(posFlags);
            var negFlagList = AdminFlagsHelper.FlagsToNames(negFlags);

            return posFlagList
                .Select(f => new AdminFlag {Negative = false, Flag = f})
                .Concat(negFlagList.Select(f => new AdminFlag {Negative = true, Flag = f}))
                .ToList();
        }

        private static List<AdminRankFlag> GenRankFlagList(AdminFlags flags)
        {
            return AdminFlagsHelper.FlagsToNames(flags).Select(f => new AdminRankFlag {Flag = f}).ToList();
        }

        // Arcane-Start
        private bool CanUseView()
        {
            return !_viewClosed && Player.Channel.IsConnected &&
                   _playerManager.TryGetSessionById(Player.UserId, out var session) &&
                   ReferenceEquals(session, Player) && UserAdminFlagCheck(AdminFlags.Permissions);
        }

        private bool CanChangePermissions(uint permissionRevision)
        {
            return permissionRevision == _permissionRevision && CanUseView();
        }
        // Arcane-End

        private bool UserAdminFlagCheck(AdminFlags flags)
        {
            return _adminManager.HasAdminFlag(Player, flags);
        }

        private bool CanTouchAdmin(Admin admin)
        {
            var posFlags = AdminFlagsHelper.NamesToFlags(admin.Flags.Where(f => !f.Negative).Select(f => f.Flag));
            var rankFlags = AdminFlagsHelper.NamesToFlags(
                admin.AdminRank?.Flags.Select(f => f.Flag) ?? Array.Empty<string>());

            var totalFlags = posFlags | rankFlags;
            return UserAdminFlagCheck(totalFlags);
        }

        private bool CanTouchRank(DbAdminRank rank)
        {
            var rankFlags = AdminFlagsHelper.NamesToFlags(rank.Flags.Select(f => f.Flag));

            return UserAdminFlagCheck(rankFlags);
        }
    }
}
