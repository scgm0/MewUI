using global::Android.Content;
using global::Android.Runtime;
using global::Android.Views;
using global::Android.Views.InputMethods;

using Aprillz.MewUI.Native;

namespace Aprillz.MewUI.Platform.Android;

/// <summary>
/// The single view of the application. It hands the Java <c>Surface</c> to the platform host as an
/// <c>ANativeWindow*</c>, reports the surface coming and going, and forwards touch and hover.
/// </summary>
internal sealed class AndroidSurfaceView : SurfaceView, ISurfaceHolderCallback2
{
    private readonly AndroidPlatformHost _host;
    private nint _window;
    private float _anchorX = float.NaN;
    private float _anchorY;
    private float _anchorBottom;
    private int _anchorSelStart = -1;
    private int _anchorSelEnd = -1;

    public AndroidSurfaceView(Context context, AndroidPlatformHost host) : base(context)
    {
        _host = host;
        Holder?.AddCallback(this);
        Holder?.SetFormat(global::Android.Graphics.Format.Rgba8888);
        Focusable = true;
        FocusableInTouchMode = true;
        KeepScreenOn = true;
        SetWillNotDraw(true); // drawn through the native window, not the View canvas
    }

    public void SurfaceCreated(ISurfaceHolder holder)
    {
        Attach(holder);
        _host.OnSurfaceReady();
    }

    public void SurfaceChanged(ISurfaceHolder holder, global::Android.Graphics.Format format, int width, int height)
    {
        // The buffer may have been reallocated: release the old wrapper and take a fresh one.
        Release();
        Attach(holder);
        _host.OnSurfaceReady();
    }

    public void SurfaceDestroyed(ISurfaceHolder holder)
    {
        Release();
        _host.OnSurfaceLost();
    }

    // A redraw request arrives inside the choreographer's frame, where the ticker is about to draw anyway: drawing
    // here as well puts two eglSwapBuffers in one frame, and the buffer the system never got to show stays on
    // screen as the last thing presented before the window lost its surface - a black screen on the way back.
    public void SurfaceRedrawNeeded(ISurfaceHolder holder) => _host.OnSurfaceReady();

    public void SurfaceRedrawNeededAsync(ISurfaceHolder holder, Java.Lang.IRunnable drawingFinished)
    {
        _host.OnSurfaceReady();
        drawingFinished.Run();
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e == null)
        {
            return false;
        }

        switch (e.ActionMasked)
        {
            case MotionEventActions.HoverMove:
            case MotionEventActions.HoverEnter:
                _host.HandleHover(e);
                return true;
        }

