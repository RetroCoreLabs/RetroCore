# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/).

## [0.1.0] - Unreleased

### Added - the keys of the tape recorder (2027-01-02)

- The tape recorder has the cassette row of the storage window and the `tape.*` commands: play, stop, record on an empty
  tape, rewind, wind to the end, and the place and the length in time.

### Fixed - Mockingboard pitch

- The Mockingboard played one octave too low. Its two sound chips now get the clock of the processor, as on the card.

### Added - registers by name (2026-12-31)

- The soft switches, the keyboard and the cards in the slots (Disk II, Super Serial, Videoterm, SCSI) are shown by the Chip
  Inspector and the chip commands, with the chips on the cards. A look works no switch.

### Added

- Break points through one debugger connection on the 6502 and on the Z80 of the SoftCard: `z80/0x0100`, or
  `z80/phys:0x1100` for the address on the bus of the Apple.
- Programs can write on a floppy. The card's own sequencer makes the bits, and each time a program is done writing the track goes
  into the file: the sectors of a `.dsk`, `.do` or `.po` file, the bits and the checksum of a `.woz` file. A floppy put in
  read-only is write protected (`AppleIIDiskWriteTests`).
- Cards for the slots, chosen with the options `slot1` to `slot5` and `slot7`. The first one is the Mockingboard A: two sound
  chips, left and right (`MockingboardTests`). A card can answer on its page `$Cn00` and at `$C800`, has a clock and the
  interrupt line.
