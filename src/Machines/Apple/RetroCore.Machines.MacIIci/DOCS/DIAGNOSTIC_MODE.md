# Mac IIci — Serial Diagnostic Mode (Test Manager)

How to enter and drive the Mac IIci ROM's built-in serial **Test Manager**
(diagnostic monitor) on this emulator. For the ROM-side disassembly of the
monitor itself, see `SCC_DIAGNOSTIC_MONITOR.md`. The host-side protocol stack and
the full command catalogue live in the **MacTest** project
(`E:\Dev\Ronny\MacTest`, `Docs/PROTOCOL.md` + `Docs/SCC_DIAGNOSTIC_MONITOR.md`).

---

## What it is

The IIci ROM contains an Apple **Test Manager** — a textual `*`-prefixed command
interpreter exposed over the **SCC modem port (channel A, `0x50F04000`)** at 9600
baud, 8N1. It is the same interface used by Apple TechStep and the modern
Reconnaissance tool. The ROM enters it instead of booting normally when:

- a **Sad Mac** (POST failure) occurs at boot, or
- **VIA1 PA0 is grounded** (the documented forced-entry strap).

While in the monitor with no serial peer connected, the ROM idles in a tight
poll loop (`ROM 0x40043DCE`) waiting for `*`-commands.

---

## Entering diagnostic mode on this emulator

The entry trigger is the **VIA1 Port A strap** — `0xC7` by default (PA0 = 1 =
normal boot). Clearing bit 0 (PA0 = 0) forces the Test Manager.

### From the CLI (retrocore-cli)

```
dotnet run --project src\Apps\RetroCore.Cli -- --machine macIIci --force-diagnostic
```

`--force-diagnostic` grounds VIA1 PA0 before the CPU runs. It requires
`--machine macIIci` and is a no-op error on other machines.

### From code

```csharp
// Construct already-strapped for diagnostic mode:
var machine = new MacIIciMachine(new MacIIciMachineConfig { Via1PortAStrap = 0xC6 });

// Or toggle at runtime (takes effect on the next boot; survives Reset):
machine.ForceDiagnostic(true);          // ground PA0
machine.SetVia1PortAStrap(0xC6);        // equivalent explicit strap
```

`MacIIciMachineConfig.Via1PortAStrap` (default `0xC7`) is the persistent config
value; `ForceDiagnostic` / `SetVia1PortAStrap` override it on the live machine.

---

## Driving the monitor (SCC injection)

Feed bytes into the SCC receiver with `machine.Scc.QueueReceiveData(channelA: true, b)`
and capture replies on `machine.Scc.OnChannelATransmit`. The RX FIFO is ~3 deep —
send one byte per poll iteration with a run-gap.

Switch to ASCII argument mode first (`*A`); the ROM boots in hex mode and `*A` is
required before commands that take ASCII-hex arguments.

```
*A   -> *A␍␊                     (ASCII mode)
*S   -> *S␍␊                     (stop the streaming banner)
*5   -> *APPLE*000000000000*7*…  (start banner; 12 status digits + machine marker)
*R   -> 000000000000*R           (status word: D6 [8 hex] + D7 low [4 hex])
*V   -> V                        (NOT supported on the IIci — only echoes)
```

### IIci command availability (per MacTest, verified against this emulator)

| Supported | Not supported |
|---|---|
| `S L B D C G 0 1 4 5 A H R M E I T` | `2 3 6 7 P N V Z` |

Notable: `*I` on the IIci is **Restart Test Manager**, not "continue boot".
`*M` dumps memory; `*T<testNum4><iter4><opts4>` then `*R` runs a critical test and
returns its result. Full per-command semantics: MacTest `Docs/PROTOCOL.md`.

---

## Notes / current findings (2026-06-07)

- Our emulated monitor's command behaviour **matches the real IIci** per MacTest's
  profile (e.g. `*A`/`*S`/`*R` work; `*V` correctly only echoes) — a strong
  validation of the SCC + Test-Manager emulation.
- With the default strap (`0xC7`, PA0 = 1) the boot still lands in the Test
  Manager and the banner reports **all-zero status** (`*APPLE*000000000000*7*` —
  no Sad Mac, no fault). The open question is why a `PA0 = 1` boot still enters the
  monitor; pin it with a runtime VIA1 port-A read trace (does the ROM read PA0 as
  0 despite the strap?).
- Screen during diagnostic mode shows the leftover video-RAM test pattern
  (2-colour), not a boot screen — the ROM never clears/draws the framebuffer
  because it diverted into the monitor.
