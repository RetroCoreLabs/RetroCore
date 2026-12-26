# Macintosh floppy interface: IWM, SWIM, the Sony drive and the GCR format

Specification notes for the clean-room rewrite of the SWIM1 controller model and the GCR codec in
`RetroCore.Chips.Apple` (2026-10-31). Every fact here comes from an Apple document
or from our own reading of a ROM; nothing comes from another emulator. The rewrite is done from
this note with the old code closed.

## 1. Sources

| Document | What it gives |
|---|---|
| Inside Macintosh volume III, "The Disk Interface" (III-33 to III-36) and the hardware summary (III-43 to III-45) | The IWM soft switches and their offsets, the SEL line, how to read and write the drive's registers, the sense and write register tables and the meaning of each register, the ROM, RAM and VIA constants |
| Guide to the Macintosh Family Hardware, 2nd ed., chapter 9 "Floppy Disk Interfaces" | Which machine has which drives and controller, the drive connector signals, the board wiring of the Plus, SE and II (including the SE's GLU that makes two internal enables from one IWM enable and VIA PA4), the clocks (7.8336 MHz on the Plus, 15.6672 MHz on the SE and II), the PWM speed line for 400 KB drives |
| Apple, "Software Control of the Disk II or IWM Controller", Norman Leung, 1984 | The Q6/Q7 function table, the one-second enable hold after motor off, the data register's MSB-valid rule and its 7 us validity, the 32-cycle byte time, the self-sync byte scheme |
| Neil Parker, "Controlling the 3.5 Drive Hardware on the Apple IIGS", 1994 (from Apple IIGS ROM disassembly and Apple publications) | The mode, status and handshake register bit layouts with bit numbers, the mode-write procedure, the full drive status and control tables including the three the Macintosh ROM uses but Apple never documented ($0B ready, $0C disk switched, control $03 reset disk-switched) |
| Apple, "SWIM Chip User's Reference", revision 1.5, 1988 | The definitive IWM register set as implemented in the SWIM (state table over L7, L6, MotorOn; every bit of mode, status and handshake; the 2^23 +/- 100 FCLK timer; latch mode; the ISM/IWM switch sequence), the complete ISM register set, the GCR nibble rule and the 64 valid values, the GCR track format with sector counts per zone, Apple's checksum algorithm, the MFM format and the CCITT CRC |
| Apple, "SWIM Chip Specification", 1987 | The SWIM as two chips in one package; which pins are shared |
| Our ROM disassembly (Mac Plus V3, Mac SE) | Where the ROM's `.Sony` driver sits, how the ROM drives the chip during start-up |

The downloaded PDFs live outside the repository; the first four are public on the Internet
Archive, bitsavers and applefritter.

## 2. Board wiring

### 2.1 Lines between controller, VIA and drive (Inside Macintosh III-33, Guide ch. 9)

- The controller drives four state-control lines to the drive: CA0, CA1, CA2 and LSTRB (on the IWM they are PHASE0 to PHASE3).
- The VIA drives one more state-control line, SEL, on Port A bit 5 (`vHeadSel`).
- CA2, CA1, CA0 and SEL together address one of sixteen drive registers; LSTRB strobes a write into the addressed register.
- The controller also drives the drive enable (/ENBL) and exchanges RD (read data) and WR (write data); the SENSE input of the chip is tied to RD, so the drive's register value is read as the chip's sense bit.
- The IWM clock is 7.8336 MHz on the 128K, 512K and Plus and 15.6672 MHz on the SE and II; on the faster machines the ROM sets the chip's divide-by-two for 800 KB drives.

### 2.2 Per-machine drive enables (Guide ch. 9, figures 9-5, 9-6, 9-7)

- Mac Plus: /ENBL1 goes to the internal drive, /ENBL2 to the external connector. Drive select is the IWM's own bit (Inside Macintosh: `intDrive` / `extDrive`).
- Mac SE: up to three drives. /ENBL2 from the IWM goes straight to the external connector. /ENBL1 goes to a GLU together with /HI.DRIVE from VIA Port A bit 4: with both asserted the GLU enables the upper internal drive (/ENBL.HI), with /ENBL1 alone the lower (/ENBL.LO). So PA4 only ever chooses between the two internal bays, and never selects the external drive.
- Mac II: /ENBL.1 and /ENBL.2 go to the two internal bays; no external connector.
- Mac IIci (figure 9-13): the SWIM's /ENBL1 goes to the internal drive and /ENBL2 to the external connector; SEL comes from VIA1 PA5; the SWIM's own HDSEL pin is not connected; PCLK is 15.6672 MHz. The IIcx is wired the same.

### 2.3 Soft-switch addresses (Inside Macintosh III-44)

`dBase` is `$DFE1FF` on the compact Macs (the IWM is on the low byte, so odd addresses). Offsets are 512 times the register number: ph0L/ph0H (CA0 off/on) at 0/1, ph1L/ph1H at 2/3, ph2L/ph2H at 4/5, ph3L/ph3H (LSTRB) at 6/7, mtrOff/mtrOn at 8/9, intDrive/extDrive at 10/11, q6L/q6H at 12/13, q7L/q7H at 14/15. Any byte access, read or write, flips the switch. The IIci maps the same sixteen switches with a 512-byte stride at its own base.

## 3. The IWM register model (SWIM User's Reference pp. 10-12, Parker, Leung)

### 3.1 State bits

Eight latches, one per soft-switch pair: PHASE0..PHASE3 (bits 0-3), MotorOn (4), DriveSel (5, 0 = /ENBL1, 1 = /ENBL2), L6 (6), L7 (7). Reset clears all. The phase latches go straight to the pins. L7, L6 and MotorOn choose the register:

| L7 | L6 | MotorOn | Register |
|---|---|---|---|
| 0 | 0 | 0 | Read all ones ($FF) |
| 0 | 0 | 1 | Read data |
| 0 | 1 | x | Read status |
| 1 | 0 | x | Read write-handshake |
| 1 | 1 | 0 | Write mode |
| 1 | 1 | 1 | Write data |

A read must be made from a "0" state (L7 = 0, L6 = 0 or MotorOn = 0), a write from a "1" state. Only one bit can change per access, so software moves through the states in order; the reference's figure shows the cycle Read-All-Ones, Status, Set-Mode on the configuration side and Read-Data, Status, Write-Data, Handshake on the transfer side, with MotorOn switching between the two rows.

### 3.2 Mode register (write only, reset to 0)

| Bit | Meaning |
|---|---|
| 0 | Latch mode. The MSB of read data is latched while the chip is selected and used to decide a valid read. Must be set in asynchronous mode. Parker: 0 = read data stays valid about 7 us, 1 = for the full byte time. |
| 1 | Asynchronous handshake. 0 = each byte must be read or written on the exact byte boundary; 1 = a byte is read when available and written when the buffer is empty. |
| 2 | Timer disabled. 0 = after MotorOn is cleared the selected /ENBLx stays active for 2^23 +/- 100 FCLK periods (about one second); 1 = no delay. Parker: 0 for 5.25 inch drives, 1 for 3.5 inch. |
| 3 | Fast mode: 2 us bit cell instead of 4 us. |
| 4 | 8 MHz: divide FCLK by 8 instead of 7 for the 1 us internal timing. |
| 5 | Test mode: operation unspecified except that status bit 5 reads and the mode register can always be set; the timer counts 100 ms instead of 1 s. |
| 6 | ISM/IWM select. To reach the ISM register set the mode register must be written four times in a row with this bit 1, 0, 1, 1. After that every access goes to the ISM until bit 6 of the ISM mode register is cleared. |
| 7 | Reserved, write 0. |

The mode register cannot be written while the timer is counting down (up to one second after MotorOn was cleared), because the mode state is selected by the internal delayed MotorOn. Software therefore writes the mode and reads the status back until bits 0-4 match (Parker's SELIWM loop). The Macintosh ROM uses mode $17 for 800 KB drives: latch, asynchronous, timer disabled, fast, 7 MHz divide (Plus) with the SE and II ROMs setting the divide for their 16 MHz clock.

### 3.3 Status register (read only)

| Bit | Meaning |
|---|---|
| 0-4 | Echo of mode register bits 0-4 |
| 5 | 1 while either /ENBL1 or /ENBL2 is active (low) |
| 6 | Reserved, reads 0 |
| 7 | Current level of the SENSE input, which is the addressed drive register |

### 3.4 Write-handshake register (read only)

| Bit | Meaning |
|---|---|
| 0-5 | Reserved, read 1 |
| 6 | 1 while writing; reset to 0 on an underrun (no byte loaded before the chip needed one) until the chip is reset or taken out of write mode |
| 7 | Write buffer empty: 1 when the chip can take another byte |

### 3.5 Data register

Reading: the chip groups bits into bytes; a byte is complete when a 1 reaches the MSB, which is why every GCR byte on disk has its MSB set. The read loop is "read, branch if plus" (Leung, Parker, Inside Macintosh). In synchronous mode the byte stays about 7 us (two bit times plus four clocks); in asynchronous latch mode it stays until read, and the register clears about 14 FCLK after a valid read (a read with D7 high). Writing: the processor loads a byte, the chip shifts it out serially; in asynchronous mode the handshake register's bit 7 says when the next byte may be loaded; a byte written while the buffer is full replaces the previous unsent byte; if no byte arrives in time an underrun occurs and nothing further is written. A 4 us bit cell gives a 32 us byte (16 us in fast mode).

### 3.6 Sense and drive registers (Inside Macintosh III-34/35, Parker)

To read a drive register: Q7 off, Q6 on, enable the drive (select it, then MotorOn), LSTRB low, set CA2 CA1 CA0 SEL, read status bit 7. To write: LSTRB off, CA0 and CA1 on, SEL 0, set CA1 CA0 for the register, set CA2 to the value, pulse LSTRB high for at least 1 us and at most 1 ms (at least half a second for EJECT). Never change CA0-CA2 or SEL while LSTRB is high. Most bits read "backwards": 0 means yes.

Read registers (CA2 CA1 CA0 SEL, Inside Macintosh names, Parker's additions marked *):

| Code | Name | Meaning |
|---|---|---|
| 0000 | DIRTN | 0 = steps go inward (to higher tracks), 1 = outward |
| 0001 | CSTIN | 0 only when a disk is in the drive |
| 0010 | STEP | 0 while the head is stepping; the drive sets it back to 1 when the step (about 12 ms) completes |
| 0011 | WRTPRT | 0 when the disk is locked |
| 0100 | MOTORON | 0 when the spindle motor runs |
| 0101 | TKO | 0 only at track 0, valid 12 ms after the step that reaches it |
| 0110 | * DISK SWITCHED | 0 = the user ejected the disk with the button (reset by control $03) |
| 0111 | TACH | 60 pulses per rotation |
| 1000 | RDDATA0 | instantaneous data from the lower head; addressing it selects that head (the drive sees only CA2 CA1 CA0 and SEL, so the head is latched from SEL whenever the lines spell 100x, whether or not the processor samples SENSE) |
| 1001 | RDDATA1 | same for the upper head |
| 1010 | (not in the documents) | measured on the IIci ROM 2026-11-01: 1 makes the ROM treat the drive as a high-density (FDHD) drive and read the disk as MFM through the ISM register set; 0 keeps it on the GCR path through the IWM registers. An 800 KB drive answers 0. |
| 1011 | (not in the documents) | read by the IIci ROM next to 1010; its level changed nothing in the same measurements, so its meaning is not established. An 800 KB drive has no register here and the line reads 1. |
| 1100 | SIDES | 0 single-sided drive, 1 double-sided |
| 1101 | * READY | 0 = ready to read, 1 = not ready; the ROM waits for it to go low before reading an address field |
| 1111 | DRVIN | 0 when a drive is connected, floats to 1 otherwise |

Write registers (CA1 CA0 SEL, value in CA2, strobed by LSTRB):

| Code | Name | Meaning |
|---|---|---|
| 000 | DIRTN | 0 inward, 1 outward |
| 001 | * reset disk-switched (CA2 = 1) | clears the disk-switched flag |
| 010 | STEP | 0 steps one track in the set direction (about 12 ms) |
| 100 | MOTORON | 0 turns the motor on, 1 off; the motor runs only while the drive is enabled and a disk is in place |
| 110 | EJECT | 1 ejects (about half a second); the drive may ignore further commands until done |

The 800 KB drive controls its own speed; the PWM line from the sound buffer only drives the 400 KB single-sided drive.

## 4. The ISM register set (SWIM User's Reference pp. 13-29)

Used by the Mac IIci ROM (the IIci has a SWIM). Address bits A0-A3 pick one of sixteen registers; A3 = 0 writes, A3 = 1 reads. Successive accesses must be at least 4 FCLK apart (8 if the setup register's FCLK/2 bit is set), including the one that switches back to the IWM.

| Address | Write | Read |
|---|---|---|
| 0 | Data (FIFO) | 8: Data (ACTION = 1) or correction bytes (ACTION = 0, two reads) |
| 1 | Mark | 9: Mark (read a mark byte without an error) |
| 2 | CRC (ACTION = 1) or IWM configuration (ACTION = 0) | 10: Error |
| 3 | Parameter RAM | 11: Parameter RAM |
| 4 | Phases | 12: Phases |
| 5 | Setup | 13: Setup |
| 6 | Mode, clear bits | 14: Status (the mode register's value) |
| 7 | Mode, set bits | 15: Handshake |

- Parameter RAM: sixteen bytes of read and write timing (MIN cell time, correction multiplier, the SSL/SSS/SLL/SLS/RPT/CSLS/LSL/LSS/LLL/LLS cell bounds, LATE/NORMAL, TIME0, EARLY/NORMAL, TIME1). An auto-incrementing counter walks them on each access; it is reset to zero by any access to the mode-clear register or by chip reset. The reference gives the formulas; for a Macintosh with 15.6672 MHz and 2/3/4 us cells the worked example lands on MIN 15, MULT 65, SSL/SSS 23, SLL/SLS 15.5, RPT 23.5, CSLS 15.5, LSL/LSS 24, LLL/LLS 16, LATE/NORMAL $97, TIME0 15.5, EARLY/NORMAL $57, TIME1 31.5 (half-clock units for all but MULT and the pre-compensation bytes).
- Phase register (reset $F0): bits 0-3 are the phase line states, bits 4-7 make each line an output (1) or input (0). Levels carry over when switching between IWM and ISM.
- Setup register (reset 0): bit 0 Q3/HDSEL pin as output, 1 3.5SEL pin state (inverted), 2 GCR mode, 3 FCLK divided by 2, 4 error correction machine on, 5 pulses (1) or transitions (0) on RDDATA/WRDATA, 6 bypass the trans-space machine (must be set for GCR), 7 enable the MotorOn timer (about half a second at 16 MHz) after the MotorOn bit is cleared.
- Mode register (reset 0), set through address 7 and cleared through address 6, read back as status at 14: bit 0 clear FIFO (toggle high then low; also resets the CRC generator), 1 enable drive 1, 2 enable drive 2 (both need bit 7), 3 ACTION starts a read or write, 4 write (1) or read (0), 5 HDSEL level, 6 ISM/IWM select (clear to return to the IWM set), 7 MotorOn enables /ENBL1 or /ENBL2. MotorOn must be set before ACTION and cleared only after ACTION is cleared; after switching back to the IWM the first thing is to clear L7.
- Error register (cleared by reading or by reset): 0 underrun, 1 mark byte read from the data register, 2 overrun, 3 correction error, 4 transition too narrow, 5 transition too wide, 6 unresolved transition, 7 reads 0.
- Handshake register: 0 next byte is a mark byte, 1 CRC error, 2 RDDATA level, 3 SENSE level, 4 MotorOn state (bit set or timer running), 5 an error bit is set, 6 two bytes available (read) or two empty (write), 7 at least one byte available or at least one empty.
- IWM configuration (address 2 with ACTION = 0): bit 5 latch asynchronous as synchronous, 6 double the IWM timer, 7 allow killing the IWM timer by clearing MotorOn and toggling drive select. Not in the standard ISM.

## 5. The GCR format (SWIM User's Reference pp. 5-6, Leung pp. 5-6)

- Serial rule: a 1 bit is a pulse, a 0 bit is none; bit cells are 2 us (4 us in slow mode), so pulse spacing is 2, 4 or 6 us for the patterns 11, 101, 1001. More than two zeros in a row is not allowed, and every byte on disk has its MSB set so the chip knows where bytes begin.
- Nibblizing: three data bytes are split into their low six bits and their top two bits; the three two-bit parts are gathered into a fourth six-bit value (byte A's top bits in bits 5-4, B's in 3-2, C's in 1-0). Each six-bit value is written as one of the 64 valid disk bytes. Of the 81 bytes that satisfy the two rules, $D5 and $AA are reserved as mark bytes and these 64 carry data (the User's Reference highlights them): $96 $97 $9A $9B $9D $9E $9F $A6 $A7 $AB $AC $AD $AE $AF $B2 $B3 $B4 $B5 $B6 $B7 $B9 $BA $BB $BC $BD $BE $BF $CB $CD $CE $CF $D3 $D6 $D7 $D9 $DA $DB $DC $DD $DE $DF $E5 $E6 $E7 $E9 $EA $EB $EC $ED $EE $EF $F2 $F3 $F4 $F5 $F6 $F7 $F9 $FA $FB $FC $FD $FE $FF, in ascending order for values 0 to 63. Note that 70 byte values satisfy the two rules once $D5 and $AA are removed; Apple's table leaves out six of them ($95, $A5, $A9, $CA, $D2, $D4), so the table is Apple's choice and cannot be derived from the rules alone.
- Speed zones and sectors per track: tracks 0-15 have 12 sectors, 16-31 have 11, 32-47 have 10, 48-63 have 9, 64-79 have 8. Sectors are spaced evenly round the track when formatted.
- Sector layout: six self-sync bytes, address mark $D5 $AA $96, five address nibbles (track low bits, sector, side and track high bits, format byte, checksum), bit-slip bytes $DE $AA, a gap, six self-sync bytes, data mark $D5 $AA $AD, the sector number nibble, 699 data nibbles for 12 tag bytes and 512 data bytes (174 full groups of three bytes make 696 nibbles, the last two bytes make 3), then the three checksum bytes A, B, C as one more group of four nibbles (the reference counts them as "699 + 3" bytes; on disk that is 703 nibbles), bit-slip bytes $DE $AA. In the address header the side goes into bit 11 and the track into bits 0-10 of a 16-bit word; the format byte is the number of sides. The 68000 example on page 30 shows the track nibble as the low six track bits and the side nibble as the side bit plus the track's upper bits.
- Self-sync byte: eight 1 bits followed by two 0 bits (written as $FF with a 40 us spacing); five such bytes are enough for the reader to find the byte boundary, so six are written before each mark.
- Checksum, writing (Apple's algorithm, page 6): start A = B = C = 0, carry clear. For each group of three bytes: A = A + byteA + carry, byteA ^= C; B = B + byteB + carry, byteB ^= A; C = C + byteC + carry, byteC ^= B; carry = C bit 7, rotate C left one bit (not through the carry). Reading reverses it: carry = C bit 7, rotate C left; byteA ^= C, A += byteA + carry; byteB ^= A, B += byteB + carry; byteC ^= B, C += byteC + carry. The three checksum bytes A, B, C are nibblized like a data group: one nibble with their top bits, then their low six bits each.

## 6. What the rewrite must do, in these terms

1. Model the eight state latches and the L7/L6/MotorOn register select exactly as section 3.1, with "read from a 0 state, write from a 1 state".
2. Model the mode, status and handshake registers bit for bit as sections 3.2 to 3.4, with the one-second (2^23 FCLK) hold of the enable after MotorOn clears unless mode bit 2 is set, and with the mode register not writable while that hold runs.
3. Produce read data as a byte stream with the MSB-valid rule and the latch-mode and asynchronous clearing behaviour of section 3.5, timed in bit cells (4 us, or 2 us in fast mode) from the machine's clock.
4. Present the drive's sense registers per section 3.6 from a drive model that tracks disk-in-place, write protect, track, stepping, motor, track-0, tachometer at 60 pulses per rotation, sides, ready, disk-switched and drive-installed, and accept the write registers through LSTRB with the timing rules there.
5. Route the enables per machine as section 2.2: IWM bit 5 to internal/external everywhere; on the SE, the first enable split by VIA PA4 into the upper and lower internal bays.
6. Implement the ISM register set of section 4 for the IIci: register addressing by A0-A3, the set/clear mode pair, the FIFO with the handshake bits, the error register, the parameter RAM counter, the phase register directions, and the 1-0-1-1 knock from the IWM side.
7. Build GCR tracks from the sector image per section 5: the 64-value table, the nibble packing, the zone sector counts, the sector layout and Apple's checksum, and decode the same way for writes.
8. Keep the public surface the machines use (constructor, the storage callbacks, `SetHeadSelect`, `SetDriveInstalled`, `SetDriveStorageUnit`, `NotifyMediaChanged`, `HasMedia`, `DiskEjected`, `DriveSelectBoard`, `SetBoardDriveSelectLine`, `EnabledDrive`, the IMemoryDevice members) so the Mac Classic and Mac IIci machines and their tests stay as they are; the diagnostic counters may change.

Acceptance: the SWIM1 unit tests, the Mac IIci floppy tests and SCSI boot gate, the Mac Classic floppy and SCSI gates, and the IWM-mode boot diagnostics.

## 7. Status (2026-11-01)

Items 1 to 8 of section 6 are implemented in `Chips.Apple\src\FDD\MacGcrCodec.cs` and `Chips.Apple\src\FDD\SWIM\SWIM1Controller.cs`. Points decided while writing them, for the documents and against the older tests:

- Drive-installed is CA2 CA1 CA0 SEL = 1111 (Inside Macintosh III-35, Parker's $0F). 1110 is not a register of the 800 KB drive; nothing drives SENSE there and it reads 1.
- The mode register is reachable only with MotorOn off (section 3.1), so the ISM knock and every mode write happen with the drive disabled and L6 set, in that order.
- The disk turns only after the MOTORON drive register is written (section 3.6); the enable alone does not start it.
- Not modelled: the IWM's bit sampler (disk bytes arrive whole every 16 us whatever the mode's cell timing), the half-second hold the drive wants on EJECT (the rising edge of LSTRB ejects), MFM and the error correction machine. Each is stated in the class remarks.
- The 400 KB drive's speed (modelled 2026-11-02, `SonyDriveKind.SingleSided400K`): the Guide (chapter 2, "Disk-speed control") and Inside Macintosh III ("The Sound Generator", "The Disk Interface") say the board reads one sound-buffer word per scan line, 370 a frame, and turns the low byte into a pulse train that powers the 400K drive's motor; the 800K drive regulates itself and ignores it. The Macintosh 128K ROM (routine at $1C12) writes a six-bit shift-register code for its speed value S (0 to 399; seed 11, step = shift right with bit0 XOR bit1 fed into bit 5, (399 - S)/10 steps, the remainder dithered over groups of ten words) and calibrates at boot by setting S = 128 and S = 256, measuring the tachometer each time (routine at $1EE6: four measurements of fifteen tach half-periods on VIA timer 2, averaged, 2^26 divided by the count) and dividing by the difference ($1EC0, the Sad Mac 0F0004 when the speed does not follow S). The board side (`MacDiskSpeedControl`) decodes a frame of codes back to the step count; the drive side turns it into a speed and TACH follows. The speed per pulse width is not in the documents: it is ASSUMED linear, anchored so the two probes give 394 and 590 rpm (the slowest and fastest zone speeds; service notes measure 390 to 600 rpm across the disk). The ROM interpolates its zone settings from what it measures, so the boot holds for any linear response.

Measured on the stock Macintosh Plus ROM, 2026-11-01, after the rewrite:

- The ROM's boot-time drive search polls CA2 CA1 CA0 SEL = **1110** (not 1111) and waits for it to read 0. Since a real Plus boots from its floppy, the 800 KB drive answers 0 at 1110 as well; the controller treats 1110 and 1111 alike. Neither Inside Macintosh nor Parker lists 1110.
- The ROM measures the spindle speed with VIA timer 2 (ROM $418A90: T2 loaded with $FFFF, wait for a TACH rising edge, time fifteen more edges, return the elapsed E-clock count; the caller averages four measurements and divides $04000000 by the sum). That only agrees with the drive when the VIA counts at the E clock (783.36 kHz) and the CPU takes its real cycles per instruction. With the Macintosh Classic machine corrected on both points and the 68K built cycle-accurate, the stock ROM boots the System from the floppy to the Finder desktop (gate `RealRom_MacPlus_StockRom_BootsFloppy_ToFinderDesktop`).
- The Macintosh IIci ROM (stock, through the same chip in its IWM register set) boots System 7.0 from the 800 KB floppy to the desktop with the fast 68K core, after three findings on 2026-11-01: (a) it reads drive registers 1010 and 1011 before the first sector and takes the MFM path when 1010 reads 1, so an 800 KB drive must answer 0 there; (b) it never samples SENSE at RDDATA0/RDDATA1 but parks the phase lines at 100 and drives SEL from VIA1 PA5, so the head must be latched from the address lines, not from a sense read; (c) its GCR read loop keeps up with the 16 us byte rate only when the fast core's tick is valued at about 4 clocks (a 68030 near 6 MIPS), not the 68000's 8.
- The same boot works with the fast 68K core once two more host defects were fixed: the device scheduler rounded intervals to whole ticks (a VIA at 783.36 kHz on a 979.2 kHz tick ran 25 percent fast, so the ROM measured 37,325 counts instead of 29,870), and the Macintosh Classic machine valued the fast core's one tick per instruction as one CPU clock instead of an average instruction of 8 clocks. Measured after both fixes: 29,860 to 29,866 counts per measurement, menu bar at 57M instructions, Finder by 200M.
