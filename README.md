# QmxRigControl

Free, open-source control and logging software for the QRP Labs **QMX / QMX+** and **QDX**
transceivers — CAT rig control over USB, and a QSO logger that keeps its own local log of record.
Built with .NET 10 and Avalonia (Windows, macOS, Linux and Raspberry Pi). A sibling of
[IcomRigControl](https://github.com/KE4CON/IcomRigControl). By Jim, KE4CON.

> **Status: early development.** Phase 1 (the CAT engine and rig model, with a built-in simulated
> radio) is in progress. There is no user interface yet. Nothing here has been tested on a real radio
> yet — see "Unverified on hardware" in [CLAUDE.md](CLAUDE.md).

## Building

```
dotnet build QmxRigControl.slnx
dotnet test QmxRigControl.slnx
```

## License

QmxRigControl is released under the **GNU General Public License v3.0 or later (GPL-3.0-or-later)**.
The full license text is in [`LICENSE`](LICENSE).

QRP Labs, QMX and QDX are names of QRP Labs; this project is independent and not affiliated with them.