        _host.HandleTouch(e);
        return true;
    }

    public override bool OnGenericMotionEvent(MotionEvent? e)
    {
        if (e == null)
        {
            return base.OnGenericMotionEvent(e);
        }

        if (e.ActionMasked == MotionEventActions.HoverMove)
        {
            _host.HandleHover(e);
            return true;
        }

        return base.OnGenericMotionEvent(e);
    }

    // ---- text input --------------------------------------------------------------------------

    /// <summary>The view is the editor: the keyboard talks to it through an <see cref="AndroidInputConnection"/>.</summary>
    public override bool OnCheckIsTextEditor() => true;

    public override IInputConnection? OnCreateInputConnection(EditorInfo? outAttrs)
    {
        if (outAttrs != null)
        {
            _host.FillEditorInfo(outAttrs);
        }

        return _host.CreateInputConnection(this);
    }

    public override bool OnKeyDown(Keycode keyCode, KeyEvent? e)
        => e != null && _host.HandleKeyDown(e) || base.OnKeyDown(keyCode, e);

    public override bool OnKeyUp(Keycode keyCode, KeyEvent? e)
        => e != null && _host.HandleKeyUp(e) || base.OnKeyUp(keyCode, e);

    internal void ShowKeyboard()
    {
        if (Context?.GetSystemService(Context.InputMethodService) is not InputMethodManager manager)
        {
            return;
        }

        if (!IsFocused)
        {
            RequestFocus();
        }

        manager.ShowSoftInput(this, ShowFlags.Implicit);
    }

    internal void HideKeyboard()
    {
        if (Context?.GetSystemService(Context.InputMethodService) is InputMethodManager manager)
        {
            manager.HideSoftInputFromWindow(WindowToken, HideSoftInputFlags.None);
        }
    }

    /// <summary>Tells the keyboard it is typing somewhere else, so it asks for a fresh editor description.</summary>
    internal void RestartInput()
    {
        if (Context?.GetSystemService(Context.InputMethodService) is InputMethodManager manager)
        {
            manager.RestartInput(this);
        }
    }

    /// <summary>
    /// Tells the keyboard where the caret is, so its candidates land under the line being typed. The
    /// view fills the window, so window coordinates in DIPs times the density are the view's pixels.
    /// </summary>
    internal void ReportCursorAnchor()
    {
        if (Context?.GetSystemService(Context.InputMethodService) is not InputMethodManager manager)
        {
            return;
        }

        var backend = _host.Window;
        if (backend == null || !backend.TryGetCaretRect(out double x, out double y, out double height))
        {
            return;
        }

        double scale = Resources?.DisplayMetrics?.Density ?? 1;
        float left = (float)(x * scale);
        float top = (float)(y * scale);
        float bottom = (float)((y + height) * scale);

        int selectionStart = -1;
        int selectionEnd = -1;
        if (backend.TryGetEditor(out var editor))
        {
            var (start, end) = editor.SelectionRange;
            selectionStart = Math.Min(start, end);
            selectionEnd = Math.Max(start, end);
        }

        // Nothing moved: the keyboard already has this anchor.
        if (left == _anchorX && top == _anchorY && bottom == _anchorBottom
            && selectionStart == _anchorSelStart && selectionEnd == _anchorSelEnd)
        {
            return;
        }

        _anchorX = left;
        _anchorY = top;
        _anchorBottom = bottom;
        _anchorSelStart = selectionStart;
        _anchorSelEnd = selectionEnd;

        var builder = new CursorAnchorInfo.Builder();

        // Positions are only meaningful with the matrix that maps them, and Build() rejects them without one.
        builder.SetMatrix(new global::Android.Graphics.Matrix());
        builder.SetInsertionMarkerLocation(left, top, bottom, bottom, CursorAnchorFlags.HasVisibleRegion);
        if (selectionStart >= 0)
        {
            builder.SetSelectionRange(selectionStart, selectionEnd);
        }

        manager.UpdateCursorAnchorInfo(this, builder.Build());
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Holder?.RemoveCallback(this);
            Release();
        }

        base.Dispose(disposing);
    }

    private void Attach(ISurfaceHolder? holder)
    {
        var surface = holder?.Surface;
        if (surface?.Handle is not { } jobject || jobject == 0)
        {
            return;
        }

        _window = LibAndroid.ANativeWindow_fromSurface(JNIEnv.Handle, jobject);
        if (_window == 0)
        {
            return;
        }

        var metrics = Resources?.DisplayMetrics;
        double scale = metrics?.Density ?? 1;

        // 以窗口自己的尺寸为准：全面屏上 DisplayMetrics 比 Surface 高出一截（导航栏/挖孔），
        // 用错尺寸会让 ANativeWindow_lock 拿不到 buffer，画面全黑。
        int width = LibAndroid.ANativeWindow_getWidth(_window);
        int height = LibAndroid.ANativeWindow_getHeight(_window);
        if (width <= 0 || height <= 0)
        {
            width = metrics?.WidthPixels ?? 0;
            height = metrics?.HeightPixels ?? 0;
        }

        _host.Window?.Surface.Attach(_window, width, height, scale);
        _host.Window?.CreateSurface();
    }

    private void Release()
    {
        if (_window != 0)
        {
            LibAndroid.ANativeWindow_release(_window);
            _window = 0;
        }
    }

    /// <summary>
    /// Reports how much of the screen the system bars and the cutout take, in device-independent pixels.
    /// This runs whenever the bars change (rotation, keyboard, gesture bar switched on), so the window
    /// padding follows the screen instead of the size it was built at.
    /// </summary>
    public override WindowInsets? OnApplyWindowInsets(WindowInsets? insets)
    {
        if (insets is not null)
        {
            ApplyInsets(insets);
        }

        return base.OnApplyWindowInsets(insets);
    }

    /// <summary>
    /// Re-reads the insets on demand. Hiding the bars with the old <c>SystemUiFlags</c> does not always
    /// make the system dispatch a new set, so the bars can be gone while the last reported insets still
    /// carry their height; the activity calls this right after it changes them.
    /// </summary>
    internal void RefreshInsets()
    {
        if (RootWindowInsets is { } insets)
        {
            ApplyInsets(insets);
        }
    }

    private void ApplyInsets(WindowInsets insets)
    {
        {
            int top, bottom;
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                var bars = insets.GetInsets(WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout());
                // 手势导航的指示条不算在 systemBars 里——它只占「手势区」，条形本身不占布局高度。
                // 只读 systemBars 的话，全面屏手机上底部那条一定会压在内容上。
                var gestures = insets.GetInsets(WindowInsets.Type.SystemGestures());
                // 遮挡尺寸和「现在到底看不看得见」是两回事：有 OEM 把栏留着、也有把它们藏了却还报高度。
                // 以可见性为准，隐藏了就一点边都不留。
                top = insets.IsVisible(WindowInsets.Type.StatusBars()) ? bars.Top : 0;
                bottom = insets.IsVisible(WindowInsets.Type.NavigationBars())
                    ? Math.Max(bars.Bottom, gestures.Bottom)
                    : 0;
            }
            else
            {
                top = insets.SystemWindowInsetTop;
                bottom = insets.SystemWindowInsetBottom;

                // API 29 及以前用旧的 SystemUiFlags 隐藏系统栏时，insets 依然报着它们的高度，
                // 照数留边就会在屏幕顶上留一条黑带。这几天是老 API 的已知脾气：以「我们要求隐藏了」为准。
                if (Context is global::Android.App.Activity activity
                    && activity.Window?.DecorView is { } decor)
                {
#pragma warning disable CA1422 // 24-29 只有这套旧标志可读。
                    var flags = decor.SystemUiFlags;
                    if ((flags & SystemUiFlags.Fullscreen) != 0)
                    {
                        top = 0;
                    }

                    if ((flags & SystemUiFlags.HideNavigation) != 0)
                    {
                        bottom = 0;
                    }
#pragma warning restore CA1422
                }
            }

            var density = Context?.Resources?.DisplayMetrics?.Density ?? 1;
            if (density <= 0)
            {
                density = 1;
            }

            _host.SetSafeArea(top / density, bottom / density);
        }
    }
}