- The SoftCard: a Z80 that takes the bus from the 6502 and runs CP/M (`SoftCardTests`). The debugger sees both processors.
- The TimeMaster II H.O. clock card: ProDOS writes date and time to the files it saves (`TimeMasterCardTests`).
- The AppleMouse II card: the mouse of the computer moves the one of the Apple II (`MouseCardTests`).
- The Apple II SCSI Card for slot 7: hard disk files that ProDOS starts from and writes to (`AppleIIScsiCardTests`).
- The Videoterm of Videx, 80 columns for slot 3 of the ][, ][+ and J-Plus (`VideotermCardTests`).
- The Super Serial Card for slot 1 and slot 2, with a printer, a terminal or a modem on it (`SuperSerialCardTests`).
- The second Disk II drive. Only the selected drive turns, moves its head, reads and writes.
- `SAVE` records on tape: a new or empty `.wav` file is a blank one.

### Removed

- The machine `appleii`: it was an Apple ][+ under another name. Use `appleiiplus`; the first model is `appleii-original`.

### Changed

- Sector images (`.dsk`, `.do`, `.po`) are now read through the real P6 sequencer too: on mount
  `WozImage.FromSectorImage` turns the sectors into the bits a drive leaves on the disk (sync bytes
  10 bit cells, gaps sized so a track is 49,984 cells, inside one 200 ms turn), and the card reads
  them like a `.woz` disk. The byte shortcut that handed the boot code ready-made bytes is gone
  (`ReadNibble` deleted), and the sequencer now also runs with the drive empty. So every disk
  needs the P6 dump in the ROMs folder; without it a mount is refused with a plain message, and a
  card built without it holds no disk. `DiskIICard.MountDisk` lost its unused read-only parameter, and `CanReadWoz` is now
  `HasSequencerRom`. Tests: `DiskIICardTests` reads through the real sequencer (the motor-off
  test now checks that no bytes come off a still disk); new
  `SectorImageTrack_HeadDownMidByte_FallsIntoStepWithinOneTurn`,
  `SectorImage_EveryTrackFitsOneTurnOfTheDisk`, `SectorImage_OfTheWrongSize_IsRefused`,
  `MountDisk_WithoutTheSequencerPROM_IsRefused`.

### Fixed

- A card with nothing at `$C800`, or an empty slot, no longer takes that space away from the card that has it.
- `appleii-original` can be the first board, revision 0 (option `board`): four colours in high resolution and coloured edges on text.
- A write to an odd address of the language card (`$C081`, `$C083`) leaves its RAM open for writing, and the card of a ][+ starts open
  for writing, as a //e does.
- A read that nothing answers gives the byte the display has just read, not 0, so programs that find the beam that way work. The
  same for the bits a button, a paddle or the tape input does not drive. On a //e the low bits of `$C010-$C01F` are the character
  of the keyboard.
- The picture is made as the beam goes over the screen, not all at once at the end: a switch or a byte changed in the middle of a
  picture changes the rest of it only (`AppleIIBeamTests`).
- The four lines of text under graphics have purple and green edges on a colour monitor.
- The disk controller, the paddles, the tape input and the soft switches are read and written in the right cycle of an
  instruction. They were reached at its start, up to three cycles early for LDA and STA and more for INC. The CPU now
  tells the scheduler its clocks before each access (`CpuMOS6502.AttachAccessClock`).
- The disk head stops on quarter tracks: two neighbouring magnets hold it half way between them. Disks that keep data
  there can now be read. Test: `TwoMagnetsTogether_HoldTheHeadOnAQuarterTrack`.

- The speaker sounds right for pulses shorter than a sound sample: a sample is the mean position of the cone, not its last one.
  Two clicks in one sample cancelled each other, so played-back speech and music came out as noise. Test:
  `TwoClicksInOneSample_MakeAPulseOfTheirLength`.

- The IIe models and the clone have the switch IOUDIS (`$C07E`, `$C07F`), and a program can read it and DHIRES there. Double high
  resolution is off after a reset. New `AppleIISoftSwitches.DoubleHighRes`. Test:
  `IIe_DoubleHighResSwitches_AreReadAtC07EAndC07F`.

- Control works with every key it works with on the real keyboards: `@ [ ] \ ^ _` give their control codes on the IIe models and
  the clone, Shift with N, M and P does on the ][. It worked with the letters only. When the keys are taken as keys and not as
  text, the symbol keys now work too. Tests: `IIe_Control_GivesTheControlCodes`, `II_ShiftAndControl_FollowItsTable`.

- Bit 7 of `$C010` ("any key down") goes back to 0. It stayed on after typed and pasted text, went off when one of two keys was
  let go, and came on for keys the Apple does not have. It is there on the IIe models and the clone only. Tests:
  `AnyKeyDown_IsSetWhileAKeyIsDown`, `AnyKeyDown_EndsAfterATypedCharacter`.

- On the ][, ][+ and J-Plus the keyboard answers at `$C000-$C00F`, its strobe at `$C010-$C01F` and the speaker at
  `$C030-$C03F`, as the board selects them; only the first address of each worked. The game inputs are at `$C068-$C06F` a second
  time on every model. Tests: `II_EveryAddressOfAGroup_DoesTheSame`, `GameInputs_AreThereTwice`.

- The //e that is not enhanced takes its own ROM, `apple2eu.rom`. No name of it was in the list, so it ran with the ROM of the
  enhanced one, which stays the second choice. Test: `IIe_StartsWithItsOwnRom`.

- The character ROM of the ][ and ][+ (341-0036) is read the right way round. Every file was taken for a ROM of the //e, so the
  letters came out mirrored and black on white. `LoadCharacterRom` now knows both kinds. Test:
  `CharacterRom_OfEitherKind_IsReadTheRightWayRound`.

- A reset of the IIe models and the clone leaves the memory at `$D000-$FFFF` ready to be written to, bank 2, with the ROM read.
  On the others it does not touch the switches of the language card, so a program there gets control back. Tests:
  `LanguageCard_Reset_SetsTheSwitchesOnTheIIeOnly`, `ResetVector_ComesFromTheLanguageCardOnTheIIPlus`.

- A floppy can be changed while the program runs. Every mount reset the machine and emptied its memory. Now only the first one
  switches the machine off and on, which puts the Disk II card in slot 6 and starts from the floppy. A reset also leaves the
  head of the drive where it is. Tests: `ChangingTheFloppy_LeavesTheProgramAlone`, `Reset_LeavesTheDriveHeadWhereItIs`.

- The RESET key works, and a reset keeps what is in memory. `Reset()` cleared all RAM, so a BASIC program was lost, and the key
  was not there. It is Pause/Break on the PC and RESET on the on-screen keyboard; the IIe models and the clone take it with
  Control held, as their hardware does. `ColdReset()` is the power switch and empties the memory. New
  `AppleIIMemoryMap.PowerOff`. Tests: `AppleIIResetTests`.

- The display shows graphics. Until now it drew the text page in every mode, so a program that used GR, HGR or HGR2 ran with
  text on the screen. Low resolution, high resolution, mixed mode and page 2 are drawn on every model; 80-column text and
  double high resolution on the IIe models and the clone. The picture is now 560 x 192 dots, each drawn twice as high as wide
  (it was 280 x 192, drawn at the same size). Page 1 stays on the screen while 80STORE is on, and the display reads its pages
  from RAM itself, so RAMRD does not change the picture. `AppleIIDisplay` takes the `AppleIIMemoryMap` and the soft switches;
  its `Page2` can no longer be set. `ReadScreenText` returns the text that is on the screen: 80 columns when they are shown,
  nothing when only graphics are. Tests: `AppleIIGraphicsTests`, `AppleIIBasicGraphicsTests`.

- On the IIe models and the clone a write to `$C000` turns 80STORE off. The keyboard kept the write to itself, so 80STORE stayed
  on after the first time the ROM scrolled the screen, and PAGE2 then never showed page 2. Test:
  `IIe_WriteToTheKeyboardAddress_Turns80StoreOff`.

- `PR#3` switches to 80 columns on the IIe models and the clone. The 80-column firmware at `$C300` goes on in the ROM at
  `$C800`, and that space showed the cards only, so BASIC ended in the Monitor. A reference to `$C3xx` now brings the machine's
  own ROM in at `$C800-$CFFF` and one to `$CFFF`, a write too, takes it out again. The clone takes `APPLE2E.ROM` also where
  file names are case-sensitive; before it started there with the II+ ROM. Tests: `AppleIIText80Tests`,
  `ExpansionRom_IsTheMachinesOwn_AfterTheC3Page_UntilCFFF`.
- A card in slot 3 of an Apple II, II+ or J-Plus shows its ROM at `$C300`. Test: `SlotThree_OnAPlus_IsTheCards`.

- `machine.screen.text` reads the J-Plus: its Monitor turns annunciator 2 on at a reset, which means Latin letters, and that
  was taken for katakana, so every character came out as '?'. With annunciator 2 off (`$C05C`) the katakana are given as such.
  Tests: `JPlus_ReadsLatinAfterC05D_AndKatakanaAfterC05C`, `JPlus_ItsScreenReadsAsTextAfterAStart`.

### Added

- Machine option `monitor`: `color` (the default), `white`, `green` or `amber`, also while the machine runs. A monochrome
  monitor shows the dots of the signal without colour. Tests: `AppleIIMonitorTests`.

- The Disk II reads `.woz` bit-stream disks (WOZ 1 and WOZ 2, 5.25", not flux tracks) the way the
  card does: `WozImage` reads the file (CRC checked), `DiskIIWozDrive` turns the disk under the
  head one bit cell at a time with the MC3470 read window of the WOZ reference, and
  `DiskIISequencer` runs the real 341-0028 P6 PROM, clocked twice per CPU cycle and caught up on
  every card access; every even card address returns its data register. The P6 dump is read from
  the machine's ROMs folder (`3410028A.bin`, `341-0028A.bin`, `341-0028.bin`, `3410028.bin`) and
  never made up; without it a `.woz` is refused with a plain message. `LoadWoz`, the `disk`
  storage slot, `--disk=` and a dropped file all take a `.woz` (found by its header). A WOZ disk
  is mounted write protected. Tests: `DiskIIWozTests`, among them the real DOS 3.3 System Master
  written as a WOZ bit stream booting through the real P5 and P6 chips. 

- The cassette port is a `tape` storage slot (`.wav`, `.cas`), so the Storage window can insert and
  eject a tape. `AppleCassette.Eject` takes the tape out and keeps what the guest recorded.
- Every Apple II catalogue entry (`appleii` and the six model variants) declares
  `[OnlineMediaSource("internetarchive", "collection:softwarelibrary_apple")]`, so
  the Online tab of the media picker and `media.*` search the Internet Archive Apple II library.
  A test fails when a new variant is added without it.
- Package scaffolded from `src\eng\_template` as the Apple II complete-stack validator for the `CPU.MOS6502` port.
- `AppleIIMachine : MachineBase` — minimal composition: `FlatAppleIIBus` (48 KB RAM + 4 KB IO scratch + 12 KB ROM) and `CpuMOS6502`, with ROM loading helpers for the Monitor ROM (`$F800..$FFFF`) and System ROM (`$D000..$F7FF`).
- `FlatAppleIIBus : ISystemBus` — 64 KB flat memory with ROM range gating (`IsROM($Dxxx..$Fxxx)` returns true; writes are silently ignored in those regions like real ROM).
- `Reset()` — clears RAM / zeroes the CPU and reads PC from the Monitor reset vector at `$FFFC/$FFFD`.
- `Run(maxInstructions)` — batched 1024-instruction loop calling `CpuMOS6502.ExecuteOne` non-virtually (matches PACKAGE-STANDARD §6.9).
- `LoadMonitorRom(byte[])` / `LoadSystemRom(byte[])` — bulk-copy helpers used by tests and the host runner.
- NUnit test fixture covering: machine construction, Reset reads the Monitor vector, ROM writes are ignored, RAM writes persist, full Run loop retires the expected number of instructions.

### Not yet in this release

- Peripheral chip ports — `AppleIIKeyboard` (`$C000`), `AppleIISoftSwitches` (`$C050..$C07F`), `AppleIIVideo` (text / lo-res / hi-res), `AppleIISpeaker` (`$C030`).
- Disk II floppy controller, cassette tape, joystick.
- Integer BASIC / Applesoft embedded ROM fallback (host wires real ROM files for now).
- `[Machine]` + `[MediaDirectory]` metadata declarations for host integration.
