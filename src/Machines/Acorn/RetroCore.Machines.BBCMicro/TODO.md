# TODO — RetroCore.Machines.BBCMicro

```status
package: RetroCore.Machines.BBCMicro
phase: Model B PLAYABLE — boots, renders MODE 7 + bitmap MODES 0-6, keyboard + sound work, DFS reads real discs
boots: YES — Model B boots OS 1.20 + BASIC II to the "BBC Computer 32K" MODE 7 banner + ">" prompt; renders to the host via the parameterless ctor (HostIntegrationTests)
variants: Model A (16K) + Model B (32K) + Model B+ 64K + Model B+ 128K all SUPPORTED. Both B+ models boot the real B+ MOS to the "Acorn OS 64K" banner + ">" with hardware shadow-screen + 12K private-RAM paging (BbcBPlusMemory: PrePC-routed $3000-$7FFF shadow per BeebEm Model::BPlus + MAME bbcbp, $FE34 ACCCON shadow bit + ROMSEL bit-7 MemSel via SHEILA). B+ 128K adds 4 writable sideways-RAM banks at sockets 0,1,12,13 (MAME bbcbp128; SidewaysRomBank.MarkBankAsRam; *SRLOAD-loadable, round-trips via ROMSEL on the bus). MASTER 128 BOOTS MOS 3.20 to the "Acorn MOS" MODE 7 banner + ">": CMOS 65C02 (CpuLevel6502.CMOS_65C02), full MOS 3.20 ROM set at the Acorn bank layout (Terminal15/View14/ADFS13/BASIC4-12/Edit11/ViewSheet10/DFS9/ANFS8, SWRAM 4-7), BbcMasterMemory ($0000-$DFFF: shadow Sh_CPUX/Sh_CPUE + ANDY $8000-$8FFF + Hazel FS-RAM $C000-$DFFF), ACCCON $FE34 decode, HD146818 CMOS/RTC bit-banged via sysVIA PB6=CE/PB7=AS + IC32 read/strobe (factory defaults MODE7 + lang 12). KEY FIX: SHEILA must READ BACK ACCCON at $FE34 — the MOS clears RAM with a TRB $FE34 read-modify-write that loops forever if $FE34 reads the ROMSEL latch instead of ACCCON (that single bug blocked the whole boot). Post-boot TODO: FDC remap $FE24/$FE28, numeric keypad
display: BbcVideoOutput composite (IGraphicsMachine) — SAA5050 teletext (MODE 7) + Video ULA bitmap MODES 0-6 (CRTC-driven, PER-SCANLINE raster splits via per-line ULA snapshot, hardware text cursor, R8 interlace addressing, screen-wrap, 16-colour palette + flash). Single 640x500 framebuffer, nearest-neighbour scaled
keyboard: WORKS — scanned 10x8 matrix, CA2 auto-scan interrupt, typed text echoes; physical + on-screen VIRTUAL KEYBOARD (caps/shift/cassette LEDs pushed from chip signals, BREAK key → reset). Master 128 adds the numeric keypad (matrix cols 10-12, rows 1-7; MAME bbc_keypad) via BbcKeyboardMatrix(masterKeypad:true)
sound: SN76489 via the system-VIA sound latch → SoundMixer (IAudioMachine)
floppy: WORKS — Acorn 1770 (WD1770), single + DOUBLE-SIDED (.dsd/.adl; $FE80 bit-2 side-select forwarded to the FDC; DFS *DRIVE 2 reads side 2). *DISC + *CAT read a real Exile .ssd end-to-end; NMI-paced sector reads. Model B / B+ use the Acorn board at $FE80/$FE84; the MASTER 128 uses its own 1770 at $FE24 (control: b0=drv0,b1=drv1,b4=side,b5=density) + $FE28-$FE2B (WD1770 regs) — Master *CAT reads the Exile catalogue end-to-end (BbcMasterFloppyTests). SHEILA carves $FE24/$FE28 out of the Video ULA block only on the Master
input: keyboard + ANALOGUE JOYSTICK (uPD7002 ADC $FEC0, Master $FE18, 4 channels, real conversion times) + 2 fire buttons (system VIA PB4/PB5), through the shared controller ports
tests: BBCMicro 177 green (incl. all 5 variants boot-to-banner + Master $FE24/$FE28 1770 disc reads + *CAT + CMOS *CONFIGURE persistence + numeric keypad + Model A no-user-VIA, where ROMs/discs present) (incl. real-ROM bitmap render + raster-split video gates + BREAK soft/hard reset gates + cartridge insert/eject + OS ROM-scan detection + B+ shadow/private-RAM paging unit gates + B+64/B+128 boot-banner gates + B+128 sideways-RAM round-trip gates, auto-skip without ROMs); deps green (Motorola 125, TexasInstruments 14, Mullard 14, WesternDigital 65, Chips.Base 33). Disc/keyboard/video tests auto-skip when ROMs/disc absent
blocker: copyrighted OS/BASIC + a Model B 1770 DFS ROM not shipped in-repo (drop into ROMs/)
econet: MC6854 ADLC at $FEA0 → frame-routed EconetBus (two BBCs exchange frames, BbcEconetTests); AUN/UDP transport (AunPacket + EconetAunGateway + UdpAunChannel); Econet NMI wiring FIXED per BeebEm (raises NMI not IRQ, via INTON $FE20 / INTOFF $FE18 mask) + reference SHEILA I/O. Econet CLIENT WORKS on the Model B: DNFS (the nfs slot, machine-type-correct per BeebEm) registers + responds to *HELP / *NET (BbcNfsRomTests). ANFS 4.21 confirmed MASTER-only — it self-de-registers on a Model B (PC &8A87 clears its &02A1 entry; BeebEm loads ANFS only for M128), used on the Master 128 (`bbcmaster128`). *DISC still uses the 1770 DFS (DNFS's 8271 DFS half is harmless). Remaining: HLE file server (port 0x99) so *I AM/*CAT/*LOAD reach a virtual disc
next: HLE Econet file server (verify FS frame layout vs aund + a real capture). Master polish DONE: disc access ($FE24/$FE28), CMOS *CONFIGURE persistence (HD146818 → Nvram/cmos.bin via MachineBase NVRAM), numeric keypad (matrix cols 10-12). Model A user-port VIA correctly absent ($FE60-$FE7F open bus). All 5 catalogue variants fully wired.
```

