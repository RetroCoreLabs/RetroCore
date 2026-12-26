# IBM System/360 and System/370 instruction timing manuals

The Principles of Operation gives no times. Each model's own
"Functional Characteristics" manual does (when it does at all). This file
lists what was found, where, and in what form.

All PDFs are kept in the S370 media folder (Machines\S370\Downloads under the
RetroCore documents folder), in `bitsavers\<document-number>\`, each with a
`SOURCE.txt` (URL, date, size, md5). Downloaded 2026-12-01.

"PDF page" is the page in the PDF file; "printed page" is the number printed
on the sheet. Example rows were read from the page image, not from the OCR
text (the OCR text mixes the table columns up).

## Summary

| Model | Document | Per-instruction times? | Form |
|---|---|---|---|
| 370/145 | GA24-3557-3 | Yes, full table | microseconds, formulas with word-boundary crossings, EC mode term |
| 370/155 | GA22-6942-1 | **No** | only cycle times |
| 370/158 | GA22-7011-4 | Yes, full table | microseconds, formulas with length and boundary terms, EC term, buffer/TLB assumptions |
| 370/165 | GA22-6935-0 | Yes, full table | microseconds, formulas with a "block not in buffer" term (BA1) |
| 370/168 | GA22-7010-4 | **No** | only cycle times |
| 360/30 | GA24-3231-7 | Yes, two tables (1.5 us and 2 us storage) | microseconds, length formulas |
| 360/40 | A22-6881-2 | Yes | microseconds, average + detailed decimal (VFL) formulas |
| 360/50 | A22-6898-1 | Yes | microseconds, average + detailed decimal (VFL) formulas |
| all 360 | A22-6825-1 | Yes, one table for all models (May 1964) | microseconds, early average figures |

## 370/145 - GA24-3557-3

- Title: IBM System/370 Model 145 Functional Characteristics, 3rd edition, Aug 1972.
- URL: http://bitsavers.org/pdf/ibm/370/funcChar/GA24-3557-3_IBM_370_Model_145_Functional_Characteristics_Aug72.pdf
- Timing pages: "Instruction Timings", PDF pages 41-48 (printed 41-48): rules p.41,
  formula legend p.42, table p.43-46, byte-oriented operands, Load Control,
  printer-keyboard p.47, shift tables p.48, channel and file adapter p.49.
- CPU cycle time: not stated in words in this manual (I did not find it in the
  text). Not verified here.
- Form: average times in microseconds, three decimals. Storage operands use
  formulas with word-boundary crossings (NWBL1, NWBL2), byte counts, and for MVC
  four cases V5-V8 by operand alignment. Some SS instructions have separate
  formulas for N<=4 and N>4. Some rows have an `EC` term (1 in EC mode).
  Rows marked `#` are weighted averages for typical data (floating point).
  Index register addition for RX: add 0.248 us. Instruction-buffer refill is
  built into the averages; the actual refill times are listed on p.41.
- Example rows (PDF/printed page 43 and 45):
  - `add  RR  1A  AR  1.373`
  - `add*  RX  5A  A  2.385`
  - p.45: `move  SS  D2  MVC  N≤4 = 5.728+0.608NWBL1 + 0.540 NWBL2 +0.681N`
    `N>4, V5 = 6.500 +0.287N` (more lines for V6, V7, V8 follow)
  - p.45: `set system mask  SI  80  SSM  7.616 +1.665EC`
- Missing: cycle-by-cycle counts; channel interference not included (p.41).

## 370/155 - GA22-6942-1

- Title: IBM System/370 Model 155 Functional Characteristics, Jan 1971.
- URL: http://bitsavers.org/pdf/ibm/370/funcChar/GA22-6942-1_370-155_funcChar_Jan71.pdf
- Contains machine cycle 115 ns and main-storage cycle 2.07 us (PDF page 5).
- **No per-instruction time table.** Checked the whole text: no table.
- Also checked and NOT kept: GC20-1720-0 (Model 155 Guide, Nov 1970) - no table.
- No "155-II" specific manual was found on bitsavers.

