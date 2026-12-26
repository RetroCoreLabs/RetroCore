# IBM System/360 and System/370 manuals for the S370 CPU

This file lists the IBM manuals collected for the RetroCore.CPU.S370 package: what each one
covers, where it came from, and which pages matter. Every PDF named here is kept in the S370
media folder (Machines\S370\Downloads under the RetroCore documents folder), in a subfolder
`<site>\<document number>\`, with a `SOURCE.txt` that holds the full URL, the date it was
fetched, the size in bytes and the MD5.

Page numbers: "p. 122" is the number printed on the page. "PDF page 146" is the page count
inside the PDF file. Both are given where they differ.

The quotes below were read from the PDF text and, for the tables, from a picture of the page.
Anything marked **(my reading)** is a value worked out from the manual, not printed in it.

The model functional-characteristics manuals (360/30, 360/40, 360/50, 370/145, 155, 158, 165,
168) were put in the media folder by a different session and are indexed for timing in
`timing-manuals.md` in this folder. They are only listed in the table at the end here.

---

## 1. RESET VALUES - what the manuals say (needed first)

### 1.1 System/360 (GA22-6821-8, ninth edition, November 1970)

Section "System Reset", chapter "System Control Panel", p. 122 (PDF page 146):

> "The system-reset function resets the CPU, the channels, and on-line, nonshared control
> units and I/O devices."
>
> "The CPU is placed in the stopped state and all pending interruptions are eliminated. The
> parity of general and floating-point registers, as well as the parity of the PSW, may be
> corrected. All error-status indicators are reset to zero."
>
> "The system-reset function is performed when the system-reset key is pressed, when initial
> program loading is initiated, or when a power-on sequence is performed."

Programming note on the same page:

> "Because the system reset may occur in the middle of an operation, the contents of the PSW
> and of result registers or storage locations are unpredictable. If the CPU is in the wait
> state when the system reset is performed, and I/O is not operating, this uncertainty is
> eliminated."
>
> "Following a system reset, incorrect parity may exist in storage in all models and in the
> registers in some models."

Section "Initial Program Loading", p. 123 (PDF page 147):

> "Pressing the load key causes a system reset, turns on the load light, turns off the manual
> light, sets the prefix trigger (if present), and subsequently initiates a read operation from
> the selected input device. When reading is completed satisfactorily, a new PSW is obtained,
> the CPU starts operating, and the load light is turned off."
>
> "System reset suspends all instruction processing, interruptions, and timer updating and
> also resets all channels, on-line nonshared control units, and I/O devices. The contents of
> general and floating-point registers remain unchanged, except that the reset procedure may
> introduce incorrect parity."
>
> "The first 24 bytes read are placed in storage locations 0-23. Storage protection, program
> controlled interruption, and a possible incorrect length indication are ignored. The
> double-word read into location 8 is used as the channel command word (CCW) for a subsequent
> I/O operation."
>
> Programming note: "The CCW for this START I/O is simulated by CPU circuitry and contains a
> read command, zero data address, a byte count of 24, command-chain flag on,
> suppress-length-indication flag on, program-controlled-interruption flag off, chain-data
> flag off, and skip flag off."

**What this means for the emulator:** System/360 has ONE reset (system reset). It does NOT set
the general or floating-point registers to any value - they keep what they had. The PSW
contents are "unpredictable" unless the CPU was in the wait state. No register is cleared to
zero by the architecture. The first edition (A22-6821-0, p. 117, PDF page 117; also the short
version on PDF page 21) only says the system "is placed in such a state that processing can be
initiated without the occurrence of machine checks".

### 1.2 System/360 Model 20 (A26-5847-3, April 1967) - DIFFERENT

"System Reset Key", PDF page 31:

> "Operation of the System Reset key stops the CPU immediately, including all I/O operations
> which may be in progress. All error conditions are reset. The condition code, channel mask,
> and the mode bit in the Program Status Word (PSW) are reset to zero. A system reset sets the
> mode to EBCDIC. The instruction address portion of the PSW is not changed. All registers
> displayed on the console are reset to zero, i. e., all bit-lights are off except the parity
> bits (P). The system reset function is also performed when the power on or program load
> sequences are initiated."

Note: "registers displayed on the console" are the console display registers, not
necessarily the program's general registers. I have not checked which ones the Model 20 manual
means.

### 1.3 System/360 Model 67 (GA27-2719-2) - extra control registers

PDF page 17: control register 6 bits 0 and 1 (machine-check masks): "These bits are set to 1
by system reset." External-interrupt mask bits 24-31 of control register 6: "They are all set
to 1 by system reset, power on reset, initial program load, IPL and external start."

PDF page 20: "Upon system reset (generated by manual system reset, manual IPL, or external
start), bit 8 of control register 6 is set to 0." (bit 8 = 0 means the normal 360 PSW format,
not the extended PSW.)

### 1.4 System/370 (GA22-7000-4, fourth edition September 1974, pages revised 1 September 1975)

Section "Resets", chapter "System Control", pp. 50-54 (PDF pages are the same numbers).

p. 50: "Two types of CPU-reset functions are provided: CPU reset and initial CPU reset. By
combining the two CPU-reset functions with the I/O-system-reset function and clearing of
storage, the following three system resets are provided: program reset, initial program
reset, and system-clear reset."

**CPU reset**, p. 51:

> "1. The execution of the current instruction or other processing sequence, such as
> interruption, is terminated, and all program and supervisor-call interruption conditions are
> cleared.
> 2. Pending external-interruption conditions are cleared.
> 3. Pending machine-check-interruption conditions and error indications are cleared.
> 4. The translation-lookaside buffer is cleared of entries.
> 5. Any buffers containing prefetched instructions or operands or results due to be stored
> are cleared of entries.
> 6. The CPU is placed in the stopped state after actions 1-5 have been completed."

**Initial CPU reset**, p. 51:

> "Initial CPU reset causes CPU reset to be performed and additionally causes the following
> actions prior to placing the CPU in the stopped state:
> 1. The contents of the PSW, prefix, CPU timer, and clock comparator are set to zeros with
> valid checking-block code.
> 2. The contents of control registers are set to their initial values with valid
> checking-block code."
>
> "By setting the contents of the PSW to zero, the initial-CPU-reset function causes the PSW
> to assume the BC-mode format. The contents of the instruction-length-code and
> interruption-code fields remain unpredictable, as these values are not retained when a new
> PSW is introduced."

**Program reset** (p. 51) = CPU reset + I/O system reset. **Initial program reset** (p. 52) =
initial CPU reset + I/O system reset.

**System-clear reset**, p. 53:

> "System-clear reset causes initial CPU reset to be performed, causes I/O system reset to be
> performed in all channels configured to the CPU, and causes the contents to be set to zeros
> with valid checking-block code in that part of main storage and of keys in storage that is
> configured to the CPU. Additionally, the checking-block code of the contents of general
> registers and floating-point registers is made valid. In most models the contents of the
> registers are cleared to zeros, but in some the contents may be left unchanged except for
> making the checking-block code valid."
>
> Programming note: "Resetting of the CPU does not affect the value and operation of the
> time-of-day clock." "System-clear reset causes all bit positions of the interval timer to be
> cleared to zeros."

**CPU power-on reset**, p. 53: "The power-on reset causes initial CPU reset to be performed and
causes I/O system reset to be performed in all channels configured to the CPU. The
checking-block code on the contents of general registers and floating-point registers is made
valid. In most models the contents are cleared to zero, but in some models the contents may be
left unpredictable except for the checking-block code." TOD clock power-on: "set to zero and
causes the clock to enter the not-set state."

**Load key**, p. 54: "Pressing the load key causes a system-clear or an initial-program-reset
operation to be performed on the CPU, as determined by the setting of the enable-system-clear
key." The IPL read acts "as if a START I/O instruction were executed that specified the device
addressed by the load-unit-address switches and used a channel address word (CAW) containing a
protection key of zero and a channel command word (CCW) address of 0."

**Table "Summary of Reset Action"**, p. 52 (read from the page picture):

| Area | CPU reset | Program reset | Initial CPU reset | Initial program reset | System clear reset | Power on |
|---|---|---|---|---|---|---|
| CPU state | S | S | S | S (1) | S (1) | S |
| Configured channels | N | R | N | R | R | R |
| PSW | U/V | U/V | C* | C* (1) | C* (1) | C* |
| Prefix | U/V | U/V | C | C | C | C |
| CPU timer | U/V | U/V | C | C | C | C |
| Clock comparator | U/V | U/V | C | C | C | C |
| Control registers | U/V | U/V | I | I | I | I |
| General registers | U/V | U/V | U/V | U/V | C/V | C/X |
| Floating-point registers | U/V | U/V | U/V | U/V | C/V | C/X |
| Keys in storage | U | U | U | U | C | C/X (3) |
| Volatile main storage | U | U | U | U | C | C/X (3) |
| Nonvolatile main storage | U | U | U | U | C | U |
| TOD clock | U (2) | U (2) | U (2) | U (2) | U (2) | C (3) |

Letters, in the manual's words: **S** "CPU reset is performed. At the completion of this
sequence, the CPU is in the stopped state." **C** "The contents are cleared to zero with valid
checking-block code." **I** "The contents are set to their initial values with valid
checking-block code." **U** "The contents, including the checking-block code, remain
unchanged". **U/V** unchanged, "However, on some models the checking-block code of the contents
may be made valid." **C/V** "The contents normally are cleared to zeros but in some models may
be left unchanged." **C/X** "The contents normally are cleared to zeros but in some models may
be left unpredictable." Note 1: "When the IPL sequence follows the reset function on that CPU,
the CPU does not enter the stopped state, and the PSW is not necessarily cleared to zeros."

**Control register initial values** - table "Assignment of Control Register Fields", p. 37
(read from the page picture). Only the bits whose initial value is 1:

| CR | Bits | Field | Initial value |
|---|---|---|---|
| 0 | 24 | Interval-timer mask | 1 |
| 0 | 25 | Interrupt-key mask | 1 |
| 0 | 26 | External-signal mask | 1 |
| 2 | 0-31 | Channel masks | 1 (all bits) |
| 14 | 0 | Check-stop control | 1 |
| 14 | 1 | Synchronous-MCEL control | 1 |
| 14 | 6 | External-damage-report mask | 1 |
| 15 | 8-28 | MCEL address | 512 - "Bit 22 is set to one, with all other bits set to zero, thus yielding a decimal byte address of 512." |

Every other assigned field (CR0 bits 0-2, 8-9, 11-12, 16-21; CR1; CR8; CR9; CR10; CR11; CR14
bits 2, 4, 5, 7, 8, 9) is 0. Also: "Except for bit 10 of control register 0, the initial value
of unassigned register positions is unpredictable." (CR0 bit 10 is "Unassigned, must be zero",
initial value 0.)

As whole words **(my reading, using IBM bit numbering where bit 0 is the leftmost)**:
CR0 = 0x000000E0, CR2 = 0xFFFFFFFF, CR14 = 0xC2000000, CR15 = 0x00000200, all other
assigned control registers = 0. Unassigned registers (CR3-CR7, CR12, CR13 in this edition) are
"unpredictable" - the emulator has to choose; 0 is the natural choice but it is a choice, not
the manual.

### 1.5 System/370 seventh edition (GA22-7000-6, March 1980) - new names

Chapter 4 "Control", pp. 4-21 to 4-26 (PDF page 71 holds "Initial CPU Reset"). This edition
renames and splits the resets: "I/O system reset" becomes part of **subsystem reset**, and
"system-clear reset" becomes **clear reset**.

> p. 4-22: "Initial CPU reset provides the functions of CPU reset together with initialization
> of the current PSW, CPU timer, clock comparator, prefix, and control registers."
>
> p. 4-24: "Initial CPU reset combines the CPU reset functions with the following clearing and
> initializing functions: 1. The contents of the current PSW, prefix, CPU timer, and clock
> comparator are set to zero. 2. All assigned control-register positions are set to their
> initial values."
>
> p. 4-24: "Registers, storage contents, and the state of conditions external to the CPU
> remain unchanged by CPU reset."
>
> p. 4-25: "Clear reset combines the initial-CPU-reset function with an initializing function
> which causes the following actions: 1. In most models the contents of the general and
> floating-point registers are set to zero, but in some models the contents may be left
> unchanged except that the checking-block code is made valid. 2. The contents of the main
> storage and the storage keys in the configuration are set to zero with valid checking-block
> code. 3. A subsystem reset is performed."

The control-register initial-value table on p. 4-7 (PDF page 54) gives the same 1-bits as the
fourth edition; it adds CR0 bit 3 (low-address-protection control, initial 0) and widens CR0
bits 8-12 to "Translation format" (initial 0). The eleventh edition (GA22-7000-10) has its
reset section at pp. 4-33 to 4-35 and its control-register table on PDF pages 83-84; I have
not compared those against the fourth edition.

---

## 2. Document index

### System/360 Principles of Operation

| Field | A22-6821-0 | A22-6821-6 | A22-6821-7 | GA22-6821-8 |
|---|---|---|---|---|
| Title | IBM System/360 Principles of Operation | same | same | same |
| Edition / date | First edition (1964; no date line found in the text) | Seventh edition, reprint of -5 with TNL N22-0244 (13 January 1967) | Eighth edition (September 1968), reprint of -6 with TNLs N22-0278 (1 Nov 1967) and N22-0282 (15 Dec 1967) | Ninth edition (November 1970), reprint of -7 with later changes |
| Covers | Whole architecture: storage, registers, PSW, all instructions, interruptions, I/O, system control panel | same | same | same, plus block-multiplexer channel pages (121.x) |
| Most important | System reset p. 117; instructions; interruption chapter | System reset; IPL | System reset; IPL | System reset p. 122, IPL p. 123, operation-code charts |
| URL | https://bitsavers.org/pdf/ibm/360/princOps/A22-6821-0_360PrincOps.pdf | https://bitsavers.org/pdf/ibm/360/princOps/A22-6821-6_360PrincOpsJan67.pdf | https://bitsavers.org/pdf/ibm/360/princOps/A22-6821-7_360PrincOpsDec67.pdf | https://vtda.org/docs/computing/IBM/Mainframe/Hardware/System/GA22-6821-8_System360PrinciplesOperation_Nov70.pdf |
| In media folder | bitsavers\A22-6821-0 | bitsavers\A22-6821-6 | bitsavers\A22-6821-7 | Not in the media folder; already held in the user's Downloads folder (not copied) |

What changed between editions: the -6 and -7 notices list the pages each newsletter changed
(quoted above) but not what the change was. Editions -1 to -5 were not found on bitsavers.

### System/370 Principles of Operation

| Field | GA22-7000-0 | GA22-7000-4 | GA22-7000-6 | GA22-7000-7 | GA22-7000-10 |
|---|---|---|---|---|---|
| Edition / date | First edition (June 1970) | Fourth edition (September 1974), pages revised 1 Sept 1975 by TNL GN22-0498 | Seventh edition (March 1980) | Eighth edition (March 1981, from file name and copyright line; no edition line found in the OCR text) | Eleventh edition (September 1987) |
| Covers | ONLY the differences from System/360 (32 pages): TOD clock, control registers, extended masks, CPU ID, etc. Must be read with GA22-6821. | Full architecture, 14 chapters: BC/EC PSW, DAT, control registers, resets, timing facilities, all instructions, I/O | Full; reorganised | Full; adds dual-address space | Full; last S/370 edition |
| Most important | Whole thing | Resets pp. 50-54; control registers p. 36-37; IPL p. 54 | Resets pp. 4-21 to 4-26; CR table p. 4-7 | - | Resets pp. 4-33 to 4-35 |
| URL | https://bitsavers.org/pdf/ibm/370/princOps/GA22-7000-0_370_Principles_Of_Operation_Jun70.pdf | https://bitsavers.trailing-edge.com/pdf/ibm/370/princOps/GA22-7000-4_370_Principles_Of_Operation_Sep75.pdf | https://bitsavers.org/pdf/ibm/370/princOps/GA22-7000-6_IBM_System_370_Principles_of_Operation_7th_ed_198003.pdf | https://bitsavers.org/pdf/ibm/370/princOps/GA22-7000-7_IBM_System_370_Principles_of_Operation_8th_ed_198103.pdf | https://bitsavers.org/pdf/ibm/370/princOps/GA22-7000-10_370_Principles_of_Operation_Sep87.pdf |
| In media folder | bitsavers\GA22-7000-0 | Not in the media folder; already held in the user's Downloads folder (not copied) | bitsavers\GA22-7000-6 | bitsavers\GA22-7000-7 | bitsavers\GA22-7000-10 |

What each edition says it changed (quoted from its own notice page):
- **-4:** "This major revision obsoletes GA22-7000-3. The revision includes format changes,
  corrections, and additions."
- **-6:** "The fifth and sixth editions of this publication were inadvertently identified as the
  fourth and fifth editions" ... "obsoletes GA22-7000-4 and -5 and Technical Newsletters
  GN22-0498 and GN22-0584" ... new "Chapter 3, 'Storage'" ... "The chapter 'Multiprocessing'
  has been deleted" ... new items: MOVE INVERSE, the recovery extensions (CLEAR CHANNEL, ...),
  INVALIDATE PAGE TABLE ENTRY, TEST PROTECTION, common-segment and low-address-protection.
  So the file named "-4 Sep75" may in fact be the edition the -6 notice calls the fifth; I
  have not resolved this.
- **-7:** "obsoletes GA22-7000-6" ... adds "the dual-address-space (DAS) facility" with "12 new
  instructions", plus BRANCH AND SAVE, TEST BLOCK, the "service signal" external interruption,
  and the sense-ID I/O command.
- **-10:** "obsoletes and replaces GA22-7000-8, GA22-7000-9, and Technical Newsletters
  GN22-0644 and GN22-0683." It does not list the changes on the notice page.
- Editions -1, -2, -3, -5, -8, -9 were not found on bitsavers.

### Reference cards and summaries

| Number | Title | Edition / date | Covers | URL | Media folder |
|---|---|---|---|---|---|
| GX20-1703-7 | System/360 Reference Data (green card) | 7th edition (no date in the text) | Opcode list, formats, PSW, fixed storage locations, code tables | https://bitsavers.org/pdf/ibm/360/referenceCard/GX20-1703-7_System-360_Reference_Data_Card.pdf | bitsavers\GX20-1703-7 |
| GX20-1703-9 | System/360 Reference Data | 9th edition (no date in the text) | Same, notes for Model 67 and protection feature | https://bitsavers.org/pdf/ibm/360/referenceCard/GX20-1703-9_System360_Reference_Data.pdf | bitsavers\GX20-1703-9 |
| 229-3174-0 | System/360 Model 67 Reference Card | not known (scan only, no text layer; title taken from the file name only, content NOT verified) | Model 67 reference card (content not verified) | https://bitsavers.org/pdf/ibm/360/referenceCard/229-3174-0_360_67_Reference_Card.pdf | bitsavers\229-3174-0 |
| GX20-1850-3 | IBM System/370 Reference Summary | Fourth edition (November 1976) | Opcodes, formats, PSW (BC and EC), control registers, fixed storage, CCW, I/O codes | https://bitsavers.org/pdf/ibm/370/referenceCard/GX20-1850-3_System370_Reference_Summary_Nov76.pdf | bitsavers\GX20-1850-3 |
| GX20-1850-7 | IBM System/370 Reference Summary | Eighth edition (February 1989) | Same, later instructions | https://bitsavers.org/pdf/ibm/370/referenceCard/GX20-1850-7_System_370_Reference_Summary_Feb89.pdf | bitsavers\GX20-1850-7 |
| GX20-1787-0 | Direct Evaluation of Floating Point Hex (Reference Data Aid) | not known | Hex floating-point number format, how to read a value by hand | https://bitsavers.org/pdf/ibm/360/referenceCard/GX20-1787-0_Floating_Point_Hex_Evaluation_Aid.pdf | bitsavers\GX20-1787-0 |

The two-page-per-sheet copy of GX20-1850-3 (`..._2up.pdf`, named in the research notes) was
not downloaded; it is the same edition.

### Different models

| Number | Title | Edition / date | Why it matters | Most important | URL | Media folder |
|---|---|---|---|---|---|---|
| A26-5847-3 | IBM System/360 Model 20 Functional Characteristics | April 1967 (from file name) | The Model 20 is NOT a full 360: its own reduced instruction set and its own PSW use (details not checked yet). This manual takes the place of the PoO for it. | System Reset key, PDF page 31 | https://bitsavers.org/pdf/ibm/360/functional_characteristics/A26-5847-3_360-20_funChar_Apr67.pdf | bitsavers\A26-5847-3 |
| GA27-2719-2 | IBM System/360 Model 67 Functional Characteristics | -2 edition (date not checked) | Dynamic address translation, 32-bit addressing mode, extended PSW, control registers, instruction timings (instruction list not checked yet) | Reset of CR6, PDF pages 17 and 20 | https://bitsavers.org/pdf/ibm/360/functional_characteristics/GA27-2719-2_360-67_funcChar.pdf | bitsavers\GA27-2719-2 |

Not downloaded: A27-2719-0 (first edition of the Model 67 manual, also on bitsavers) and
C20-1647-0 (Model 67 Time Sharing System preliminary summary).

### Timing

| Number | Title | Covers | URL | Media folder |
|---|---|---|---|---|
| A22-6825-1 | System/360 Instruction Timing Information | Instruction times for 360 models (12 pages) | https://bitsavers.org/pdf/ibm/360/A22_6825-1_360instrTiming.pdf | bitsavers\A22-6825-1 |

Per-model timings are in the functional-characteristics manuals listed in `timing-manuals.md`.

### Floating point and decimal

No separate IBM manual for hexadecimal floating point or decimal arithmetic on System/360 or
System/370 was found. The rules are in the PoO chapters "Floating-Point Instructions" and
"Decimal Instructions". Related but later and NOT used for the base CPU: SA22-7093-0 "High
Accuracy Arithmetic" (January 1984) and SA22-7094-1 "System/370 Mathematical Assists"
(December 1984), both on bitsavers under /pdf/ibm/370/princOps/; not downloaded.

### Operating system

| Number | Title | Covers | Most important | URL | Media folder |
|---|---|---|---|---|---|
| mvs38bas | Base Program Directory for MVS 3.8J | Install and hardware needs of MVS 3.8J | Section 2.8 "Machine Configuration", p. 17 | https://www.jaymoseley.com/hercules/downloads/pdf/mvs38bas.pdf | jaymoseley\mvs38bas |

Section 2.8 says: "The minimum configuration required for VS2 operation or system generation
is: S/370 model 145, 155II, 158, 158MP, 165II, 168, or 168MP. The model 145 requires the clock
comparator and CPU timer feature (2001), the advanced control program support feature (1001),
and the floating point arithmetic feature (3910). A multiplexor channel. A selector or byte
multiplexor channel."

### Other files already in the media folder (added by another session)

A22-6881-2 (360/40), A22-6898-1 (360/50), GA24-3231-7 (360/30), GA24-3557-3 (370/145),
GA22-6942-1 (370/155), GA22-7011-4 (370/158), GA22-6935-0 (370/165), GA22-7010-4 (370/168) -
all functional characteristics. Each has its own `SOURCE.txt`. I only checked that each one's
title page names the model its file name says.

---

## 3. Not found or not checked

- System/360 PoO editions -1 to -5 and System/370 PoO editions -1, -2, -3, -5, -8, -9: not on
  bitsavers. vtda.org and the Internet Archive were not searched for them.
- GX20-1850 editions other than -3 and -7: not found on bitsavers.
- A Model 20 "Principles of Operation" as its own book: not found; the functional
  characteristics manual is what bitsavers has.
- Exact dates of the GX20-1703 cards, the Model 67 card and GX20-1787-0: not read.
