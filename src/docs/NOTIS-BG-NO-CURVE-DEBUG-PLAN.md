OWNER: not set - Ronny decides (the steps change nd100x, whose canonical clone is in WSL)
STATUS: cause found 2026-12-11 (section 0) - in the NOTIS-BG program, not the emulator

# NOTIS-BG draws no curve - plan for finding the cause

**Next:** nothing left on the emulator side - the cause is in the NOTIS-BG C04 program (section 0).
The only thing left to do: if a real ND-100 is ever available, check the result there.

## 0. Cause found (2026-12-11, nd100x, float log + write watch + CPU trace + program file)

1. **Own data as a BG language file draws right.** `(NOTIS)OWN-EX06:PLOT` (`PLOT-TYPE=LINE` and
   the lines `1,32.4` .. `9,45.6`, 7-bit ASCII) drawn with `@NOTIS-BG OWN-EX06:PLOT`: one 9-point
   line, X = 167, 201, 235, 269, 303, 338, 372, 406, 440, Y following the values.
2. **The same data through stored forms fails.** Stored by NOTIS-BG itself (Archive/Store as
   `OWN-C:CDBG` and `OWN-T:DABG`), fetched again in a fresh NOTIS-BG and drawn: all nine points at
   X = 303 (middle of the frame), Y right. Our stored table holds the same category bytes as
   `BG-EX06-EN-C04:DABG` (`40 40 00 00 ..` = 1.0 at 416h ..), so the example files are not damaged.
3. **Where X is lost.** In the bad draw the category read from the in-memory table (D-space
   032640 ..) is `000310 100000 000000`: right mantissa, exponent word 000310 (about 0). The good
   draw reads `040002 100000 000000` for 2.0 at the same place.
4. **Who writes it.** Write watch on 032640 (level 1, page table 1, alternative page table 2)
   with the CPU trace ring: the routine at 165344 converts the 8-byte ND-500 number to 48-bit
   (T 040001, A 100000, D 0 for 1.0), stores it at B-152, and then the code runs
   `LDT 127` (P-relative, reads 020104 = 000310) and `STF ,X 0`. The value (Y) store a few
   words further on (watch on 032643) runs the same steps but has `LDF ,B -152` (reload the
   converted number) where the category store has `LDT 127`.
5. **Both words are in the program file.** `(NOTIS)BG-PR0-EN-C04:PROG` file word 020355 =
   `050127` (followed by `032000` STF ,X 0); the value store's word is `034626`. File word 020504
   (P+127) = `000310`, next to `000003` (element size) and `165344` (routine address); its value
   at run time is the same. nd100x reads a P-relative operand through the normal page table
   (`src/cpu/cpu.c`, cpu_get_effective_addr); here the word read is the file's own constant.
6. **Conclusion.** Every machine that runs this file stores numeric categories from a stored data
   table with exponent 000310, so the curve lands on one X. Not an emulator fault; nothing to fix
   in nd100x or RetroCore. Charts with numeric X work from a BG language file.
7. **Float instructions.** The float log (nd100x `floattrace` / `--trace-float`) showed the
   arithmetic and conversions in both draws; the good and bad draws run the same float code on
   different inputs. Steps 2-8 below are no longer needed for this defect.
