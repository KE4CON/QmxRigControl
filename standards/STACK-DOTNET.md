# C# / .NET / Avalonia Rules

*KE4CON Engineering Standard v1.4.0 — for projects on C# / .NET with an Avalonia desktop user interface
(any KE4CON desktop app). Every rule here was learned on a real bug.*

> **In a nutshell.** .NET 10 LTS, Avalonia 12.x, nullable on, async everywhere with cancellation tokens,
> zero warnings. Never use Avalonia's CheckBox — use a ToggleButton with all three style selectors and its
> own text converter. Construct platform-specific services only through their factory, and grep every
> construction site. Pin the patched native SQLite.

---

## Version decisions (DECIDED — do not revisit without new evidence)

### .NET: stay on .NET 10 LTS, then jump to .NET 12 LTS (DECIDED 2026-12-02)
- FINDINGS: .NET 11 (shipped 2026-11-10) is a short-term-support release; its support ends Nov 2028 — the
  same month as .NET 10 LTS — so it adds features (C# 15) but no support runway.
- DECISION: stay on .NET 10 LTS (supported to about Nov 2028). Next move is straight to .NET 12 LTS
  (expected Nov 2027), skipping 11.
- REVISIT WHEN: a dependency or a specific .NET 11 / C# 15 feature requires it, or .NET 12 LTS ships.
- BEFORE ANY BUMP: confirm Avalonia 12.x supports the target; on a branch, retarget every project,
  pass the whole suite, re-check the Avalonia rendering workarounds, update the pinned `10.0.x` in
  `ci.yml`/`release.yml` and the installer scripts, and re-test packaging on all four platforms.

### Avalonia: stay on 12.x (DECIDED 2026-08)
- FINDINGS: the "control invisible until interaction" symptom is a filed upstream bug new to the 12.x
  line (AvaloniaUI/Avalonia#20726). Working, tested workarounds exist for every known rendering bug
  (DataGrid, an Image that stopped repainting, CheckBox).
- DECISION: stay on 12.x; do not downgrade to 11.x.
- REVISIT WHEN: a new, genuinely unexplainable rendering bug appears.

## Language and async

- C# 12+ features are fine. **Nullable reference types enabled**; no suppression without a comment saying
  why.
- `async`/`await` everywhere I/O is involved — no blocking calls on the UI thread.
- A `CancellationToken` passed through every asynchronous path.
- Events raised off the UI thread are marshalled with `Dispatcher.UIThread` (`Post`/`InvokeAsync`).
- `record` types for immutable data.
- Never `Thread.Sleep` — `Task.Delay` with a cancellation token.
- No magic numbers or command strings: protocol codes, ports and file keywords are named constants
  (with their specification source — PRINCIPLES.md, P2).
- All device I/O goes through an interface (`IScannerTransport`, `ICivTransport`, …) so tests can fake it.
- Build with `TreatWarningsAsErrors` off but **zero warnings** as the gate (QA.md).

## Avalonia user interface — confirmed bugs and their workarounds

- **Never use Avalonia's `CheckBox`** — confirmed bug in Avalonia 12 (#20726): it can stay invisible until
  clicked. Use a `ToggleButton`.
- **Every `ToggleButton` needs the full three-selector style set** — `:checked`, `:pointerover` and
  `:checked:pointerover` — copied completely each time. A partial set leaves a state unstyled.
- **Every new `ToggleButton` gets its own dedicated text converter.** Never reuse another feature's.
- **A `ToggleButton` bound to both `IsChecked` and `Command`**: bind `IsChecked` with `Mode=OneWay` when the
  command's handler sets the underlying property, or the two fight.
- **Tabular data**: `ItemsControl`/`ListBox` + `DataTemplate`, not `Avalonia.Controls.DataGrid`.
- **Evenly spaced items across a width**: `ItemsControl` + `UniformGrid` (`Rows="1"`), not `Canvas` + a value
  converter.
- **Per-row lookups against a view-model collection**: `IMultiValueConverter` + `MultiBinding`, not a
  single-value converter.
- **Custom-drawn controls** (waterfall, map, meters) may need `InvalidateVisual()` on the specific child
  element, not just the parent.
- **The ColorPicker** needs its Fluent theme registered in `App.axaml` (`StyleInclude`) or the color wheel
  is invisible.
- **Console output from a `WinExe` app is swallowed on Windows** — use `AttachConsole(ATTACH_PARENT_PROCESS)`
  when console output is needed.
- **Settings windows load, then modify, the settings object** — never build a fresh one — so settings
  owned by other windows are not reset (a confirmed bug, 2026-08-15: saving one window wiped another's settings).

## Platform-specific services: every construction site

When a service has platform-specific implementations behind one interface (for example audio output,
which differs on Windows, macOS and Linux), **every** place that constructs it must go through the
platform-aware factory. Confirmed bug: one window constructed the Windows-only implementation directly;
the whole app crashed on macOS the moment a user opened that window. Tests did not catch it (the
Windows-only test correctly skips on macOS).

- Grep the whole codebase for the old concrete type's name and fix every hit.
- A port is not done until the real app has been run on the other platform and every window that might
  touch the service has been opened.

## Files and folders

- `Environment.SpecialFolder.MyDocuments` may be redirected to OneDrive (Windows) or iCloud Drive (macOS).
  Verify the real output path when debugging file I/O.
- User settings and secrets live in the per-user app-data folder (`settings.json`, `secrets.json`, in
  `.gitignore`), never next to the program. `Environment.SpecialFolder.ApplicationData` is, since .NET 8:
  Windows `%APPDATA%`, macOS `~/Library/Application Support` (not `~/.config`), Linux `~/.config`
  (Microsoft Learn, "GetFolderPath behavior on Unix"). Write the real per-OS path in user guides. On
  macOS/Linux create `secrets.json` owner-only (`File.SetUnixFileMode`, 0600) before writing a secret to it.
  Moving settings out of an older location (e.g. Documents) is automatic: write, read back, compare, then
  delete the old file and leave a short note saying where they went.

## Screenshots of the program (DOCUMENTATION.md, "Screenshots")

- Give the desktop host a developer-only switch, for example `--screenshot <name> <out.png>`, that builds
  the named window with fixture or demo data (never the user's settings: point the settings folder at a
  temporary one), waits for layout and rendering (`Dispatcher.UIThread` idle, then a short poll for
  tiles or async content — no fixed sleep as the only wait), renders it with `RenderTargetBitmap`, saves
  the PNG and exits. Keep the switch out of the user-facing help.
- Scale: new projects render at 2 (sharp on high-resolution screens and in print). A project whose guides
  already crop or blank parts of pictures by pixel position keeps the scale and window size those
  positions were measured at, set once in its shot list — changing it would move every crop.
- Isolate the owner's data (DOCUMENTATION.md, "The capture command cannot see the owner's data"): on Linux
  set `HOME`, `XDG_CONFIG_HOME`, `XDG_DATA_HOME`, `XDG_CACHE_HOME` and `XDG_DOCUMENTS_DIR` to folders
  inside a throw-away folder, **create every one of them first**, and start the program with that folder as the
  current directory. Reason: on Linux and macOS `Environment.GetFolderPath` returns an empty string for a
  special folder that does not exist (it only checks, unless `SpecialFolderOption.Create` is passed), so
  `Path.Combine("", "MyApp", "Logs")` becomes a path relative to the current directory — a capture run
  from the repository wrote its log files into the repository (2026-12-12, CHANGELOG 1.4.0). The same
  empty string can bite the real program: code that builds a folder from `GetFolderPath` treats "" as
  "not available" and falls back, or passes `SpecialFolderOption.Create`.
- On Linux and in CI, run it under a virtual display: `xvfb-run -a dotnet <Desktop.dll> --screenshot …`.
  Fonts differ between machines, so pictures are committed as made on one machine and never compared byte
  for byte in CI.

## Packages

- List a NuGet package in CLAUDE.md (version and reason) **before** adding it (PRINCIPLES.md, P15).
- Prefer fully managed packages (they run on the Raspberry Pi/ARM64 without native builds). Check a
  package's supported runtimes before adding it.
- **Microsoft.Data.Sqlite** pulls a vulnerable native SQLite (CVE-2025-6965). Pin
  `SQLitePCLRaw.lib.e_sqlite3` to **3.50.3 or later** in every project that references it, keep a test that
  asserts the loaded native version, and do not remove the pin until the fix is confirmed upstream.
- Packages that ship native runtimes for many targets: reference only the runtime you need (for example
  a CPU-only runtime rather than an "all runtimes" bundle that drags in GPU libraries for x64 only). Large
  model or data files are downloaded or supplied by the user, never bundled.

## .NET session start additions

Add to WORKFLOW.md's checklist:
- `dotnet build <solution>.slnx` and `dotnet test <solution>.slnx` before changing anything.
- Never use `CheckBox` in new UI work.
- For any new `ToggleButton`: dedicated converter, `Mode=OneWay` if a command also drives it, full
  three-selector style set.
- Evenly spaced layout → `UniformGrid`; per-row lookups → `MultiBinding`.
- New platform-specific service → grep every construction site.
