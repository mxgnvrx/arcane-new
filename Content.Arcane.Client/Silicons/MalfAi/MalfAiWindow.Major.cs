using System.Linq;
using Content.Arcane.Shared.Silicons.MalfAi;

namespace Content.Arcane.Client.Silicons.MalfAi;

public sealed partial class MalfAiWindow
{
    public event Action<NetEntity>? ScanDevices;
    public event Action<NetEntity, NetEntity, Guid>? UseDevice;
    public event Action<NetEntity>? PreviewOccupation;
    public event Action<NetEntity, Guid>? StartOccupation;
    private bool _occupationListed;

    private MalfAiModule _majorModule = MalfAiModule.DeviceIsolation;
    private List<MalfAiDeviceOption> _majorDevices = new();
    private NetEntity? _majorSector;
    private NetEntity? _majorDevice;

    private void InitializeMajorControls()
    {
        MajorOperation.OnItemSelected += args =>
        {
            MajorOperation.SelectId(args.Id);
            _majorModule = (MalfAiModule) args.Id;
            RefreshAbilityButtons();
        };
        MajorDevice.OnItemSelected += args =>
        {
            MajorDevice.SelectId(args.Id);
            _majorDevice = args.Id > 0 && args.Id <= _majorDevices.Count ? _majorDevices[args.Id - 1].Id : null;
            RefreshAbilityButtons();
        };
        MajorScan.OnPressed += _ =>
        {
            if (_selectedApc is not { } apc || !IsSpecialized())
                return;
            if (_majorModule == MalfAiModule.Occupation)
                PreviewOccupation?.Invoke(apc);
            else
                ScanDevices?.Invoke(apc);
        };
        MajorExecute.OnPressed += _ =>
        {
            if (MajorExecute.Disabled || _selectedApc is not { } apc || !IsSpecialized())
                return;
            if (_majorModule == MalfAiModule.DeviceIsolation)
            {
                if (_majorDevice is { } device && _state is { } scan && scan.DeviceSector == apc)
                    UseDevice?.Invoke(device, apc, scan.DevicePreviewId);
            }
            else if (_majorModule == MalfAiModule.Occupation)
            {
                if (_state is { } state && state.OccupationPreviewApc == apc)
                    StartOccupation?.Invoke(apc, state.OccupationPreviewId);
            }
            else
                UseAbility?.Invoke(_majorModule, apc);
        };
    }

    private static string MajorKey(MalfAiModule module) => module switch
    {
        MalfAiModule.DeviceIsolation => "malf-ai-major-ui-device",
        MalfAiModule.SectorIsolation => "malf-ai-major-ui-department",
        MalfAiModule.SectorSilence => "malf-ai-major-ui-silence",
        MalfAiModule.Bastion => "malf-ai-major-ui-bastion",
        MalfAiModule.BorgHack => "malf-ai-major-ui-borg",
        MalfAiModule.Occupation => "malf-ai-major-ui-occupation",
        _ => throw new ArgumentOutOfRangeException(nameof(module)),
    };

    private void ResetMajorChoices()
    {
        MajorHeader.Text = Loc.GetString("malf-ai-major-ui-header");
        MajorScan.Text = Loc.GetString("malf-ai-major-ui-scan");
        MajorOperation.Clear();
        foreach (var module in new[] { MalfAiModule.DeviceIsolation, MalfAiModule.SectorIsolation,
                     MalfAiModule.SectorSilence, MalfAiModule.Bastion, MalfAiModule.BorgHack })
            MajorOperation.AddItem(Loc.GetString(MajorKey(module)), (int) module);
        _occupationListed = _state?.Operations.Exists(x => x.Module == MalfAiModule.Occupation) == true;
        if (_occupationListed)
            MajorOperation.AddItem(Loc.GetString(MajorKey(MalfAiModule.Occupation)), (int) MalfAiModule.Occupation);
        else if (_majorModule == MalfAiModule.Occupation)
            _majorModule = MalfAiModule.DeviceIsolation;
        MajorOperation.SelectId((int) _majorModule);
        ConfigureOptionButtons(MajorOperation);
        MajorDevice.Clear();
    }