8. **Proved by a test (2026-12-12, throwaway disk copy).** The routine is on the disk twice: in the
   :PROG file and in a second copy (image byte 67342798) that is what actually runs - changing only
   the :PROG file changed nothing in memory. With the word changed from `050127` to `034626` in
   both, the categories are stored as 1.0, 2.0, 2.99999.. and the curve spreads from X 137 to 538;
   unchanged, all its points are at X 338. Also checked that day: the same word in all 20 copies on
   this PC (install floppy and a second site's disk included); the save at B-152 (014203) and the
   load at 020104 sit at different places in their pages, so they cannot meet under any page table;
   EX06 itself stores categories 3 and 6 as 2.99999.. and 5.99999..; language files with the
   default and with `XAXIS=LINEAR` X axes never run this store and draw right.

How to start the machine, log in and draw the chart is in `NOTIS-BG-NO-CURVE-REPRO.md` beside
this file. The open defect is the "NOTIS-BG line chart" row in `Nuget/BUGS.md`. This file holds
only what is still to do, plus the facts the steps build on.

## 1. What is known (all measured, 2026-12-10 and 2026-12-11)

1. **The curve is sent, and the terminal draws it right.** Decoding every graphics byte of the
   recorded chart in order: after the frame (X 87..589, Y 75..228) comes one line of 801 points.
   All 801 have X = 338, the exact middle of the frame. Points 0, 100, 200 .. 800 have the Y of
   the nine data values (32.4, 39.8, 43.5, 44.3, 42.1, 38.3, 44.7, 46.8, 45.6). So the smoothing
   ran (100 steps between each pair of points), every Y is right, and only X is wrong: the same
   number for all nine points. The graphics data stream is NOT misunderstood, and the emulated
   terminal and its graphics board are not part of the fault.
   **Why the picture looks as if no curve was sent:** NOTIS-BG also draws the axis for
   category 0 as a line from (338,75) to (338,228). The curve, X = 338 and Y 79..216, lies
   exactly on top of it. A picture, and any check that compares pictures, cannot tell the two
   apart; only the decoded points can. The RetroTermWeb test folder
   (`c/tests/tek/notis-bg/README.md`: "The data has no curve; the recording shows none
   either") holds the same file (SHA-256 `53695ba8...68eef3d23`) and is wrong on this point.
   **D102 is not a real machine:** it is the legacy RetroCore ND-100 emulator running the
   D102 disk (BUGS.md, "legacy RetroCore.exe, `tcp start 9102`"). So "the real machine does
   the same" is not a fact; no real ND-100 has been seen drawing this chart.
2. **The same data with text categories draws the full curve** (BUGS.md row, 2026-12-10). Only
   numeric categories become one X.
3. **The data form shows the numeric categories right** (1.0 .. 9.0). So the numbers are read
   from the file and turned into text correctly; they are lost on the way to the plot.
4. **Typing the category axis limits 1..9 by hand does not help** (repro doc). So it is not the
   automatic axis limits; the nine X values themselves are wrong.
5. **nd100x and the legacy RetroCore ND-100 run the same 48-bit float code.** The C# source says
   so itself: `Emulated.HW/ND/CPU/ND100/Instructions.FloatingPointConversion.cs` ("ported 1:1
   from the nd100x reference") and `Emulated.Tests/ND110/ND110_FloatingPoint48.cs`. So "both
   emulators fail the same way" proves nothing about the float instructions: a fault in that
   code is in both.
6. **The 48-bit float code has never been checked against microcode.** The same test file says:
   "There is NO 48-bit microcode oracle", the tests are hand-worked values. The 32-bit float
   code was checked against the ND-110 microcode; the 48-bit code was not.
7. **Read in `~/repos/nd100x/src/cpu/float.c` (48-bit part, lines 60-500), not yet tested:**
   - `float_do_dnz`: when exponent + scale is exactly 0 neither branch runs, so A becomes 0
     and the overflow flag Z is not set. For `DNZ -16` that is any value 32768..65535. The
     manual (ND-06.014, 3.2.2.1.1) says overflow sets Z.
   - `float_do_dnz` uses only the A register (the top 16 bits of the number).
   - FAD/FSB/FMU/FDV take only the two operands. The status bit TG ("rounding indicator for
     floating point operations", ND-06.014 STS bit 1) is never read or written by them.
   - FDV always adds one to the result when the division has a remainder.
   Worked by hand, none of these turns 1.0 .. 9.0 into 0. They are listed because step 3
   will show whether NOTIS-BG ever meets them.

## 2. What has to be explained

Nine different numbers (1.0 .. 9.0, exponents 1 to 4) all come out as the same X, while
numbers like 32.4 on the Y side come out right, and the same nine numbers show right as text.

Causes that fit, all **GUESS, NOT VALIDATED**:

| # | Possible cause | What would show it |
|---|---|---|
| A | A float instruction gives a wrong answer for some operand shape (for example a number whose low 16 bits are zero: 1.0 .. 9.0 all are, 32.4 is not) | Step 1 chart a, step 2, step 3 |
| B | Another instruction (shift, double-word, byte, an ND-110/120-only one) is wrong on the path only numeric categories take | Step 4 |
| C | A float flag is wrong (Z after DNZ, TG rounding), and the program branches on it | Step 3 (the log holds the flags) |
| D | The program or its example data is at fault, not the emulator (no real ND-100 has been seen drawing this chart) | Left over when steps 2 to 6 find every instruction right; then step 6 shows the program's own logic |

## 3. The steps, in order

Each step says what it costs and what its result decides. Use a private copy of the D102 disk
(repro doc section 3). Never the real D100 / D102 machines.

### Step 1 - our own data, from the manuals (about 1 hour, no code)

What the NOTIS-BG documents in NDInsight say (read 2026-12-11):

- **Numeric categories are the documented way to draw (X,Y) data, and only for line charts.**
  User manual `Reference-Manuals/Notis/ND-863033-2-NO.md` page 35 ("Kategoritype"): numeric
  "fits only line charts", and NOTIS-BG itself picks the numbers along the axis. Page 18-19
  shows a line chart with categories 22..32 on the axis. So the chart we fail on is the
  normal case, not an odd one.
- **A chart can be a plain text file, with no forms and no binary data file.** Chapter 6 of
  the same manual ("NOTIS-BG-språk", pages 133-170): 7-bit ASCII, one `Name = value` per line,
  then the data rows. Only the chart type line is required. Page 148 has a line chart with
  `Kategori-data-type=numerisk` and the rows `12 35 52 103` / `15 46 54 11` / `17 71 78 112` /
  `19 92 33 115`, and page 149 shows its picture with the axis 11..20.
- **ND's own English example of exactly our case:** installation description
  `Installation/Installation-Description/ND-10724-2-EN.md` page 7, "Line Chart with
  Non-Increasing x-Values", for NOTIS-BG for ND-100, 48-bit floats:
  `PLOT-TYPE=LINE`, `SIZE-OF-PLOT=70,140`, then x,y pairs `1,2` `7,2` `7,8` `13,2` `19,2`
  `19,10` `13,18` `13,12` `7,18` `1,10` `1,2`, and two more `PLOT-TYPE=LINE` blocks. The
  pairs draw closed outlines, so the right picture is known from the numbers alone.
- **How to draw such a file:** manual page 135, method 1: Archive / Fetch, drawer SINTRAN,
  folder empty, the file name with its type (normally `:PLOT`) on the chart line. NOTIS-BG
  turns it into a chart description and a table (numeric categories), which can then be
  looked at in the forms and drawn.
- **A table can also come from a plain text file of columns:** manual pages 121-122: Archive /
  Fetch with the file's type given (for example `salg-data:text`), columns two or more spaces
  apart, no empty places. NOTIS-BG "tries to understand the file" and fills in a table.
- **A check with no graphics at all:** Services / Analysis ("Tjenester/Analyse", manual page
  123) does a straight-line fit Y = aX + b of a value set against the numbers in the category
  column, and makes an extra value set from it. It is "meant for (X,Y) line data with numeric
  categories". The a and b it gives show whether the program sees X = 1..9 or X = 0, with no
  drawing involved.

Do, on nd100x, each with a screenshot AND the decoded curve points from the byte log:

- 1. Write the ND-10724 page 7 file as a text file on the disk copy (ndfs-images skill), fetch
  it, look at the table NOTIS-BG made from it, draw it. Right outlines = numeric X works for
  data that comes in as text, and the fault is tied to the EX06 data table or to tables kept
  in the binary format. One vertical line again = the fault is in the program's X path for
  every numeric table, and steps 2 to 6 follow that path with a far smaller chart (11 points,
  no smoothing, known numbers).
- 2. Store the table NOTIS-BG made from that text file, and compare its bytes with
  `BG-EX06-EN-C04:DABG` (section 4 has the raw bytes of EX06). This shows how a numeric
  category is kept in the file, from numbers we chose ourselves.
- 3. Run Services / Analysis on the EX06 table and on the new table. Read the printed numbers.

Then three charts typed by hand, with a new plain line chart (smoothing 1, defaults):

- a. Numeric categories that are NOT whole numbers and have a full mantissa: 1.1, 2.3, 3.7,
  4.9, 5.2, 6.4, 7.6, 8.8, 9.9. Curve right = the fault depends on the shape of the number
  (cause A). Still one X = it does not.
- b. Text categories, and the whole numbers 1 .. 9 as the VALUES. Right heights = whole
  numbers survive the value path, so the category path is what loses them.
- c. The numeric categories 1 .. 9 with the category limits typed as -1 and 9 (repro doc 6.3
  point 3). All points at category 0 = X really is 0 and not some other number.

Record for each: the screenshot, and the decoded curve line from the byte log (the X of points
0, 100, .. 800), not only how the picture looks.

### Step 2 - run ND's own float test on the emulator (about 1 hour)

The ND test program INSTRUCTION-B (203384B / 83.11.01, used by the instruction-verify campaign
in the ND110Compile repository, `INSTRUCTION-VERIFY-Test-Campaign.md`) has a command
`48-BITS-FLOATING`. That campaign left it out because its machine was the 32-bit float model.
Run it on nd100x started with `--fpp=48`, and on the legacy RetroCore ND-100.

- It reports a failure = a named float instruction with operands; go straight to step 7.
- It passes = the float instructions pass ND's own checks; that is not proof for every
  operand, so step 3 still runs.

**NOT VERIFIED:** where the INSTRUCTION-B image is and how the campaign loaded it. Read the
campaign document first.

### Step 3 - log every float instruction while the chart draws (the main step)

nd100x has the float log (commit 0f1b03d in WSL `~/repos/nd100x`, local, not pushed yet):
start nd100x with `--trace-float=FILE` or `[runtime] trace_float = FILE`. One line per FAD,
FSB, FMU, FDV, LDF, STF, NLZ and DNZ: instruction count, level, the level's paging control
register, P, the instruction word, the effective address and the three memory words (NLZ /
DNZ: the scale instead), T A D before and after, and the low status byte before and after
(TG = bit 1, Z = bit 3). The file is line buffered, so note its size before the last Enter
that draws the chart and read only what comes after it.

Still to add for step 4: switching the log on and off from the debugger, so it does not run
during the whole boot.

Then:

1. Draw the failing chart with the log on. Draw the working chart (text categories) with the
   log on. Two files.
2. **Check every line by machine, not by eye:** a small checker (a unit test in nd100x's
   `tests/`, exact whole-number arithmetic, no host floats) works out each result again from
   the operands by the rule of the manual, and lists every line where the emulator's answer
   differs, with the size of the difference. This looks at ALL float operations, not only the
   ones under suspicion.
3. **Read the log in order** from the first place the nine categories show up (1.0 is
   `040001 100000 000000`, 2.0 `040002 100000 000000`, 3.0 `040002 140000 000000`, .. 9.0
   `040004 110000 000000`). Follow each one: what is loaded, what is done to it, what is
   stored. The place where nine different numbers become one number is the answer, whether the
   checker flagged it or not.
4. If the nine categories never show up in the float log at all, they never reach a float
   instruction as 48-bit numbers. That is a result too: go to step 4.

### Step 4 - which code runs only for numeric categories

Add to the same change a second log: a list of every (page table, address) that executed, and a
count per opcode. Draw the failing chart and the working chart, and compare:

- addresses that ran only in the failing run = the code for numeric categories. A short list.
- opcodes that ran only there = the instructions to check first (cause B).

This gets round the 65536-instruction limit of the trace ring (repro doc 2.1), because it
keeps one bit per address and not one record per instruction.

### Step 5 - read that code (carve)

Load the NOTIS-BG program files into Ghidra (skill `nd100-ghidra`; file list and float
instruction counts in section 4 below) and read the routines at the addresses from steps 3 and
4. Write down in plain words what the program does to a numeric category between the data
table and the plot. Note which program file is in memory at the time: the same 16-bit address
exists in several of them.

### Step 6 - watch it live with the debugger

With the address from step 5: one long-lived DAP connection to nd100x (port 4711, one client
per run), a breakpoint at the routine, then single steps for the first data point, reading
T A D and the memory words after each instruction. Compare each instruction's result with the
manual by hand. Stop at the first instruction whose result differs from the manual, or at the
first program decision that throws the number away.

### Step 7 - say what is right from the specification, not from another emulator

For the instruction found, the answer comes from, in this order:

1. microcode that holds the 48-bit float routines. **NOT VERIFIED** whether the ND-110 RASK
   listing in ND110Compile has them (the campaign ran the 32-bit model), or whether the ND-100
   or ND-120 microcode listing must be found; check before use;
2. the ND-100 reference manual ND-06.014 (3.1.2.5 the 48-bit word, 3.2.2.1.1 NLZ / DNZ, the
   FAD / FSB / FMU / FDV pages, the TG status bit);
3. INSTRUCTION-B's own expected values for that instruction.

nd100x against RetroCore is not a check here (fact 5 above).

### Step 8 - fix at the root

In nd100x first (WSL clone, commit, push, CI, then the references in the repositories that
carry it), with a unit test in `tests/test_float.c` that fails before the fix. Then the same
fix and test in the C# code (`Nd100FloatMath.cs`, `ND110_FloatingPoint48.cs`). Then draw the
chart on both, decode the curve line, and close the BUGS.md row with the measured X values.
If the cause is D (the program or its data), the BUGS.md row says so by name and stays open
for Ronny to decide.

### About comparing with nd100x (asked 2026-12-11)

Already done on 2026-12-10: nd100x and the legacy RetroCore ND-100 draw the same wrong chart
from the same disk. Because the float code is shared, a difference between them could only
come from a non-float instruction, and there is none to see: they agree. The comparison that
can still tell something is step 4 run on both emulators: if the two do not execute the same
addresses for the same chart, the first address where they part is a fault in one of them.
Do that only if steps 2 to 4 on nd100x alone find nothing.

## 4. The NOTIS-BG program files

Read off the D102 disk image (read-only) on 2026-12-11 with the norskdata-ndfs library
(`read_file(path, parity='none')`, skill `ndfs-images`). The raw bytes below were checked a
second time by hand. To get the files again, read them off a disk copy the same way.

### 4.1 The data table file is NOT in the ND-100 float format

`(NOTIS)BG-EX06-EN-C04:DABG`, 4923 bytes. It is made of 1024-byte blocks. Each block starts
with a 22-byte header (`03 38`, a 16-bit count, `00 01`, 16 spaces), then the data.

| Block at | Count word | Holds |
|---|---|---|
| 400h | 9 | nine 8-byte numbers from 416h: the categories |
| 800h | 0 | text labels in 16-byte fields from 816h: "1", "2", "3" .. |
| C00h | 0 | (empty) |
| 1000h | 0 | nine 8-byte numbers from 1016h: value set 1 |

The numbers are 8 bytes each. Read as the ND-500 64-bit float (1 sign bit, 9-bit exponent
with 256 added, 54-bit mantissa whose leading 1 is not stored) they give exactly what the
data form shows, so this reading is checked against the program's own screen:

| Offset | Bytes | Value |
|---|---|---|
| 416h | `40 40 00 00 00 00 00 00` | 1.0 |
| 41Eh | `40 80 00 00 00 00 00 00` | 2.0 |
| 426h | `40 9F FF FF FF FF FF FF` | 3.0 less one last bit |
| 42Eh | `40 C0 00 00 00 00 00 00` | 4.0 |
| 436h | `40 D0 00 00 00 00 00 00` | 5.0 |
| 43Eh | `40 DF FF FF FF FF FF FF` | 6.0 less one last bit |
| 446h | `40 F0 00 00 00 00 00 00` | 7.0 |
| 44Eh | `41 00 00 00 00 00 00 00` | 8.0 |
| 456h | `41 08 00 00 00 00 00 00` | 9.0 |
| 1016h | `41 80 CC CC CC CC CC CD` | 32.4 |
| 101Eh | `41 8F 99 99 99 99 99 9A` | 39.8 |
| 1026h | `41 97 00 00 00 00 00 00` | 43.5 |
| 102Eh .. 1056h | | 44.3, 42.1, 38.2, 44.6, 46.7, 45.6 |

What follows from this (facts first, then guesses):

- The categories ARE in the file, as 1 .. 9. "The example data has categories that really
  are 0" is ruled out.
- The Y values in the file are the Y values in the drawn curve (fact 1 in section 1). So the
  program reads this 8-byte format right for the value block.
- The bar chart table (`BG-EX02`, count 3) and the pie chart table (`BG-EX04`, count 5) have
  the same layout, and their 400h blocks hold 1.0, 2.0, 3.0 (, 4.0, 5.0) although their
  categories are text. So NOTIS-BG keeps a number for every category in the 400h block, and
  for text categories it is the row number. This fits the manual (page 123: with text
  categories "BG replaces the category column with the numbers 1 to n").
- This program is the ND-100 build with 48-bit float instructions (it stops with a FORTRAN
  error under 32-bit floats, BUGS.md), but its files hold 64-bit numbers. So somewhere it
  turns 8-byte numbers into 6-byte ones and back. **NOT KNOWN** how: with float instructions,
  or with shifts and whole-number instructions, or with a software 64-bit number type. This
  is the first thing step 5 must find, and it widens cause B in section 2: the faulty step may
  have no float instruction in it at all.
- **GUESS, NOT VALIDATED:** for a line chart with text categories the program does not read
  the 400h block but counts 1, 2, 3 itself, and only numeric categories go through "read the
  8-byte category and use it as X". That would explain why text categories draw right from
  the same file. Step 1 point 2 and step 4 test it.

More read from the files on 2026-12-11 (raw bytes; what each field means is a reading, marked):

- **The table says itself that its categories are numeric.** The table header has, at offset
  2Ah, the words `0338 0001 0001` in EX06, `0338 0001 0000` in EX04 (pie, text categories) and
  `0338 0003 0000` in EX02 (bars, three value sets, text categories). **Reading, not proved:**
  the word at 2Ch is the number of value sets and the word at 2Eh is the category type,
  1 = numeric. It fits all three files and the data form, which shows "Numeric" for EX06.
- **The chart description `BG-EX05-EN-C04:CDBG` (2254 bytes) holds its numbers in the same
  8-byte format:** at 124h `40 C0 00..` = 4.0, at 144h `41 80 00..` = 32.0 and at 14Ch
  `41 A0 00..` = 48.0. The last two are the value axis limits 32 and 48 seen on the drawn
  chart. The matching place for the category axis holds zeros, so its limits are left to be
  worked out from the data. The category type is not in the chart description; it is a
  field of the table (manual page 35).
- **The evidence folder from the ndterm session** (`notis-bg-curve`, in the Tandberg hardware
  folder outside this repository) was checked. Its stream result is right and was found
  independently: the same 801 points at X = 338. Its data-file result ("no category numbers
  found, value format not known") is wrong: its search only took 8-byte values whose second
  byte is 80h or more, so it skipped 1.0 (`40 40`), 8.0 (`41 00`) and 9.0 (`41 08`), found the
  other six at 41Eh and took them for something else. The cause is therefore NOT "text
  categories where the chart wants numbers".

### 4.2 The program files

All under user NOTIS. The load procedure `BG-100-DUMP-C:MODE` (text, on the disk) builds two
reentrant programs: NOTIS-BG from UI0, UI1, UI2 (segments BGEN0C, BGEN1C, BGEN2C), and
BG-PROD-EN-C from PR0 .. PR3 (segments PREN0C .. PREN3C); BG-RAST becomes BGRASTC.

| File | Bytes | Code part, octal addresses | Second part |
|---|---|---|---|
| BG-UI0-EN-C04:PROG | 403456 | 0..175726 | 020000..156644 |
| BG-UI1-EN-C04:PROG | 411648 | 0..161736 | none |
| BG-UI2-EN-C04:PROG | 409600 | 0..167650 | none |
| BG-PR0-EN-C04:PROG | 399360 | 0..167670 | 024000..176551 |
| BG-PR1-EN-C04:PROG | 399360 | 0..171062 | none |
| BG-PR2-EN-C04:PROG | 397312 | 0..173051 | none |
| BG-PR3-EN-C04:PROG | 397312 | 0..075756 | none |
| BG-RAST-C04:PROG | 235520 | 0..072306 | 022000..167335 |
| NOTIS-BG-SW-B02:PROG | 464896 | 0..175353 | 0..163425 |

The file layout (8 header words, first part at file offset 200h, second at 20200h) is in
NDInsight `SINTRAN/File-Formats/prog-fileformat.md`. Seven of the files also have a part at
file offset 60200h that starts with the segment name; what it is, is not known.

There is no `:PLOT`, `:TEXT` or text `:DATA` file on this disk: ND's text example charts are
not installed, so step 1 has to write its own.

### 4.3 Float instructions in the program files

Counted by looking up every word of each file, data and text included, so these are "words
that look like the instruction", not exact counts. Good enough to say where the float work is.

| File (code part) | FAD | FSB | FMU | FDV | LDF | STF | NLZ | DNZ |
|---|---|---|---|---|---|---|---|---|
| PR1 | 524 | 755 | 462 | 366 | 1935 | 1923 | 142 | 75 |
| PR2 | 683 | 750 | 584 | 464 | 2225 | 2275 | 99 | 71 |
| PR3 | 137 | 331 | 122 | 144 | 750 | 774 | 41 | 41 |
| PR0 | 127 | 116 | 35 | 77 | 624 | 1118 | 24 | 13 |
| NOTIS-BG-SW | 903 | 642 | 824 | 459 | 2069 | 2210 | 204 | 36 |
| UI0 / UI1 / UI2 | 26-56 | 30-71 | 32-50 | 29-107 | 783-919 | 1346-1714 | 2-14 | 6-119 |
| RAST | 11 | 5 | 1 | 3 | 178 | 414 | 34 | 15 |

- The float arithmetic sits in PR1, PR2, PR3 (the chart-making program) and NOTIS-BG-SW. The
  form programs (UI0-2) mostly load and store floats.
- `NLZ +16` and `DNZ -16` are the common forms (PR1: 135 and 71; PR2: 94 and 71; PR3: 41 and
  41; SW: 125 and 27). `DNZ -16` is in the files about 215 times, not 71 as the repro
  document says. A few other scale values turn up once or twice each; whether those are code
  or data is not known.
- Every float, shift, multiply, divide and byte-move word found has an entry in nd100x's
  instruction table. The scan found no instruction nd100x lacks. It cannot say an
  instruction gives the right answer.
- Words that only the ND-110/120 instruction table knows turn up in PR3 (15 words, around
  024071 and 031604-034743), SW (4), PR0 (1) and UI2 (1). Their neighbours look like tables of
  addresses, not code. **GUESS, NOT VALIDATED.** Step 4's per-opcode count settles it.
