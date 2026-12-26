# RetroCore.Machines.ZXSpectrum

Emulation of the Sinclair ZX Spectrum (1982) family — 48K, ZX Spectrum+ and the
ZX Spectrum 128 "Toastrack" — built on the RetroCoreLabs RetroCore framework.

## Hardware

- **CPU:** Zilog Z80A (`RetroCore.CPU.Z80`)
- **Video / IO / IRQ:** Sinclair ULA (`RetroCore.Chips.Sinclair`) — 256x192 attribute-cell colour, 50 Hz IM 1 interrupt, port `$FE` (keyboard / border / beeper)
- **Sound:** 1-bit Beeper on every model; the 128 adds the AY-3-8912 (`RetroCore.Chips.GeneralInstruments`)
- **Input:** 8x5 matrix keyboard, on-screen virtual keyboard, Kempston + Sinclair joysticks
- **Storage:** `.sna` / `.z80` (48K) snapshots; `.tap` cassette (pulse-level, fed to the ULA EAR pin)

## Variants

One enum-variant machine with a thin `[Machine]` subclass per bootable model:

- `zxspectrum` — `ZXSpectrumMachine`, 48K (default; banner regression gate).
- `zxspectrumplus` — `ZXSpectrumPlusMachine`, ZX Spectrum+ (48K-class hardware).
- `zxspectrum128` — `ZXSpectrum128Machine`, ZX Spectrum 128 (128 KB paging + AY-3-8912).

The `16k`, `+2`, `+2a` and `+3` models are declared follow-ups — their constructors
throw `NotImplementedException` until ROMs and paging land.

## Get started

```csharp
using RetroCore.Machines.ZXSpectrum;

// 48K (default), or new ZXSpectrum128Machine() / new ZXSpectrumMachine("128k")
ZXSpectrumMachine machine = new ZXSpectrumMachine();
machine.Run(maxInstructions: 1_000_000);
```

ROM images are loaded from disk (none are embedded) under
`<RetroCore root>\Machines\ZXSpectrum\ROMs\`. The 128 needs both `128-0.rom`
(editor / menu) and `128-1.rom` (its own modified 48-BASIC) to boot its menu.

See the [API reference](api/index.md) for the full surface area.

## References

- ZX Spectrum ROM images and checksums: <https://sinclair.wiki.zxnet.co.uk/wiki/ROM_images>
- World of Spectrum archive: <https://worldofspectrum.org/>
- ULA timing notes: <https://sinclair.wiki.zxnet.co.uk/wiki/Contended_memory>
