using System.Diagnostics.CodeAnalysis;

using global::Android.Text;
using global::Android.Views;

using Aprillz.MewUI.Input;
using Aprillz.MewUI.Platform;
using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.Platform.Android;

/// <summary>
/// The single top-level window of an Android host. It owns the surface the graphics backend draws
/// into, translates <c>MotionEvent</c> into the framework's pointer router, and lays the window out
/// for the current surface size before every frame.
/// </summary>
internal sealed class AndroidWindowBackend : IWindowBackend
{
    private readonly AndroidPlatformHost _host;
    private bool _disposed;
    private bool _shown = true;

    // What the cached GL window resources were made for. The factory keys them by window handle, and a
    // rotation keeps the handle: without this the frame keeps being drawn into a surface the size of the
    // screen's last orientation, and half the screen is never painted.
    private nint _resourcesHandle;
    private PlatformDisplayIdentity _resourcesIdentity;
    private int _resourcesPixelWidth;
    private int _resourcesPixelHeight;
    private double _resourcesScale;

    internal AndroidWindowBackend(AndroidPlatformHost host, Window window)
    {
        _host = host;
        Window = window;
        Surface = new AndroidWindowSurface();

        // A phone window loses what it shows whenever it goes to the background or the system recreates the
        // surface: the buffer it was drawing into is gone by the time the app comes back. Saying so is what lets
        // the framework stop trusting the last frame and paint the whole of the next one - without it the app
        // comes back to whatever part of the screen the redraw happened to cover, and the rest is black.
        Window.PlatformReportsLostFrames = true;
    }

    /// <summary>The window lost what it showed; the next frame has to cover all of it.</summary>
    internal void NoteSurfaceLost()
    {
        Window.NotePresentedFrameLost();
        NeedsRender = true;
    }

    internal Window Window { get; }

    internal AndroidWindowSurface Surface { get; }

    internal bool NeedsRender { get; private set; } = true;

    internal void MarkNeedsRender() => NeedsRender = true;

    // ---- IWindowBackend ----------------------------------------------------------------------

    public nint Handle => Surface.Handle;

    public void CreateSurface()
    {
        Window.SetDpi(DpiOf(Surface.DpiScale));
        NeedsRender = true;
    }

    public void PresentSurface()
    {
        _shown = true;
        NeedsRender = true;
        RenderFrame();
    }

    public void Hide() => _shown = false;

    public void Close() => Application.Shutdown();

    public void SetResizable(bool resizable) { }

    public void Invalidate(bool erase) => NeedsRender = true;

    public void SetTitle(string title) { }

    public void SetIcon(IconSource? icon) { }

    public void SetClientSize(double widthDip, double heightDip) { }

    public Point GetPosition() => default;

    public void SetPosition(double leftDip, double topDip) { }

    public void SetPositionPx(int leftPx, int topPx) { }

    public void CaptureMouse() { }

    public void ReleaseMouseCapture() { }

    public Point ClientToScreen(Point clientPointDip) => clientPointDip;

    public Point ScreenToClient(Point screenPointPx) => screenPointPx;

    public void EnsureTheme(bool isDark) { }

    public void CenterOnOwner() { }

    public void Activate() => Window.SetIsActive(true);

    public void SetOwner(nint ownerHandle) { }

    public void SetEnabled(bool enabled) { }

    public void SetOpacity(double opacity) { }

    public void SetAllowsTransparency(bool allowsTransparency) { }

    public void SetCursor(CursorType cursorType) { }

    public void SetImeMode(ImeMode mode) { }

    /// <summary>Drops the pre-edit the control is showing; a keyboard that goes away mid-composition leaves nothing behind.</summary>
    public void CancelImeComposition() => CompositionEnd(string.Empty);

    // ---- frames ------------------------------------------------------------------------------

    /// <summary>Sizes the window to the surface and draws one frame.</summary>
    internal void RenderFrame()
    {
        if (_disposed || !_shown || Surface.Handle == 0 || Surface.PixelWidth <= 0 || Surface.PixelHeight <= 0)
        {
            return;
        }

        DropStaleWindowResources();

        double scale = Surface.DpiScale > 0 ? Surface.DpiScale : 1;
        uint dpi = DpiOf(scale);
        bool resized = false;
        if (Window.Dpi != dpi)
        {
            Window.SetDpi(dpi);
            resized = true;
        }

        double widthDip = Surface.PixelWidth / scale;
        double heightDip = Surface.PixelHeight / scale;
        var old = Window.ClientSize;
        if (Math.Abs(old.Width - widthDip) > 0.01 || Math.Abs(old.Height - heightDip) > 0.01)
        {
            Window.SetClientSizeDip(widthDip, heightDip);
            Window.InvalidateSizingTransaction();
            resized = true;
        }

        if (resized)
        {
            NeedsRender = true;
        }

        NeedsRender = false;
        Window.PerformLayout();
        Window.RenderFrame(Surface);
    }

