# Sun-4c hardware spec (SPARCstation 1 family)

What the Sun-4c machine package must do, taken from the original Sun documents. This is the
spec the clean-room rebuild in `Machines.Sun4c` is written against. MAME and TME are read only to
fill gaps the documents leave open, and every such fact is marked **[gap, from source]**; they are
never copied as code (see the package `TODO.md`, "Ground rules").

**Status:** step 1 of the Sun-4c plan, complete. Points still open are marked **open** and are
carried in the package `TODO.md`.

## Sources and how they are cited

| Short name | Document | Notes |
|---|---|---|
| CS pN | 960-1043-03 *SPARCstation 1 S4 Chip Set* (Jan 1990) | N = PDF page. PDF pages 9-30 hold the Programmer's Model, Draft 8, v8.4 (90/02/11) |
| PM pN | Programmer's Model printed page number, inside CS | |
| PM8.3 | *SPARCstation 1 Programmer's Model*, June 1989 | checked against v8.4: every compared fact is the same |
| SBus | 800-5922-10 *SBus Specification B.0* | |
| SE1E | 800-8137-02 *SPARCengine 1E* manual | a different board; used only to fill gaps, never for the address map |
| V8 | *The SPARC Architecture Manual, Version 8*, SPARC International, Inc., revision SAV080SI9308 | kept outside the repository; printed page numbers |

The text layer in the Sun PDFs is bad OCR. Every bit diagram below was checked against the page
image (CS pp 11, 12, 15, 16, 19-22, 24, 27-30).

## 1. Address spaces (ASIs)

| ASI | Use | Source |
|---|---|---|
| 0x0, 0x1 | reserved | CS p10 |
| 0x2 | control ("system") space, see §2 | CS p10 |
| 0x3 | segment map | CS p10 |
| 0x4 | page map | CS p10 |
| 0x5, 0x6, 0x7 | reserved, no function (block copy / region map / flush region on other Sun-4s) | CS p10 note 2 |
| 0x8 / 0x9 / 0xA / 0xB | user instruction / supervisor instruction / user data / supervisor data | CS p10 |
| 0xC / 0xD / 0xE | cache flush by segment / page / context | CS p10, CS p79 |
| 0xF | reserved ("flush user", changed between Sunrise and Sunray) | CS p10 |
| 0x10-0x17, 0x1B, 0x1F | reserved | CS p10 |

- ASIs 8-B are "device space" and go through the MMU; every other ASI is control space (CS p10).
- Control-space accesses need supervisor mode and are not mapped (SE1E).
- **Not in the documents:** what an access to an undefined ASI does.

## 2. Control space (ASI 2, register chosen by A31:28)

| A31:28 | Register | Behaviour | Source |
|---|---|---|---|
| 0x0 | (IDPROM on other Sun-4s) | **times out** — Sun-4c has no ID PROM here | CS p11 |
| 0x1, 0x2 | reserved | | CS p11 |
| 0x3 | context register | see §3 | CS p11, p28 |
| 0x4 | system enable | see below | CS p11 |
| 0x5 | reserved | | CS p11 |
| 0x6 | bus error registers | see below | CS p11-16 |
| 0x7 | diagnostic | writes ignored, **no** timeout ("ignored (with an ACK)") | CS p11, p232 |
| 0x8 | cache tags | 32-bit, A15:4 picks the line | CS p11, p30 |
| 0x9 | cache data | 32-bit, A15:2 | CS p11 |
| 0xA-0xE | reserved (0xE = VME interrupt acknowledge on other Sun-4s) | | CS p11, p80 |
| 0xF | serial port, MMU bypass: byte loads/stores at ASI 2, A = 0xF0000000 | | CS p11, p17 |

### System enable register (byte, ASI 2, 0x40000000) — CS p11, p81-82

| Bit | Name | Meaning |
|---|---|---|
| 7 | ENA_NOTBOOT | 0 = boot state (see §4); 1 = normal MMU |
| 6 | — | reserved |
| 5 | ENA_SDVMA | 1 = all DVMA enabled |
| 4 | ENA_CACHE | 1 = cache fills on; with 0, "all IU reads will miss" |
| 3 | — | reserved |
| 2 | ENA_RESET | a 0→1 change resets the system (SB_RESET_) |
| 1 | — | reserved |
| 0 | ENA_DIAG | always reads 0, writes have no effect |

