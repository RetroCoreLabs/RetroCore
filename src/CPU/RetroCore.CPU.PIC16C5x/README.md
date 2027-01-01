# RetroCore.CPU.PIC16C5x

An emulator of the **12-bit PIC microcontrollers** for the RetroCoreLabs Emulation (RetroCore)
ecosystem, written from the data sheets of Microchip and General Instrument.

These are small computers in one chip: a program memory of 12-bit words, 23 to 73 bytes of RAM, 33
instructions (29 on the NMOS parts), one working register `W`, a return stack of two levels, a timer and
two to four ports. The CMOS parts also have a prescaler, a watchdog, sleep, and registers for the
direction of each pin.

The first use is Apple's **342S0440-B**, the chip between a Macintosh II and its keyboard line (ADB): a
**PIC1654S** with Apple's own program in it. The package knows nothing of that; it only gives the pins.

## Devices

| Device       | Program    | RAM  | Ports   | Kind | Clocks per cycle |
|--------------|------------|------|---------|------|------------------|
| PIC16C54     | 512 × 12   | 25 B | A,B     | CMOS | 4                |
| PIC16C55     | 512 × 12   | 24 B | A,B,C   | CMOS | 4                |
| PIC16C56     | 1024 × 12  | 25 B | A,B     | CMOS | 4                |
| PIC16C57     | 2048 × 12  | 72 B | A,B,C   | CMOS | 4                |
| PIC16C58     | 2048 × 12  | 73 B | A,B     | CMOS | 4                |
| PIC1650A     | 512 × 12   | 23 B | A,B,C,D | NMOS | 4                |
| **PIC1654S** | 512 × 12   | 25 B | A,B     | NMOS | **8**            |
| PIC1655A     | 512 × 12   | 24 B | A,B,C   | NMOS | 4                |

Port A has four pins on every device but the PIC1650A; the four high bits read as 0.

## How it behaves

- `ExecuteOne()` gives **instruction cycles**: 1, or 2 for `CALL`, `GOTO`, `RETLW`, a skip that is taken and a
  write to `PCL`. Multiply by `ClockDivider` for clocks of the oscillator.
- A reset starts the program at the **last** word of the program memory.
- `CALL` and a write to `PCL` clear bit 8 of the program counter; the page comes from `STATUS`.
- After a write to `TMR0` the timer stands still for the two cycles that follow.
- An instruction that changes one bit of a port reads all pins and writes the whole latch.
- The NMOS parts have no `OPTION`, `SLEEP`, `CLRWDT` and `TRIS`. What these words do there is not documented;
  here they do nothing for one cycle. Bits 3 to 7 of `STATUS` read as 1.
- The watchdog has an oscillator of its own in the chip, 18 ms typical. Here it runs out after 18000
  instruction cycles, which is 18 ms with a 4 MHz clock.
- After `SLEEP`, `ExecuteOne()` lets one cycle pass and runs nothing until the watchdog or `Reset()` ends it.
- The register list of the debugger shows `PORTC`, `PORTD` and `TRISC` only on a device that has them.

Not emulated: the start-up time after a reset, a `MCLR` pin apart from `Reset()`, code protection, and the
mask options of the NMOS parts (a timer that counts cycles, open-drain pins).

## Pins

```csharp
cpu.OnPortRead = port => levels;                          // port is Pic16C5xPort.PortA, PortB, ...
cpu.OnPortWrite += (port, value, inputs) => { ... };      // inputs: a 1 for each pin the CPU does not drive
cpu.OnTrisChange += (port, inputs) => { ... };            // CMOS parts only
cpu.SetT0CKI(level);                                      // clock pin of the timer: T0CKI, or RTCC
```

`OnPortRead` is asked each time the program reads a port. On an NMOS part the read gives the AND of these
levels and the output latch, because a latch with a 1 only pulls the pin up weakly. Without `OnPortRead` a
read gives the output latch.

Program and registers are inside the chip, so `LoadProgram` loads the program and the `ISystemBus` of the
constructor is not used.

## Sources

- Microchip, *PIC16C5X Data Sheet*, DS30453D, 2002: all CMOS parts.
- Microchip, *PIC1654S*, DS33013A, in the *1990 Data Book*, pages 4-35 to 4-50.
- General Instrument, *PIC Series Microcomputer Data Manual*, April 1983: instructions, timer and ports of the
  NMOS parts, PIC1655A.
- General Instrument, *Microelectronics Data Catalog*, 1980: PIC1650A and PIC1655A.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.CPU.PIC16C5x
```

## Usage

```csharp
using RetroCore.CPU.PIC16C5x;

using RetroCore.CPU.Base;

Pic16C5xCpu cpu = new Pic16C5xCpu(bus, Pic16C5xVariant.Pic1654S);
cpu.LoadProgram(rom);
cpu.Reset();
int cycles = cpu.ExecuteOne();

// The options are the same for every CPU. This one has no JIT, so it runs without and says so.
cpu.Use(new CpuOptions { Jit = CpuJit.On });
Console.WriteLine(cpu.RunsAs.Why);
```

## License

MIT License — see [LICENSE](LICENSE).

<!-- END nuget-template-sections -->