    /// <summary>
    /// Drops the GL resources the factory keeps for the last shape of this window. They are cached by window
    /// handle, and rotating the screen keeps the handle while the surface turns 90 degrees and changes size:
    /// the kept EGL window surface is then the size of the old orientation, the frame covers only part of the
    /// screen and the rest shows whatever was there before. A surface that came back from the background is
    /// the same story - the handle can be the same address while the buffer behind it is a new one.
    /// </summary>
    private void DropStaleWindowResources()
    {
        if (Surface.Handle == 0)
        {
            return;
        }

        nint handle = Surface.Handle;
        PlatformDisplayIdentity identity = Surface.DisplayIdentity;
        bool same = handle == _resourcesHandle
            && identity == _resourcesIdentity
            && Surface.PixelWidth == _resourcesPixelWidth
            && Surface.PixelHeight == _resourcesPixelHeight
            && Math.Abs(Surface.DpiScale - _resourcesScale) <= 0.001;

        nint previousHandle = _resourcesHandle;
        _resourcesHandle = handle;
        _resourcesIdentity = identity;
        _resourcesPixelWidth = Surface.PixelWidth;
        _resourcesPixelHeight = Surface.PixelHeight;
        _resourcesScale = Surface.DpiScale;

        if (same || Application.Current?.GraphicsFactory is not IWindowResourceReleaser releaser)
        {
            return;
        }

        // The window's own render context is dropped by the framework when the surface it was made for
        // changes; this disposes what the factory keeps behind it, so the next context is built for the
        // surface this window has now. A window that comes back at another address leaves its old entry
        // behind unless it is released by the address it was cached under.
        if (previousHandle != 0)
        {
            releaser.ReleaseWindowResources(previousHandle);
        }

        if (handle != previousHandle)
        {
            releaser.ReleaseWindowResources(handle);
        }
    }

    private static uint DpiOf(double scale) => (uint)Math.Max(96, Math.Round((scale > 0 ? scale : 1) * 96));

    // ---- input -------------------------------------------------------------------------------

    internal void PointerDown(MotionEvent e, int index)
    {
        int id = e.GetPointerId(index);
        var point = ToDip(e, index);
        WindowInputRouter.PointerDown(Window, id, PointerTypeOf(e, index), point, point, Timestamp(), ModifierKeys.None);
        NeedsRender = true;
    }

    internal void PointerMove(MotionEvent e, int index)
    {
        int id = e.GetPointerId(index);
        var point = ToDip(e, index);
        WindowInputRouter.PointerMove(Window, id, PointerTypeOf(e, index), point, point, Timestamp(), ModifierKeys.None);
    }

    internal void PointerUp(MotionEvent e, int index)
    {
        int id = e.GetPointerId(index);
        var point = ToDip(e, index);
        WindowInputRouter.PointerUp(Window, id, PointerTypeOf(e, index), point, point, Timestamp(), ModifierKeys.None);
        NeedsRender = true;
    }

    internal void CancelPointers()
    {
        WindowInputRouter.PointerCancel(Window);
        NeedsRender = true;
    }

    internal void Hover(MotionEvent e)
    {
        var point = ToDip(e, 0);
        WindowInputRouter.MouseMove(Window, point, point, false, false, false);
        NeedsRender = true;
    }

    private Point ToDip(MotionEvent e, int index)
    {
        double scale = Surface.DpiScale > 0 ? Surface.DpiScale : 1;
        return new Point(e.GetX(index) / scale, e.GetY(index) / scale);
    }

    private static PointerType PointerTypeOf(MotionEvent e, int index) => e.GetToolType(index) switch
    {
        MotionEventToolType.Stylus => PointerType.Pen,
        MotionEventToolType.Mouse => PointerType.Mouse,
        _ => PointerType.Touch,
    };

    private static long Timestamp() => System.Diagnostics.Stopwatch.GetTimestamp();

    // ---- text input --------------------------------------------------------------------------

