using Godot;
using System;

namespace ScreenshotKit;

// F12 (or whatever the host binds to the "screenshot" InputMap action) anywhere → PNG under
// OutputDirectory + a ~2s toast. The capture is taken before the toast is shown, so the toast
// is never in the shot. Toast label is a typed [Export] wired via node_paths in
// screenshot_manager.tscn (internal, exposed read-only via ToastLabel for host/test code).
public partial class ScreenshotManager : CanvasLayer
{
    private const string ModuleName = "ScreenshotManager";
    private const double ToastSeconds = 2.0;

    private string _outputDirectory = "user://screenshots/";

    /// <summary>
    /// Directory screenshots are written to. A trailing '/' is appended
    /// automatically if the assigned value is missing one, so e.g.
    /// "user://screenshots" (no trailing slash) writes inside the directory
    /// instead of producing a malformed sibling path.
    /// </summary>
    [Export]
    public string OutputDirectory
    {
        get => _outputDirectory;
        set => _outputDirectory = string.IsNullOrEmpty(value) || value.EndsWith('/') ? value : value + "/";
    }

#nullable enable
    [Export] internal Label? _toastLabel;
#nullable restore

    /// <summary>Read-only accessor for the toast label wired via node_paths.</summary>
#nullable enable
    public Label? ToastLabel => _toastLabel;
#nullable restore

    public static ScreenshotManager Instance { get; private set; } = null!;

    // Monotonic token so a new toast restarts the hide countdown instead of the old
    // timer hiding the new text early.
    private int _toastGen = 0;

    // Testability seam: fires the instant a capture is attempted (successful or not),
    // always strictly before ShowToast() runs below. Headless execution can't otherwise
    // distinguish "capture attempted before the toast is shown" from a swapped ordering by
    // watching CaptureNow()'s external effects alone — it runs synchronously start-to-finish
    // with no yield point a test could interleave with. Internal, like _toastLabel: not part
    // of the module's host-facing API, only visible to code compiled into the same assembly
    // (e.g. the demo harness).
#nullable enable
    internal event Action? CaptureAttempted;
#nullable restore

    public override void _EnterTree()
    {
        Instance = this;
        GD.Print("[ScreenshotKit] live");
        base._EnterTree();
    }

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null!;
        base._ExitTree();
    }

    public override void _Ready()
    {
        Log.Info(ModuleName,
            $"Ready: outputDirectory={ProjectSettings.GlobalizePath(OutputDirectory)}, " +
            $"toastLabel={(_toastLabel != null ? "ok" : "null")}");
    }

    public override void _Input(InputEvent @event)
    {
        // Deliberately does NOT SetInputAsHandled — nothing else uses the screenshot
        // action today, and a screenshot key must never swallow input from a future
        // consumer silently.
        if (@event.IsActionPressed("screenshot"))
        {
            CaptureFromInputAsync();
        }
    }

    // Real gameplay entry point: a second F12 within the ~2s toast window would otherwise
    // capture a frame with the previous "Screenshot saved:" label still baked in. Hide the
    // toast and let one frame render before grabbing the image so no capture ever contains
    // it. async void is fire-and-forget from _Input — same pattern as other Autoload
    // coroutine entry points in the source project.
    private async void CaptureFromInputAsync()
    {
        if (_toastLabel is { Visible: true })
        {
            _toastLabel.Visible = false;
            // FramePostDraw never fires on a headless build (no renderer to draw a frame),
            // so awaiting it there would strand this continuation forever. This path is only
            // reachable via the F12 _Input handler with a toast already visible, but
            // async void means nothing blocks on it either way — skip the wait headless.
            if (DisplayServer.GetName() != "headless")
                await ToSignal(RenderingServer.Singleton, RenderingServerInstance.SignalName.FramePostDraw);
        }
        CaptureNow();
    }

    /// <summary>
    /// Captures the current viewport to a PNG under <see cref="OutputDirectory"/> and shows a
    /// toast reporting the result. The capture happens before the toast is shown, so the toast
    /// itself is never in the shot. Returns the path the screenshot was written to (or, on
    /// failure — e.g. no renderable image available — the path that was attempted).
    /// </summary>
    public string CaptureNow()
    {
        // A toast still visible from a prior capture is hidden immediately so this capture
        // doesn't carry it over. Callers driving CaptureNow() directly (as opposed to the F12
        // _Input path above) get this same-frame best-effort guard rather than the extra
        // frame-wait, since this method returns synchronously.
        if (_toastLabel is { Visible: true })
        {
            _toastLabel.Visible = false;
        }

        string fileName = $"screenshot_{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}.png";
        string path = $"{OutputDirectory}{fileName}";

        // Ensure the directory exists before touching the viewport, so OutputDirectory is
        // ready for the host to enumerate even on a run where the capture itself fails
        // (e.g. no renderable viewport headless — see README).
        var dirErr = DirAccess.MakeDirRecursiveAbsolute(OutputDirectory);
        if (dirErr != Error.Ok && dirErr != Error.AlreadyExists)
        {
            Log.Error(ModuleName, $"Screenshot failed: cannot create {OutputDirectory} ({dirErr})");
            ShowToast("Screenshot failed — see log");
            return path;
        }

        var image = GetViewport().GetTexture().GetImage();
        CaptureAttempted?.Invoke();
        if (image == null || image.IsEmpty())
        {
            Log.Error(ModuleName, "Screenshot failed: viewport returned no image");
            ShowToast("Screenshot failed — see log");
            return path;
        }

        var saveErr = image.SavePng(path);
        if (saveErr != Error.Ok)
        {
            Log.Error(ModuleName, $"Screenshot failed: SavePng {fileName} ({saveErr})");
            ShowToast("Screenshot failed — see log");
            return path;
        }

        Log.Info(ModuleName, $"Screenshot saved: {fileName}");
        ShowToast($"Screenshot saved: {fileName}");
        return path;
    }

    private async void ShowToast(string text)
    {
        if (_toastLabel == null) return;
        _toastLabel.Text = text;
        _toastLabel.Visible = true;
        int gen = ++_toastGen;
        await ToSignal(GetTree().CreateTimer(ToastSeconds), SceneTreeTimer.SignalName.Timeout);
        // A second capture within the toast window bumps _toastGen; only the timer that
        // still matches the current generation is allowed to hide the label, so a new
        // toast's countdown is never cut short by the previous one's timer. Guard both
        // `this` and the label against disposal — quitting within the window can free
        // either before this continuation resumes.
        if (gen == _toastGen && IsInstanceValid(this) && _toastLabel != null && GodotObject.IsInstanceValid(_toastLabel))
        {
            _toastLabel.Visible = false;
        }
    }
}
