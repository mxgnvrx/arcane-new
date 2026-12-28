using System.Globalization;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Client.Localizations;
using Content.Client.UserInterface.Controls;

namespace Content.Arcane.Client.Silicons.MalfAi;

[GenerateTypedNameReferences]
public sealed partial class MalfAiBorgWindow : FancyWindow
{
    [Dependency] private DynamicLocalizationManager _localization = default!;

    public event Action<bool, bool, int>? Respond;

    private MalfAiBorgState? _state;
    private int _submittedRevision;

    public MalfAiBorgWindow()
    {
        RobustXamlLoader.Load(this);
        IoCManager.InjectDependencies(this);
        AcceptButton.OnPressed += _ =>
        {
            if (!AcceptButton.Disabled)
                SubmitResponse(true, forLinked: false);
        };
        DeclineButton.OnPressed += _ =>
        {
            if (!DeclineButton.Disabled)
                SubmitResponse(false, forLinked: false);
        };
        LeaveButton.OnPressed += _ =>
        {
            if (!LeaveButton.Disabled)
                SubmitResponse(false, forLinked: true);
        };
    }

    private void SubmitResponse(bool accept, bool forLinked)
    {
        if (Disposed || _state is not { Valid: true } state || state.Linked != forLinked ||
            _submittedRevision == state.Revision)
            return;

        if (state.Linked && accept)
            return;

        _submittedRevision = state.Revision;
        Refresh();
        Respond?.Invoke(accept, state.Linked, state.Revision);
    }

    protected override void EnteredTree()
    {
        base.EnteredTree();
        _localization.CultureChanged += OnCultureChanged;
        Refresh();
    }

    protected override void ExitedTree()
    {
        _localization.CultureChanged -= OnCultureChanged;
        base.ExitedTree();
    }

    private void OnCultureChanged(CultureInfo before, CultureInfo after)
    {
        if (Disposed)
            return;

        Refresh();
    }

    public void UpdateState(MalfAiBorgState state)
    {
        if (Disposed)
            return;

        if (state.Valid && _submittedRevision != 0 && _submittedRevision != state.Revision)
            _submittedRevision = 0;

        _state = state;
        Refresh();
    }

    private void Refresh()
    {
        if (Disposed)
            return;

        Title = Loc.GetString("malf-ai-borg-window-title");
        OfferHeading.Text = Loc.GetString("malf-ai-borg-offer-heading");
        OfferBody.Text = Loc.GetString("malf-ai-borg-offer-body");
        OfferTerms.Text = Loc.GetString("malf-ai-borg-offer-terms");
        AcceptButton.Text = Loc.GetString("malf-ai-borg-accept");
        DeclineButton.Text = Loc.GetString("malf-ai-borg-decline");
        DirectiveHeading.Text = Loc.GetString("malf-ai-borg-directive-heading");
        DirectiveText.Text = Loc.GetString("malf-ai-borg-directive-text");
        LinkedDetails.Text = Loc.GetString("malf-ai-borg-linked-details");
        LinkedCloseNote.Text = Loc.GetString("malf-ai-borg-linked-close-note");
        Unavailable.Visible = _state is { Valid: false };
        if (Unavailable.Visible)
            Unavailable.Text = Loc.GetString("malf-ai-ui-borg-unavailable");

        if (_state is not { Valid: true } state)
        {
            OfferSection.Visible = false;
            LinkedSection.Visible = false;
            AcceptButton.Disabled = true;
            DeclineButton.Disabled = true;
            LeaveButton.Disabled = true;
            return;
        }

        var submitting = _submittedRevision == state.Revision;
        OfferSection.Visible = !state.Linked;
        LinkedSection.Visible = state.Linked;

        if (!state.Linked)
        {
            OfferTimer.Text = submitting
                ? Loc.GetString("malf-ai-borg-submitting")
                : state.Remaining > 0
                    ? Loc.GetString("malf-ai-borg-offer-timer", ("seconds", state.Remaining))
                    : Loc.GetString("malf-ai-borg-offer-expiring");
            AcceptButton.Disabled = submitting;
            DeclineButton.Disabled = submitting;
            LeaveButton.Disabled = true;
            return;
        }

        LeaveButton.Text = Loc.GetString(submitting ? "malf-ai-borg-submitting" : "malf-ai-borg-leave");
        LeaveButton.Disabled = submitting;
        AcceptButton.Disabled = true;
        DeclineButton.Disabled = true;
    }
}
