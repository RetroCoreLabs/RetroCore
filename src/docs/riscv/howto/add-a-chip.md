# How to add a chip to the virt machines

For `RiscVVirt` in `RetroCore.Machines.RiscV`. The UART (`Ns16550`), CLINT,
PLIC, test device and virtio-mmio slots are all added this way.

## 1. The chip

A chip is its own class in a chip package, not in the machine. It derives from `ChipBase` and
implements `IMemoryDevice`: `StartAddress`, `EndAddress`, `ReadByte`, `WriteByte`, and
`PeekByte` for the debugger, which must not change anything (a status read that clears bits
does so in `ReadByte` only).

- An interrupt output is an event with a named delegate, raised when the level changes.
- A chip that needs time takes a time-source delegate in its constructor and offers
  `NextDeadline` and `Update()`: the machine calls `Update()` once its time reaches the
  deadline. The CLINT and the UART's character timeout work like this.
- Test the chip on its own in its package's `tests/` project, from its data sheet or spec.

## 2. Into the machine

In `RiscVVirt.Build`:

- create the chip with its address from the QEMU virt memory map (kept as constants at the top
  of `RiscVVirt`);
- add it with `memory.Chip(chip, "name")` on the `MachineBuilder`;
- wire its interrupt to a PLIC source: `chip.OnInterruptChanged += asserted => _plic.SetLine(source, asserted)`.

Then reset it in `RiscVVirt.Reset`, and, if it has a deadline, add its check to the loop in
`Run` next to the CLINT's.

## 3. The device tree

Add a node for it in `RiscVVirt.BuildDeviceTree`, with the binding's `compatible`, `reg`, and
`interrupts-extended` or `interrupts` for its PLIC source. The guest finds the chip only
through this tree. List only what the chip really does.

## 4. Tests

A machine test that reaches the chip over the bus (`machine.Bus` or the chip's property on the
machine), and the device tree tests in `RiscVDeviceTreeTests`.