    /// <summary>True while a control that takes typed text holds focus; the soft keyboard follows it.</summary>
    internal bool WantsTextInput()
        => !_disposed && _shown && Window.FocusManager.FocusedElement is ITextInputClient;

    /// <summary>True while the focused control shows an IME pre-edit.</summary>
    internal bool IsComposing
        => !_disposed && _shown && Window.FocusManager.FocusedElement is ITextCompositionClient { IsComposing: true };

    internal bool TryGetEditor([NotNullWhen(true)] out ITextCompositionEditor? editor)
    {
        editor = _disposed || !_shown ? null : Window.FocusManager.FocusedElement as ITextCompositionEditor;
        return editor != null;
    }

    /// <summary>Reports the caret in window coordinates (DIPs); false when nothing holds one.</summary>
    internal bool TryGetCaretRect(out double x, out double y, out double height)
    {
        x = 0;
        y = 0;
        height = 0;
        if (_disposed || !_shown || Window.FocusManager.FocusedElement is not ITextCompositionClient client)
        {
            return false;
        }

        int caretIndex = client is ITextCompositionEditor editor ? editor.CaretPosition : client.CompositionStartIndex;
        var rect = client.GetCharRectInWindow(caretIndex);
        x = rect.X;
        y = rect.Y;

        // Layout may not have run for the control yet, and a target with no height would let the
        // candidate list land on top of the line it belongs to instead of below it.
        height = rect.Height > 0 ? rect.Height : DefaultCaretHeightDip;
        return true;
    }

    internal void CompositionStart()
    {
        if (_disposed || !_shown)
        {
            return;
        }

        var args = new TextCompositionEventArgs();
        Window.RaisePreviewTextCompositionStart(args);
        if (!args.Handled && Window.FocusManager.FocusedElement is ITextCompositionClient client)
        {
            client.HandleTextCompositionStart(args);
        }

        NeedsRender = true;
    }

    internal void CompositionUpdate(string text)
    {
        if (_disposed || !_shown)
        {
            return;
        }

        var args = new TextCompositionEventArgs(text);
        Window.RaisePreviewTextCompositionUpdate(args);
        if (!args.Handled && Window.FocusManager.FocusedElement is ITextCompositionClient client)
        {
            client.HandleTextCompositionUpdate(args);
        }

        NeedsRender = true;
    }

    internal void CompositionEnd(string text)
    {
        if (_disposed || !_shown)
        {
            return;
        }

        var args = new TextCompositionEventArgs(text);
        Window.RaisePreviewTextCompositionEnd(args);
        if (!args.Handled && Window.FocusManager.FocusedElement is ITextCompositionClient client)
        {
            client.HandleTextCompositionEnd(args);
        }

        NeedsRender = true;
    }

    internal bool TextInput(string text)
    {
        if (_disposed || !_shown || string.IsNullOrEmpty(text))
        {
            return false;
        }

        var args = new TextInputEventArgs(text);
        WindowInputRouter.TextInput(Window, args);
        NeedsRender = true;
        return args.Handled;
    }

    /// <summary>Commits whatever pre-edit the control is showing, keeping it in the document and in undo history.</summary>
    internal void CommitActiveComposition()
    {
        if (_disposed || !_shown)
        {
            return;
        }

        if (Window.FocusManager.FocusedElement is ITextCompositionEditor editor)
        {
            editor.CommitActiveComposition();
        }
        else if (Window.FocusManager.FocusedElement is ITextCompositionClient { IsComposing: true })
        {
            CompositionEnd(string.Empty);
        }

        NeedsRender = true;
    }

    /// <summary>Deletes what the keyboard asks for around the caret, through the control's own backspace.</summary>
    internal void DeleteSurrounding(int beforeLength, int afterLength)
    {
        if (!TryGetEditor(out var editor) || (beforeLength <= 0 && afterLength <= 0))
        {
            return;
        }

        var (start, end) = editor.SelectionRange;
        int from = Math.Clamp(Math.Min(start, end) - beforeLength, 0, editor.TextLength);
        int to = Math.Clamp(Math.Max(start, end) + afterLength, from, editor.TextLength);
        DeleteRange(editor, from, to);
    }

