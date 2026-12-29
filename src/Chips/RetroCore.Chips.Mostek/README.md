# RetroCore.Chips.Mostek

📖 **[Read the full API docs on GitHub Pages](https://retrocorelabs.github.io/RetroCore.Chips.Mostek/)** — auto-generated from the package XML docs by the workflow in `.github/workflows/docs.yml` (lights up after the package moves to its own GitHub repo and Pages is enabled).

Mostek timekeeper / NVRAM family. BCD real-time clock + battery-backed
NVRAM in a single DIP package, used across Sun, SGI, and other late-
1980s / early-1990s workstations.

## What's in the package

| Chip       | NVRAM size | File                      | Notes                                            |
|------------|------------|---------------------------|--------------------------------------------------|
| MK48T02    | 2 KB       | `src/Mostek48T02.cs`      | Clock window at the top 8 bytes of NVRAM.        |
| MK48T08    | 8 KB       | `src/Mostek48T08.cs`      | Thin subclass; clock window at 0x1FF8..0x1FFF.   |

Both classes share the BCD calendar arithmetic, alarm trigger, and
battery-backed-RAM read/write path.

## IDPROM blob format

Sun systems store a 32-byte IDPROM blob (machine type, hostid, MAC
address, checksum) at the start of the NVRAM region. The helper that
formats it lives in [`Chips.Sun`](https://retrocorelabs.github.io/RetroCore.Chips.Sun/)
as `SunIdpromBlob.Format(...)` — call it once at machine init and
copy the result into `Mostek48T0x.NvramBytes[0..31]`.

## Consumers

- `RetroCore.Machines.Sun3`  (MK48T02)
- `RetroCore.Machines.Sun4c` (MK48T02)
- `RetroCore.Machines.Sun4m` (MK48T08)
- (future) SGI / DECstation / NeXT packages.

## Installation

```bash
dotnet add package RetroCore.Chips.Mostek
```

## Usage

```csharp
using RetroCore.Chips.Mostek;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

## License

MIT License — see [LICENSE](LICENSE).

<!-- END nuget-template-sections -->
