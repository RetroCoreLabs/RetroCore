# TODO — RetroCore.Machines.Coco

```status
package: RetroCore.Machines.Coco
phase: WORKING — CoCo 3 boots NitrOS-9 Level 2 (EOU) from the Glenside IDE; **gshell (MultiVue GUI) boots to the FULL desktop, renders correctly, and has a working mouse.** Remaining = KEYBOARD READ RELIABILITY: NitrOS-9 reads keystrokes non-deterministically (drops keys at random), so the keyboard scan/PIA-strobe path needs validating against the reference code.
boots: CoCo 2 boots Color BASIC; CoCo 3 boots BASIC "OK"; HDB-DOS "DOS" → NitrOS-9 L2 EOU BOOTS from 68IDE.VHD; **gshell renders the complete MultiVue desktop (menu bar, /DD /H1 /D0 drive icons, printer, trash, framed window + scrollbars), full-window, grayscale (composite monitor), with a working right-joystick mouse.** The OS stays healthy (S=$08F4, kernel idle, no crash).
tests: 87 passing, 0 skipped (13 GimeMmu reference + GimeVideo incl. composite palette + joystick/mouse (CoCo 1, 2 and 3) + boot diagnostics)
blocker: KEYBOARD READ RELIABILITY under NitrOS-9. The desktop crash + wrong-screen are FIXED — root cause was a 6809 16-bit overflow (V) flag bug (8-bit test on a 16-bit result → broke EVERY signed 16-bit branch BGT/BLE/BGE/BLT; fix = carry-chain form on bit 15 in MC6809Instructionset Index/Accumulator16). Colour FIXED (composite palette in GimeVideo), resolution FIXED (XFactor/YFactor=1 → 3x fill), mouse DONE (shared AnalogJoystick + Coco3 IPointerInputMachine). REMAINING: NitrOS-9 randomly drops keystrokes — validate CocoKeyboardMatrix scan + PIA0 column-strobe/row-read timing against the reference (VCC coco keyboard, MAME coco_state, NitrOS-9 keydrv polling) — the key read is currently non-deterministic. NEXT: keyboard reliability (Phase 12); then floppy/CoCo-SDC boot; optional hi-res mouse.
```

**Status:** In progress — CoCo 1/2 + CoCo 3 boot BASIC; keyboard + disk-mount verified; DECB needs the exact CoCo-compat cart-mapping.
**Wave:** Tandy Color Computer family port
**Briefing:** plan `i-need-to-build-wild-quasar.md`
**Owner:** —
**Last update:** 2026-06-14

Tandy Color Computer 1 / 2 / 3. CoCo 1/2 reuse the Dragon chip set
(MC6883 SAM + MC6847 VDG + MC6821 PIA × 2 on the MC6809). CoCo 3 adds the GIME
(TCC1014): banking MMU (8 × 8 KB pages → 512 KB/2 MB physical), enhanced video
(text 32/40/80, graphics to 640×225×4 / 320×225×16, 16-of-64 palette) and a
programmable interrupt/timer.

## Phases

- [x] **Phase 0 — Package scaffolding.** `CocoModel` + `CocoModelConfigs` table,
      `CocoMachineBase`, package builds clean.
- [~] **Phase 1 — CoCo 1/2 (VDG path).** DONE: `Coco12MachineBase` wires SAM +
      2× PIA + MC6847 VDG + `CocoKeyboardMatrix`; `[MachineRom]` BASIC slots via
      `RomManager` + `CocoRomLoader` ($A000 Color / $8000 Extended / vector
      mirror); `Coco1Machine` + `Coco2Machine`. Synthetic-ROM regression test
      verifies the full reset-vector→CPU→bus→RAM→VDG path. PENDING: cassette /
      sound / joystick / cartridge slot, 64 KB SAM-TY banking, and the real
      Color BASIC boot anchor (needs a user ROM).
- [~] **Phase 2 — CoCo Disk BASIC floppy (WD179x).** DONE: `CocoDiskController`
      (WD179x modelled as FD1793) @ $FF40 DSKREG + $FF48-$FF4B; one-hot drive
      select, motor/halt decode, /INTRQ→NMI, /DRQ→halt event; wired into
      Coco3Machine (NMI→CPU); 4 register-level tests. PENDING: disk-image mount +
      StorageManager slot, HALT-mode data handshake, the Disk BASIC controller
      ROM (disk11.rom — NOT in the BASIC_OS archive folder) → no Disk BASIC /
      NitrOS-9 boot yet. DriveWire/becker: see Phase 9.
