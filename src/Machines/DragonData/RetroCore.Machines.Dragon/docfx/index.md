# RetroCore.Machines.Dragon

Emulation of the Dragon 32 (1982) and Dragon 64 (1983) home computers, built on
the RetroCoreLabs RetroCore framework.

## Hardware

- **CPU:** MC6809E @ ~0.89 MHz
- **Video:** MC6847 VDG (256x192 semigraphics / alphanumeric)
- **SAM:** MC6883 — memory paging, clock, display offset
- **PIAs:** Two MC6821 — keyboard / sync / sound / cassette / cartridge
- **ACIA (Dragon 64):** MC6850 RS-232 port at $FF04-$FF07
- **Keyboard:** 8x7 matrix

## Packages on this site

- API reference for everything under `RetroCore.Machines.Dragon.*`
- Cartridge support, including DragonDOS (WD2797 + 4 floppy drives)
- Cassette (`.cas`) loader

## Get started

```csharp
using RetroCore.Machines.Dragon;

Dragon32Machine machine = new Dragon32Machine();
machine.Storage.MountFile("cart", "MyCart.rom");
machine.Run(maxInstructions: 1_000_000);
```

See the [API reference](api/index.md) for the full surface area.

## References

- World of Dragon archive: <http://archive.worldofdragon.org/>
- Dragon hardware notes: <https://www.6809.org.uk/dragon/hardware.shtml>
- Memory map: <http://dragon32.info/info/memmap.html>
