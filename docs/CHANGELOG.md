# QmxRigControl — Change Log

A running list of changes, newest first, so you can see at a glance what was done and when. Each entry
notes the pull request (PR) it landed in, so it can always be traced back in the git history.
(KE4CON Engineering Standard — AUDIT-TRAIL.md, §1.)

---

## 2026-12-14

- **Engineering Standard 1.4.1 (sync branch).** Updated the shared rules from 1.4.0. Before proposing a change, check prior decisions, corrections and commitments. Explain what changed and keep the approved choice until the owner agrees to a replacement.

## 2026-12-13

### Phase 1: talk to a QMX or QDX (PR #1)

The engine that speaks the radios' CAT language, and a model of the radio the rest of the program
will use. On connect it checks that a QRP Labs radio is answering, reads the firmware version, and
works out whether it is a QMX/QMX+ or a QDX so it only ever sends a QDX the commands a QDX knows. It
reads both VFOs, mode, transmit state, split, RIT and AF gain, and on a QMX also RF gain, keyer speed,
S-meter, SWR, power, the LCD text and the CW decoder. It can set frequency, mode, split, RIT, gains and
keyer speed, change band, key the transmitter and send CW text.

Keying the transmitter and sending CW are locked until the operator unlocks them, and a built-in
simulated radio lets everything run with no radio attached. Not yet tested on a real radio.

### Project started

Empty repository, KE4CON Engineering Standard 1.4.0, GPL-3.0-or-later.
