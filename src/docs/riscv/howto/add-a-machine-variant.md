# How to add a machine variant

For the virt machines in `RetroCore.Machines.RiscV`. A variant is the same
board with another hart, RAM size or guest: `riscv32-bare`, `riscv32-rtos`, `riscv64-xv6`,
`riscv64-nuttx` and `riscv64-linux` are all variants of `RiscVVirt`.

## 1. The class

Derive a sealed class from `RiscVVirt` and pass the register width, the extensions and the RAM
size to its constructor:

```csharp
[Machine(
    Id = "riscv64-xv6",
    DisplayName = "RISC-V 64 (xv6)",
    Description = "...",
    Family = "RISC-V",
    Vendor = "RISC-V International",
    FolderName = "RiscV",
    WindowTitle = "RISC-V 64 (xv6)",
    CpuClockHz = RiscVVirt.ClockHz,
    Tags = new[] { "risc-v", "riscv", "rv64", "qemu-virt", "xv6" })]
public sealed class RiscV64Xv6Machine : RiscVVirt
{
    public RiscV64Xv6Machine()
        : base(Xlen.Rv64, Extensions, RamBytes)
    {
        ...
    }
}
```

The `[Machine]` attribute puts it in the catalogue the hosts show. `FolderName = "RiscV"`
gives it the same media folder as the other variants.

## 2. The guest

Load the guest in the constructor, from the media root
(`RetroCorePaths.GetMachineHome("RiscV")`):

- `TryLoadFile` or `LoadElf` for an ELF program;
- `LoadImage(bytes, address, isEntry)` for a raw image. The image loaded as the entry is
  where the boot ROM jumps; load the others first, since that load resets the machine;
- a disk image goes into a storage slot (`StorageManager.MountFromData`).

When the files are missing the constructor still succeeds and the hart runs into empty RAM.
Images are built by `src/eng/scripts/riscv/build-guests.ps1`, never committed.

## 3. Tests and status

- Add the new `Id` to the list in `RiscVCatalogueTests`.
- A gate test that runs the guest and compares its console with a transcript taken from the
  same image elsewhere.
- Update the status fence in the package's `TODO.md` and run
  `pwsh src/eng/scripts/sync-port-status.ps1`.