    private void RefreshMajorControls(MalfAiState state, bool hasSelection)
    {
        if (_occupationListed != state.Operations.Exists(x => x.Module == MalfAiModule.Occupation))
            ResetMajorChoices();
        MajorPanel.Visible = state.Operations.Count > 0 && IsSpecialized() && !state.Completed;
        if (!MajorPanel.Visible)
        {
            MajorOperation.ToolTip = null;
            MajorDevice.ToolTip = null;
            SetReason(MajorDeviceDetails, null);
            return;
        }
        MajorOperation.ToolTip = Loc.GetString(MajorKey(_majorModule));
        var operation = state.Operations.Find(x => x.Module == _majorModule);
        var isDevice = _majorModule == MalfAiModule.DeviceIsolation;
        var isOccupation = _majorModule == MalfAiModule.Occupation;
        var hasScan = hasSelection && state.DeviceSector == _selectedApc;
        var devices = hasScan ? state.Devices : null;
        if (_majorSector != _selectedApc || MajorDevice.ItemCount == 0 ||
            (devices == null ? _majorDevices.Count != 0 : !_majorDevices.SequenceEqual(devices)))
        {
            var preferred = _majorSector == _selectedApc ? _majorDevice : null;
            _majorSector = _selectedApc;
            _majorDevice = null;
            _majorDevices = devices == null ? new() : new(devices);
            MajorDevice.Clear();
            MajorDevice.AddItem(Loc.GetString("malf-ai-major-ui-select-device"), 0);
            var index = 0;
            for (var i = 0; i < _majorDevices.Count; i++)
            {
                var item = _majorDevices[i];
                var name = Loc.GetString("malf-ai-major-ui-device-id", ("name", item.Name), ("id", item.Id.ToString()));
                MajorDevice.AddItem(name, i + 1);
                MajorDevice.SetItemMetadata(i + 1, name);
                if (preferred != item.Id)
                    continue;
                _majorDevice = item.Id;
                index = i + 1;
            }
            MajorDevice.SelectId(index);
            ConfigureOptionButtons(MajorDevice);
        }

        MajorScan.Visible = isDevice || isOccupation;
        MajorScan.Disabled = !hasSelection || isOccupation && !state.OccupationCanStart;
        MajorScan.Text = Loc.GetString(isOccupation ? "malf-ai-major-ui-occupation-check" : "malf-ai-major-ui-scan");
        MajorDevice.Visible = isDevice && hasScan && _majorDevices.Count > 0;
        MajorDevice.ToolTip = MajorDevice.Visible ? MajorDevice.SelectedMetadata as string : null;
        SetReason(MajorDeviceDetails, MajorDevice.ToolTip);
        SetReason(MajorWarning, isOccupation && state.OccupationStage == 0
            ? Loc.GetString("malf-ai-major-ui-occupation-alert")
            : null);
        SetRichText(MajorHint, Loc.GetString(MajorKey(_majorModule) + "-hint") + "\n" +
            Loc.GetString("malf-ai-major-ui-stats", ("links", operation.Links), ("seconds", operation.Duration),
                ("cooldown", operation.Cooldown)) + (isOccupation
                ? "\n" + Loc.GetString("malf-ai-major-ui-occupation-warmup", ("seconds", state.OccupationWarmup))
                : string.Empty) + MajorPreviewDetails(state, hasScan, isDevice, isOccupation));
        MajorExecute.Text = Loc.GetString("malf-ai-major-ui-activate", ("cost", operation.Cpu));
        string? reason = isOccupation && state.OccupationStage > 0
            ? Loc.GetString(state.OccupationStage == 1
                    ? "malf-ai-major-ui-occupation-preparing"
                    : "malf-ai-major-ui-occupation-active",
                ("seconds", state.OccupationSeconds),
                ("sector", state.OccupationAnchor is { } anchor ? GetSectorDisplayName(anchor) : "—"))
            : !hasSelection ? Loc.GetString("malf-ai-ui-actions-no-sector")
            : isOccupation && state.Finalizing ? Loc.GetString("malf-ai-major-ui-occupation-finale")
            : _majorModule == MalfAiModule.BorgHack && (state.BorgPending || state.BorgLinked)
                ? Loc.GetString("malf-ai-major-borg-conflict")
            : _majorModule == MalfAiModule.BorgHack && state.BorgHackStage > 0
                ? Loc.GetString(state.BorgHackStage == 1 ? "malf-ai-major-ui-writing" : "malf-ai-major-ui-directive",
                    ("seconds", state.BorgHackSeconds))
            : _majorModule == MalfAiModule.Bastion && state.BastionRemaining > 0
                ? Loc.GetString("malf-ai-major-ui-shield", ("seconds", state.BastionRemaining))
            : state.LiveLinks < operation.Links
                ? Loc.GetString("malf-ai-major-ui-links", ("current", state.LiveLinks), ("needed", operation.Links))
            : operation.Remaining > 0 ? Loc.GetString("malf-ai-major-ui-cooldown", ("seconds", operation.Remaining))
            : state.Cpu < operation.Cpu ? GetAbilityReason(true, 0, state.Cpu, operation.Cpu)
            : isOccupation && !state.OccupationCanStart ? Loc.GetString("malf-ai-major-ui-occupation-unavailable")
            : isOccupation && state.OccupationPreviewApc != _selectedApc
                ? Loc.GetString("malf-ai-major-ui-occupation-check-first")
            : isOccupation && (!state.OccupationTargetReady || state.OccupationDevices.Count == 0 || state.OccupationSources.Length == 0)
                ? Loc.GetString("malf-ai-major-ui-occupation-target-invalid")
            : isDevice && !hasScan ? Loc.GetString("malf-ai-major-ui-scan-first")
            : isDevice && (state.DeviceSources.Length == 0 || state.DevicePreviewId == Guid.Empty)
                ? Loc.GetString("malf-ai-major-ui-domain-unavailable")
            : isDevice && _majorDevices.Count == 0 ? Loc.GetString("malf-ai-major-ui-no-devices")
            : isDevice && _majorDevice == null ? Loc.GetString("malf-ai-major-ui-select-device")
            : null;
        MajorExecute.Disabled = reason != null || operation.Module != _majorModule;
        SetReason(MajorStatus, reason);
    }

    private string MajorPreviewDetails(MalfAiState state, bool hasScan, bool isDevice, bool isOccupation)
    {
        if (isDevice && hasScan && state.DeviceSources.Length > 0)
            return "\n" + MajorSourceDescription(state.DeviceSources);

        if (!isOccupation || state.OccupationPreviewApc != _selectedApc ||
            !state.OccupationTargetReady || state.OccupationStage > 0)
            return string.Empty;

        var devices = string.Join("\n", state.OccupationDevices.Select(device =>
            Loc.GetString("malf-ai-major-ui-device-id", ("name", device.Name),
                ("id", device.Id.ToString()))));
        return "\n" + MajorSourceDescription(state.OccupationSources) + "\n" +
               Loc.GetString("malf-ai-major-ui-occupation-plan", ("count", state.OccupationDevices.Count)) + "\n" + devices;
    }

    private static string MajorSourceDescription(NetEntity[] sources) =>
        Loc.GetString("malf-ai-major-ui-sources", ("count", sources.Length),
            ("ids", string.Join(", ", sources.Select(id => "#" + id))));
}