**Status:** Playable Model B (boots, display incl. bitmap modes, keyboard, sound, DFS floppy).
**Architecture:** [`ARCHITECTURE.md`](ARCHITECTURE.md) — diagrams (memory map, SHEILA, interrupts, keyboard, run loop).
**Handoff:** [`HANDOFF.md`](HANDOFF.md) — what's done, the hard-won fixes, where to pick up.
**Briefing:** [`src/docs/architecture/bbcmicro-machine-port-briefing.md`](src/docs/architecture/bbcmicro-machine-port-briefing.md)

## Done (2026-09-04) — hand-ticks removed; DeviceScheduler owns every clocked chip

`Run()` drove eleven chip ticks by hand, which breaks HARD RULE #0 of the
`retrocore-machine-integration` skill. All of them are now registered in
`RegisterScheduledDevices()` and the loop advances the scheduler with
`DeviceScheduler?.ProcessTicks(cycles)` — one scheduler tick is one 2 MHz CPU cycle, and
registration order preserves the old firing order (CRTC, ADLC poll, then the 1 MHz group of
system VIA, user VIA, ADC, PSG, FDC).

Three chips could not be registered directly and have wrappers:

- **`PsgQuadClock`** — the SN76489 is clocked at **4 MHz, faster than the CPU**. A scheduler
  tick is one CPU cycle and `RegisterDeviceByFrequency` clamps the interval to a minimum of 1,
  so asking for 4 MHz against this 2 MHz CPU would round to 1 and run the sound chip at HALF
  speed — every note an octave flat, with no error anywhere. The wrapper bursts four ticks per
  1 MHz fire, exactly as the old loop did. **Anyone scheduling a faster-than-CPU chip hits this.**
- **`CrtcCharacterClock`** — the 6845's character clock is 2 MHz in the 80-column modes and
  1 MHz in the 40-column modes and MODE 7, selected by a Video ULA bit the guest can change at
  any time. A fixed scheduler interval cannot express that, so the wrapper registers at the
  faster rate and drops alternate ticks in slow mode, re-reading the bit every tick.
