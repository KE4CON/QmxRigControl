# QmxRigControl — Findings Ledger

Every audit and test session, newest first, and what happened to each finding.
(KE4CON Engineering Standard — QA.md and AUDIT-TRAIL.md, §2.)

Status: ☑ fixed (name the regression test) · ◐ partial · ☐ open · ⏸ won't-fix (give the reason).

## Adoption audit — KE4CON Engineering Standard v1.5.0 (2026-12-19)

Reviewed 5d5f644c2f against Engineering-Standards 6dca62e482 (Full). Confirmed the Claude import, version workflow, Git attributes, ignore file and change log. Updated the local copy from 1.4.0. This review covers repository setup. Product behavior remains unverified.

- ☐ Principles and audit trail. Record an independent source, relevant decision and observed result for the scenario below.
- ☐ Documentation. Verify the guide rebuild and drift check or document the equivalent process. No docs/build_all.py was found. Check recovery steps against the current guide.
- ☐ QA and workflow. Confirm all three platform jobs on this revision.
- ☐ Distribution. Verify release evidence for applicable targets, including signing where required. Record any inapplicable gates with reasons.
- ☐ .NET. Check framework and package pins, cancellation and UI dispatch against STACK-DOTNET.md for applicable code.
- ☐ P17. Disconnect CAT in demo mode or with a simulator. Verify the last log entry survives and reconnecting cannot key the transmitter. Record first use, repeat use and recovery by supported platform, including elapsed time, errors, prompts and help needed.

## Audit hooks — fill in once, keep current

| Hook | This project |
|---|---|
| **Languages / stack** | C# / .NET 10, Avalonia 12 (UI from Phase 2) |
| **Build command** | `dotnet build QmxRigControl.slnx -warnaserror` |
| **Test command** | `dotnet test QmxRigControl.slnx` |
| **Coverage command** | `dotnet test QmxRigControl.slnx --collect:"XPlat Code Coverage"` |
| **Static analysis / lint** | compiler warnings (zero-warning gate in CI) |
| **Run / launch the app** | `dotnet run --project QmxRigControl.UI` (Demo QMX / Demo QDX need no radio) |
| **Input-parsing surfaces** (fuzz targets, M3) | `CatFrameParser.Feed`, `IfStatus.TryParse`, `FirmwareInfo.Parse`, `Transceiver.ParseCwBuffer` |
| **Reference oracle** (M2) | QMX CAT manual 1_04_003; QDX operating manual 1_08 §4.10 |
| **Concurrency hot spots** (M5) | `Transceiver` request gate + pending reply; poll loop vs UI commands; `SerialCatTransport` write gate |
| **Security-sensitive surfaces** (M6) | none yet (no network) |
| **Real-world side effects** (P8) | `Transceiver.SetTransmitAsync`, `SendCwAsync` (gated by `TransmitAllowed`); later MM writes to EEPROM |
| **Canonical spec / docs to check against** (M9) | as Reference oracle |
| **Known-latent list** | see CLAUDE.md "Unverified on hardware" |

---

## Candidates for the standard

- ☐ ADIF read/write and the WSJT-X UDP "Logged ADIF" reader as standard templates — evidence: QmxRigControl
  Phase 3 (2026-12-25) wrote them fresh rather than copy IcomRigControl's — general because: every KE4CON
  radio app logs contacts.
- ☐ IcomRigControl's ThemeManager (Theme* keys, 11 styles, light/dark, accents) as a standard template, so
  sibling apps share one look without copying code — evidence: QmxRigControl Phase 2 (2026-12-13) had to
  freeze the default palette instead of copying it — general because: every KE4CON Avalonia app wants it.

---

## Sessions

### 2026-12-25 — Phase 3B transmit protection checks (Claude, Linux container)
Scope: unit tests for `TransmitGuard` and the main window against the demo radio. Not covered: a real
QMX's SW readings, a real high-SWR load, a paddle keying the radio.
- ☑ A single SWR spike on key-down does not trip; two readings in a row do. Test: `TwoHighReadingsTripAndItStaysTripped`.
- ☑ The stop survives unkeying and re-keying from the radio, and unlock is refused until cleared. Test:
  `HighSwrUnkeysLocksAndStaysLockedUntilCleared`.
- ☑ USB/DIGI audio can cross a band edge even with the dial inside — the check includes 3 kHz of audio.
  Test: `TransmitGuardTests.BandCheck`.
- ☑ The stop message is shown only after the radio confirms the unkey (otherwise the "connected" status
  after a successful command would overwrite it); the test first waited only for unkey and failed in a
  Release run — it now waits for the message.
- ☐ Real radio: SW scale, settling time, whether TX0 stops a paddle — see CLAUDE.md Unverified.

