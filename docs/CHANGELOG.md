# QmxRigControl — Change Log

A running list of changes, newest first, so you can see at a glance what was done and when. Each entry
notes the pull request (PR) it landed in, so it can always be traced back in the git history.
(KE4CON Engineering Standard — AUDIT-TRAIL.md, §1.)

---

## 2026-12-25

### Phase 3B: transmit protection (PR #7)

Also in this change: the program recognises the new QMX+2, and any other QMX-family radio whose firmware
adds something after "QMX" in its version reply. The main window shows exactly what the radio reported.
The plan gains an optional link to a Tab5 panadapter (on hold until Jim says he has one).

If the QMX or QMX+ reports an SWR of 3.0:1 or more twice in a row while you transmit, the program stops
transmitting and locks transmit. A red box under the PTT button says what happened. Transmit can't be
unlocked again until you press Clear SWR stop, so check the antenna first. The QDX doesn't report SWR,
so this works on the QMX family only.

PTT is also refused when any part of your signal would be outside an amateur band. In CW that means the
dial frequency; in USB, LSB and DIGI it is the dial plus up to 3 kHz of audio. The message says which band
edge is too close. Band edges are the US allocations. Neither check can stop a paddle or key plugged
straight into the radio.

### Phase 3A: the live waterfall (PR #6)

A Waterfall window (the Waterfall button, or Ctrl+B). Press Start and the radio switches to I/Q mode and
the window shows about 48 kHz of the band as a scrolling waterfall with a spectrum line above it. Tap or
click a signal to tune to it; with Snap on, the tap lands on the strongest signal within 300 Hz. With
"Tap sets RIT" on, a tap moves only the receiver and leaves your transmit frequency alone. A strip under
the frequency scale shows the band edges (red outside the band) and the usual CW and FT8 spots.

Zoom from 48 kHz down to 2 kHz with the − and + buttons, the mouse wheel or a two-finger pinch, and look
either side with ◀ and ▶. With Hold still on, the picture stays put while you tune and the dial marker
moves, until the dial nears an edge. Choose Classic, Amber or Grey colours; set the black level and
contrast yourself or leave Auto levels on; smooth the picture, show a slowly falling peak trace, or
flatten the noise floor. Swap I/Q mirrors the picture if a real radio sends its channels the other way.

Stop (or closing the window, or disconnecting) turns I/Q mode off again so WSJT-X can use the radio's
audio. The demo radios show a pretend 40 m and 20 m band. On a real radio the program reads the radio's
USB sound card (pick it from the list if it isn't found by name). This needs a new package, ppy.SDL3-CS
(MIT), listed in CLAUDE.md for Jim to confirm. Not yet tried on a real QMX or QDX.

### Build plan: the Tab5 ideas (PR #6)

Jim picked the Tab5 QMX panadapter ideas to build, apart from the ones the list suggested leaving out.
CLAUDE.md now lists the order: the live waterfall and its extras, transmit protection, callsign lookup,
logbook extras, CW, the settings editor, spots and propagation, portable operating, radio and sound
features, and built-in RTTY/Olivia. Every new window is to work on a 10.1" Raspberry Pi touchscreen.

### Plan: the live waterfall comes right after the logger (PR #4)

Jim chose to build a live waterfall with click-to-tune straight after the logger, ahead of CW sending and
the settings editor. The plan also lists other ideas from the Tab5 QMX panadapter for later: live spots,
worked-before marks, a high-SWR transmit cutoff and a band-edge check. No change to the program yet.

## 2026-12-19 — Engineering foundation

- Sync 1.4.0 to 1.5.0. Align Codex and Claude with the Full tier. Record review gaps and the proposed recovery exercise in the findings ledger. No runtime changes.

## 2026-12-25

### Phase 3: the logbook (PR #5)

A Logbook window (the Logbook button, or Ctrl+L). Type the callsign, reports, name, grid, state and notes
in the same order as IcomRigControl's logger, and press Enter or Log QSO. Frequency and mode come from the
radio (the transmit frequency when split is on); type over them to log something else, or press From radio
to follow the radio again. It works with no radio connected too. As you type a call it says whether you have
worked it before. Esc clears the entry; Undo last takes back the contact you just logged.

Every contact is written twice: first to an ADIF journal file (plain text any logger can read) in
Documents/QmxRigControl/Logs, then to the log database in your settings folder, which keeps a daily copy.
Export ADIF writes the whole log; Import ADIF… adds a file's contacts and skips any already in the log, so
importing twice is harmless. Turn on WSJT-X and every contact you log in WSJT-X lands here too.


### Phase 2: the main window (PR #2)

The program now has a window. Pick the radio's port and press Connect, or press Demo QMX or Demo QDX to
try it with a simulated radio (an orange banner says so, and nothing can be transmitted). The window
shows the frequency large, both VFOs, the mode and band, and RIT. You can tune up and down by 10 Hz to
10 kHz, type a frequency (7.030 or 7030), jump bands (each band button goes back to where you last were
on that band), change mode, and switch split and RIT. AF gain is a slider; on a QMX so are RF gain and
keyer speed, and the window also shows the S, SWR and power meters, a copy of the radio's own display,
and the radio's CW decoder text. A QDX shows only what a QDX can do.

Transmit stays locked until you click the lock button, then PTT keys the radio; locking again while
transmitting unkeys at once. Settings (port, tuning step, last frequency per band) are saved in your
user settings folder, with the previous copy kept as a backup.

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
