# RetroCore.Devices.CommodoreExpansion

Devices for the **expansion port of the Commodore 64 and the Commodore 128**. Both machines
share one port (`ICommodoreExpansionDevice` / `ICommodoreExpansionPort` in
`RetroCore.Machines.Base`), so each device here works in both.

| Class | Device | Memory | Registers |
|---|---|---|---|
| `CommodoreReu` | Commodore 1700, 1764, 1750 RAM Expansion Unit | 128, 256, 512 KB | `$DF00-$DF0A` |
| `GeoRam` | geoRAM | 512 KB, 1 MB, 2 MB | window `$DE00-$DEFF`, `$DFFE`, `$DFFF` |

```csharp
CommodoreReu reu = new CommodoreReu(CommodoreReuModel.Reu1750);
machine.AttachExpansionDevice(reu);       // C64Machine or C128Machine
reu.SaveMemory(path);                     // keep a RAM disk
reu.LoadMemory(path);                     // and put it back
```

`CommodoreExpansionDevices.Create("reu1750")` makes a device from the name a machine's
`expansion` option uses.

A memory file is the device's memory byte for byte, so its length is the memory size (524288
bytes for a 1750). `LoadMemory` refuses a file of any other length and leaves the memory as it
was; nothing is cut or filled up.

`CommodoreExpansionMemoryFile` is what a machine uses for its `expansion-file` option: the
memory is read from the named file when a device goes into the port and written back when the
device is taken out or the machine closes. A file that does not exist yet is made at the first
write. Without the option nothing is read or written. The Commodore 128 has the option; the
Commodore 64 does not yet.

## Where the rules come from

Every register rule in the source names its source or is marked as picked:

- REU: "Programming the Commodore RAM Expansion Units (REUs)" by Richard Hable, Commodore
  Hacking issue 8, and the programmer's reference of the Super 1750 Clone user's guide
  (Project 64 text); "Technical Reference Documentation, Commodore RAM Expansion Unit
  Controller, 8726R1" by Wolfgang Moser; and the public C64 test programs for the REU, for the
  banks of a 1764 that hold no RAM.
- geoRAM: the C64-Wiki page "GeoRAM".
- Rules marked OTHER are not measured.
- Rules marked CHOICE or OUR CHOICE have no source.

## What is not modelled

- REU timing: the port cannot halt the processor, so a transfer is done inside the register
  write that starts it. A real unit moves one byte per clock cycle with the processor halted.

## Tests

`tests/` holds the register tests against a made-up port and the machine tests that run
6502 programs on a real `C64Machine` and `C128Machine`: the register sequence of GEOS
`StashRAM`, `FetchRAM`, `SwapRAM`, `VerifyRAM`, and the REU search GEOS 128 CONFIGURE does.