- [x] **Phase 3 — GIME chip core.** `Gime` (ChipBase) in `src/Gime/`
      (namespace `...Coco.Chips`) owns physical RAM (512 KB default); 8-entry MMU
      page table (standard top-64 KB map + MMU mode, two task sets via INIT1 TR);
      ROM gating $8000-$FEFF (INIT0 MC1:MC0=11 → all-RAM); 12-bit timer →
      Timer IRQ source; IRQ/FIRQ latches + per-source masks ($FF92/$FF93) +
      master enables (INIT0 IEN/FEN) + read-to-ack; OnIrq/OnFirq line events.
      15 unit tests. NOT yet wired into a machine (Phase 4).
- [x] **Phase 4 — Coco3Machine boots Super Extended Color BASIC.** `Coco3Machine`
      (GIME + 2× PIA + SAM-compat); GIME banked-memory facet ($0000-$FEFF) +
      register facet ($FF90-$FFBF) on the canonical bus; vector overlay from the
      ROM tail; GIME IRQ/FIRQ → CPU; run loop drives 60 Hz vsync + the timer.
      `[MachineRom("system")]` resolves coco3.rom (32 KB). Boots to the real
      Super ECB banner (asserted in the text page). NOTE: ROM-window vectors are
      a static overlay (fine for ROM boot; revisit for NitrOS-9 all-RAM in P5).
      UPDATE: CoCo 3 now AUTOSTARTS Disk Extended Color BASIC from disk11.rom —
      fixed a GIME cart-gating bug (the $C000 cart ROM was mapped unconditionally;
      it must be hidden when INIT0 MC1=1 = 32K-internal mode, so the cold-start
      runs in internal ROM and sets up the stack before switching to the cart).
      Disk-image mount DONE: `Coco3Machine.MountDisk` wires each WD179x drive via
      `AddController("coco-floppy<d>")` + `StorageManager.MountFromData` +
      `InsertMountedFloppy`; the NitrOS-9 `_40d_1.dsk` auto-IDs + mounts (test).
      Keyboard VERIFIED working end-to-end (matrix + queue + PIA0 + BASIC echo —
      3 tests). CORRECTION: DECB does NOT functionally take over — the autostart
      copies its banner to RAM but the active interpreter stays Super ECB, so
      `DOS` returns `?SN ERROR`. The cart-gating fix stopped the reset-loop but
      the $C000 cart ROM is hidden during normal BASIC (INIT0 MC1=1), so DECB's
      command hooks point at internal ROM, not the cart. NEXT: get the CoCo3
      ROM/cart mapping right so the cart stays visible for DECB operation, THEN
      the WD179x read path (HALT-less polling) → NitrOS-9 DOS boot.
- [~] **Phase 5 — GIME video → NitrOS-9 graphical boot.** *(Primary goal.)*
      DONE (5a): legacy CoCo-compatible display via MC6847 VDG reading GIME RAM —
      the Super ECB boot screen RENDERS to the framebuffer
      (LegacyVideo_RendersBannerToFramebuffer).
      DONE (5b, graphics): `GimeVideo` (DisplayChipBase) is now the machine's
      primary display. It delegates legacy (COCO-bit) frames to the VDG and
      renders the GIME NATIVE GRAPHICS modes itself (HRES/CRES → bytes-per-row +
      1/2/4 bpp, video base from $FF9D/$FF9E, 16-of-64 6-bit palette → ARGB), with
      a per-mode framebuffer + dynamic DisplayCapabilities. [Machine] ScreenWidth/
      Height = 0 so the SDL blitter follows the chip's caps + recreates its texture
      on a mode switch. 4 GimeVideo tests (1bpp 320×225, 4bpp 16-colour, palette,
      legacy delegation) + ActiveDisplay_CapsMatchFramebuffer. Clean-room from MAME
      gime.cpp.
      PENDING (5b, remainder): GIME NATIVE TEXT (40/80-col) needs the GIME
      character font — currently renders as the border colour; plus per-scanline
      mid-frame register latching (Phase 6), the all-RAM (MC=11) vector path, and a
      NitrOS-9 disk that actually reaches a native-graphics screen to anchor it.
