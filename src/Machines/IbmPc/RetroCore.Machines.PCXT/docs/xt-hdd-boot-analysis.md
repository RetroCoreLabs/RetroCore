# Booting the PC/XT from a Hard Disk — Analysis

Status: **IMPLEMENTED** (both approaches; HLE verified end-to-end). Goal: make
GLaBIOS (our shipping XT BIOS) boot an OS from the XT-IDE hard disk that is
already wired through the MachineBase block-device manager (`XtIdeAdapter` @
0x300/IRQ5 + `AtaHardDisk` + `StorageManager`).

> **Implementation note (delivered).** Selectable via `--hdd-bios=hle|rom`
> (default `hle`). Approach B (HLE) is wired and VERIFIED: a CPU software-INT
> trap (`Cpu8086.OnSoftwareInterrupt`, fired only from the `INT imm8` opcode
> `0xCD`) routes every `DL >= 0x80` INT 13h call to a C# servicer
> (`PcXtHardDiskBios`), and a synthetic ~512-byte option ROM at 0xD0000
> sets the BDA fixed-disk count AND **revectors INT 19h** (because the shipped
> GLaBIOS is built with `INT_19_BOOT_HD = 0` — see GLABIOS.ASM line 283 — so its
> own bootstrap never IPLs drive 0x80; its option-ROM scan + INT-19h-hook is the
> documented escape hatch a real fixed-disk ROM uses). A synthetic bootable MBR
> reaches its boot code (`HardDiskBootTests.Boots_from_hard_disk_via_hle`).
> Approach A (`rom`) installs a user-supplied XT-IDE option ROM (slot `xtide`)
> and is wired but UNVERIFIED pending a correctly-configured XUB for port 0x300.

> ASSUMPTION MARKERS: lines tagged `[VERIFY]` are derived from general PC/XT
> knowledge or the cloned reference docs and should be confirmed against the real
> GLaBIOS 0.4.x source before relying on them.

---

## 1. Why the HDD does not boot today

GLaBIOS is an 8 KB XT BIOS. Per the cloned reference
(`E:\Dev\Emulators\x86\GLaBIOS\hdd_emulator_implementation_guide.md`, §1) and the
GLaBIOS boot analysis (`glabios_boot_analysis.md`):

- **Floppy INT 13h is built into the BIOS ROM** — that is why our floppy DOS boot
  works today.
- **Hard-disk INT 13h is NOT in GLaBIOS.** On a real PC/XT the fixed-disk INT 13h
  handler lives in an **option ROM on the controller card** (the IBM/Xebec or WD
  hard-card BIOS, or the XT-IDE Universal BIOS for an XT-IDE card).

So our machine has the *controller* (the `XtIdeAdapter` register file at 0x300) but
no code that knows how to drive it for INT 13h, and nothing tells INT 19h that a
fixed disk exists. Result: INT 19h finds no bootable HDD.

### The boot chain GLaBIOS actually runs

From `glabios_boot_analysis.md` (boot flow + §1 of the HDD guide):

1. **POST option-ROM scan.** GLaBIOS scans adapter-ROM space for the `0xAA55`
   signature and `FAR CALL`s each ROM's init entry (offset 3).
   - Phase 17: **video** option ROMs, C000h–C800h, 2 KB steps.
   - Phase 26: **other/storage** option ROMs — the standard adapter window
     `C800h–F400h` in 2 KB steps. `[VERIFY]` exact top bound in GLaBIOS.
   - A valid option ROM = `0xAA55` at offset 0, size-in-512-byte-blocks at offset 2,
     init code at offset 3, and the **8-bit checksum of the whole ROM == 0**.
   - The HDD controller's option ROM init hooks INT 13h (chaining floppy through to
     the original vector) and sets the fixed-disk count at **40:75h**.
2. **INT 19h bootstrap.** Try floppy (drive 0); if that is not the boot device, try
   **hard disk (drive 0x80)**:
   - `INT 13h AH=02h`, `CX=0001h` (cyl 0, sector 1), `DH=00h`, `DL=80h`,
     `ES:BX=0000:7C00h` → read the 512-byte MBR.
   - Verify `55AAh` at offset `1FEh`.
   - `JMP 0000:7C00h`.
3. The MBR then walks the partition table, loads the active partition's boot
   sector, and chains to the OS (e.g. DOS `IO.SYS`).

The HDD guide §8 documents this exact sequence; §6 documents the BDA the handler
must maintain.

---

## 2. Two ways to make it boot

### Approach A — Real option ROM + register-level controller (authentic)

Ship/operate a genuine fixed-disk option ROM and let it drive a cycle-faithful
controller:

- **Controller options:**
  - **XT-IDE** (what we already started): keep `XtIdeAdapter` @ 0x300, pair it with
    the **XTIDE Universal BIOS** option ROM. XUB is the canonical open-source ROM
    that lets any XT boot from IDE/CF (xtideuniversalbios.org). It must be built
    with `XTIDECFG.COM` for our exact port layout + the **high-byte latch register
    offset** and then checksummed/padded.
  - **XT HDC (WD1002/Xebec, ST-506)**: implement the controller at **0x320–0x327,
    IRQ5, DMA channel 3** (HDD guide §2 has the full register map, command set, and
    DMA sequence) and use the matching Xebec/WD option ROM.
- **Pros:** fully authentic; real low-level disk utilities and OS drivers work;
  nothing special in the CPU.
- **Cons:**
  - Licensing: XUB is GPL; the IBM/Xebec ROM is proprietary — neither can be
    bundled in this MIT repo (same rule we already follow for GLaBIOS + PC-DOS:
    user supplies the ROM, resolved via `RomManager`).
  - Our `XtIdeAdapter` must match *exactly* what XUB expects (port base, the
    74LS373 high-byte latch offset, IRQ, the `IDENTIFY`/CHS/LBA behaviour of
    `AtaHardDisk`). Today the latch is at offset 8 — XUB's "XT-IDE rev 2" / "Lo-tech"
    layouts differ; this needs reconciling. `[VERIFY]`
  - Most work for the least reuse of what we already built.

### Approach B — HLE INT 13h trap (recommended, matches our codebase)

Service fixed-disk INT 13h **in C#**, straight from the `StorageManager`-backed
`AtaHardDisk`, exactly like the existing **C64 KERNAL `$FFD5` LOAD trap**
(`project_c64_loading_iec_cartridge_plan`: a `CpuMOS6502` PC-trap hook → handler in
C#). The same pattern exists for this CPU: `Cpu8086` already has the interrupt
plumbing we added for the PIC.

Mechanism:

1. **Tell the BIOS a fixed disk exists.** Install a tiny *synthetic* option ROM
   (emulator-generated bytes, not copyrighted) in the adapter window, e.g. at
   `0xD0000`:
   - `0xAA55`, size byte, checksum byte so the whole image sums to 0.
   - Init routine (a few bytes) that:
     - sets `40:75h` = number of HDDs (1),
     - saves the current INT 13h vector (for floppy pass-through),
     - points INT 13h at a 3-byte stub *inside this ROM*,
     - `RETF`.
   - The INT 13h stub: `if DL < 80h: JMP FAR [saved floppy vector]` else execute a
     **trap opcode** the emulator recognises, then `IRET`.
2. **Trap opcode → C# handler.** `Cpu8086` recognises a reserved/illegal opcode
   (DOSBox uses `0xFE 0x38 nn`; PCem/86Box use a callback table) as "call host BIOS
   callback N". On that trap the emulator reads `AH/AL/CX/DX/ES:BX`, services the
   request from `AtaHardDisk` via `StorageManager`, writes back `CF/AH/AL`, and
   returns. This is the XT analogue of the 6502 PC-trap we already ship.
3. **INT 13h functions to implement** (HDD guide §4 has the full spec):
   - `AH=00h` Reset, `AH=02h` Read, `AH=03h` Write, `AH=04h` Verify,
     `AH=08h` Get Parameters, `AH=15h` Get Disk Type, `AH=0Ch` Seek,
     `AH=10h` Test Ready (boot needs 00/02/08/15; the rest for DOS).
   - CHS→LBA: `LBA = (C*heads + H)*spt + (S-1)`, byte offset `= LBA*512`
     (HDD guide §5). Geometry from the image size — 10 MB = 306/4/17, 20 MB =
     615/4/17, etc. (HDD guide §5 table). `AtaDiskConfig.FromBytes` already derives
     this; reuse it.
4. **Boot.** INT 19h sees `40:75h=1`, issues `AH=02h DL=80h` → our trap fills
   `0000:7C00` from LBA 0 → GLaBIOS checks `55AA` → jumps. Done.

- **Pros:** no copyrighted/GPL ROM; ~one synthetic 32-byte ROM blob + one CPU trap
  opcode + a C# INT 13h servicer; reuses `AtaHardDisk`, `StorageManager`, and the
  proven trap pattern; writes persist through the block-device manager.
- **Cons:** not register/cycle accurate — software that pokes 0x320/0x300 directly
  (low-level diagnostics) won't see a controller. Irrelevant for booting DOS.

> Hybrid is also valid: keep the real `XtIdeAdapter` for register-level fidelity AND
> add the HLE INT 13h trap for a guaranteed boot, gated by a `--hdd-bios=hle|rom`
> switch.

---

## 3. What we already have vs. what's missing

| Piece | Status |
| --- | --- |
| Block-backed HDD media (`AtaHardDisk` + `StorageManager`, `MountHardDisk`) | DONE |
| Controller register file (`XtIdeAdapter` @ 0x300/IRQ5) | DONE |
| CHS/LBA geometry from size (`AtaDiskConfig.FromBytes`) | DONE (reuse) |
| `Cpu8086` interrupt/dispatch plumbing | DONE (PIC path) |
| INT 13h fixed-disk handler (option ROM **or** HLE trap) | **MISSING** |
| BDA 40:75h fixed-disk count + INT 13h vector hook | **MISSING** |
| Option-ROM scan honoured by our BIOS region | GLaBIOS does it; we install no ROM there yet |
| A trap opcode/callback in `Cpu8086` (for Approach B) | **MISSING** (precedent = C64 6502 PC-trap) |
| A *bootable* HDD image (MBR + active partition + DOS system files) | **MISSING** (test fixture) |

---

## 4. Recommended plan (Approach B)

1. **`Cpu8086` host-callback opcode.** Add a recognised reserved opcode that
   invokes a `BiosCallbackHandler` delegate with `ref CpuState8086`. Mirror the C64
   PC-trap: it must set CF in FLAGS and leave the stack as an `IRET` expects.
2. **Synthetic fixed-disk option ROM.** Generate the ~32-byte blob in C# (sig +
   size + checksum + init that sets `40:75h`, hooks INT 13h, `RETF`; plus the INT
   13h stub that floppy-passes-through or fires the callback). Install it read-only
   in the adapter window (e.g. 0xD0000) so GLaBIOS's Phase-26 scan runs its init.
