# QmxRigControl — Findings Ledger

Every audit and test session, newest first, and what happened to each finding.
(KE4CON Engineering Standard — QA.md and AUDIT-TRAIL.md, §2.)

Status: ☑ fixed (name the regression test) · ◐ partial · ☐ open · ⏸ won't-fix (give the reason).

## Audit hooks — fill in once, keep current

| Hook | This project |
|---|---|
| **Languages / stack** | C# / .NET 10, Avalonia 12 (UI from Phase 2) |
| **Build command** | `dotnet build QmxRigControl.slnx -warnaserror` |
| **Test command** | `dotnet test QmxRigControl.slnx` |
| **Coverage command** | `dotnet test QmxRigControl.slnx --collect:"XPlat Code Coverage"` |
| **Static analysis / lint** | compiler warnings (zero-warning gate in CI) |
| **Run / launch the app** | none yet (Phase 2) |
| **Input-parsing surfaces** (fuzz targets, M3) | `CatFrameParser.Feed`, `IfStatus.TryParse`, `FirmwareInfo.Parse`, `Transceiver.ParseCwBuffer` |
| **Reference oracle** (M2) | QMX CAT manual 1_04_003; QDX operating manual 1_08 §4.10 |
| **Concurrency hot spots** (M5) | `Transceiver` request gate + pending reply; poll loop vs UI commands; `SerialCatTransport` write gate |
| **Security-sensitive surfaces** (M6) | none yet (no network) |
| **Real-world side effects** (P8) | `Transceiver.SetTransmitAsync`, `SendCwAsync` (gated by `TransmitAllowed`); later MM writes to EEPROM |
| **Canonical spec / docs to check against** (M9) | as Reference oracle |
| **Known-latent list** | see CLAUDE.md "Unverified on hardware" |

---

## Candidates for the standard

- ☐ (none yet)

---

## Sessions

### 2026-12-14 — Engineering Standard 1.4.1 (sync branch)

Compared the 1.4.0 copy at `5d5f644` with the shared standard. Checked the 12 generated files against `sync_standard.py` output from Engineering-Standards commit `5cca288`. This check covers the standards files only. Application behavior was outside its scope.

### 2026-12-13 — Adoption audit — KE4CON Engineering Standard v1.4.0 (new project)
Scope: new repository; compared against every standard document.
- ☐ No end-user guides or docs pipeline yet (`docs/build_all.py`, chapters, web reader, drift guard). Due
  with Phase 2, when there is something to document.
- ☐ No screenshot shot list or capture harness (DOCUMENTATION.md "Screenshots"). Due with Phase 2's first window.
- ☐ No release / signing workflow (DISTRIBUTION.md). Due before the first release.
- ☐ No hardware session yet; Verified list is empty. Needs Jim's radios and firmware versions.
- ☐ CAT reply formats taken from the manuals via one reading only; P2 asks for a second, independent
  check — rendered pages, and real replies from the radio — before any line moves to Verified.