- "All bits are initialized to zero by a reset." Byte access only; the byte sits on D31:24.

### Bus error registers (ASI 2, 0x6000000x) — CS p12-16

Full words; byte, halfword and word access all allowed; writable for diagnostics.

| Address | Register |
|---|---|
| 0x60000000 | SER — synchronous error |
| 0x60000004 | SEVAR — synchronous error virtual address |
| 0x60000008 | ASER — asynchronous error |
| 0x6000000C | ASEVAR — asynchronous error virtual address |

SER bits: 15 SE_WRITE; 7 SE_INVALID; 6 SE_PROTERR; 5 SE_TIMEOUT; 4 SE_SBERR; 3 SE_MEMERR; 2 always 0;
1 SE_SIZERR; 0 SE_WATCHDOG; every other bit 0. "Reading any portion of the register also clears
that portion." SER records every error, asynchronous ones too.

SEVAR: the VA of the last synchronous error (see conflict B). On a cache fill it may not hold the
exact word address.

ASER bits: 7 ASE_WBACKERR; 5 ASE_TIMEOUT; 4 ASE_DVMAERR; 6 and 3:0 are 0; 31:8 undefined. A read
clears the part read. Latches the first asynchronous error; also latched on a synchronous
SE_MEMERR. Errata: ASER is not always set.

ASEVAR: bits 29:0 a pseudo-VA, bits 31:30 copies of bit 29 (see conflict C). Released when ASEVAR
itself is read, not when ASER is.

**Not in the documents:** reset values of SER and ASER.

## 3. MMU — CS p28-30, p229-236

- VA layout: segment = VA29:18 (12 bits), page = VA17:12 (6 bits), offset = VA11:0.
- "VA31:29 must all be the same … An SE_INVALID error results otherwise." (See conflict F.)
- Each context covers 1 GB in two halves: 0x00000000-0x1FFFFFFF and 0xE0000000-0xFFFFFFFF.
- Segment map: CID2:0 ‖ VA29:18 → 32K entries, 8 bits each, low 7 used (bit 7 = 0), value = PMEG number.
- Page map: PMEG6:0 ‖ VA17:12 → 8K entries = 128 PMEGs × 64 entries.
- No "invalid segment" marker: SunOS points unused segments at the last PMEG, all entries invalid.
- PTE (page map entry):

| Bits | Field |
|---|---|
| 31 | V — valid ("implies read access", CS p230) |
| 30 | W — writable |
| 29 | S — supervisor only |
| 28 | X — do not cache |
| 27:26 | TYP: 0 main memory, 1 I/O (SBus/onboard), 2 and 3 VMEbus (reserved on Sun-4c; time out) |
| 25 | A — accessed |
| 24 | M — modified |
| 23:16 | 0 |
| 15:0 | PPN; PPN ‖ VA11:0 = 28-bit physical address |