## 370/158 - GA22-7011-4

- Title: IBM System/370 Model 158 Functional Characteristics, Apr 1976.
- URL: http://bitsavers.org/pdf/ibm/370/funcChar/GA22-7011-4_IBM_System_370_Model_158_Functional_Characteristics_197604.pdf
- Timing pages: "Appendix B. Instruction Times for System/370 Model 158",
  PDF pages 49-60 (printed 45-56): assumptions p.45, floating-point shift
  times and multiprocessing extra times p.46, legend p.47-48, table from p.49.
- CPU cycle time: "Machine cycle time for the CPU is 115 nanoseconds." (PDF page 9).
  Most times in the table are multiples of 0.115 us.
- Form: microseconds, formulas with byte counts (N, N/4, N/8 rounded up),
  doubleword counts, branch-taken (BT), boundary crossing (C1), EC mode term.
  Assumes operands in the buffer (cache) 90 % of the time, TLB always hits;
  a table on p.45 gives the extra time for a TLB miss (0.690 to 2.300 us).
  Floating point given as one-decimal averages (data dependent), with
  per-shift times on p.46. MP (two CPU) extra time per storage reference on p.46.
- Example rows (PDF page 53, printed 49):
  - `Add  RR  1A  AR  00.495`
  - `Add  RX  5A  A  00.933`
  - `Branch on Condition  RR  07  BCR  00.380+00.288(BT)+00.345(CC)`
- Example row (PDF page 56, printed 52):
  - `Move (Characters)  SS  D2  MVC  Formula is dependent on length:`
    `16 Bytes or Less  00.784+00.115(N)+00.702(N/4)+00.092(DW)`
    `More than 16 Bytes  01.797+01.271(N/8)-00.805(N/16)`
- Missing: I/O instruction times ("not included", p.45); times are averages over
  cache hit rates, not cycle counts.

## 370/165 - GA22-6935-0

- Title: IBM System/370 Model 165 Functional Characteristics, 1st edition, Jun 1970
  (this is the original 165, not the 165-II; no later edition was found on bitsavers).
- URL: http://bitsavers.org/pdf/ibm/370/funcChar/GA22-6935-0_370-165_funcChar_Jun70.pdf
- Timing pages: "Instruction Times", PDF pages 33-39 (printed 33-39): rules and
  assumptions p.33, table p.33-37, special assumptions p.37-38, legend p.38-39.
- CPU cycle time: 80 ns (PDF page 6). Processor storage cycle 25 CPU cycles (p.11).
- Form: microseconds, mostly multiples of 0.08. Fetches assumed from buffer;
  `BA1` terms add time when the block is not in the buffer; p.33 says add
  1.3 us for the first doubleword plus 0.08 us for each of the next three when
  a block comes from processor storage. Separate column for the High-Speed
  Multiply feature. IBM itself warns real times can differ by up to 28.5 %.
- Example rows (PDF/printed page 33 and 35):
  - `Add  RR  AR  0.08`
  - `Add  RX  A  0.16 + 2.54BA1`
  - p.35: `Move*  SS  MVC  0.48 + 0.08(3N)` followed by two more lines
    `0.98` and `0.56 + 0.24N` (which case each applies to is in the special
    assumptions, p.37-38 - not yet read in detail).
- Missing: 165-II changes (virtual storage, DAT) are not covered in this edition.

## 370/168 - GA22-7010-4

- Title: IBM System/370 Model 168 Functional Characteristics, Jul 1976.
- URL: http://bitsavers.org/pdf/ibm/370/funcChar/GA22-7010-4_370-168_funcChar_Jul76.pdf
- **No per-instruction time table.** Checked the whole text.
- Also checked and NOT kept: GC20-1755-0 and GC20-1755-3 (Model 168 guides) and
  G520-2633-0 (168 facts folder). They give storage times (480 ns cycle,
  800 ns access vs 1440 ns on the 165) and relative performance, no table.