- **`AdlcLinePoll`** — only because the ADLC's entry point is `PollLine`, not a chip tick. The
  cadence (BeebEm's TimeBetweenBytes, every 128 CPU cycles) is now the registered interval.

Also deleted: `_chipCycleAccum`, `_adlcCycleAccum`, `_crtcCycleAccum` and `_emulatedNanoseconds`.
The last one mattered — the scheduler puts real emulated nanoseconds in the `SchedulerTick` it
hands to the FDC, so the machine no longer keeps a second clock that could drift from the first.

Left in the run loop on purpose: the cassette byte feed (gated on the motor) and the per-frame
block that renders the field, scans the keyboard and services the Econet link. Those are
machine-level work, not chip clocking.

Suite **183/183**, including the tests that would catch each wrapper going wrong:
`TeletextBit_SwitchesBackToMode7Path` (the dynamic CRTC rate), `Sound_AddressableLatchStrobe_WritesThePsg`
and `Audio_PsgPushesToMixer_AndMixerRendersStereo` (PSG), `RealExileDisc_ReadsCatalogueThroughTheFdc`
(FDC timed /DRQ), the Econet/ADLC frame tests, and all four boot-banner tests.
Analysis: `src/docs/architecture/machine-construction-and-clocking-uniformity.md`.

## Done

- **Chips:** MC6845 CRTC (clean-room, `Chips.Motorola`), SAA5050 teletext (`Chips.Mullard`),
  SN76489 PSG (`Chips.TexasInstruments`), WD1770 variant (`Chips.WesternDigital`); reused
  MOS6522 VIA + MC6850 ACIA.
- **Video ULA** (`BbcVideoUla`, in-package) — control `$FE20` + 16-colour palette `$FE21`
  with the one's-complement physical-colour quirk and flash, plus the b-em-faithful pixel
  de-interleave table.
- **Bitmap graphics (MODES 0-6)** — `BbcVideoOutput` composite display renders the CRTC-driven
  bitmap (screen-start wrap via `screenlen[scrsize]` from latch bits 4-5) and the SAA5050 MODE 7
  path into one 640x500 framebuffer. (`BbcVideoUlaTests`, `BbcBitmapVideoTests`.)
- **Per-scanline bitmap video (raster splits)** — the bitmap path captures the live Video ULA
  state (control + 16 physical-colour palette + screen-size) per displayed scanline as the CRTC
  walks the field (driven off `MC6845CRTC.OnFrameComplete` + `OnDisplayEnable`), so mid-frame
  palette / mode / screen-size changes (status panels, colour bars, smooth scroll) render on the
  right scanlines. Completed fields are double-buffered into a "ready" set; a cold force-render
  (no ticks) falls back to a full-frame render so the direct-call tests still pass. Folds in the
  hardware text cursor (Video ULA control bits 5-7 + R8 bits 6-7 skew, R10/R11 raster range,
  blink) and R8 bits 0-1 = 3 interlace-sync addressing. The CRTC character clock is now gated on
  the Video ULA clock-rate bit (2 MHz 80-column / 1 MHz 40-column + MODE 7) so 80-column fields
  complete one field per 50 Hz frame. (`BbcBitmapVideoTests.BitmapMode_MidFieldPaletteChange_RendersRasterSplit`.)
- **Machine:** SystemBus via MachineBuilder; SidewaysRomBank (`$8000-$BFFF`, ROMSEL `$FE30`);
  SHEILA dispatcher (`$FE00-$FEFF`); IRQ merger (system VIA + user VIA + ACIA); floppy NMI.
- **Display/audio/input** capability interfaces wired and host-verified.
- **DFS floppy** end-to-end (`*DISC` / `*CAT` reads the Exile catalogue), single + **double-sided**
  (`$FE80` bit-2 side-select → FDC; `BbcDoubleSidedDiscTests`, incl. a `*DRIVE 2` DFS test).
- **Analogue joystick** — `Upd7002Adc` ($FEC0, 4 channels) + 2 fire buttons (system VIA PB4/PB5),
  driven from the `MachineBase` joystick events (`BbcJoystickAdcTests`).
- **Virtual keyboard** — on-screen 10×8 layout with exact key widths, BREAK key (→ reset), and 3
  live LEDs (cassette / caps-lock / shift-lock) pushed from system-VIA latch outputs 6/7 + the
  cassette motor signal. Uses the shared `MatrixKeyboardBase` indicator/decoration framework
  (`BbcVirtualKeyboardTests`).
- **Disk persistence (host)** — mounted discs are remembered per-machine in the layered config and
  re-attached on the next launch (UI.RetroCore `RecordMount` / `RestoreMachineMedia`).
- **Cartridge (sideways ROM)** — `ICartridgeMachine` loads a `.rom` into the highest free sideways
  socket (16 KB direct, 8 KB mirrored), then cold-reboots so the OS ROM scan detects + initialises
  it. No built-ins (DFS/ADFS are `[MachineRom]` slots). Host UI (CartridgeWindow / drop router) is
  generic over the declared `[CartridgeSupport]`. Verified end-to-end: a real OS boot records the
  inserted service ROM's type at `&02A1+slot` (`BbcCartridgeTests`).

## Econet (in progress)

- **Done:** MC6854 ADLC (`Chips.Motorola`, frame-level HLE) at `$FEA0-$FEBF` via SHEILA;
  IRQ into the merger; `Buses.Econet` frame-routed bus (unicast + broadcast + sniffer);
  each machine exposes an `EconetStation` seat. Two emulated BBCs exchange a frame
  end-to-end (`BbcEconetTests`). Plan: `src/docs/architecture/bbcmicro-econet-port-briefing.md`.
- **Done (AUN):** `AunPacket` (Econet-over-UDP codec), `EconetAunGateway` (bridges the bus
  to remote stations via a station↔endpoint map), `UdpAunChannel` (real socket, polled).
- **Done (Econet client — Model B):** the machine-type-correct Econet ROM is **DNFS** (the
  `nfs` slot), matching BeebEm's `Roms.cfg` (Model B = DNFS; Master = ANFS). DNFS loads into
  sideways slot 11, the OS keeps it registered, and it responds to `*HELP` / `*NET`
  (`BbcNfsRomTests`). The NMI wiring is fixed (Econet raises NMI via the INTON/INTOFF mask) and
  the SHEILA `$FE18`/`$FE20` decode is reference-faithful. DNFS's 8271 DFS half is harmless — the
  higher-priority 1770 DFS still wins for `*DISC`/`*CAT`.
- **ANFS is Master-only:** `anfs421.rom` de-registers itself on a Model B (PC `&8A87` clears its
  `&02A1` entry, an "Advanced"/Master path); BeebEm loads ANFS only for the M128. Kept in the
  `anfs` slot, loaded only for the Master 128 (`bbcmaster128`).
- **Next:** an HLE file server (an `EconetDevice` on port `0x99`, reply on the client's port):
  `*I AM` / `*CAT` / `*LOAD` / `*SAVE`. Verify the FS frame layout against `aund` + a real
  capture (BeebEm `Src/Econet.cpp` is the model) — the notes so far are partly derived, do not
  implement blind.

Smaller open items: Tube (`$FEE0`), serial ULA (`$FE10`), user port are stubs (the printer port
works on the Model B, both B+ and the Master, 2026-11-18); DFS `SAVE`
through the OS isn't explicitly tested (raw FDC writes are).

## Regression gates

- Boot: MODE 7 framebuffer at `$7C00-$7FFF` shows `BBC Computer 32K` + `>`.
- Keyboard: typed characters echo (`BbcKeyboardEchoTests`).
- Floppy: `*CAT` lists the Exile catalogue (`StarCat_OnExileDisc...`, skips without a Model B DFS).
- Bitmap: a programmed CRTC + Video ULA + screen RAM renders the expected colour
  (`BbcBitmapVideoTests`); the teletext bit switches back to the MODE 7 path.
- Raster split: a mid-field palette change paints the top scanlines the old colour and the bottom
  scanlines the new colour (`BbcBitmapVideoTests.BitmapMode_MidFieldPaletteChange_RendersRasterSplit`).
- Real-ROM video: a real OS boot into MODE 0 renders a bitmap field (high-freq path + CRTC
  clock-gating) and a mid-field `$FE21` palette swap produces a real raster split
  (`BbcRealRomVideoTests`, auto-skips without ROMs).
- BREAK reset: plain BREAK leaves the BASIC program `OLD`-recoverable; CTRL/SHIFT-BREAK clears it
  (`BbcBreakResetTests`, auto-skips without ROMs).
- Cartridge: a `.rom` inserts into the highest free sideways socket and is detected by the OS
  ROM scan (`&02A1+slot`); insert/eject lifecycle + 8 KB mirror (`BbcCartridgeTests`).
- Double-sided: read/write both sides + `*DRIVE 2` reads side 2 (`BbcDoubleSidedDiscTests`).
- Joystick: ADC channels read the axis value + fire buttons reach PB4/PB5 (`BbcJoystickAdcTests`).
- Virtual keyboard: layout + LED indicator state (`BbcVirtualKeyboardTests`).
