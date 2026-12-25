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
QMX, QMX+ and QDX only. The CAT protocol does not distinguish a QMX from a QMX+ (both report a "QMX"
firmware suffix — unverified), so they share one code path. Support is claimed only for radios that
have been through the hardware checklist (P3); until then every claim is "not yet tested on a real
radio". Which radios and firmware Jim owns: TO BE RECORDED.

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
- **Phase 3 — Logger** (SQLite log of record, ADIF import/export, rig-filled frequency/mode, callsign
  lookup, WSJT-X UDP logging). IN PROGRESS (PR open), 116 tests. Done: `LogStore` (SQLite, soft delete,
  daily backup), ADIF journal written before every database insert, ADIF import (duplicates skipped) and
  export, the Logbook window (Ctrl+L) with rig-filled frequency/mode, worked-before, undo, search, and
  WSJT-X "Logged ADIF" over UDP. Still to do for Phase 3: callsign lookup (QRZ/HamQTH — needs secrets
  handling) as its own PR.
- **Phase 3A — Live waterfall** (I/Q over the radio's USB audio, click-to-tune, band-plan strip; QMX/QMX+
  and QDX). NOT STARTED. Runs after Phase 3 and before Phase 4 (decision B).
- **Phase 4 — QMX CW** (keyboard/macro sending via KY, keyer speed, decoder window via TB). NOT STARTED.
- **Phase 5 — QMX settings editor** (MM/ML browse, backup, guarded restore). NOT STARTED.
- **Later, on request:** LoTW/QRZ/Cloudlog upload, POTA/SOTA activation mode; ideas from the
  Tab5 panadapter (decision B): POTA/RBN/DX-cluster spots on the waterfall, worked-before and new-country
  marks from the local log, high-SWR transmit cutoff (QMX), band-edge check before keying.

## Verified on hardware
Nothing yet.

## Unverified on hardware (never present as fact — P5)
- The IF reply layout. The QMX manual lists the fields in order but gives no example string; the parser
  uses the TS-480 positions (see `IfStatus`) and rejects any other length.
- Whether a QMX+ reports a `QMX` suffix in its VN reply, and what VN looks like on current QDX firmware.
- The reply widths of KS, SM and SA (the manual gives units but no example).
- The SM reference level (what dB value corresponds to S9).
- Whether a QDX answers `AG;` in the QMX's `0nnn` quarter-dB form or in plain dB (its manual's example is a set).
- Whether every set command really is silent on success on both radios (the ID-after-set confirm relies on it).
- Whether any QMX/QDX CAT reply is affected by the "TS-480 compatibility" menu option other than KY.
- What the radio answers to FA/FB outside the bands it covers (assumed `?;`, shown in the status line).
- The S-meter bar's full scale (100 dB) and the meter poll rate (250 ms) on a real radio's CAT port.
- I/Q mode (`Q9`, listed in both CAT manuals; lasts for the session, not written to EEPROM): the I/Q channel
  order, any frequency offset between the dial and the centre of the I/Q signal, and whether audio programs
  such as WSJT-X can work while it is on (the QDX manual says I/Q mode is not suitable for them).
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

## Packages (P15 — list before adding)
- System.IO.Ports 10.0.9 (CatEngine — serial port).
- Avalonia, Avalonia.Desktop, Avalonia.Themes.Fluent, Avalonia.Fonts.Inter 12.1.0 (UI).
- CommunityToolkit.Mvvm 8.4.1 (UI view-models).
- Microsoft.Data.Sqlite 10.0.10 (Services — the log database) with SQLitePCLRaw.lib.e_sqlite3 3.50.3 pinned
  (CVE-2025-6965, STACK-DOTNET); `LogStoreTests.NativeSqliteIsPatched` checks the loaded version.
- xunit 2.9.3, xunit.runner.visualstudio 3.1.4, Microsoft.NET.Test.Sdk 17.14.1, coverlet.collector 6.0.4 (tests).