- A web search found no separate 168 timing manual. The Model 168 Theory of
  Operation / Diagrams manuals (SY22-6931 to 6936) are cited in papers; no copy found.

## 360/30 - GA24-3231-7

- Title: IBM System/360 Model 30 Functional Characteristics (edition -7, date not checked).
- URL: http://bitsavers.org/pdf/ibm/360/functional_characteristics/GA24-3231-7_360-30_funcChar.pdf
- Timing pages: PDF pages 25-33: rules and legend p.25, Figure 17 (1.5 us storage)
  p.26-29, Figure 18 (2 us storage) p.30-33. Multiply algorithm timings p.60.
- Storage cycle: 1.5 us or 2 us, two separate tables.
- Form: whole microseconds, simple length formulas.
- Example row (PDF/printed page 28, Figure 17, 1.5 us storage):
  - `Move  SS  MVC  31 + 3N`
  - `Multiply  RR  MR  228`

## 360/40 - A22-6881-2

- Title: IBM System/360 Model 40 Functional Characteristics (edition -2).
- URL: http://bitsavers.org/pdf/ibm/360/functional_characteristics/A22-6881-2_360-40_funcChar.pdf
- Timing pages: PDF pages 44-54: average formulas, detailed VFL formulas,
  legends for average and detailed times.
- Cycle: read-only storage 0.625 us; main storage 2.5 us for 2 bytes (PDF page 7).
- Form: microseconds, formulas; detailed decimal formulas by digit counts.
- Example rows: not copied from the page image (OCR text too mixed up to quote safely).

## 360/50 - A22-6898-1

- Title: IBM System/360 Model 50 Functional Characteristics, 1967.
- URL: http://bitsavers.org/pdf/ibm/360/functional_characteristics/A22-6898-1_360-50_funcChar_1967.pdf
- Timing pages: "Instruction Times", PDF pages 41-51 (printed same): Group 1 average
  times, Group 2 detailed VFL formulas (p.47), large capacity storage
  adjustments (p.48), legend (p.50-51).
- Cycle: read-only storage 0.5 us; main storage 2 us for 4 bytes (PDF page 7).
- Form: microseconds; G2 and other legend terms; double indexing adds 0.5 us.
- Example rows (PDF/printed page 41 and 44):
  - `Add  RR  AR  3.25 + G2`
  - `Add*  RX  A  4.00 + G2`
  - p.44: `Load  RR  LR  2.50`
  - p.44: `Move  SS  MVC  10.69 + 1.00N`

## All System/360 models - A22-6825-1

- Title: System/360 Instruction Timing Information, May 1964.
- URL: http://bitsavers.org/pdf/ibm/360/A22_6825-1_360instrTiming.pdf
- 12 pages, one table with a column per model (30, 40, 50, 60, 62, 70).
  Early figures, written before the machines shipped; the per-model
  Functional Characteristics manuals above are later and should win.

## What is missing

- No per-instruction times found for the 370/155, 155-II, 168 or 165-II.
- None of the manuals gives cycle counts per instruction; all give average
  microseconds under stated assumptions (cache hit rate, random data, alignment).
  A cycle-timed emulator has to turn these into cycles (for the 158: divide by
  0.115 us; for the 165: by 0.08 us) and must still choose how to handle the
  buffer and TLB terms.
- The real per-cycle behaviour is in the microcode / theory-of-operation manuals,
  which were not found.

## Recommendation

**370/158 (GA22-7011-4)** is the best target: it is supported by MVS 3.8J, has
a complete table with a stated 115 ns cycle, most entries are clean multiples
of that cycle, it covers EC mode, gives explicit TLB-miss and buffer-miss times,
and even MP mode. The 370/145 (GA24-3557-3) is the second choice: equally
complete and with alignment cases spelled out, but no cycle time is stated in
the manual. For System/360, the Model 50 (A22-6898-1) has the clearest tables.
