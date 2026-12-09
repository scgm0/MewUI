using global::Android.Text;
using global::Android.Views;
using global::Android.Views.InputMethods;

using Java.Lang;

namespace Aprillz.MewUI.Platform.Android;

/// <summary>
/// The soft keyboard's view of the focused control. Nothing is mirrored into an editable of its own:
/// every call reads and edits the control through <see cref="AndroidWindowBackend"/>, so what the
/// keyboard sees is the text the control draws, and what it commits lands in the control's undo history.
/// </summary>
internal sealed class AndroidInputConnection : BaseInputConnection
{
    private readonly AndroidSurfaceView _view;
    private readonly AndroidWindowBackend _backend;

    internal AndroidInputConnection(AndroidSurfaceView view, AndroidWindowBackend backend)
        : base(view, false)
    {
        _view = view;
        _backend = backend;
    }

    // ---- composition -------------------------------------------------------------------------

    public override bool SetComposingText(ICharSequence? text, int newCursorPosition)
        => Composing(text?.ToString());

    private bool Composing(string? text)
    {
        // The control composes at the caret: the first pre-edit starts a composition there, and every
        // later one replaces what the previous showed.
        if (!_backend.IsComposing)
        {
            _backend.CompositionStart();
        }

        _backend.CompositionUpdate(text ?? string.Empty);
        return true;
    }

    public override bool SetComposingRegion(int start, int end)
    {
        // A region over text already in the document is reconversion, which the control cannot show as
        // a pre-edit. The keyboard is told it worked; the text stays as it is.
        return true;
    }

    public override bool CommitText(ICharSequence? text, int newCursorPosition)
        => Commit(text?.ToString());

    private bool Commit(string? text)
    {
        string value = text ?? string.Empty;

        // Ending the composition with the result is what commits it: the control replaces the pre-edit
        // with the result and keeps that in undo history as one edit.
        if (_backend.IsComposing)
        {
            _backend.CompositionEnd(value);
        }
        else
        {
            _backend.TextInput(value);
        }

        return true;
    }

    public override bool FinishComposingText()
    {
        _backend.CommitActiveComposition();
        return true;
    }

    public override void CloseConnection()
    {
        _backend.CommitActiveComposition();
        base.CloseConnection();
    }

    // ---- deletion ----------------------------------------------------------------------------

    public override bool DeleteSurroundingText(int beforeLength, int afterLength)
    {
        _backend.DeleteSurrounding(beforeLength, afterLength);
        return true;
    }

    public override bool DeleteSurroundingTextInCodePoints(int beforeLength, int afterLength)
    {
        _backend.DeleteSurroundingCodePoints(beforeLength, afterLength);
        return true;
    }

    // ---- reading the document ----------------------------------------------------------------

    public override ICharSequence? GetTextBeforeCursorFormatted(int length, GetTextFlags flags)
        => ToCharSequence(_backend.TextBeforeCursor(length));

    public override ICharSequence? GetTextAfterCursorFormatted(int length, GetTextFlags flags)
        => ToCharSequence(_backend.TextAfterCursor(length));

    public override ICharSequence? GetSelectedTextFormatted(GetTextFlags flags)
        => ToCharSequence(_backend.SelectedText());

    public override CapitalizationMode GetCursorCapsMode(CapitalizationMode reqModes)
        => _backend.CursorCapsMode();

    public override bool SetSelection(int start, int end)
    {
        _backend.SetSelection(start, end);
        return true;
    }

    // ---- keys and actions --------------------------------------------------------------------

    public override bool SendKeyEvent(KeyEvent? e)
    {
        if (e == null)
        {
            return false;
        }

        return e.Action == KeyEventActions.Down ? _backend.KeyDown(e) : _backend.KeyUp(e);
    }

    public override bool PerformEditorAction(ImeAction actionCode)
    {
        switch (actionCode)
        {
            case ImeAction.Next:
                return _backend.SendKey(Key.Tab);

            case ImeAction.Previous:
                return _backend.SendKey(Key.Tab, ModifierKeys.Shift);

            case ImeAction.None:
            case ImeAction.Unspecified:
                return _backend.SendKey(Key.Enter);

            default:
                // Done, Go, Send, Search: the text is already in the control, so the action only says
                // the keyboard is finished with it.
                _backend.CommitActiveComposition();
                _view.HideKeyboard();
                return true;
        }
    }

    public override bool RequestCursorUpdates(int cursorUpdateMode)
    {
        // The caret is drawn by the control and pushed every frame while the keyboard is up, so there
        // is nothing to schedule; one report now answers an immediate request.
        _view.ReportCursorAnchor();
        return true;
    }

    private static ICharSequence? ToCharSequence(string? text)
        => text == null ? null : new Java.Lang.String(text);
}
