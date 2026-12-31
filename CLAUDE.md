# QmxRigControl — Project Rules (CLAUDE.md)

## Project Identity
Name: QmxRigControl
Author: Jim, KE4CON
Language: C# (.NET 10 LTS)
UI Framework: Avalonia 12.x (cross-platform desktop — macOS, Windows, Linux, Raspberry Pi). Version
decisions are in `standards/STACK-DOTNET.md`.
Target radios: QRP Labs QMX / QMX+ and QDX, over the radio's USB virtual COM port (CAT).
Sibling project: github.com/KE4CON/IcomRigControl — same layering, same standard, same "local log is
the backup of record" rule. When a service there fits (ADIF, callsign lookup, LoTW, WSJT-X UDP),
bring it across deliberately, one piece per PR, with its tests.

## KE4CON Engineering Standard (applies to this project)
This project follows the **KE4CON Engineering Standard** — the copy in `standards/` (version in
`standards/VERSION`; source: github.com/KE4CON/Engineering-Standards). It is part of these
instructions; the rules in it apply to every change here. Do not edit files in `standards/` — update the
standard upstream and re-sync with its `scripts/sync_standard.py`.

@standards/ESSENTIALS.md

The full documents are in the same folder — read the relevant one when the task calls for it (they are
deliberately NOT imported, to keep every session's context small): `standards/PRINCIPLES.md` (the why
behind each rule), `standards/QA.md` (gates and the M0–M12 audit methods — read before any audit),
`standards/AUDIT-TRAIL.md` (record formats), `standards/WORKFLOW.md`, `standards/DOCUMENTATION.md`
(read before writing any guide), `standards/DISTRIBUTION.md` (signing and releases),
`standards/STACK-DOTNET.md` (.NET projects only).

Where this project's CLAUDE.md is stricter than the standard, this file wins. Where it is looser, the
standard wins. Project-specific records live below: scope decision, layers, phases, Verified/Unverified
lists, decision records, packages.

Audit trail for this project: `docs/CHANGELOG.md` (changes) and `docs/internal/audit/FINDINGS.md`
(audits, test sessions, and their findings).

## Supported Radios — Scope
QMX, QMX+, QMX+2 and QDX only. The QMX+2 (qrp-labs.com/qmxp/qmxp2.html, 2026) is a QMX+ with a doubled
4+4 BS170 PA (about 6–10 W at 12 V before the power setting) and its own firmware build, told apart by
a resistor on BAND_0; QRP Labs says nothing about its CAT differing, so it shares the QMX code path until
a real one says otherwise. Jim owns a QMX+ and a QDX and has a QMX+2 kit on order (2026-12-28). The CAT protocol does not distinguish a QMX from a QMX+ (both report a "QMX"
firmware suffix — unverified), so they share one code path. Support is claimed only for radios that
have been through the hardware checklist (P3); until then every claim is "not yet tested on a real
radio". Jim owns a QMX+ (2026-12-25) and two QDX kits, low and high band, not yet built (2026-12-31), the QMX+ on the firmware it shipped with; version to be read from the
radio (the main window shows it on connect). It may be older than CAT manual 1_04_003, so expect some
commands (for example `Q9`) to be refused: each refusal must show in the status line, never crash.

## Core Design Principle: the local log is the backup of record
Every QSO lands in QmxRigControl's own local log first. Uploads and integrations (LoTW, QRZ, Cloudlog,
WSJT-X, N1MM) are one-way, best-effort additions and never a gate on saving a QSO (P4).

## Architecture Layers (never mix concerns across layers — P7)
- Layer 1 — **CatEngine**: CAT framing (`;`-terminated ASCII), command constants, request builders,
  reply parsers, the `ICatTransport` interface, the USB serial transport and the simulated radio.
  No UI, no radio model.
- Layer 2 — **RigModel**: `Transceiver` — the radio as properties, events and async commands; radio
  identification and capabilities; polling; the transmit gate. Consumes CatEngine only.
- Layer 3 — **Services** (Phase 3+): logger, ADIF, lookups, settings, integrations. Consume RigModel only.
- Layer 4 — **UI**: Avalonia views and view-models. Never calls CatEngine; it gets a `Transceiver` only
  from `RigModel.TransceiverFactory`. It may use CatEngine's plain data enums (`OperatingMode`,
  `RadioFamily`) — types, not protocol.
