# Mac IIci ROM — Ghidra annotation pick-up plan

**Ghidra program:** `368CADFE - Mac IIci.ROM` (Raw Binary, 68000:BE:32:MC68030, **based at
0x40000000**, so ROM offset N = Ghidra address 0x40000000+N; the running emulator executes
the same code at the 0x40800000 mirror).
**MCP:** the `mcp__ghidra__*` tools (list/get_code/get_disassembly/rename_symbol/set_comment;
`get_code` runs async → poll with `get_task_status`).
**Status:** 857 functions defined, ~674 still `FUN_xxxx`. Boot/POST cluster largely named by a
prior session; this session corrected the POST_RouteResult polarity + documented the
machine-ID classifier. Companion: `MAME_TestManager_Divergence_Investigation.md`.

## Rule
Follow `feedback_ghidra_annotate_renames`: rename every `FUN_*`/`DAT_*`/`unk_*` you touch to
what it actually does, and add `set_comment` (plate for routine headers, eol for tricky
lines) at meaningful PCs. Leave the DB better than found. Verify against MAME 0.244 before
asserting behaviour; cite file:line / the investigation doc.

## Done this session (2026-06-09)
- `0x4000321A` plate — `MachineID_BuildVIASignature` (VIA1+paired Port A/B signature; paired
  chip 0x50F02000 must be open-bus; PB4/5 idle high; true sig 0xC7380000; +0x2000 alias gotcha).
- `0x400008EC` plate — POST_RouteResult gate; **corrected the inverted polarity** (bit SET →
  0x8F6 → DiagMonitor_Entry is the BOOTING path per MAME; bit CLEAR → Test-Manager dead-end).
- `0x40003124` plate — `VIA1_WalkingBitDecodeProbe` (+0x20000 alias must be open-bus; selects
  machine class).

## Pick-up list (ordered by value)
1. **Name the classifier helpers as real functions where they are function starts.** These are
   currently mid-`GetHardwareInfo` (0x2F18) or unnamed:
   - `0x40002E00` — descriptor/VBR setup that returns D3 = descriptor offset, then the
     computed-jump dispatch (jmp (2,PC,D3.l)). Suggest `MachineID_SelectDescriptor`.
   - `0x4000142C` — `ori #$700,SR; jmp(-8,PC,A0.l)` position-independent ROM-call trampoline →
     0x40002F18. Suggest `Call_GetHardwareInfo_Trampoline`.
   - `0x4000132E` — builds USP machine-state word from D0 bits (D0 bit12→USP28, 17→27, 13→29,
     18→26, 1→30). Suggest `MachineID_PackStateToUSP`.
   - `0x40003064` — walking-bit orchestrator (3 calls to 0x3124 at +0x20000/+0x40000).
     Suggest `VIA1_DecodeSelfTest_Orchestrator`.
2. **`0x40007A5A` region (currently undefined data).** Disassemble + define as code: it is a
   `move.l D0,D1; swap D1; DBF D0,*; DBF D1,*` nested **delay loop** (NOT a terminal). MAME
   executes it on normal boot. Name the enclosing routine `Delay_NestedDBF` (or find its
   caller) and comment that the checkpoint test's "terminal" flag on 0x07A5A is a false
   positive. Confirm D0/D1 magnitude (see boot-progress test).
3. **Normal-boot continuation after POST:** annotate the path DiagMonitor_Entry (0x434E4) →
   POST gauntlet (0x435AA tests 0x01-0x8E) → exit → `SysInit_*` Toolbox managers →
   `Boot_AttemptBoot` (0x2FC). Identify where POST hands off to SysInit and name the glue.
4. **The 0x8FA bit-CLEAR (misclassified) path target** — resolve the computed jmp at 0x900
   (`lea 0x4081E,A0; jmp(-8,PC,A0.l)`) and name the SCC Test-Manager dispatcher it reaches
   (~0x41118/0x41140) `TestManager_Dispatcher`; comment that this is the dead-end the bogus
   VIA aliases caused.
5. **Sweep remaining `FUN_*` in 0x40004xxx-0x40006xxx** (SysInit/Toolbox area) — many are
   Manager init stubs; cross-name against Inside Macintosh trap names where obvious.

## How to verify a renaming/comment before committing it
Run the relevant MAME 0.244 probe (`F:\Prog\Mame_0244`, see investigation doc §7) or the
NUnit boot-exploration tests; never assert a behaviour you haven't observed in MAME or our
trace.
