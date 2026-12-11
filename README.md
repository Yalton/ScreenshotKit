# ScreenshotKit (Godot C# addon)

F12-style screenshot capture for Godot 4 / C#: an autoload `CanvasLayer`
(`ScreenshotManager`) that captures the current viewport to a PNG under a
configurable directory and shows a non-intrusive toast reporting the result.
Dependency-free — only `using Godot` / `System`.

## Files

| File | Role |
|------|------|
| `ScreenshotManager.cs` | `ScreenshotManager : CanvasLayer` — the autoload. |
| `screenshot_manager.tscn` | The scene the autoload registers (see "Ships a `.tscn`" below). |
| `Log.cs` | Minimal `GD.Print`/`PushError` shim, tagged `[ScreenshotKit]`. |

## Ships a `.tscn` — install path matters

Unlike most of this library, this module's autoload is the **scene**
(`screenshot_manager.tscn`), not the script. The toast `Label` is wired as a
typed `[Export] internal Label? _toastLabel` via the scene's `node_paths`,
which is genuine node structure, not something a script alone can express.
That means **the addon must be installed at `res://addons/ScreenshotKit/`
exactly** — the scene's `ext_resource` script path is baked in at that
location.

## Install

```bash
git submodule add git@repo.billbert.co:artifactory/ScreenshotKit.git addons/ScreenshotKit
```

Submodule only: do not copy or edit the kit's files. If you already committed the
folder inline, `git rm -r --cached addons/ScreenshotKit` first; `git submodule add`
refuses a path that is already in the index.

## Wiring

Register the autoload as the scene, and add a `screenshot` input action (see
Setup for an F12 binding):

```ini
[autoload]
ScreenshotManager="*res://addons/ScreenshotKit/screenshot_manager.tscn"
```

Pressing the `screenshot` action now saves a PNG. To capture from code:

```csharp
using Godot;
using ScreenshotKit;

public partial class PhotoMode : Node
{
    public void TakePhoto()
    {
        // The autoload already printed "[ScreenshotKit] live".
        string path = ScreenshotManager.Instance.CaptureNow();
        GD.Print($"saved {path}");
    }
}
```

Running the game prints `[ScreenshotKit] live` once, when the autoload enters
the tree.

## Setup

1. Install the submodule (see Install).
2. Register the autoload as the **scene**:
   ```ini
   [autoload]
   ScreenshotManager="*res://addons/ScreenshotKit/screenshot_manager.tscn"
   ```
3. Define an InputMap action named `screenshot` — the module requires this;
   it does not create one itself. Example (F12):
   ```ini
   [input]
   screenshot={
   "deadzone": 0.2,
   "events": [Object(InputEventKey,"resource_local_to_scene":false,"resource_name":"","device":-1,"window_id":0,"alt_pressed":false,"shift_pressed":false,"ctrl_pressed":false,"meta_pressed":false,"pressed":false,"keycode":0,"physical_keycode":4194342,"key_label":0,"unicode":0,"location":0,"echo":false,"script":null)
   ]
   }
   ```
   (`physical_keycode` `4194342` is F12.)
4. Optionally set `OutputDirectory` (Inspector or
   `ScreenshotManager.Instance.OutputDirectory`) — defaults to
   `user://screenshots/`, must end with `/`.

## API

```csharp
using ScreenshotKit;

// Programmatic capture (also what the "screenshot" InputMap action drives):
string path = ScreenshotManager.Instance.CaptureNow();

// Toast label, if a host wants to read/style it directly:
Label? toast = ScreenshotManager.Instance.ToastLabel;
```

`CaptureNow()` always returns the path a screenshot was (or would have been)
written to under `OutputDirectory`, even on failure — see "Headless
limitation" below.

## Porting caveats

This module is a coupling-cut of sundering's
`Autoload/ScreenshotManager/ScreenshotManager.cs`, not a straight copy.

**Two behaviours are deliberate — do not "simplify" them away:**

- **The capture is taken before the toast is shown**, so the toast itself is
  never in the shot.
- **A monotonic generation token** means a second capture restarts the
  toast's hide countdown rather than the first capture's timer hiding the
  second toast's text early.

**Headless limitation:** `godot --headless` runs on Godot's "dummy" rendering
driver, under which `GetViewport().GetTexture()` never produces a real
texture — `GetImage()` returns `null` and `CaptureNow()` always takes its
failure path (toast shows "Screenshot failed — see log", no PNG is written).
This is a genuine limitation of headless execution, not a module bug. The
bundled smoke gate (`ScreenshotKit.demo/DemoHarness.cs`) does not attempt to
verify image content; it asserts what headless execution actually makes
observable: the singleton resolves, the toast label is wired through
`node_paths`, the computed path lands under the configured
`OutputDirectory`, that directory gets created, the hardcoded default
(`user://screenshots/`) is never touched, repeated captures compute distinct
paths, the toast's generation-token hide-countdown restart still works
correctly, and — via the internal `CaptureAttempted` testability seam (see
`ScreenshotManager.cs`, not part of the host-facing API) — that the capture
is genuinely attempted before the toast is shown on every call, not just
observed to have the right final state. **Image content itself remains the
one thing this gate cannot verify** — if you need to check actual pixel
output, do it in a windowed (non-`--headless`) run.

Three couplings were cut to make this a standalone, dependency-free module —
plus a fourth found by sweeping past what the extraction catalog's row
listed for this source (see "Catalog gap" below):

1. **`DebugLogger.RegisterModule` / `.Info` (×2) → `Log`.** Replaced by this
   module's own `Log` shim. `RegisterModule` is dropped entirely —
   per-module debug registration is `DebugLogKit`'s concern, and depending
   on it would violate ScreenshotKit's zero-dependency rule.
2. **Requires an InputMap action named `screenshot`.** This is a host
   responsibility — the module does not define the action itself. Document
   and bind it as shown above.
3. **Toast `Label` wired via `node_paths`.** Structural, not a coupling to
   cut — genuine node structure per the extraction spec. See "Ships a
   `.tscn`" above.
4. **Hardcoded `user://screenshots/` → `[Export] public string
   OutputDirectory`.** *(Catalog gap: the row for this source did not list
   this coupling — see below.)*

### Catalog gap found during extraction

The row for this source listed only `DebugLogger.RegisterModule`/`.Info` ×2,
the `screenshot` InputMap action, and the `node_paths` toast export as
couplings. It did **not** list the hardcoded `user://screenshots/` output
directory. The catalog's coupling sweep is documented elsewhere as grepping
for `X.Instance`, `res://`, and `GetNode("/root/…")` — a `user://` literal
matches none of those patterns, so this coupling was invisible to that sweep.
It has been cut here (parameterized as `OutputDirectory`); report this gap
if you are updating the catalog.

A second, minor finding: the original wrote files as `sundering_<timestamp>.png`
— a host-name literal baked into every output filename. Not a compile-time
coupling (it doesn't reference a host type), but still host-specific content
a portable module shouldn't carry. Renamed to `screenshot_<timestamp>.png`.
