using System.Diagnostics;

using global::Android.App;
using global::Android.Content;
using global::Android.Runtime;
using global::Android.Util;
using global::Android.Text;
using global::Android.Views;
using global::Android.Views.InputMethods;

using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Input;
using Aprillz.MewUI.Platform;

namespace Aprillz.MewUI.Platform.Android;

/// <summary>
/// A phone-shaped host: exactly one window, filling one <see cref="AndroidSurfaceView"/>, with frames
/// paced by the display's Choreographer and input read from <c>MotionEvent</c>.
/// The application drives nothing itself; the surface view calls back into <see cref="RunFrame"/>.
/// </summary>
internal sealed class AndroidPlatformHost : IPlatformHost
{
    public const string PlatformIdentifier = "Android";

    private readonly AndroidPlatformOptions _options;
    private readonly AndroidDispatcher _dispatcher = new();
    private AndroidClipboardService _clipboard;
    private global::Android.App.Activity _activity;
    private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private AndroidWindowBackend? _window;
    private AndroidSurfaceView? _view;
    private Application? _app;
    private SynchronizationContext? _previousContext;
    private FrameTicker? _ticker;
    private bool _framePending;
    private bool _running;
    private bool _keyboardUp;
    private double _frameRate;
    private readonly bool _presentWithDamage;
    private double _safeTop;
    private double _safeBottom;
    private object? _keyboardEditor;

    /// <summary>/system/fonts entries tried as the process-wide default, in order.</summary>
    private static readonly string[] SystemFontCandidates =
    [
        "Roboto-Regular.ttf",
        "NotoSans-Regular.ttf",
        "DroidSans.ttf",
    ];

    private static readonly Lazy<string?> SystemFont = new(RegisterSystemFont, isThreadSafe: true);

    /// <summary>The most recent frame, split into dispatcher work, animation pulse and render.</summary>
    internal FramePhases LastFramePhases { get; private set; }

    internal AndroidPlatformHost(AndroidPlatformOptions options)
    {
        _options = options;
        _activity = options.Activity;
        _frameRate = options.FrameRate;
        _presentWithDamage = options.PresentWithDamage;
        _clipboard = new AndroidClipboardService(_activity);
    }

    /// <summary>
    /// Android has no font estimator to plug into: the platform's fonts are ordinary files under
    /// /system/fonts, so the first one that exists becomes the default family for every control.
    /// </summary>
    private static string? RegisterSystemFont()
    {
        foreach (var name in SystemFontCandidates)
        {
            var path = "/system/fonts/" + name;
            try
            {
                if (!File.Exists(path))
                {
                    continue;
                }

                using var stream = File.OpenRead(path);
                var family = FontResources.Register(stream, ".ttf", "sans-serif").FontFamily;
                Log.Info(PlatformIdentifier, $"default font {family} from {name}");
                return family;
            }
            catch (Exception ex)
            {
                Log.Warn(PlatformIdentifier, $"font {name}: {ex.Message}");
            }
        }

        return null;
    }

    internal static AndroidPlatformHost? Active { get; private set; }

    internal Application? App => _app;

    internal AndroidWindowBackend? Window => _window;

    internal AndroidSurfaceView? View => _view;

    public IMessageBoxService MessageBox { get; } = new UnsupportedMessageBoxService();

    public IFileDialogService FileDialog { get; } = new UnsupportedFileDialogService();

    public IClipboardService Clipboard => _clipboard;

    public string DefaultFontFamily => SystemFont.Value ?? "sans-serif";

    public IReadOnlyList<string> DefaultFontFallbacks => [];

    // ---- IPlatformHost -----------------------------------------------------------------------

    public IWindowBackend CreateWindowBackend(Window window)
    {
        if (_window != null)
        {
            throw new NotSupportedException("MewUI on Android hosts one top-level window.");
        }

        _window = new AndroidWindowBackend(this, window);
        return _window;
    }

    public IDispatcher CreateDispatcher(nint windowHandle) => _dispatcher;

    public uint GetSystemDpi() => _activity.Resources?.DisplayMetrics is { } metrics
        ? (uint)Math.Max(96, Math.Round(metrics.Density * 96))
        : 96;

    public uint GetDpiForWindow(nint windowHandle) => GetSystemDpi();

    public bool EnablePerMonitorDpiAwareness() => true;

    public int GetSystemMetricsForDpi(int nIndex, uint dpi) => 0;

    public ThemeVariant GetSystemThemeVariant() => ThemeVariant.Dark;

    public Rect GetWorkAreaForPoint(Point screenPositionPx)
    {
        var metrics = _activity.Resources?.DisplayMetrics;
        return metrics == null ? default : new Rect(0, 0, metrics.WidthPixels, metrics.HeightPixels);
    }

