# Multi-CPU DAP debugging + CLI CPU selection

Path in the repository: `src\docs\multi-cpu-dap-debugging.md`

Some RetroCore machines contain **more than one CPU**, and an attached peripheral can
add yet another. The Commodore 128 is the canonical case:

- **8502** — the main 6502-family CPU (the machine's primary).
- **Z80** — the second CPU, used for CP/M.
- **drive8..drive11** — the *own 6502* inside each attached low-level-emulated (LLE) 1571
  floppy drive (device numbers 8-11). The drive is a whole computer with its own ROM/bus.

Historically the CLI `cpu.*` commands and the DAP debug server bound to **one** CPU (the
machine's primary), so you could only ever inspect the 8502 — never the Z80 or the drive's
6502. This feature exposes every CPU for debugging: pick which one the CLI `cpu.*` commands
target, and/or give each CPU its own DAP TCP port with its own breakpoints/registers/state.

Implemented in commit `c48bdb6b6` (`feat(dap): per-CPU DAP debugging + CLI CPU selection for
multi-CPU machines`).

---

## The named-CPU model

A machine advertises its debuggable CPUs through `IMultiCpuDebugMachine`
(`src\Core\RetroCore.Machines.Base\src\IMultiCpuDebugMachine.cs`):

```csharp
public interface IMultiCpuDebugMachine
{
    // One entry per debuggable CPU, in a stable order (primary first).
    IReadOnlyList<DebuggableCpu> GetDebuggableCpus();
}

// readonly struct: Name, CpuBase Cpu, bool IsPrimary, double ClockHz
```

The C128 returns `8502` (primary, `== base Cpu`), `z80` (`== C128.Z80`), and a
`drive8`..`drive11` entry for each attached LLE-1571 (`_lleAtUnit[unit].Cpu`, name derived
from the IEC device number `8 + unit`). A drive CPU only appears once its drive is attached
(`machine.iec.attach 8 lle1571`).

Both features below — CLI target selection and per-CPU DAP ports — read this one list, so a
new multi-CPU machine only has to implement `IMultiCpuDebugMachine` to get both.

---

## All processors over one connection

A connection to the machine's normal port sees every processor. `threads` answers one thread for each; thread 1 is the
machine's main processor. A break point names another processor in front of the address or in the field `processor`:

```
z80/0x1300          an instruction of the Z80
drive8/phys:0xEB00  an instruction of the drive's 6502
```

`stopped` carries the thread of the processor that stopped, and `stackTrace` and the step requests take its `threadId`.
The others stand still too, until `continue`. `listProcessors` gives the names. The whole form of the address is in
[DAP.md](DAP.md), section 11. In the console: `break.set z80/0x1300` or `break.set 0x1300 --processor=z80`.

A processor that has its own port, as below, is not reached this way at the same time: the answer names the port.
A drive that is taken off loses its break points, and the client is told with a `breakpoint` event.

---

## CLI CPU selection (`cpu.list` / `cpu.info` / `cpu.switch`)

The internal CLI `cpu.*` commands (`cpu.pc`, `cpu.reg`, `cpu.disasm`, `cpu.step`, `mem.read` /
`mem.write` / `mem.dump`, breakpoints) are **DAP-backed** — each sends a DAP request to the
CLI's debug session, which is bound to a CPU. These three commands pick *which* CPU that is.
They are drivable over the retrocore MCP via `cli_run`.

- **`cpu.list`** — list the machine's debuggable CPUs; `*` marks the current CLI target, and
  the DAP port column shows each CPU's per-CPU DAP port (or the default for the primary).

  ```
  Target  CPU     Type     Role       DAP port
  *  8502    MOS6502  primary    4711 (default)
     z80     Z80      secondary  4712
     drive8  MOS6502  secondary  4713
  ```

- **`cpu.info`** — metadata for the *currently targeted* CPU: name, type (`MOS6502` / `Z80`),
  clock (Hz), running/halted state, and current PC.

- **`cpu.switch <name>`** — re-point the CLI `cpu.*` commands at that CPU. After
  `cpu.switch z80`, `cpu.pc` returns the **Z80's** PC; after `cpu.switch drive8`, `cpu.disasm`
  disassembles the *drive's* 6502 ROM and `mem.dump` reads the *drive's* bus. The default
  target is always the primary, so nothing changes unless you switch.

Mechanism: `cpu.switch` calls `DapDebugSession.RebindCpu(cpu)`, which re-points the (already
attached) CLI session's `DebugCpu` at the selected `CpuBase` without disturbing any per-port
sessions.

---

## Per-CPU DAP servers (own port, own breakpoints)

For full breakpoint/step debugging with an external DAP client (VS Code, or the dap MCP),
each CPU can get its **own DAP TCP server on its own port**, keeping its own breakpoints and
state. This is **off by default** for the non-primary CPUs.

- **Primary CPU (8502)** — served on the default DAP port **4711** whenever `--dap` is given
  (unchanged behaviour). This is the machine's single primary `Debugger` slot.

- **Other CPUs (Z80, drive8, ...)** — enabled explicitly, two ways:

  Command line (`Program.cs`, repeatable):
  ```
  retrocore-cli --machine c128 --dap --dap-cpu z80=4712 --dap-cpu drive8=4713
  ```
  `--dap-cpu <name>[=<port>]` — omit `=<port>` to let the OS pick a free port (read it back
  with `dap.cpu.list`). Note a drive CPU (`drive8`) only exists after its drive is attached,
  so enable it from a startup script *after* `machine.iec.attach`, not on the command line.

  CLI / MCP (`dap.cpu.*`, from `DapCpuCommandModule`):
  ```
  dap.cpu.list                       list secondary CPUs and their live ports
  dap.cpu.enable z80 --port 4712     start a DAP server for the Z80 on 4712
  dap.cpu.enable drive8 --port 4713  start a DAP server for the drive's 6502 on 4713
  dap.cpu.disable z80                stop the Z80's DAP server
  ```

The orchestrator is `MultiCpuDapCoordinator`
(`src\Debugger\RetroCore.Debugger.Dap.Server\src\MultiCpuDapCoordinator.cs`): it owns
one `DapDebugSession` + TCP port per non-primary CPU, and rejects enabling the primary or
double-enabling a CPU. Each secondary session wires that CPU's own `Debugger` / call-stack /
bus-watchpoint / stop-mode hooks (`DapDebugSession.AttachToCpu(machine, cpu)`), independent of
the machine's single primary `Debugger`.

### Attaching a debugger to a specific CPU

Point your DAP client (or the dap MCP tools) at the CPU's port:

- `localhost:4711` — the 8502
- `localhost:4712` — the Z80
- `localhost:4713` — the LLE 1571's 6502

Each connection has its own breakpoints, registers, single-step, memory view, and call stack.

---

## `start-c128cpm.bat` — the wired example

`src\UI\RetroCore.UI.Sdl2\start-c128cpm.bat` launches the C128 CP/M setup with all
three CPUs debuggable:

- `--dap --dap-cpu z80=4712` on the launch line (8502 → 4711, Z80 → 4712),
- `dap.cpu.enable drive8 --port 4713` in the startup CLI script, run *after*
  `machine.iec.attach 8 lle1571` so the drive's 6502 exists.

Because the launch uses `--dap` + `--machine`, the machine starts **paused at entry** — connect
a debugger (or the dap MCP) and `continue` to boot.

---

## Worked example: finding a cross-CPU stall (the CP/M `A>` blocker)

This feature exists because a bug needed it. C128 CP/M boots to the sign-on but never reaches
the `A>` prompt: the **8502** spins forever at `$2654` in the fast-serial burst-receive wait
(`BIT $DC0D / BEQ $2654`), waiting for a byte the drive never sends.

With `cpu.switch drive8` (over MCP `cli_run`) the *drive's* 6502 was inspected directly and
found stuck in its own tight loop:

```
$8864: LDA #$01
$8866: BIT $2000     ; test WD1770 status bit 0 (BUSY)
$8869: BNE $8866     ; loop while BUSY set
```

`mem.dump 0x2000` on the drive's bus returned `FF FF FF FF …` — the 1571's WD1770 FDC region
(`$2000-$2FFF`) is unmapped, so bit 0 (BUSY) reads as permanently set and the drive's ROM never
leaves the loop, so it never clocks out the byte the 8502 is waiting for. That cross-CPU
diagnosis is impossible with a single-CPU debugger — it took inspecting the drive's own 6502.

---

## Notes / current limitations

- **Stepping a secondary CPU** currently drives the whole machine `Run(1)`; breakpoints on that
  CPU fire correctly (via its own `Debugger`), but there is no true single-CPU step API on
  `CpuBase` yet. Register / breakpoint / memory binding is fully per-CPU.
- Enabling a per-port session on a CPU **and** `cpu.switch`-ing the CLI to the same CPU both wire
  that CPU's `Debugger` slot — last-writer-wins. Not exercised in normal use.
- `cpu.info` reports the type from the CPU class name (`MOS6502`, `Z80`); it does not yet
  distinguish 6502 vs 65C02 variants.