- [ ] Phase 6 — Scanline-accurate GIME video (optional fidelity upgrade).
- [ ] Phase 7 — HD6309 CPU support (later, in the MC6809 package).
- [ ] **Phase 8 — Reusable ATA (CF / IDE) mass storage.** Shared with the Dragon
      team — design: `src\docs\architecture\coco-storage-expansion-plan.md`.
      - [x] 8a — DONE. New `Buses.ATA` package (refs Abstractions + Common):
            `AtaBus` (one IDE channel, master+slave, 8-register task-file decode,
            16-bit PIO data port, /INTRQ), `AtaDevice` base (LBA28 + CHS, IDENTIFY
            DEVICE, READ/WRITE SECTORS + MULTIPLE, per-sector interrupts, abort
            paths), `AtaEnums` (AtaRegister / AtaStatus / AtaCommand / AtaError),
            `IAtaConfigurable`. 8 unit tests (RAM-backed device); in the sln.
      - [x] 8b — DONE. New `Devices.ATA` package (refs Abstractions + Common +
            Buses.ATA): `AtaHardDisk` (`IStorageCallbackReceiver`, sectors via the
            `BlockReadDelegate`/`BlockWriteDelegate` StorageManager seam at
            `lba*512`) + `AtaCompactFlash` (CF True-IDE subclass) + `AtaDiskConfig`
            (capacity→CHS helpers). 7 unit tests (in-memory backing store); in the
            sln. ATAPI CD/DVD deferred.
      - [x] 8c — DONE (adapter + wiring). `CocoIdeCartridge` (`IMemoryDevice` +
            `ChipBase`) maps `AtaBus` at the Glenside window `$FF50-$FF58` with the
            8↔16-bit data latch ($FF50 data + $FF58 high-byte latch), base address
            configurable for a later SuperIDE profile. Wired into `Coco3Machine`
            (always mapped, inert until mount); `MountIdeDisk(slot,…)` derives
            geometry from the image and wires the drive via `AddController("coco-ide<slot>")`
            + `StorageManager`. 4 tests (latch round-trip, register passthrough,
            IDENTIFY, machine mount); Super ECB boot NOT regressed (47 Coco tests).
            REMAINING: NitrOS-9 HDB-DOS boot-from-`.vhd` anchor; Dragon cart adapter
            reusing the same `Buses.ATA`.
- [~] **Phase 9 — DriveWire / becker transport.**
      DONE: the Becker port, `Machines.Base/src/Expansion/BeckerPort.cs` (status `$FF41`
      bit 1 = byte waiting, data `$FF42`; Dragon `$FF49`/`$FF4A`), a TCP client to a
      DriveWire server. The server is not in RetroCore: RetroServer hosts one (RetroIO's
      DriveWire package). `--becker[=HOST:PORT]` on the CoCo 3 and the Dragon 64. Proof:
      `tests/Coco3BeckerBootTests.cs` boots NOS9_6809_L2_v030300_coco3_becker.dsk from
      RetroServer with HDB-DOS `hdbdw3bc3.rom` to the shell, `dir`, and `date` showing
      the server's time.
      DONE: `--becker` on the CoCo 1/2 (`Coco12MachineBase`, now `IConfigurableMachine`) and
      the Dragon 32; guest-code proof in `tests/Coco12BeckerPortTests.cs` and the Dragon's
      `DragonBeckerPortTests`.
      DONE: the CoCo 1/2 cartridge slot, `--rom:cart=FILE` (8 or 16 KB, repeated through
      `$C000-$FEFF`; `tests/Coco12CartridgeSlotTests.cs`). With HDB-DOS `hdbdw3bck.rom` in it the
      CoCo 2 signs on, `DIR` lists the server's disk and `RUN"BECKER"` runs a program from it
      (`tests/Coco2BeckerDiskBasicTests.cs`, needs `RETROCORE_BECKER_DECB_SERVER`). Getting there
      found a PIA defect: the CoCo 1/2 PIAs answered 4 bytes instead of 32, so Color BASIC's PIA0
      set-up through `$FF1C-$FF1F` was lost and the 60 Hz IRQ ran once. Fixed in `MC6821PIA`
      (register select from the low two address bits) and in `Coco12MachineBase` (32-byte windows).
      NOT BUILT, by the owner's decision (2026-10-31): the PIA bit-banger serial line (the
      `_dw` disks). Phase 9 is complete without it.