    public void Run(Application app, Window? mainWindow)
        => throw new NotSupportedException("MewUI on Android requires Application.RunAsync: the activity drives the loop.");

    public Task RunAsync(Application app, Window? mainWindow, CancellationToken cancellationToken = default)
    {
        _running = true;
        Active = this;
        _app = app;
        _previousContext = SynchronizationContext.Current;
        _dispatcher.SetWake(RequestFrame);
        app.Dispatcher = _dispatcher;
        SynchronizationContext.SetSynchronizationContext(_dispatcher);

        // A window starts at MewUI's default 800x600 and lays its first frame out there, which on a phone is
        // a size the surface never has: anything sized from the window is built for it and rebuilt once the
        // surface arrives. The display's size is close enough to start from.
        var metrics = _activity.Resources?.DisplayMetrics;
        if (mainWindow != null && metrics is { WidthPixels: > 0, HeightPixels: > 0, Density: > 0 })
        {
            mainWindow.SetDpi((uint)Math.Max(96, Math.Round(metrics.Density * 96)));
            mainWindow.SetClientSizeDip(metrics.WidthPixels / metrics.Density, metrics.HeightPixels / metrics.Density);
        }

        app.OnHostLoopStarting(mainWindow);

        if (cancellationToken.CanBeCanceled)
        {
            cancellationToken.Register(static state => ((AndroidPlatformHost)state!).Quit(Application.Current), this);
        }

        // The window backend exists by now; the surface view is attached as soon as the activity asks.
        ApplySafeArea();
        AttachSurfaceView();

        return _completion.Task;
    }

    public void Quit(Application app)
    {
        if (!_running)
        {
            return;
        }

        _running = false;
        StopFrames();
        DropKeyboard();
        _dispatcher.EndRun(_previousContext);
        _completion.TrySetResult();
    }

    public void Dispose()
    {
        StopFrames();
        if (ReferenceEquals(Active, this))
        {
            Active = null;
        }
    }

    [Obsolete("DoEvents will be removed. Await asynchronous work, use the dispatcher, or run an explicit nested loop via RunNestedLoop.")]
    public void DoEvents() => _dispatcher.ProcessWorkItems();

    // ---- surface + frames --------------------------------------------------------------------

    /// <summary>Puts the MewUI window's view on screen; called once the application has started.</summary>
    internal void AttachSurfaceView()
    {
        if (_view != null || _window == null)
        {
            return;
        }

        if (_window is not null)
        {
            _window.Surface.PresentsWithDamage = _presentWithDamage;
            Log.Info(PlatformIdentifier,
                $"present: damage {(_presentWithDamage ? "on" : "off")}, frame rate {_frameRate:0.#}");
        }

        _view = new AndroidSurfaceView(_activity, this);
        _activity.SetContentView(_view);
        _view.RequestFocus();
        // The view is on screen now, so the insets it will report are the ones that matter.
        _view.RequestApplyInsets();
    }

    /// <summary>
    /// Moves the running window onto another activity, for the case where the system destroys and
    /// recreates the activity while the process - and with it the window and its state - stays alive.
    /// </summary>
    internal void Reattach(global::Android.App.Activity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);

        _activity = activity;
        _clipboard = new AndroidClipboardService(activity);

