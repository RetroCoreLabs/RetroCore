# ROM archive references

Single index of every PROM / boot ROM the RetroCore machine packages expect, where to find it on the internet, and what (if anything) is already in the local archive.

**Convention** (matches the `[MediaDirectory(MachineMediaType.Firmware, "Roms")]` attribute on every machine class):

```
%MyDocuments%/RetroCore/Machines/<FolderName>/Roms/<filename>.bin
```

ROMs must be **raw binary** — no Intel HEX, no S-Record, no `.zip`. The
`RetroCore.Common.Format.IntelHexReader` utility converts
HEX dumps to raw `.bin` at bundle / import time so the runtime loader
stays simple.

Last refresh: **2026-05-17**.

---

## Sun-4c — `RetroCore.Machines.Sun4c` (FolderName: `Sun4c`)

| Variant | Loader filename chain | Have? | Source |
|---|---|---|---|
| SS1 | `ss1v29.rom` → `525-1108-05_1.3_ver_4.bin` | ✅ via SS1+ fallback | [SunShack Archive (Internet Archive)](https://archive.org/details/sunshack_bootroms) |
| SS1+ | `525-1108-05_1.3_ver_4.bin` (128 KB, SHA1 `276ec5ca1dcbdfa202120560f55d52036720f87d`) | ✅ **local** | [MAME `sun4_65` ROM set](https://www.planetemu.net/rom/mame-roms/sun4-65); [SunShack mirror](https://ia801903.us.archive.org/13/items/sunshack_bootroms/bootroms.html) |
| SS2 | `ss2-29.rom` (256 KB) → `525-1108-05_1.3_ver_4.bin` | ⚠️ falls back to SS1+ (not ideal — SS2 is the briefing's M4 boot-to-kernel anchor) | [MAME `sun4_75` ROM set](https://www.planetemu.net/rom/mame-roms/sun4-75); [SunShack archive](https://archive.org/details/sunshack_bootroms); [OldSilicon Sun ROM Archive](https://oldsilicon.com/technologies/sun-rom-images/) |
| IPC / IPX / ELC / SLC | (no preferred name; uses SS1+ fallback) | ✅ via SS1+ | as above |

**Most-wanted next:** `ss2-29.rom` — unblocks the SS2 boot-to-kernel test in the briefing.

## Sun-4m — `RetroCore.Machines.Sun4m` (FolderName: `Sun4m`)

| Variant | Loader filename chain | Have? | Source |
|---|---|---|---|
| SS5 / SS4 | `ss5.bin` → `ss5-rom.bin` → `openbios-sparc32` | ✅ via `openbios-sparc32` fallback | as below |
| SS10 | `ss10.bin` → `ss10-rom.bin` → `openbios-sparc32` | ✅ via fallback | as below |
| SS20 | `ss20.bin` → `ss20-rom.bin` → `openbios-sparc32` | ✅ via fallback | as below |
| LX | `lx.bin` → `ss5.bin` → `openbios-sparc32` | ✅ via fallback | as below |
| Classic | `classic.bin` → `ss5.bin` → `openbios-sparc32` | ✅ via fallback | as below |

**`openbios-sparc32` is on disk** (`Sun4m/Roms/openbios-sparc32`, 382 080 bytes, SHA1 `cd873f0073ba135a553af15ceb6b07837bf1661a`, big-endian SPARC ELF). Single binary satisfies the fallback for every Sun-4m variant.

⚠️ **File is an ELF, not a raw PROM image.** QEMU parses the ELF header and loads sections at their LMA before jumping to the entry point. The Sun-4m machine currently loads the file as raw bytes starting at `0xFFD00000`, which puts the ELF header (magic `7F 45 4C 46`) where code should be — the CPU executes ~4 garbage instructions and halts. To boot OpenBIOS for real, the loader needs an ELF parser that extracts the LOAD program-header segments and places them at their `p_paddr` addresses (the entry point typically lands at `0xFFD00000` itself, but the first valid instruction sits past the header). Tracked as a follow-up in `Machines.Sun4m/TODO.md`. A flat-binary OpenBIOS could side-step this, but no canonical flat build ships with QEMU.

Source — pulled 2026-05-17 from the QEMU mainline mirror on GitHub via direct raw download:

```bash
curl -L -o openbios-sparc32 \
  https://raw.githubusercontent.com/qemu/qemu/master/pc-bios/openbios-sparc32
```

The blob view at [github.com/qemu/qemu/blob/master/pc-bios/openbios-sparc32](https://github.com/qemu/qemu/blob/master/pc-bios/openbios-sparc32) is binary so the browser won't render it — switch to the raw URL above. QEMU rebuilds this file occasionally; if our SHA1 stops matching, the upstream image was updated, not corrupted.

## Sun-3 — `RetroCore.Machines.Sun3` (FolderName: `Sun3`)

Full sun3arc.org PROM archive (25 PROMs) now extracted into `Sun3/Roms/`. Original HEX dumps preserved under `intel-hex-originals/`.

| Variant | Loader filename | SHA1 | Source |
|---|---|---|---|
| Sun-3/50 | various — preferred `sun3_50_v2.8.bin` | `5773ac1c46399501d29d1758aa342862b03ec472` | [sun3arc 3/50](https://www.sun3arc.org/ROMs/3_50/) |
| Sun-3/60 (Carrera) | `sun3_60_v3.0.1.bin` (preferred; what Sun3Machine targets) | `6e48414ce2139282e69f57612b20f7d5c475e74c` | [sun3arc 3/60](https://www.sun3arc.org/ROMs/3_60/) |
| Sun-3/60 (legacy 3.0) | `sun3-carrera-rev-3.0.bin` | `440d532e1848298dba0f043de710bb0b001fb675` | as above |
| Sun-3/110 | `sun3_110_v3.0.bin` | `0f54212ee3a5709f70e921069cca1ddb8c143b1b` | [sun3arc 3/110](https://www.sun3arc.org/ROMs/3_110/) |
| Sun-3/160 | `sun3_160_v2.8.4.bin`; Rimfire variant `sun3_160_Rimfire_v2.1.bin` | `f642bb42200b794e6e32e2fe6c87d5c269c8656d` | [sun3arc 3/160](https://www.sun3arc.org/ROMs/3_145680/) |
| Sun-3/260 | `sun3_260_v3.0.bin` | `204880436bd087ede136f853610403d75e60bd75` | [sun3arc 3/260](https://www.sun3arc.org/ROMs/3_2680/) |
| Sun-3/E | `sun3_E_v2.3.bin` | `1ab6ec28f4365a613a5e326c34cb37585c3f0ecc` | [sun3arc 3/E](https://www.sun3arc.org/ROMs/3_E/) |
| Sun-3**x**/80 (separate package eventually) | `sun3_80_v3.0.3.bin` (128 KB), older v3.0 / v3.0.2 / v2.9.2 also present | `e4be2dcbb29fc5c60ed9d838ab241c634fdd24e5` | [sun3arc 3/80](https://www.sun3arc.org/ROMs/3_80/eprom.phtml) |
| Sun-3/75, 3/140 | (not in sun3arc archive; same physical board as 3/160 — PROM compatible) | — | use 3/160 PROMs |

Note: `sun3_80_v3.0.3` is Intel HEX text format. Convert to raw `.bin` with `IntelHexReader.ConvertFileToBin(hex, bin)`. Verified byte-identical to the standalone `sun3x80-rom.bin` SHA1 `e4be2dcbb29fc5c60ed9d838ab241c634fdd24e5`.

The Carrera rev-3.0 PROM IS exposed as `Sun3_60CarreraFilename` const but **NOT** in the default `FromRomDirectory` candidate chain. Reason: v3.0 stalls at a different address than v3.0.1 (PC `0x0FEFAC34` vs the `0x0FEF0C58` print_banner target the boot tests assert). Picking it up implicitly would turn the boot-progress assertion into ambiguous failure. To boot rev 3.0 explicitly, pass the bytes through the `Sun3Machine(configId, byte[] promImage)` ctor.

**Most-wanted next:** `sun3_60_v3.0.1.bin` (the canonical Sun-3/60 PROM the Sun3Machine targets and the legacy `0xFFFFE0BA` stall reference uses).

## Sun-2 — `RetroCore.Machines.Sun2` (FolderName: `Sun2`)

| Variant | Loader filename | SHA1 | Source |
|---|---|---|---|
| Multibus (Sun-2/120) — rev 10F | `Sun2_multi_bootrom_10f.bin` (64 KB) | `99f8b491ad124c0f626ff0b28966488a5e7c7269` | ✅ **local** (originally from [github.com/wfjm/emulator-sun-2](https://github.com/wfjm/emulator-sun-2) `media/rom/`) |
| Multibus (Sun-2/120) — rev R (older) | `Sun2_multi_bootrom_R.bin` (32 KB) | `4d6bcf09ddc9cc8f5823847b8ea88f98fe4a642e` | ✅ **local** (same source); not in Sun2Machine's fallback chain — alternate available for testing |
| VME (Sun-2/50) | `Sun2_vme_bootrom.bin` | **deferred** | [SunShack bootROM Archive (Internet Archive)](https://archive.org/details/sunshack_bootroms); [OldSilicon](https://oldsilicon.com/technologies/sun-rom-images/) |

**Sun-2/50 VME path is deferred.** The Multibus (2/120) variant is the primary Sun-2 target; the VME (2/50) variant uses a different bootloader and a different chassis layout, and isn't on the active roadmap. The loader still declares `Sun2_vme_bootrom.bin` as a fallback in `Sun2MachineConfig` for VME-flavoured configIds, but neither the PROM nor a boot test will land until the Multibus path reaches OpenBoot. Pick up the VME ROM from SunShack / OldSilicon when (and if) the VME variant gets prioritised.

Reference emulator: [wfjm/emulator-sun-2](https://github.com/wfjm/emulator-sun-2) (Walter F.J. Mueller's Sun-2 emulator, separate from TME). Source of the Multibus 10F + Rev R PROMs.

## Mac family — `RetroCore.Machines.MacClassic` + `MacIIci`

Loader matches by **first-4-bytes big-endian checksum**, so any filename works. Folder names: `MacClassic` and `MacIIci`. Sources for all Mac ROMs: see [Macintosh ROM Archive at Internet Archive](https://archive.org/details/mac_rom_archive_-_as_of_8-19-2011), [Macintosh Repository — All Macintosh ROMs](https://www.macintoshrepository.org/7038-all-macintosh-roms-68k-ppc-), or [hampa.ch Mac 68K ROMs](http://hampa.ch/pub/software/ROM/Macintosh%2068K/).

| Mac | Checksum | Have? | Bundled name in archive |
|---|---|---|---|
| Mac 128K | `0x28BA61CE` | ✅ **local** (2026-11-02) as `28BA61CE - Macintosh-128k.ROM` (64 KB) | that name, in the archive's zip |
| Mac 512K | `0x28BA4E50` | ✅ **local** (2026-11-02) as `28BA4E50 - Macintosh-512k.ROM` (64 KB) | that name, in the archive's zip |
| Mac Plus v1 | `0x4D1EEEE1` | ❌ | (128 KB) |
| Mac Plus v2 | `0x4D1EEAE1` | ❌ | (128 KB) |
| Mac Plus v3 | `0x4D1F8172` | ⚠️ **local** at `Macintosh/unsorted/4D1F8172 - MacPlus v3.ROM` (move into MacClassic/Roms/) | [sentient06/MacROMan](https://github.com/sentient06/MacROMan/tree/master/TestImages) has the 128 KB version |
| Mac SE | `0xB2E362A8` | ✅ **local** as `MacClassic/Roms/Mac-SE.rom` (256 KB) | as above |
| Mac SE FDHD | `0xB306E171` | ❌ | (256 KB) |
| Mac Classic | `0xA49F9914` | ❌ | (512 KB) |
| Mac Classic II | `0x3193670E` | ❌ | (1 MB) |
| Mac II v1 | `0x97851DB6` | ❌ | (256 KB) |
| Mac II v2 | `0x9779D2C4` | ❌ | (256 KB) |
| Mac II FDHD / IIx / IIcx | `0x97221136` | ✅ **local** as `MacClassic/Roms/Mac-II-FDHD.rom` (256 KB) | as above |
| **Mac IIci** | **`0x368CADFE`** | ✅ **local** as `MacIIci/Roms/Mac-IIci.rom` (512 KB, SHA1 verified) | [sentient06/MacROMan — Mac IIci.ROM](https://github.com/sentient06/MacROMan/blob/master/TestImages/512KB%20ROMs/1989-09%20-%20368CADFE%20-%20Mac%20IIci.ROM) |
| Mac IIfx | `0x4147DD77` | ❌ | (512 KB) |
| Mac IIsi | `0x36B7FB6C` | ❌ | (512 KB) |
| Quadra 700/900/PB140/170 | `0x420DBFF3` | ⚠️ **local** at `Macintosh/ROMs/420DBFF3 - Quadra 700&900 & PB140&170.ROM` (1 MB) | (no Quadra machine package yet) |

## Apple II — `RetroCore.Machines.AppleII` (FolderName: `AppleII`)

User has a **large collection** at `Macintosh/AppleII/ROMs/` and `/x/` with 50+ ROM files (Apple II original, Apple IIe, IIc, IIgs, peripheral card ROMs). Currently no machine class targets a specific Apple II PROM by filename — wiring is implicit. Document layout when the AppleII loader formalises.

Source for any missing piece: [Apple II ROM archive at archive.org](https://archive.org/details/Apple_II) or [Big Mess o' Wires Apple II archive](https://www.bigmessowires.com/apple-ii-resources/).

## Atari ST — `RetroCore.Machines.AtariST` (FolderName: `AtariST`)

| Variant | Loader filename | Have? | Source |
|---|---|---|---|
| TOS | `tos.img` | ✅ **local** at `AtariST/ROMs/tos.img` | [Atari Mania TOS ROM archive](http://www.atarimania.com/tos/) |

---

## Conventions & tooling

- **One source of truth**: this file. When a new machine class declares
  a PROM filename, add a row here in the same commit.
- **Folder layout**: `%MyDocuments%/RetroCore/Machines/<FolderName>/Roms/`
  — case-insensitive on Windows, but use lowercase `Roms` to match the
  `[MediaDirectory(...)]` attribute string and stay portable across
  case-sensitive filesystems.
- **Format**: raw `.bin` only. Vintage dumps in Intel HEX go through
  `RetroCore.Common.Format.IntelHexReader.ConvertFileToBin`
  before they're dropped into `Roms/`.
- **Verification**: SHA1 / first-4-byte checksum / file size noted here
  where known so future drops of the same ROM can be cross-checked.

## Local omnibus mirrors

The dev machine has a full mirror of sun3arc.org under `F:\ROMS\Sun\sun3arc-full-mirror\www.sun3arc.org\` — useful when an extracted PROM goes missing or a new variant needs trying. `.gz` files are raw binary; `.srec.gz` are Motorola S-records (use `Common.Format.IntelHexReader`-style parser when an S-record reader lands). `.tar.gz` (e.g. Sun-3/460) bundle multiple files.

The same root has Sun-2 disk images (`F:\ROMS\Sun\Sun2\sun2-sunos-collection\`) and Sun-4 disk image archives (`F:\ROMS\Sun\Sun4\sunos_202004\`) — no PROMs for Sun-2 / Sun-4 in this mirror; those still come from SunShack / OldSilicon archives.

## Best omnibus sources

- [SunShack bootROM Archive (Internet Archive)](https://archive.org/details/sunshack_bootroms) — every Sun-2 / Sun-3 / Sun-4 PROM in one archive
- [OldSilicon Sun ROM Archive](https://oldsilicon.com/technologies/sun-rom-images/) — curated Sun PROMs + firmware patches
- [sun3arc.org](https://www.sun3arc.org/) — Sun-3 family-specific archive (per-variant)
- [QEMU `pc-bios/`](https://github.com/qemu/qemu/tree/master/pc-bios) — every OpenBIOS / OpenFirmware image QEMU bundles; SPARC32 OpenBIOS for Sun-4m, PPC OpenBIOS for PowerMac
- [Macintosh ROM Archive (Internet Archive)](https://archive.org/details/mac_rom_archive_-_as_of_8-19-2011) — every 68K Mac ROM
- [sentient06/MacROMan](https://github.com/sentient06/MacROMan/tree/master/TestImages) — checksum-named Mac ROM dumps on GitHub
- [Macintosh Repository — All Macintosh ROMs](https://www.macintoshrepository.org/7038-all-macintosh-roms-68k-ppc-) — Mac ROM catalogue

## Linked from

- `src/PORT-STATUS.md`
- `src/Machines/Sun/RetroCore.Machines.Sun4c/TODO.md`
- `src/Machines/Sun/RetroCore.Machines.Sun4m/TODO.md`
- Future Sun-2 / Sun-3 / Mac machine TODOs