3. **C# INT 13h servicer.** `PcXtHardDiskBios` translating AH=00/02/03/04/08/
   15/0C/10 to `StorageManager` block reads/writes on `xt-ide{unit}`; status codes
   per HDD guide §4; update `40:74h` status byte.
4. **Boot test.** Mount a bootable image (no floppy in A:), run, assert the OS
   prompt (e.g. `C:\>` / DOS banner) on the MDA page. Build a fixture: 10 MB image,
   `FDISK`-style MBR + active FAT12/16 partition + `IO.SYS`/`MSDOS.SYS`/`COMMAND.COM`
   — or capture one once Approach A/an external tool can format it.
5. **Optional Approach A later** behind `--hdd-bios=rom` using the user-supplied XUB
   (resolved via `RomManager`, never bundled), once the `XtIdeAdapter` latch/port
   layout is reconciled with XUB config.

---

## 5. Reference code (all local)

- **`E:\Dev\Emulators\x86\GLaBIOS\hdd_emulator_implementation_guide.md`** — the
  authoritative spec: XT HDC (§2) + IDE (§3) register maps & command sequences, full
  INT 13h function reference (§4), CHS/LBA + geometry tables (§5), BDA layout (§6),
  IRQ/DMA wiring (§7), boot+MBR flow (§8), and a unit-test matrix (§9).
- **`E:\Dev\Emulators\x86\GLaBIOS\HardDiskController.cs` / `_IO.cs` / `_Example.cs`**
  + `hdc_initialization_boot_analysis.md`, `hdd_post_boot_validation.md` — reference
  C# for an emulator HDD controller + boot validation.
- **`E:\Dev\Emulators\x86\GLaBIOS\glabios_boot_analysis.md`** — GLaBIOS POST phases,
  the option-ROM scan, INT 19h bootstrap, hang points.
- **MAME** `E:\Dev\Emulators\mame\src\devices\bus\isa\`: `hdc.cpp` (XT HDC ST-506),
  `wd1002a_wx1.cpp` (WD variant), `xtide.cpp` (XT-IDE card + option ROM), `ide.cpp`.
- **In-repo precedent:** the C64 KERNAL `$FFD5` LOAD trap (CpuMOS6502 PC-trap →
  IECDiskDrive) — the same HLE shape to copy for INT 13h on `Cpu8086`.

## 6. External sources

- XTIDE Universal BIOS — https://www.xtideuniversalbios.org/
- XTIDE Universal BIOS manual — https://xtideuniversalbios.org/export/17/xtideuniversalbios/wiki/Manual.wiki
- "How do DOS Option ROMs, boot process, XT-IDE work?" (VOGONS) — https://www.vogons.org/viewtopic.php?t=82501
- VCF XT-IDE Basics — https://minuszerodegrees.net/xtide/XT-IDE%20-%20Basics.htm
- XTIDE Universal BIOS (Lo-tech wiki) — https://www.lo-tech.co.uk/wiki/XTIDE_Universal_BIOS