        OnSurfaceLost();
        _view?.Dispose();
        _view = null;
        AttachSurfaceView();
    }

    /// <summary>
    /// Keeps the window's content clear of the status bar, the navigation bar and any display cutout.
    /// The surface covers the whole screen; the bars sit on top of it and report their heights as insets,
    /// so the content has to be laid out inside them - every other mobile toolkit does the same.
    /// Bars that are really hidden report nothing, so immersion and padding do not fight each other.
    /// </summary>
    internal void SetSafeArea(double top, double bottom)
    {
        Log.Info(PlatformIdentifier, $"safe area {top:0} {bottom:0} dp");

        _safeTop = top;
        _safeBottom = bottom;
        ApplySafeArea();
    }

    private void ApplySafeArea()
    {
        if (_window is not { } backend)
        {
            return;
        }

        var padding = new Thickness(0, _safeTop, 0, _safeBottom);
        if (backend.Window.Padding.Equals(padding))
        {
            return;
        }

        backend.Window.Padding = padding;
        backend.MarkNeedsRender();
        RequestFrame();
    }

    /// <summary>Re-reads the insets after the bars were hidden or shown.</summary>
    internal void RefreshInsets() => _view?.RefreshInsets();

    internal void OnSurfaceReady()
    {
        // The surface is new (or new again): nothing of the last frame survives in it.
        _window?.NoteSurfaceLost();
        // A new surface comes with the window's frame-rate wish forgotten, so it is asked again here.
        _window?.Surface.SetFrameRate(_frameRate);
        StartFrames();
    }

    /// <summary>Asks the compositor for a frame rate; 0 leaves it to the system.</summary>
    internal void SetFrameRate(double frameRate)
    {
        _frameRate = frameRate;
        _window?.Surface.SetFrameRate(frameRate);
    }

    internal void OnSurfaceLost()
    {
        StopFrames();
        _window?.NoteSurfaceLost();
        _window?.Surface.Detach();
        DropKeyboard();
    }

    // ---- text input --------------------------------------------------------------------------

    internal IInputConnection? CreateInputConnection(AndroidSurfaceView view)
        => _window == null ? null : new AndroidInputConnection(view, _window);

    /// <summary>Describes the focused control to the keyboard: what it takes and which key ends the line.</summary>
    internal void FillEditorInfo(EditorInfo info)
    {
        bool multiLine = _window?.Window.FocusManager.FocusedElement is MultiLineTextBox;
        info.InputType = InputTypes.ClassText | (multiLine ? InputTypes.TextFlagMultiLine : InputTypes.TextVariationNormal);

        // A single line gets a Done key; a box of several lines needs its own enter key, which
        // NoEnterAction keeps the keyboard from replacing with an action.
        info.ImeOptions = multiLine
            ? (ImeFlags)((int)ImeAction.None | (int)ImeFlags.NoEnterAction)
            : (ImeFlags)(int)ImeAction.Done;

        if (_window != null && _window.TryGetEditor(out var editor))
        {
            var (start, end) = editor.SelectionRange;
            info.InitialSelStart = Math.Min(start, end);
            info.InitialSelEnd = Math.Max(start, end);
        }
    }

    internal bool HandleKeyDown(global::Android.Views.KeyEvent e) => _window?.KeyDown(e) == true;

    internal bool HandleKeyUp(global::Android.Views.KeyEvent e) => _window?.KeyUp(e) == true;

    /// <summary>
    /// Follows the focused control with the soft keyboard: up while a control takes typed text, down
    /// when none does, restarted when another one takes the focus, and its caret reported every frame.
    /// </summary>
    private void SyncKeyboard()
    {
        if (_window == null || _view == null)
        {
            return;
        }

        bool wants = _window.WantsTextInput();
        object? editor = _window.Window.FocusManager.FocusedElement;
        if (wants != _keyboardUp)
        {
            _keyboardUp = wants;
            _keyboardEditor = editor;
            if (wants)
            {
                _view.ShowKeyboard();
            }
            else
            {
                _window.CommitActiveComposition();
                _view.HideKeyboard();
            }

            return;
        }

        if (!wants)
        {
            return;
        }

        if (!ReferenceEquals(editor, _keyboardEditor))
        {
            _keyboardEditor = editor;
            _view.RestartInput();
        }

        _view.ReportCursorAnchor();
    }

    private void DropKeyboard()
    {
        if (!_keyboardUp)
        {
            return;
        }

        _keyboardUp = false;
        _keyboardEditor = null;
        _view?.HideKeyboard();
    }

    /// <summary>One animation frame: dispatcher work, animation pulse, layout and draw.</summary>
    internal void RunFrame()
    {
        if (!_running || _window == null || _app == null)
        {
            return;
        }

        try
        {
            long started = Stopwatch.GetTimestamp();
            _dispatcher.ClearWakeRequest();
            _dispatcher.ProcessWorkItems();

            try
            {
                SyncKeyboard();
            }
            catch (Exception ex)
            {
                // The keyboard is not the application: failing to talk to it must not take the frame
                // loop down, which is what an unhandled exception here would do.
                Log.Warn(PlatformIdentifier, $"keyboard sync failed: {ex.Message}");
            }

            long afterWorkItems = Stopwatch.GetTimestamp();

            using var pulse = AnimationManager.Instance.BeginPulse(_app.RenderLoopSettings, Stopwatch.GetTimestamp());
            bool wanted = _framePending || pulse.ShouldRender(_window.Window, _window.NeedsRender);
            _framePending = false;

            long afterPulse = Stopwatch.GetTimestamp();

            if (!wanted)
            {
                return;
            }

            long renderStarted = Stopwatch.GetTimestamp();
            _window.RenderFrame();
            long renderEnded = Stopwatch.GetTimestamp();

            NoteFrameTime(renderEnded - renderStarted);
            NoteFramePhases(
                afterWorkItems - started,
                afterPulse - afterWorkItems,
                renderEnded - renderStarted);
        }
        catch (Exception ex)
        {
            Log.Error(PlatformIdentifier, $"frame failed: {ex}");
            Application.RouteLifecycleException(ex);
        }
    }

    /// <summary>
    /// Frame cost, reported once every <see cref="FrameTimeReportFrames"/> frames: on a phone the difference
    /// between smooth and laggy is all in this number, and there is no profiler on the device.
    /// </summary>
    /// <summary>
    /// Splits a frame the way this host can see it: the dispatcher's work, the animation pulse, and the
    /// window's own render. Those three are what a phone actually waits on, and they are measured here so
    /// they exist in every build - the framework's own profiler only records frames it renders itself.
    /// </summary>
    private void NoteFramePhases(long workTicks, long pulseTicks, long renderTicks)
    {
        double toMs = 1000.0 / Stopwatch.Frequency;
        _lastPhases = new FramePhases(
            workTicks * toMs,
            pulseTicks * toMs,
            renderTicks * toMs,
            (workTicks + pulseTicks + renderTicks) * toMs);
        LastFramePhases = _lastPhases;
    }

    private FramePhases _lastPhases;

    private void NoteFrameTime(long ticks)
    {
        _frameTicksTotal += ticks;
        _frameTicksPeak = Math.Max(_frameTicksPeak, ticks);
        if (++_frameCount < FrameTimeReportFrames)
        {
            return;
        }

        double toMs = 1000.0 / Stopwatch.Frequency;
        Log.Info(PlatformIdentifier,
            $"frame {_frameCount}: avg={_frameTicksTotal * toMs / _frameCount:0.0}ms peak={_frameTicksPeak * toMs:0.0}ms");
        _frameCount = 0;
        _frameTicksTotal = 0;
        _frameTicksPeak = 0;
    }

    private const int FrameTimeReportFrames = 60;

    private long _frameCount;
    private long _frameTicksTotal;
    private long _frameTicksPeak;

    private void RequestFrame()
    {
        _window?.MarkNeedsRender();
    }

    private void StartFrames()
    {
        if (_ticker != null)
        {
            return;
        }

        _ticker = new FrameTicker(this);
        Choreographer.Instance?.PostFrameCallback(_ticker);
    }

    private void StopFrames()
    {
        if (_ticker == null)
        {
            return;
        }

        Choreographer.Instance?.RemoveFrameCallback(_ticker);
        _ticker = null;
    }

    private sealed class FrameTicker(AndroidPlatformHost host) : Java.Lang.Object, Choreographer.IFrameCallback
    {
        public void DoFrame(long frameTimeNanos)
        {
            host.RunFrame();
            Choreographer.Instance?.PostFrameCallback(this);
        }
    }

    // ---- input -------------------------------------------------------------------------------

    internal void HandleTouch(MotionEvent e)
    {
        if (!_running || _window == null)
        {
            return;
        }

        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
            case MotionEventActions.PointerDown:
                _window.PointerDown(e, e.ActionIndex);
                break;

            case MotionEventActions.Move:
                for (int i = 0; i < e.PointerCount; i++)
                {
                    _window.PointerMove(e, i);
                }

                break;

            case MotionEventActions.Up:
            case MotionEventActions.PointerUp:
                _window.PointerUp(e, e.ActionIndex);
                break;

            case MotionEventActions.Cancel:
                _window.CancelPointers();
                break;
        }
    }

    internal void HandleHover(MotionEvent e)
    {
        if (!_running || _window == null)
        {
            return;
        }

        _window.Hover(e);
    }

    // ---- dispatcher --------------------------------------------------------------------------

    private sealed class AndroidDispatcher : ManagedUiDispatcher
    {
        private bool _runEnded;
        private SynchronizationContext? _contextAfterRun;

        protected override int MaxPumpIterations => 8;

        protected override int NoTimerPollTimeout(int maxMs) => maxMs;

        protected override void DispatchDueTimer(Action action) => action();

        /// <summary>
        /// After the run ends nothing pumps the queue any more, so the work still queued goes to the
        /// thread pool, and so does everything posted later.
        /// </summary>
        internal void EndRun(SynchronizationContext? contextAfterRun)
        {
            _runEnded = true;
            _contextAfterRun = contextAfterRun;
            _ = Task.Run(ProcessWorkItems);
        }

        public override void Post(SendOrPostCallback callback, object? state)
        {
            if (_runEnded)
            {
                var context = _contextAfterRun;
                if (context != null)
                {
                    context.Post(callback, state);
                }
                else
                {
                    ThreadPool.QueueUserWorkItem(
                        static state =>
                        {
                            var (callback2, state2) = ((SendOrPostCallback, object?))state!;
                            callback2(state2);
                        },
                        (callback, state));
                }

                return;
            }

            base.Post(callback, state);
        }
    }
}