### 2026-12-25 — Phase 3A waterfall checks (Claude, Linux container)
Scope: unit and integration tests (164), the waterfall window rendered off-screen at 1100 px and 800 px
wide (portrait Touch Display 2 at 150 %) and looked at; SDL3 capture end to end through SDL's "disk" input
driver. Not covered: a real radio's I/Q, a real sound card, the Pi 5's speed, touch input on real hardware.
- ☑ FFT checked against a plain DFT; a tone lands in the right bin on both sides of centre; a full-scale
  tone reads 0 dBFS; Swap I/Q mirrors. Tests: `DspTests`.
- ☑ Hard-keyed simulated CW splattered clicks across the whole picture (horizontal stripes) — the simulator
  now shapes keying with a ~4 ms rise and fall, as a real transmitter does. Seen in the rendered window.
- ☑ Disconnecting while the waterfall ran would have sent Q90 after the radio was already released —
  I/Q mode is now turned off before the radio is let go. Test: `WaterfallDemoTests`.
- ☑ A tap that starts a pinch would have retuned the radio — tuning now happens on release, only if the
  finger didn't slide or pinch.
- ☑ Capture that goes silent (cable pulled) stops with a plain message instead of hanging. Test:
  `WaterfallViewModelTests.CaptureFailureStopsAndSaysSo` (simulated failure; real unplugging not tried).
- ☐ Real QMX/QMX+ and QDX: Q9 syntax, channel order, centre offset, sound-card name — see CLAUDE.md
  Unverified. ☐ Waterfall CPU on the Pi 5.

### 2026-12-25 — Phase 3 logger checks (Claude, Linux container)
Scope: unit and integration tests (116), the Logbook window rendered off-screen and looked at. Not covered:
a running WSJT-X or JTDX, a real radio, Windows/macOS desktops (CI builds and tests there only), the P17
operator acceptance check (needs a person at each platform).
- ☑ UDP port already taken (GridTracker/JTAlert often hold 2237) is explained in plain words, not thrown.
  Test: `LoggerViewModelTests.WsjtxPortInUseExplainsItself`, `WsjtxListenerTests.PortInUseIsReported`.
- ☑ A failed save leaves the entry on screen so nothing typed is lost (P17). Tests:
  `RefusesBadCallAndKeepsEntry`, `RefusesBadFrequencyAndKeepsEntry`.
- ☑ Search text containing `%` or `_` matched everything (SQL LIKE wildcards) — escaped. Test:
  `LogStoreTests.LikeWildcardsInSearchAreLiteral`.
- ☑ CI (Linux, PR #5) failed `TransceiverTests.RadioErrorReplySurfacesAsCatException`: the simulated radio
  raised each write's reply on its own `Task.Run`, so an `ID020;` could overtake the `?;` before it — a
  real port never reorders bytes. Fixed: replies are chained in write order. Test:
  `TransceiverTests.SimulatedRadioNeverReordersReplies` (the race is rare; the new test did not fail on the
  old code locally in one run, so the CI failure is the evidence).
- ☐ P17 acceptance check (log, repeat, recover from a missing radio and a busy WSJT-X port) with an operator
  on Windows, macOS and Linux — not yet run.

### 2026-12-13 — Phase 2 window check (Claude, Linux container, Avalonia headless renderer)
Scope: the main window rendered off-screen in three states (not connected, Demo QMX, Demo QDX) and
looked at. Not covered: a real desktop on Windows/macOS, a real radio, keyboard/screen-reader use.
- ☑ The QMX layout ran past the bottom of a 720-px window (levels hidden behind the status line) — fixed:
  controls area now scrolls and the default height is 780. Check: rendered again, all panels visible.
- ☐ The screenshot harness the standard asks for (`--capture-shots`, shot list, throw-away HOME) is not
  built yet; this check used a scratch program outside the repository.

### 2026-12-13 — Adoption audit — KE4CON Engineering Standard v1.4.0 (new project)
Scope: new repository; compared against every standard document.
- ☐ No end-user guides or docs pipeline yet (`docs/build_all.py`, chapters, web reader, drift guard). Due
  with Phase 2, when there is something to document.
- ☐ No screenshot shot list or capture harness (DOCUMENTATION.md "Screenshots"). Due with Phase 2's first window.
- ☐ No release / signing workflow (DISTRIBUTION.md). Due before the first release.
- ☐ No hardware session yet; Verified list is empty. Needs Jim's radios and firmware versions.
- ☐ CAT reply formats taken from the manuals via one reading only; P2 asks for a second, independent
  check — rendered pages, and real replies from the radio — before any line moves to Verified.