- 4 KB pages, 64 pages per segment = 256 KB.
- Segment map write: byte store to ASI 3 with A29:18 ("half and fullword stores will work but are
  not recommended"). Page map write: word store to ASI 4, A29:18 segment, A17:12 page.
- A and M are set by the hardware on main memory reads and writes (CS p233).
- Protection check: user access against S, write against W (CS p234). An LDSTUB/SWAP needs a
  writable page on its read half too (CS pp 229-230).
- Context register (ASI 2, 0x30000000, byte only): bits 3:0 CID, only CID2:0 used on SS1 → 8
  contexts. STBA writes both the MMU copy and the cache copy; LDUBA with A0 = 0 reads the MMU copy,
  A0 = 1 reads the cache copy (CS p28).
- The S4-MMU chip can hold 16 contexts and 256 PMEGs; the SS1 is wired for 8 and 128 (CS p230-231).
- DVMA forces context 0 (CS p230, p25).
- The hardware keeps neither the cache nor the MMU consistent with the other (CS p29).
- **Not in the documents:** MMU RAM contents after reset; context/PMEG counts for IPC, SS1+, SS2,
  IPX, ELC, SLC.

## 4. Boot state and reset

- Power-up is in boot state (ENA_NOTBOOT = 0) (CS p232).
- In boot state supervisor references go to the 128 KB EPROM at type 1, PA 0xF6000000 — but which
  supervisor references is in dispute, see conflict A.
- EPROM address: "PA[16:0] into the EPROM always come from VA[16:0]"; when PA27:24 select the
  EPROM, PA23:12 are ignored. It must be mapped one-to-one on a 128 KB boundary (CS p21). The
  EPROM is wired to the virtual address bus (CS p236).
- After reset the IU fetches from address 0 (PM8.3 PDF p36, p62, L64801 datasheet).
- Reset sources: power-on, watchdog (IU error mode, for example a trap with traps disabled), and
  software (ENA_RESET). SE_WATCHDOG = 1 after a watchdog reset, 0 otherwise (CS p27-28).
- SB_RESET_ lasts at least 512 clocks (S4-Cache).
- The cache does not see DVMA: "Hardware Cache Consistency-- Removed" (S4-Cache 7/18/88, page 31,
  change history of 2/1/88). Software flushes.

## 5. Physical address map

Physical addresses are 28 bits. Type 0 = RAM, type 1 = I/O, types 2/3 time out (CS p17). Type 1
addresses are written below with PA31:28 shown as ones, as the documents do.

| PA (type 1) | Device | Source |
|---|---|---|
| 0xF0000000 | keyboard/mouse SCC: +0 mouse ctl, +2 mouse data, +4 kbd ctl, +6 kbd data | CS p17-18 |
| 0xF1000000 | serial SCC: +0 B ctl, +2 B data, +4 A ctl, +6 A data | CS p17-18 |
| 0xF2000000 | TOD/NVRAM (MK48T12, 2 KB) | CS p19-20 |
| 0xF3000000 | counter/timers | CS p20 |
| 0xF4000000 | memory error (parity) register | CS p20 |
| 0xF5000000 | interrupt register | CS p21 |
| 0xF6000000 | EPROM, 128 KB | CS p21 |
| 0xF7100000 | ECC (HPD only) | CS p21-22 |
| 0xF7200000 | floppy: +0 MSR (read) / DSR (write), +1 FIFO | CS p21-22 |
| 0xF7201000 | audio 79C30A, +0..+7 | CS p21-22 |
| 0xF7300000 | audio DAC (internal PWM) | CS p237-238 |
| 0xF7400003 | auxiliary I/O register | CS p21-22 |
| 0xF8000000 | SBus slot 0 (onboard) | CS p22-23 |
| 0xFA000000 | SBus slot 1 | CS p22-23 |
| 0xFC000000 | SBus slot 2 | CS p22-23 |
| 0xFE000000 | SBus slot 3 (video) | CS p22-23 |

- "Reference to a Type 1 address to which no device responds results in a timeout."
- Slot 0: +0x000000 ID word 0xFE810101; +0x400000 DMA registers; +0x800000 ESP SCSI (registers every
  4 bytes, byte access); +0xC00000 LANCE RDP, +0xC00002 RAP (halfword).
- Slot 3: ID 0xFE010101; +0x400000 video/DAC; +0x800000 frame buffer. Slots 1 and 2 may be DVMA
  masters; slot 3 is slave only.
- Each slot decodes 25 address bits.

### Timeouts — CS p66-68, p78

- A cycle nobody answers times out after 256 clocks.
- IU reads and standard writes report it synchronously (IU_MEXC_ → SER.SE_TIMEOUT, SEVAR).
- Buffered writes (writes to type 0 and type 1) and cache write hits report it asynchronously
  (SB_MERR_ → ASER, level 15).
- On an IU_MEXC_ read the S4-Buffer drives a SPARC NOP onto the data bus.
- At most 64 reruns.
- Errata: DMA timeouts set SER.SE_TIMEOUT wrongly.
- SCC recovery time: a 34-clock hold-off (CS p234).

**The CPU side:** a synchronous timeout raises data_access_exception (tt 0x09) on a data access
and instruction_access_exception (tt 0x01) on a fetch. The Sun documents name only the signal
(IU_MEXC_). The trap type comes from the kernel: NetBSD's sun4c trap table
(`sys/arch/sparc/sparc/locore.s`, `trapbase_sun4c`) sends only 0x01 and 0x09 to `memfault_sun4c`,
which reads the sync error register to tell a timeout from a page fault. data_access_error 0x29 and
instruction_access_error 0x21 are wired on the sun4m only. [gap, from source; the L64801 IU
datasheet was not found, and would still be the better source]

The EPROM's address pins are on the virtual address bus (CS p236), so the byte a mapped EPROM read
returns is chosen by VA[16:0] (VA[17:0] for a 256 KB part), whatever page frame the PTE holds
inside 0xF6xxxxxx (CS p21).

## 6. Interrupts

Interrupt register, byte at 0xF5000000 (CS p21):

| Bit | Meaning |
|---|---|
| 7 | enable level 14 (counter 1) |
| 6 | 0 |
| 5 | enable level 10 (counter 0) |
| 4 | enable level 8 |
| 3 | software interrupt level 6 |
| 2 | software interrupt level 4 |
| 1 | software interrupt level 1 |
| 0 | enable all; writing 0 also clears a held level 15 |

- Writing 0 to an enable bit only masks. Reset clears every bit.
- Interrupts are level sensitive and asynchronous. Level 15 is caught on a clock edge and held
  until bit 0 is cleared. Levels 10 and 14 are cleared by reading the limit registers (CS p235).

Levels (CS p27 — this table, not the S4-MMU "assumed configuration" one, is the SS1's; conflict J):

| Level | Source |
|---|---|
| 15 | asynchronous memory error |
| 14 | counter 1 |
| 13 | audio |
| 12 | keyboard, mouse and serial SCCs |
| 11 | floppy |
| 10 | counter 0 |
| 9 | SBus IRQ7 |
| 8 | SBus IRQ6 |
| 7 | video, SBus IRQ5 |
| 6 | software 6 |
| 5 | Ethernet, SBus IRQ4 |
| 4 | software 4 |
| 3 | SCSI, DMA, SBus IRQ3 |
| 2 | SBus IRQ2 |
| 1 | software 1, SBus IRQ1 |

SBus IRQ lines are open drain (SBus p29), so several sources can share one level.

## 7. Counter/timers — CS p20, p236-237

| Address | Register |
|---|---|
| 0xF3000000 | counter 0 |
| 0xF3000004 | limit 0 |
| 0xF3000008 | counter 1 |
| 0xF300000C | limit 1 |

- Full words. Bit 31 = L (limit reached), bits 30:10 = 21-bit count, bits 9:0 = 0. The count goes up
  by one at bit 10 every microsecond (a 100 ns clock divided by 10).
- On reaching the limit: the counter goes back to "one microsecond", L is set in both counter and
  limit, and level 10 (timer 0) or 14 (timer 1) is raised.
- Reading the limit clears the interrupt and both L bits; reading the counter does not.
- Writing the limit sets the counter back to 1 µs. Limit 0 = free run, wrapping after about 2 s.
  Reset sets the limits to 0.
- Counting is held off while a read is in progress (S4-MMU).
- SE1E adds: writing 0 to the L bit of a limit register also resets both registers.

## 8. NVRAM / TOD / IDPROM — CS p19-20

- 0xF2000000-0xF20007D7: NVRAM.
- 0xF20007D8-0xF20007F7: IDPROM, 32 bytes. id_machine byte = 0x51 (0x50 = sun4c architecture).
- 0xF20007F8 control (byte stores only), 0x7F9 seconds, 0x7FA minutes, 0x7FB hours, 0x7FC day (1-7),
  0x7FD date, 0x7FE month, 0x7FF year. BCD, 24-hour.
- **Not in the documents:** the IDPROM field layout beyond id_machine.

The IDPROM lives at NVRAM offset 0x7D8, not at offset 0. (The current package seeds it at 0.)

## 9. Main memory — CS p17-18

- Two RAM controllers, a 32 MB bank on each; each bank two 16 MB sets of 4 SIMMs. 1 Mbit chips give
  4 MB per set, 4 Mbit chips 16 MB. Minimum 4 MB, maximum 64 MB.
- PA27 = 1 times out. PA26:25 = 0/1 selects a controller, 2/3 time out. PA24 selects the set.
- A missing set is a hole: writes are lost, reads return close to all ones. A set of 1 Mbit chips
  repeats every 4 MB (decoded on PA23:22). This is how the PROM sizes memory — there is no other
  way described.
- Parity register 0xF4000000 (CS p20): 7 E, 6 M, 5 T (test), 4 N (check enable), 3:0 A-D (byte
  lanes 31:24 … 7:0). E, M, A-D clear on read; reset clears all. Even parity.

## 10. DVMA — CS p24-25, p230; SBus p40, p58, p63

- ENA_SDVMA (system enable bit 5) turns DVMA on.
- DVMA uses the CPU's MMU, always in context 0. The DMA address register latches its high byte;
  the low 24 bits roll over.
- DMA masters can reach only type 0.
- LANCE drives the top 8 VA bits as 0xFF.
- DMA CSR: 31:28 DEV_ID (0b1000; DMA+ 0b1001); 15 ILACC; 14 TC; 13 EN_CNT; 12:11 BYTE_ADDR;
  10 REQ_PEND; 9 EN_DMA; 8 WRITE (1 = device to memory); 7 RESET; 6 DRAIN; 5 FLUSH; 4 INT_EN;
  3:2 PACK_CNT; 1 ERR_PEND; 0 INT_PEND.
- The SBus controller times out after 256 clocks; the SS1 drives PA27:25 to an unspecified value.
- **Not in the documents:** whether DVMA is protection checked.

## 11. Cache — CS p29-30, p79

- 64 KB, 4096 lines of 16 bytes, direct mapped, virtually indexed and tagged, write-through. Index = VA15:4.
- Tag word: 24:22 CID; 21 W; 20 S; 19 V; 15:2 = VA29:16; everything else 0. Supervisor lines
  ignore the context.
- Tags are **not** cleared at reset. Software clears them with word stores of 0 to ASI 2,
  A31:28 = 0x8. Non-word tag writes give SE_SIZERR.
- Fill on a device-space read with X = 0, ENA_CACHE = 1 and no protection error: four word reads,
  wanted word first. A write miss invalidates the line.
- Flushes: context (ASI 0xE, A15:4; hits lines whose CID matches and S = 0); segment (ASI 0xC,
  A29:18 + A15:4); page (ASI 0xD, A29:12 + A11:4).
- Aliases must agree modulo 64 KB or be mapped with X set.

The cache is invisible to correct software apart from these control-space reads and writes and
flush timing. Whether the package models its contents is a separate step-4 decision; the tag and
data control-space registers must answer either way, because the PROM clears the tags.

## 12. CPU requirements (SPARC V8)

- All traps are precise by default: a trapping instruction changes no program-visible state and
  the instructions after it do not run (V8 §7.1-7.2, pp. 69-71).
- Trap types used here: instruction_access_exception 0x01, data_access_exception 0x09,
  data_access_error 0x29 (V8 Table 7-1, §7.5 p. 77).
- A trap while ET = 0 puts the IU in error mode, which on Sun-4c is a watchdog reset (§4).

## Conflicts between the documents

| | Topic | What each says | What the package does |
|---|---|---|---|
| A | Boot state | Programmer's Model (CS p11, p21): **all** supervisor references go to the EPROM. S4-Cache (CS p81), S4-MMU (CS p232) and SE1E: **only supervisor instruction fetches** | Follow the chip specs (instruction fetches only): they describe the logic that does it, and the PROM's own data accesses to the MMU and control space in boot state only work that way. [gap, from source] MAME does the same. |
| B | SEVAR latching | PM: "not latched" (CS p15). S4-Cache: latches the first error, cleared on read (CS p82) | Open — decide when the error registers are written; note in the test. |
| C | ASEVAR on DVMA errors | PM errata: bits 31:30 read 0. S4-Cache: copies of bit 29 | Open, low impact. |
| D | Contexts / PMEGs | S4-MMU can do 16 / 256; SS1 uses 8 / 128 | Per model; counts for later models from source [gap]. |
| E | SE1E address map | Different board: keyboard at 0xE0000000, slot 0 at 0xF0000000, 8 KB pages | Never used for the map. |
| F | Invalid VA range | PM: VA31:29 all equal, else SE_INVALID. S4-MMU: cycle cancelled when VA31:28 are not all 0 or all 1 | Open — the two differ for VA31:28 = 0b0001 / 0b1110. Use PM (bits 31:29) until a test on the PROM shows otherwise. |
| G | TOD chip | PM: MK48T12-15. SE1E: MK48T02-15 | Same register layout at 0x7F8; no impact. |
| H | ASER bit 7 text | Copied text ("Valid bit was zero…") | Editing mistake in the doc; bit is write-back error. |
| J | Interrupt table | S4-MMU "assumed configuration" differs | Use the PM table (CS p27). |

## Facts from emulator source (gaps only)

Read from NetBSD (`src/sys/`), MAME (`src/`) and TME 0.8 as spec, never as code. Each fact is
used only where the Sun documents above say nothing; where a source disagrees with the documents,
the documents win and the difference is listed. TME models only the SPARCstation 2; NetBSD reads
most sizes from the PROM at run time; MAME leaves cache flushes, the SDVMA gate and the VA hole
unmodelled.

### Per-model numbers

| Model | CPU | Clock | Contexts | PMEGs | Cache line | PROM | Max RAM |
|---|---|---|---|---|---|---|---|
| SS1 4/60 | MB86901A or L64801 | 20 MHz | 8 | 128 | 16 | 128 KB | 64 MB |
| SS1+ 4/65 | L64801 | 25 MHz | 8 | 128 | 16 | 128 KB | 64 MB |
| SLC 4/20 | MB86901A or L64801 | 20 MHz | 8 | 128 | 16 | 128 KB | 16 MB |
| IPC 4/40 | MB86901A or L64801 | 25 MHz | 8 | 128 | 16 | 256 KB | 48 MB |
| ELC 4/25 | MB86903 or W8701 | 33 MHz | 8 | 256 | 32 | 256 KB | 64 MB |
| IPX 4/50 | MB86903 or W8701 | 40 MHz | 8 | 256 | 32 | 256 KB | 64 MB |
| SS2 4/75 | CY7C601 | 40 MHz | 16 | 256 | 32 | 256 KB | 64 MB on board, 128 MB total |

Sources: MAME `mame/sun/sun4.cpp` (machine configs 1469-1616, ROM sizes 1742-1797, header
57-243); NetBSD `arch/sparc/sparc/pmap.c:365-366` ("eight (SS1,IPC) or sixteen (SS2,IPX)");
TME `machine/sun4/sun44c-mmu.c:1182-1188`, `sun44c-cache.c:931-933`. SS1 rows agree with the Sun
documents (8 / 128 / 16-byte lines). The IPX has 8 contexts: `ipx-29.rom`
declares mmu-nctx 8 and each of its context loops ends at 8, where the same loops of `ss2-29.rom`
end at 16. Weak rows: ELC (MAME only, with the 16-context line commented out); SLC/IPC/SS1+
PMEG counts are defaults in every source, not stated.

On the 32-byte-line models the cache tag's context field is one bit wider (NetBSD
`arch/sparc/sparc/cache.h:58-80`), on the IPX too although it has 8 contexts: both
PROMs test the tag with 0x03F8FFFC.

### IDPROM layout (32 bytes)

NetBSD `dev/sun/idprom.h:39-60`: format (= 1), machine type (high nibble 0x5 = sun4c; 0x51 SS1,
0x55 SS2), Ethernet address (6), date (4), serial number (3), checksum (1, the header calls it
"XOR over the first 16 bytes"), 16 reserved bytes not checked. Settled by the SS1+ PROM's own
IDPROM check (ROM Rev. 1.3, decoded 2026-10-29): `0 idprom@ 1 = 1 idprom@ 53 = and`, then the XOR
of bytes 0..14 compared with byte 15. So the serial is bytes 12..14 and the checksum byte 15, and
the XOR of all 16 bytes is 0. The SS1+ machine type is 0x53; the IPC PROM's check wants 0x52. The offset 0x7D8 inside the NVRAM comes from the Sun Programmer's Model (§8); no
source states it for sun4c (NetBSD reads the IDPROM through a PROM property).

### MMU RAM after reset

Not settled. MAME clears every segment map entry to PMEG 0 and every PTE to 0; TME fills the
segment map with the last PMEG. The PROM must initialise the MMU itself either way (NetBSD
`pmap.c:117-119`: the last PMEG holds the invalid PTEs "since the ROM does as well"). Real MMU
RAM is not cleared by reset in any document, so its power-up contents are unknown. **Open: what the
PROM reads before it writes the maps decides whether this matters — find out from a boot trace and
record it as a test.**

### Hardware flush ASIs 0x5 / 0x6 / 0x7 / 0xF

The SS1 documents list 0x5-0x7 as "no function" (CS p10). NetBSD (`arch/sparc/include/ctlreg.h:73-76`,
`sparc/cache.c:393-501`), TME and MAME all define them as hardware-assisted flush by segment / page /
context (and 0xF flush all, TME + MAME), present only on models with the `vac_hwflush` PROM property
(NetBSD `cpu.c:1320-1322`). So: SS1/SS1+ follow the documents; the later models get the hardware
flush ASIs.

### Undefined ASI and undefined control register

TME stops the emulator on both (`sun44c-mmu.c:636-639`, `sun44c-control.c:117-118`); MAME maps
nothing. No source shows real hardware behaviour. The package fails loudly (a logged defect plus a
data_access_exception) rather than returning a made-up value — **open.**

### Bus timeout as a trap

- TME: unused type-1 address → synchronous timeout fault; missing RAM inside the 64 MB → no fault,
  reads all ones, writes lost (`sun44c-mmu.c:380-414`), matching the documents' "hole" rule (§9).
- MAME: unused type-1 address → only the asynchronous registers, no trap. This contradicts the
  documents (an IU read reports synchronously, §5) and is not followed.
- The SPARC trap type: 0x09 for data, 0x01 for a fetch, from NetBSD `locore.s` `trapbase_sun4c`
  (see §5). TME and MAME raise their generic "memory access exception"; the trap number they map it
  to was not checked.

### Asynchronous error extras

TME has data-low/high registers at 0x60000010/14 and extra ASER bits (0x40, 0x08, 0x02, 0x01, a size
field 0x0300). The SS1 documents do not have them; they are SS2-era. Not modelled for SS1/SS1+.

### Other details used

- Serial bypass (ASI 2, 0xF0000000) reaches the **serial** SCC at 0xF1000000, byte offsets
  B ctl +0, B data +2, A ctl +4, A data +6 (TME `sun44c-mmu.c:644-669`; MAME `sun4.cpp:1498`).
  The documents only say "serial port"; NetBSD says it is "for the PROM".
- System enable software reset (bit 2): TME resets enable, interrupt register and level 15, then
  the CPU (`sun44c-control.c:292-331`); MAME pulses CPU reset. Agrees with the documents (§4).
- SCC clock 4.9152 MHz (TME `tme/machine/sun.h:62`, MAME `sun4.cpp:1402`).
- Timer: the limit must be N+1 because the counter wraps to 1 (NetBSD `timerreg.h:56-64,121`).
  After a limit read, TME zeroes the counter and MAME keeps it; the documents say only that the
  L bits and the interrupt clear — the counter keeps counting (§7).
- 48T02 control bits WRITE 0x80, READ 0x40; seconds bit 7 stops the oscillator; year 0 = 1968
  (NetBSD `dev/ic/mk48txxreg.h:89-100`, `arch/sparc/sparc/mkclock.c:239`).
- Interrupt levels LANCE 5, ESP/DMA 3, floppy 11, audio 13, SCCs 12 agree with the documents (§6).

### Where the sources disagree with the Sun documents

| Topic | Documents | Source | Followed |
|---|---|---|---|
| VA hole | SE_INVALID fault | MAME aliases it; NetBSD and TME fault | documents |
| Boot-state PROM wrap | 128 KB, VA[16:0] | TME masks 256 KB, MAME 512 KB | documents, per-model PROM size |
| Parity register byte bits | bit 3 = A (D31:24) | NetBSD same; TME 0x01 = D31:24 | documents |
| Parity clear on read | E, M, A-D clear; T, N stay | NetBSD + MAME same; TME clears all | documents |
| User read of a supervisor page | refused (CS p234) | MAME allows it | documents |
| Unused type-1 read | synchronous timeout | MAME: async only | documents |
| DVMA context | forced to context 0 (CS p25, p230) | TME and MAME use the current context | documents (NetBSD maps the kernel into all contexts, so both work for SunOS) |
| Cache tags in control space | one per line | MAME one per word | documents |