    /// <summary>The same, counted in code points: a surrogate pair is one character to the keyboard.</summary>
    internal void DeleteSurroundingCodePoints(int beforeLength, int afterLength)
    {
        if (!TryGetEditor(out var editor) || (beforeLength <= 0 && afterLength <= 0))
        {
            return;
        }

        var (start, end) = editor.SelectionRange;
        int from = Math.Min(start, end);
        int to = Math.Max(start, end);
        for (int index = 0; index < beforeLength && from > 0; index++)
        {
            from = PreviousCodePointBoundary(editor, from);
        }

        for (int index = 0; index < afterLength && to < editor.TextLength; index++)
        {
            to = NextCodePointBoundary(editor, to);
        }

        DeleteRange(editor, from, to);
    }

    /// <summary>
    /// A backspace over a selection removes exactly that range and is one undo step, so the range is
    /// selected and the key pressed rather than the document edited from here.
    /// </summary>
    private void DeleteRange(ITextCompositionEditor editor, int from, int to)
    {
        if (to <= from)
        {
            return;
        }

        editor.SetSelectionRangeForPlatform(from, to);
        SendKey(Key.Backspace);
    }

    private static int PreviousCodePointBoundary(ITextCompositionEditor editor, int index)
    {
        if (index <= 0)
        {
            return 0;
        }

        char low = editor.GetTextSubstring(index - 1, 1)[0];
        if (char.IsLowSurrogate(low) && index >= 2 && char.IsHighSurrogate(editor.GetTextSubstring(index - 2, 1)[0]))
        {
            return index - 2;
        }

        return index - 1;
    }

    private static int NextCodePointBoundary(ITextCompositionEditor editor, int index)
    {
        if (index >= editor.TextLength)
        {
            return editor.TextLength;
        }

        char high = editor.GetTextSubstring(index, 1)[0];
        if (char.IsHighSurrogate(high) && index + 1 < editor.TextLength
            && char.IsLowSurrogate(editor.GetTextSubstring(index + 1, 1)[0]))
        {
            return index + 2;
        }

        return index + 1;
    }

    internal string? TextBeforeCursor(int length)
    {
        if (!TryGetEditor(out var editor))
        {
            return null;
        }

        var (start, end) = editor.SelectionRange;
        int caret = Math.Min(start, end);
        int from = Math.Max(0, caret - Math.Max(0, length));
        return editor.GetTextSubstring(from, caret - from);
    }

    internal string? TextAfterCursor(int length)
    {
        if (!TryGetEditor(out var editor))
        {
            return null;
        }

        var (start, end) = editor.SelectionRange;
        int caret = Math.Max(start, end);
        int count = Math.Min(Math.Max(0, length), editor.TextLength - caret);
        return count <= 0 ? string.Empty : editor.GetTextSubstring(caret, count);
    }

    internal string? SelectedText()
    {
        if (!TryGetEditor(out var editor))
        {
            return null;
        }

        var (start, end) = editor.SelectionRange;
        int from = Math.Min(start, end);
        int to = Math.Max(start, end);
        return to > from ? editor.GetTextSubstring(from, to - from) : string.Empty;
    }

    /// <summary>What the keyboard should capitalise at the caret: the start of a line, or a sentence start.</summary>
    internal CapitalizationMode CursorCapsMode()
    {
        if (!TryGetEditor(out var editor))
        {
            return default;
        }

        var (start, end) = editor.SelectionRange;
        int caret = Math.Min(start, end);

        // Only the caret's own line matters, and only its last stretch.
        int from = Math.Max(0, caret - 64);
        string before = caret > from ? editor.GetTextSubstring(from, caret - from) : string.Empty;
        string line = before[(before.LastIndexOf('\n') + 1)..].TrimStart();
        if (line.Length == 0)
        {
            return CapitalizationMode.Sentences;
        }

        return line[^1] is '.' or '!' or '?' or '。' or '！' or '？'
            ? CapitalizationMode.Sentences
            : default;
    }

    internal void SetSelection(int start, int end)
    {
        if (!TryGetEditor(out var editor))
        {
            return;
        }

        editor.SetSelectionRangeForPlatform(
            Math.Clamp(start, 0, editor.TextLength),
            Math.Clamp(end, 0, editor.TextLength));
        NeedsRender = true;
    }

    // ---- keys --------------------------------------------------------------------------------

    internal bool KeyDown(global::Android.Views.KeyEvent e)
    {
        if (_disposed || !_shown)
        {
            return false;
        }

        var args = ToKeyArgs(e, e.RepeatCount > 0);
        WindowInputRouter.KeyDown(Window, args);
        bool handled = args.Handled;

        // Android reports a typed character as a key event and never as text input, and a control
        // inserts what TextInput delivers - so the key's own text goes through the same door.
        if (!handled && !IsComposing && args.KeySymbol is { Length: > 0 } symbol
            && (args.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Meta)) == 0)
        {
            handled = TextInput(symbol);
        }

