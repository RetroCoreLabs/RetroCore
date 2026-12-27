# PC/XT — Boot floppy → FDISK → install DOS to HD → boot from HD

A complete, repeatable manual test procedure: boot PC-DOS from the floppy, partition
the hard disk with FDISK, format + system-transfer it, then boot DOS from the hard
disk. Uses the default HLE hard-disk BIOS (`--hdd-bios=hle`).

> Boot order is **floppy-first, then hard disk** (real PC/XT `A: → C:`). While a disk
> is in drive A: the machine boots it; eject the floppy to boot from C:.

---

## 0. One-time prerequisites (files on the host)

All paths are under your machine home `…\RetroCore\Machines\PCXT\`
(on this PC: `C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCXT\`).

| File | Location (folder) | Notes |
| --- | --- | --- |
| `glabios.rom` | `ROMs\` | The XT BIOS. Already present. Required to POST. |
| `pcdos330.img` | `Media\Disks\` | PC-DOS 3.30 boot floppy (has FDISK + FORMAT.COM). |
| a blank HD image | `Media\HardDisks\` | You create this (next step). |

### Create a blank hard-disk image (PowerShell)

A blank, zero-filled image is an unpartitioned disk. 10 MB is a safe size (DOS 3.30
allows one primary partition up to 32 MB). The geometry is auto-derived from the size
(10 MB → C/H/S ≈ 20/16/63, reported as `C: 9 MB`).

```powershell
$hd = "$env:USERPROFILE\OneDrive\Documents\RetroCore\Machines\PCXT\Media\HardDisks\hd10.img"
New-Item -ItemType Directory -Force (Split-Path $hd) | Out-Null
$fs = [IO.File]::Create($hd); $fs.SetLength(10MB); $fs.Close()   # 10 MB = exact 512-byte multiple
```

> Put your own `pcdos330.img` in `Media\Disks\` first. It is not in this repository; its size
> and checksum are in the PC/AT package's `docs/pc-dos-3.30.md`.

---

## 1. Two surfaces: the CLI console vs. the machine screen

- **CLI console** (the retrocore-cli overlay / the RetroCore console): you type
  `machine.*` commands here to attach the machine and mount/unmount media.
- **Machine screen** (the emulated MDA display window): give it keyboard focus to
  type to DOS (date/time, FDISK menus, FORMAT prompts, DOS commands).

`machine.reset` is the emulator's **Ctrl-Alt-Del**: it re-runs POST + the boot
selector, and **mounted disks survive** the reset.

> PERSISTENCE: the hard-disk image is held **in memory for the session**. Everything
> below (partition, format, system files) lives in RAM and survives `machine.reset`,
> but is **lost when you stop/detach the machine**. Do the whole procedure in one
> session. (Saving the modified image back to the file across sessions is a separate,
> not-yet-implemented feature.)

---

## 2. Attach the machine and mount both disks

In the CLI console:

```text
machine.create pcxt            # attach, paused, so we can mount before boot
machine.mount floppy pcdos330.img     # drive A:  (bare name resolves under Media\Disks)
machine.mount hdd    hd10.img         # drive C:  (resolves under Media\HardDisks)
machine.slots                         # verify: floppy unit 0 + hdd unit 0 show "mounted"
machine.run                           # power on → POST → boot
```

(Equivalent: `machine.start pcxt`, then the two `machine.mount` lines, then
`machine.reset`.)

Default HLE HDD BIOS is implied. To be explicit:
`machine.create pcxt --args "--hdd-bios=hle"`.

---

## 3. Boot PC-DOS from the floppy

On the machine screen you should see GLaBIOS POST, then it detects the disk:

```text
GLaBIOS [.] Reboot the Past
...
FDD    [ 2 ]                    HDD    [ 1 ]
C:     [ 9 MB ]                 CHS    [ 20 16 63 ]
```

Because a floppy is in A:, DOS boots from it:

```text
Current date is Tue  1-01-1980
Enter new date (mm-dd-yy):_
```

Give the screen focus and press **Enter** twice (accept date, then time). You land at:

```text
A>_
```

✅ **Checkpoint 1 — booted DOS from floppy.**

---

## 4. Partition the hard disk with FDISK

At `A>` type:

```text
FDISK
```

In the FDISK menu (type the number, then Enter):

1. **Create DOS Partition** → **Create Primary DOS Partition**.
2. When asked to use the maximum size and make it active → **Y** (Enter).
3. Press **ESC** to leave FDISK. FDISK reports the partition table changed and asks
   you to **reboot**.

Reboot from the CLI console (the floppy is still in A:, so it boots the floppy again —
this is exactly why the HD is not booted half-finished):

```text
machine.reset
```

Press **Enter** twice again through the date/time prompts → `A>`.

✅ **Checkpoint 2 — C: is partitioned and active.** (`FDISK` → option 4 "Display
Partition Information" shows a single active primary DOS partition.)

---

## 5. Format C: and transfer the system (make it bootable)

At `A>`:

```text
FORMAT C: /S
```

- FORMAT warns the data on C: will be lost → **Y**, Enter.
- It formats, then `/S` copies the system files (`IBMBIO.COM`, `IBMDOS.COM`,
  `COMMAND.COM`) so C: can boot.
- When it asks for a Volume Label, type one or just press Enter.

```text
Format complete
System transferred
...
```

(Optional) copy the DOS utilities so they're on C::

```text
A>MD C:\DOS
A>COPY A:*.* C:\DOS
```

✅ **Checkpoint 3 — C: is formatted and bootable.**

---

## 6. Boot DOS from the hard disk

Eject the floppy so A: is empty, then reboot — the boot selector falls through to C::

```text
machine.unmount floppy
machine.reset
```

GLaBIOS POSTs, A: is empty, so it boots **C:**. DOS comes up from the hard disk:

```text
Current date is Tue  1-01-1980
Enter new date (mm-dd-yy):_
```

Enter twice → and the prompt is now **C** (not A):

```text
C>_
```

Verify:

```text
C>DIR
```

You should see `COMMAND.COM` (and `\DOS` if you copied it). 

✅ **Checkpoint 4 — booted DOS from the hard disk.** Test complete.

---

## 7. What each step proves

| Step | Exercises |
| --- | --- |
| 3 boot floppy | BIOS INT 13h floppy path → uPD765 FDC → DMA → boot sector (already covered by the floppy DOS-boot test) |
| 4 FDISK | HLE INT 13h **AH=08h** (geometry) + **AH=03h** (write MBR/partition table) → StorageManager-backed HD |
| 5 FORMAT /S | HLE INT 13h **AH=03h** writes (boot sector, FATs, root dir, system files) + **AH=02h** read-back |
| 6 boot HD | Floppy-first boot selector falls to C:; option-ROM INT 19h reads the HD MBR (AH=02h) → MBR → DOS VBR → `IBMBIO`/`IBMDOS` |

---

## 8. Troubleshooting

- **POST says `Cannot run — supply the required ROM`**: `glabios.rom` is not in
  `…\PCXT\ROMs\`. Put it there (or `machine.rom bios <path>`), then retry.
- **`machine.mount` "File not found"**: pass a full path, or put the file in the
  slot's media folder (`Media\Disks` for floppy, `Media\HardDisks` for hdd) and use
  the bare filename. `machine.slots` lists the slots.
- **FDISK/FORMAT say "Invalid drive C:"**: the HD isn't mounted, or you skipped the
  post-FDISK `machine.reset` (DOS only re-reads the partition table after a reboot).
  Check `machine.controllers` shows `xt-ide0` mounted.
- **After step 6 it still boots the floppy**: the floppy is still in A:. Run
  `machine.unmount floppy` then `machine.reset`. Confirm with `machine.slots`
  (floppy unit 0 = empty).
- **"Missing operating system" / hang when booting C:**: C: was partitioned but not
  `FORMAT C: /S`-ed (no system files). Re-boot the floppy (re-mount it) and run
  `FORMAT C: /S`.
- **Everything lost after stopping the machine**: expected — the HD image is
  in-session memory. Keep the machine attached; use `machine.reset` to reboot, not
  `machine.stop`.

---

## 9. Variant — the register-level XT-IDE path (`--hdd-bios=rom`)

The default HLE path services INT 13h in the emulator. To instead drive the real
`XtIdeAdapter` (0x300) through a genuine XT-IDE option ROM:

```text
machine.create pcxt --args "--hdd-bios=rom"
machine.rom xtide <path-to-XTIDE-Universal-BIOS.bin>   # user-supplied, built for port 0x300
machine.mount floppy pcdos330.img
machine.mount hdd hd10.img
machine.run
```

This needs an XTIDE Universal BIOS image configured for I/O base 0x300 (GPL, not
bundled). The same FDISK/FORMAT/boot steps then apply. The register-level path is
proven by the automated test `Boots_from_hard_disk_via_rom` (which uses a small
in-repo MIT XT-IDE boot ROM); a full DOS install in `rom` mode depends on the exact
XUB build.

---

## 10. Related automated tests (no manual steps)

`src\Machines\IbmPc\RetroCore.Machines.PCXT\tests\`:
- `HardDiskBootTests.cs` — `Boots_from_hard_disk_via_hle` + direct INT 13h servicer tests.
- `HddBiosPathTests.cs` — `Boots_from_hard_disk_via_rom`, the hle/rom wiring tests, and
  `Floppy_preferred_over_hard_disk_at_boot` (proves floppy-first boot order).
- `BootDiagnosticTests.cs` — floppy DOS boot + DIR.

See also `docs\xt-hdd-boot-analysis.md` for the design (HLE trap, synthetic option ROM,
INT 19h revector).
