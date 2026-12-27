# RetroCore.Chips.RiscV

RISC-V platform chips for the RetroCore ecosystem, at the addresses and sizes of QEMU's
virt board:

- **`Clint`**: the core-local interruptor. mtime (64-bit, from a tick source the machine
  supplies), per-hart mtimecmp and msip, driving MTIP and MSIP. The machine compares its tick
  count with `NextDeadline` instead of ticking the chip every cycle.
- **`Plic`**: the platform-level interrupt controller (RISC-V PLIC Specification 1.0.0):
  level-triggered gateways, 3-bit priorities, per-context enables and thresholds,
  claim/complete.
- **`SiFiveTest`**: the "sifive,test0" register QEMU's virt board uses to power off
  (0x5555, 0x3333 with an exit code) and reset (0x7777).
- **`GoldfishRtc`**: the "google,goldfish-rtc" clock QEMU's virt board has, with the
  register layout of Linux's `timer-goldfish.h`: time in nanoseconds from a clock the machine
  supplies, settable, and a one-shot alarm on an interrupt line. Like the CLINT, the machine
  calls `Update` when its time passes `NextDeadline`.

Every chip takes byte accesses, as the bus delivers them; a 32-bit store arrives as four
bytes, lowest address first.

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.Chips.RiscV.html) for the full surface area exposed by this NuGet package.

## Installation

```bash
dotnet add package RetroCore.Chips.RiscV
```

## Usage

```csharp
using RetroCore.Chips.RiscV;

Clint clint = new Clint(0x0200_0000, harts: 1, ticks: () => (ulong)cpu.TotalCycles);
clint.OnTimerInterrupt += (hart, high) => SetMtip(high);
// after each instruction:
if ((ulong)cpu.TotalCycles >= clint.NextDeadline) clint.Update();
```

`RetroCore.Machines.RiscV` (`RiscVVirt`) wires all four.

## License

MIT License — see [LICENSE](LICENSE).