        NeedsRender = true;
        return handled;
    }

    internal bool KeyUp(global::Android.Views.KeyEvent e)
    {
        if (_disposed || !_shown)
        {
            return false;
        }

        var args = ToKeyArgs(e, isRepeat: false);
        WindowInputRouter.KeyUp(Window, args);
        NeedsRender = true;
        return args.Handled;
    }

    /// <summary>Routes a key the platform has no event for, such as an IME action standing in for one.</summary>
    internal bool SendKey(Key key, ModifierKeys modifiers = ModifierKeys.None)
    {
        if (_disposed || !_shown)
        {
            return false;
        }

        var down = new KeyEventArgs(key, 0, modifiers);
        WindowInputRouter.KeyDown(Window, down);
        WindowInputRouter.KeyUp(Window, new KeyEventArgs(key, 0, modifiers));
        NeedsRender = true;
        return down.Handled;
    }

    private static KeyEventArgs ToKeyArgs(global::Android.Views.KeyEvent e, bool isRepeat)
    {
        ModifierKeys modifiers = ModifierKeys.None;
        if (e.IsShiftPressed)
        {
            modifiers |= ModifierKeys.Shift;
        }

        if (e.IsCtrlPressed)
        {
            modifiers |= ModifierKeys.Control;
        }

        if (e.IsAltPressed)
        {
            modifiers |= ModifierKeys.Alt;
        }

        if (e.IsMetaPressed)
        {
            modifiers |= ModifierKeys.Meta;
        }

        int unicode = e.UnicodeChar;
        string? symbol = unicode > 0 ? char.ConvertFromUtf32(unicode) : null;
        return new KeyEventArgs(MapKey(e.KeyCode), (int)e.KeyCode, modifiers, isRepeat)
        {
            KeySymbol = symbol,
            BaseKeySymbol = symbol,
        };
    }

    private static Key MapKey(Keycode code)
    {
        // The letter, digit, numpad and function ranges are contiguous on both sides.
        if (code >= Keycode.A && code <= Keycode.Z)
        {
            return Key.A + (code - Keycode.A);
        }

        if (code >= Keycode.Num0 && code <= Keycode.Num9)
        {
            return Key.D0 + (code - Keycode.Num0);
        }

        if (code >= Keycode.Numpad0 && code <= Keycode.Numpad9)
        {
            return Key.NumPad0 + (code - Keycode.Numpad0);
        }

        if (code >= Keycode.F1 && code <= Keycode.F12)
        {
            return Key.F1 + (code - Keycode.F1);
        }

        return code switch
        {
            Keycode.Del => Key.Backspace,
            Keycode.ForwardDel => Key.Delete,
            Keycode.Enter or Keycode.NumpadEnter => Key.Enter,
            Keycode.Tab => Key.Tab,
            Keycode.Escape => Key.Escape,
            Keycode.Space => Key.Space,
            Keycode.DpadLeft => Key.Left,
            Keycode.DpadUp => Key.Up,
            Keycode.DpadRight => Key.Right,
            Keycode.DpadDown => Key.Down,
            Keycode.MoveHome => Key.Home,
            Keycode.MoveEnd => Key.End,
            Keycode.PageUp => Key.PageUp,
            Keycode.PageDown => Key.PageDown,
            Keycode.Insert => Key.Insert,
            Keycode.NumpadAdd => Key.Add,
            Keycode.NumpadSubtract => Key.Subtract,
            Keycode.NumpadMultiply => Key.Multiply,
            Keycode.NumpadDivide => Key.Divide,
            Keycode.NumpadDot => Key.Decimal,
            Keycode.Comma => Key.Comma,
            Keycode.Period => Key.Period,
            Keycode.Slash => Key.Slash,
            Keycode.Semicolon => Key.Semicolon,
            Keycode.Apostrophe => Key.Quote,
            Keycode.Minus => Key.Minus,
            Keycode.Equals => Key.Equal,
            Keycode.LeftBracket => Key.BracketLeft,
            Keycode.RightBracket => Key.BracketRight,
            Keycode.Backslash => Key.Backslash,
            Keycode.Grave => Key.Backquote,
            _ => Key.None,
        };
    }

    private const double DefaultCaretHeightDip = 16;

    public void Dispose() => _disposed = true;
}