- Beside the layers — **Dsp** (pure computation, no I/O: FFT, I/Q spectrum, waterfall history and
  pixels, display processing, signal finder, the simulated I/Q source and the `IIqSource` interface) and
  **Audio** (the only project that knows SDL3: lists sound-card inputs and captures I/Q as an `IIqSource`).
  The UI may use both. The waterfall never talks to the radio: it asks the main window through
  `IWaterfallHost` (tune, RIT, I/Q mode on/off), so every radio failure still lands in `RunAsync`.
- Every radio command from the UI goes through `MainWindowViewModel.RunAsync`, which shows failures in
  the status line (P6). Radio events are marshalled with `IUiDispatcher` (tests use the immediate one).
- Latched buttons (band, mode, split, RIT, TX lock, PTT) are `Button` + `Classes.on`, never `ToggleButton`
  (STACK-DOTNET's ToggleButton rules). No CheckBox anywhere.
- Look: IcomRigControl's Theme* resource keys with its default "Soft raised · Light · Amber" values, fixed
  in App.axaml. Its ThemeManager is deliberately NOT copied (standard 1.4.0: shared code becomes a
  standard template, never copied between projects) — see the findings ledger.

## CAT protocol notes (sources: QMX CAT manual 1_04_003; QDX operating manual 1_08 §4.10)
- Every command ends with `;`. Never send CR or LF: a CR switches the radio's port to terminal mode.
- Set commands give no reply on success and `?;` on failure. `?;` carries no command code, so the
  Transceiver keeps one request outstanding at a time and follows each set with `ID;` — an `ID020;`
  with no `?;` before it proves the set was accepted.
- The QDX supports a small subset (FA/FB/FR/FT/MD/IF/TX/RX/TQ/SP/RT/RU/RD/AG/VN/ID + Q-commands).
  QMX-only commands are gated by `RadioCapabilities` so they are never sent to a QDX.
- The QMX menu manager (`MM`/`ML`) writes to EEPROM — Phase 5, behind its own guarded path (P8).

## Feature Phases — Status
- **Phase 1 — CAT engine + rig model + simulated radio.** COMPLETE 2026-12-13 (PR #1, 52 tests).
- **Phase 2 — Main window** (frequency A/B, tuning, bands with per-band memory, mode, split, RIT,
  TX lock + PTT, AF/RF gain, keyer speed, meters, QMX LCD mirror, CW decoder text, Demo QMX / Demo QDX,
  settings). IN PROGRESS (PR #2 merged 2026-12-25), 81 tests. Not COMPLETE until the user guide exists (docs pipeline ☐).
  Tune (carrier) is left out until how the QMX does it over CAT is confirmed.
- **Phase 3 — Logger.** IN PROGRESS. Main part merged 2026-12-25 (PR #5 merged, 117 tests): `LogStore` (SQLite,
  soft delete, daily backup), ADIF journal written before every database insert, ADIF import (duplicates
  skipped) and export, the Logbook window (Ctrl+L) with rig-filled frequency/mode, worked-before, undo,
  search, and WSJT-X "Logged ADIF" over UDP. Callsign lookup (QRZ/HamQTH, needs secrets handling) is 3C.

Build order from here (decision D). Each line is one or more PRs; "(Tab5)" marks ideas taken from the
Tab5 QMX panadapter as ideas only — our own code, nothing copied. Every new window must work on Jim's
Raspberry Pi 5 with the 10.1" Touch Display 2 (1200 × 1920, portrait by default; landscape too): touch
targets at least 44 px, no hover-only controls, no window wider than the screen. Large text preference
(Jim, 2026-12-28): text and controls big enough to read easily on the 10" screen.
- **Phase 3A — Live waterfall** (I/Q over the radio's USB audio via `Q9`, click-to-tune, band-plan strip;
  QMX/QMX+ and QDX). IN PROGRESS (PR #6, 164 tests): built and tested in demo mode with the extras (Tab5):
  zoom and pan (48 kHz down to 2 kHz; wheel, pinch or buttons), the picture holds still while tuning (the
  marker moves), colours, black level, contrast, smoothing, peak hold, flattened noise floor, snap to the
  nearest CW signal, RIT by tapping a signal. Capture of the radio's USB audio through SDL3 is tested with
  SDL's file-backed "disk" input only. Not COMPLETE until it has shown a real QMX/QDX (see Unverified).
- **Phase 3B — Transmit protection** (Tab5): high-SWR cutoff (QMX/QMX+; default 3.0:1, latched until
  cleared), band check before transmitting (dial plus audio tone; cannot stop a paddle on the radio).
  IN PROGRESS (PR #7): `Services.TransmitGuard` — two SWR readings in a row at or above `SwrCutoff` (1.5–10)
  unkey and lock transmit until "Clear SWR stop"; PTT refused unless the whole signal (dial, plus 3 kHz of
  audio in USB/LSB/DIGI) is inside one band (`BandCheck`). Both settings get a control in Phase 5's editor.
- **Phase 3F — Switching radios on one Pi** (Jim, 2026-12-28: one Pi screen unit, one USB cable moved
  between the QMX+, QDX and QMX+2). Works today: Connect identifies the radio and shows only its controls;
  the waterfall finds the sound card by name. Missing: noticing the cable was pulled (today it only says
  "Radio not answering" until Disconnect) and offering the new radio's port when one is plugged in; settings
  kept per radio (band memory, tune step, waterfall offset/levels, SWR cutoff, audio input), chosen by what
  the radio reports and nameable by the operator, since a QMX+ and QMX+2 may report alike; the logbook
  recording which radio and power (ADIF MY_RIG, TX_PWR) on each contact. Jim's radios (2026-12-31): QMX+,
  QMX+2 (kit coming), and two QDX kits, the low-band and the high-band version. Nothing in the QDX CAT
  manual tells the two QDX versions apart (both answer the same VN, as far as documented), so each radio
  gets a profile the operator picks or names on first connect, and the profile sets which band buttons show
  (a QDX shows only its own bands; today every band shows and the radio refuses ones it can't do).
  QDX bands (qrp-labs.com/qdx.html, 2026-12-31): low-band version 80/60/40/30/20 m; high-band version
  20/17/15/12/11/10 m. 11 m is not an amateur band in the US: no band button, and the band check refuses
  transmit there. QRP Labs recommends QDX firmware 1_10 for now (1_12 has reported issues); a firmware
  setting can move the QDX to other bands after hardware changes, so the profile's band list is editable.
- **Phase 3G — Getting contacts into Ham Radio Deluxe** (Jim, 2026-12-31: HRD Logbook is his master log;
  part of the 3D logbook work). This program's log stays the first copy (P4); HRD gets a copy.
  1. ADIF that HRD reads fully: today we write CALL, QSO_DATE/TIME_ON(/OFF), FREQ, BAND, MODE/SUBMODE,
     RST_SENT/RCVD, NAME, GRIDSQUARE, STATE, COMMENT, TX_PWR, STATION_CALLSIGN, MY_GRIDSQUARE. Add OPERATOR,
     QTH, MY_RIG (which radio — see 3F) and the POTA/SOTA fields (SIG/SIG_INFO, MY_SIG/MY_SIG_INFO) with 7.
     HRD's import fills country and zones itself. Check with a real HRD import before calling it done.
  2. Over the home network: send each new contact to HRD's "QSO Forwarding → UDP Receive" in WSJT-X's
     Logged ADIF format (HRD 6.4.0.886+; its guide uses port 2333 on 127.0.0.1), to the HRD computer's
     address or a multicast group. Whether HRD accepts it from another computer is UNVERIFIED — Jim tests.
     Fallback: write the not-yet-sent contacts as an ADIF file into a shared folder on the HRD computer and
     import it there. Either way: only contacts not sent before, marked sent once delivered, and a resend.
     Sources: support.hamradiodeluxe.com articles 51000052684 (QSO forwarding), 51000052694 (ADIF import).
- **Phase 3C — Callsign lookup** (QRZ/HamQTH; secrets in secrets.json, owner-only, never in settings.json).
- **Phase 3D — Logbook extras** (Tab5): edit a logged contact, needed/confirmed marks (new country/band/state,
  using the log plus a LoTW confirmations file), log check (missing call/date/reference), export part of the
  log (today, or ticked), contest and Field Day logging (serials, class/section, contest name, dupe
  warnings), signal report from the S-meter (QMX; S9 level checked on a real radio first), logging from
  JS8Call, passing logged contacts on to GridTracker/JTAlert in WSJT-X's format.
- **Phase 4 — QMX CW** (keyboard/macro sending via KY, keyer speed, decoder window via TB) plus (Tab5):
  NEXT button (CQ → report → thanks and log), Stop (drops queued text not yet sent to the radio), two sets
  of six messages (general; contest with serials), station card picked from the decoded CW.
- **Phase 5 — QMX settings editor** (MM/ML browse, backup, guarded restore) plus (Tab5): CW profiles (pitch
  and filter widths — radio settings), settings backup to one file and restore (passwords never in plain
  text in it).
- **Phase 6 — Spots and propagation** (Tab5; needs internet, says so when it is missing): POTA, SOTA,
  DX-cluster and RBN spots on the waterfall (worked-on-band shown gray, click to tune), on-air-now list (last
  30 minutes), spot alerts for a watch list, who-is-hearing-me map and list (RBN, PSK Reporter, WSPRnet),
  band conditions (SFI, A, K, day/night ratings), NCDXF beacon schedule (click to listen).
- **Phase 7 — Portable operating**: POTA/SOTA activation mode, plus (Tab5) self-spot to POTA after the
  operator confirms (public once sent — P8 gated), places nearby saved for offline use, more award programs
  (WWFF, IOTA, GMA, WCA, WWBOTA).
- **Phase 8 — Radio, sound and convenience** (Tab5): 32 memory channels (frequency, mode, name), practice
  stations on the demo radio (never keys a real radio), listen through the computer (CW/SSB/AM from the
  I/Q; noise reduction, auto-notch, stereo CW later), receive recorder, four voice messages (QMX/QMX+ with
  SSB firmware), sharing the radio with WSJT-X/fldigi/N1MM (a local CAT server on this computer only — P9).
- **Phase 9 — Built-in RTTY and Olivia** (works on QMX, QMX+ and QDX), then PSK31/63 if wanted (QRP Labs
  says the QDX is not suitable for PSK31). FT8/FT4/WSPR stay with WSJT-X, JS8 with JS8Call, SSTV later.
- **Later:** LoTW, QRZ, Cloudlog and eQSL uploads.
- **Left out** (decision D; any can move up on request): auto-answering CQ robot, web/phone control and
  network commands (no login yet), web radio, WeFax/NavTex, battery/screen/Bluetooth/SD tools, WiFi/clock/GPS
  setup, the Tab5 firmware updater.

## Verified on hardware
Nothing yet.

## Unverified on hardware (never present as fact — P5)
- The IF reply layout. The QMX manual lists the fields in order but gives no example string; the parser
  uses the TS-480 positions (see `IfStatus`) and rejects any other length.
- What a QMX+2 reports to VN (any suffix containing "QMX" is taken as the QMX family and shown as sent),
  whether its CAT differs at all, and its SW/PC meter scales at up to 10 W.
- Whether a QMX+ reports a `QMX` suffix in its VN reply, and what VN looks like on current QDX firmware.
- The reply widths of KS, SM and SA (the manual gives units but no example).
- The SM reference level (what dB value corresponds to S9).
- Whether a QDX answers `AG;` in the QMX's `0nnn` quarter-dB form or in plain dB (its manual's example is a set).
- Whether every set command really is silent on success on both radios (the ID-after-set confirm relies on it).
- Whether any QMX/QDX CAT reply is affected by the "TS-480 compatibility" menu option other than KY.
- What the radio answers to FA/FB outside the bands it covers (assumed `?;`, shown in the status line).
- The S-meter bar's full scale (100 dB) and the meter poll rate (250 ms) on a real radio's CAT port.
- I/Q mode (`Q9`, listed in both CAT manuals; lasts for the session, not written to EEPROM): the set syntax
  (`Q91;`/`Q90;` assumed — the manual gives the values, not an example), the I/Q channel order (the
  waterfall's Swap I/Q button and `WaterfallSwapIq` setting cover either), any frequency offset between the
  dial and the centre of the I/Q signal (`IqCenterOffsetHz`, 0 until measured), whether that offset changes
  in CW mode, and whether audio programs such as WSJT-X can work while it is on (the QDX manual says I/Q mode
  is not suitable for them).
- The name each system gives the radio's USB sound card (the waterfall looks for "QMX", "QDX", then
  "QRP Labs"; the operator can pick the input), and that SDL3 delivers it at 48 kHz stereo without loss.
- Waterfall speed and CPU on the Raspberry Pi 5 (2048-point FFT, about 23 lines a second).
- What the SW reply means on a real QMX/QMX+ (the cutoff assumes it is SWR ×100, e.g. `SW115;` = 1.15:1),
  and how quickly it settles after keying (the cutoff waits for two readings in a row, about 0.5 s).
- Whether `TX0;` stops a transmission keyed by a paddle or straight key plugged into the radio.
- RIT by tap: RC then RU/RD then RT1 is assumed to give the same offset whether the "CAT RU and RD" menu is
  absolute or relative.
- BU/BD band stepping order on a real QMX (follows the radio's own band configuration).
- WSJT-X logging has been tested only with packets this program builds from the documented format
  (NetworkMessage.hpp, community notes), not with a running WSJT-X or JTDX.

## Decision Records
- **A (2026-12-13, Jim) — a separate sibling app, not part of IcomRigControl.** IcomRigControl's scope is
  locked to three Icom radios; QMX/QDX support lives here in its own private repo, KE4CON/QmxRigControl.
- **B (2026-12-25, Jim) — the live waterfall is built right after the logger**, ahead of QMX CW and the
  settings editor. Findings: Jim's inspiration for this app is the Tab5 QMX panadapter
  (github.com/SteffenLav/qmx-panadapter, community), whose centrepiece is the waterfall. The logger stays
  first because worked-before marks need the local log. Would reopen it: I/Q mode not working on a real
  QMX or QDX.

- **C (2026-12-25, Claude, for Jim's review) — where the log lives, and writing the logger fresh.**
  The database is in the per-user settings folder (`log/qmxrigcontrol-log.sqlite`, daily copies in
  `log/backups/`), not Documents, because OneDrive/iCloud can sync a SQLite file half-written. The ADIF
  journal (every contact ever logged, plain text) and exports go to Documents/QmxRigControl/Logs where people
  look for files; both paths are shown at the foot of the Logbook window (P17). The logger, ADIF and
  WSJT-X code are written fresh rather than copied from IcomRigControl, because standard 1.4.0 says shared
  code becomes a standard template, never a copy between projects; the files stay compatible (same ADIF
  field names, UTF-8 byte lengths). Would reopen it: the ADIF/WSJT-X code becoming a standard template.

- **D (2026-12-25, Jim) — build the Tab5 ideas list, except its "leave out" table**, in the order above.
  Source: the list made in the project's "Find QMX app ideas from video" thread (Tab5 ideas for
  QmxRigControl, 2026-12-25), from Steffen Lav OZ1LAV's Tab5 QMX panadapter (github.com/SteffenLav/
  qmx-panadapter, GPL-3.0, community) and M0FXB's video. Ideas only: no code, text or images are copied
  (P16). Built-in RTTY/Olivia is included, late (Jim: "incorporate everything else"). Also: the app must run
  on Jim's Raspberry Pi 5 (4 GB) with the 10.1" Touch Display 2. Would reopen: Jim moving a left-out item up,
  or a real radio showing an idea can't work (for example I/Q mode). 2026-12-28: a link to a Tab5 itself was
  considered and dropped (Jim has no Tab5; the Pi with this app does the job).

## Packages (P15 — list before adding)
- System.IO.Ports 10.0.9 (CatEngine — serial port).
- Avalonia, Avalonia.Desktop, Avalonia.Themes.Fluent, Avalonia.Fonts.Inter 12.1.0 (UI).
- CommunityToolkit.Mvvm 8.4.1 (UI view-models).
- Microsoft.Data.Sqlite 10.0.10 (Services — the log database) with SQLitePCLRaw.lib.e_sqlite3 3.50.3 pinned
  (CVE-2025-6965, STACK-DOTNET); `LogStoreTests.NativeSqliteIsPatched` checks the loaded version.
- ppy.SDL3-CS 2026.1217.0 (Audio — capturing the radio's I/Q from its USB sound card for the waterfall).
  MIT; SDL3 natives for win-x64/arm64, osx-x64/arm64, linux-x64/arm64 (the Pi 5) in the package. Chosen
  2026-12-25 over PortAudioSharp2 (no stated license, last update Oct 2025) and per-OS code (three back ends).
  Only `QmxRigControl.Audio` references it, behind `IIqSource`, so it can be swapped. Jim to confirm at review.
- xunit 2.9.3, xunit.runner.visualstudio 3.1.4, Microsoft.NET.Test.Sdk 17.14.1, coverlet.collector 6.0.4 (tests).