- [~] **Phase 11 — Joystick + mouse (NitrOS-9 / Multi-Vue graphical UI).**
      The joystick (every model, `CocoJoystick` on the shared `AnalogJoystick`) and the CoCo 3
      mouse are built. Still not checked: NitrOS-9's joydrv reading the mouse end to end on a
      live machine.
      - [ ] 11c — (optional) the CoCo "hi-res joystick interface" (the timer-based
            high-resolution mouse mod) for finer-than-6-bit pointer resolution. The
            current mouse is the authentic COARSE 64-step joystick-mouse.
- [ ] **Phase 12 — Keyboard read reliability under NitrOS-9 (validate vs reference).**
      SYMPTOM: NitrOS-9 reads keystrokes **non-deterministically** — it drops keys
      at random (a typed `gshell`/`DOS` line often needs re-typing). The matrix +
      PIA echo work in BASIC (3 passing tests), but NitrOS-9's `keydrv` polls the
      keyboard differently (its own scan cadence, debounce, and timing) and our
      `CocoKeyboardMatrix` + PIA0 column-strobe/row-read path is dropping events
      under that load. TASK: validate the keyboard read path against reference code
      — do NOT assume:
      - Compare `CocoKeyboardMatrix.SetKeyboardColumn` / `ReadKeyboardRow` + the
        PIA0 PORT_B(out=columns)/PORT_A(in=rows) decode against the reference
        (VCC coco keyboard, MAME `coco_state` keyboard, XRoar) — column-strobe
        polarity, all-columns-low full scan, ghost/roll-over, and the PA7 joystick
        overlay must not corrupt a row read.
      - Check the queue→matrix injection timing (`QueueChar`): NitrOS-9 may scan
        faster/slower than the queue releases keys, so a key can be present for too
        few/many scans → missed or repeated. Align the hold duration to a real
        key-down/up cadence the OS debounce expects.
      - Verify against NitrOS-9 `keydrv`/`SysGo` polling (source on WSL
        `repos/nitros9`) — how many consecutive identical scans it needs to accept
        a key, and the inter-scan interval.
      Anchor with a test that drives a multi-char line through the NitrOS-9 shell
      and asserts every character is received (no drops).
- [ ] Phase 10 — (was 8) further HDD fidelity / additional cart profiles.

## Done (2026-09-04) — hand-ticks removed; DeviceScheduler owns the VDG

Both `Coco12MachineBase.Run` and `Coco3Machine.Run` drove the VDG by hand with
`_vdg.Tick(cycles)`, which breaks HARD RULE #0 of the `retrocore-machine-integration` skill.
The VDG is now registered in `RegisterScheduledDevices()` at the model's CPU clock and both run
loops advance the scheduler with `DeviceScheduler?.ProcessTicks(cycles)` — one scheduler tick is
one MC6809 cycle, so the rate is unchanged. No chip fix was needed: `MC6847VDG` already carries
`Clock(in SchedulerTick) => Tick(1)`.

Deliberately left alone: `DriveGimeTiming(cycles)` on the CoCo 3 is machine-level frame
accounting, not a chip tick; and the CoCo 3 FDC still uses instant command completion because
nothing clocks it — giving it a real rate is a separate change with DECB cold-start to re-verify.
Only the VDG was ever ticked, so the SAM and PIAs stay bus-driven rather than being given a
clock they never had.

Suite 89/89.
Analysis: `src/docs/architecture/machine-construction-and-clocking-uniformity.md`.

## Notes

- Banking is a fault-free banked `IMemoryDevice` owned by the GIME — NOT an
  `IAddressTranslator` (the MC6809 has no translator plumbing and the GIME never
  faults). Video DMA reads the same physical RAM array directly.
- Clean-room: MAME / XRoar / CoCo3FPGA are hardware references only; RetroCore is MIT.
