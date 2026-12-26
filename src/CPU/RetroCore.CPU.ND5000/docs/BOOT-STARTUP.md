# ND-5000 Microcode Boot: What Startup Really Does

Analysis of the REAL B30 control-store image booting from address 0, validated by
executing it on the microcode emulator (`tests\BootTests.cs`, green 2026-07-20).

Evidence grades: **[V]** verified by executing the real microcode and observing the
result, **[D]** derived from the disassembly/label names, **[OPEN]** unknown.

## The reset vector

Control-store word `000000` is labeled **SAMSON** and is a plain jump to
**INIT_SAMSON** at CS `014517` [V]. The whole first page of control store is a
vector table (each entry one word):

| CS | Label | Purpose |
|---|---|---|
| 000000 | SAMSON | Cold-boot vector -> INIT_SAMSON [V] |
| 000001 | VERSION | Returns the microcode version constant (LARG 0o27232 = 0x2E9A, matches word 1 of the image) [V] |
| 000002 | LOOK_HARDWARE | Debug entry -> hardware inspection [D] |
| 000005 | HWF | Hardware-failure trap entry -> TRAP_HWF_START [D] |
| 000006 | POWER_FAIL | Self-looping stop word (STOP + jump-to-self) [D] |
| 000007 | CPUMODEL | Constant word read via the EXUC trick (SARG 0o70 = 0x38, the model byte) [V] |
| 000016/17 | GOIDLE/goidle | Warm entries -> INIT_FROM17 (skip the full cold init) [D] |
| 000020-000027 | OFFSET, PSTBASE, WIP_PGU, WIP_PGU_SIZE, NKMB_POINT, SAMSON_CPU, START_MESS, ZERO_P | EXUC-readable configuration constants (START_MESS = 0x2000 is the mailbox global header base) [V] |
| 000100 | TRAP | The trap vector -> TRAP_SAM [V] |

## The cold-boot sequence (INIT_SAMSON, CS 014517-014605)

Executed and traced on the emulator; the numbered stages below are in execution
order.

### 1. Wipe the scratch register file (CS 014517-014522) [V]

`LC := (1 << 12) - 1 = 4095`, `MIC,CNT32 := 0` (free-running counter cleared),
`RFA2 := 4095`, then the one-word loop **INIT_SRF** writes zero through `D,RF2D`
(SRF cell addressed by RFA2, post-decrement) with `LCDECR` until `LCZ` — all 4096
SRF cells cleared in 4096 ticks. This is also the proof that the SRF is 4096
words: the walk starts at exactly (1&lt;&lt;12)-1 (`BM14` is octal = bit 12).

### 2. Message/trace plumbing reset (CS 014523-014526) [D]

Calls `MSG_CLRADCO` (clear the ADC output state), initializes `MOD` via `ADR_MOD`,
and `MSG_ARMTRACE` (arms the trace module through `D,SPEC,CTRACE` — modeled as a
no-op sink in the emulator).

### 3. INIT_FROM17 — the warm-boot join point (CS 014527-014541) [V]

The `GOIDLE`/`goidle` vectors (CS 000016/000017) enter here, skipping stages 1-2.

- `SRF11 := 0`, call `SET_IDLE` (idle bookkeeping).
- `ADR_CPUAVA` — addresses the CPU_AVAIL SRF cell (0x40E) [D].
- **INIT_CLRSTS** (CS 014606-014620): clears every status/test register — ALU TE,
  `MIC,TE`, `IDU,TE`, ALU STS, `MIC,STS`, `IDU,STS` — then loads
  **`MIC,MISTS := (1 << 8) - 1 = 0xFF`** [V], pulses the trap plumbing
  (`CLEAR`, `D,MM,CTRP`, `D,SPEC,TRPCLR`, `D,SPEC,TRPARM`).
- **INIT_REG** (CS 014621-014635): installs the math-constant bank in the low SRF
  cells: `SRF0 := 0`, **`SRF1 := 0x66666666`** [V], **`SRF2 := 0x60000000`** [V],
  `SRF3 := 0x3FFFFF` (BM26-1) [D], `SRF4-SRF7` derived masks/constants
  (SRF7 from LARG 0o02104210420 = 0x11111110 &gt;&gt; layout) [D], then jumps to
  `MATH_CONST`. CORRECTED 2026-08-22 [V]: `MATH_CONST` @020014 does NOT load the
  floating-point constant pool at boot — it loads zero and calls `WAIT_SRF`
  (@020011-020012, a `T,RETURN` settle spin), returning WITHOUT walking the pool.
  The transcendental coefficient blocks (TANF_CONST @020015, SINF_CONST @020061,
  EXPF_CONST @020232, ... through @020433) are STATIC control-store immediates
  (`A,LARG ... D,RF1D T,RETURN`, one word per coefficient, each ending in T,RETURN
  so they cannot fall through) that each transcendental instruction pulls ON DEMAND
  via the EXUC sneak (e.g. COSF_0 @025755, SINF_0 @025761, EXPF_0 @025674). Boot
  builds NO table; the old "continues into MATH_CONST for the constant pool" wording
  overstated a one-word no-op touch as a pool load.
- `INIT_ADRP`, `CLR_DC` / `CLR_IC` (data/instruction cache clear),
  `CLR_DTSB` / `CLR_ITSB` (data/instruction translation shadow-bank clear — the
  MMS TLB shadows), `TRAP_ARM` [D].

### 4. Fill/verify loop (FILL_CC / ZERO_INSTR, CS 014542-014551) [D]

A counted loop (SC14 from BM15 = 0x2000 down to 0) that pokes `D,SPEC,MIB` twice,
issues `LOADLA` and `D,SPEC,CC` — filling the cache/control array line by line.
Modeled as no-op sinks; the loop still executes for real (the emulator runs all
~8192 iterations, which is why the boot test budget is 200k ticks).

### 5. System-parameter and process-zero setup (CS 014552-014563) [D]

`ADR_SYSPAR` (SRF 0x406), three descending `RF1D` writes, `ADR_ASTBAD` +
`ASTS_BADAP1` (first ACCP exchange — see stage 7), `ADR_PROC0`, `SYS_READ`,
`SYS_DATAF`, `WIP_PGU` (loads the PGU/working-set constant 3).

### 6. MMS base-register programming (INIT_SAM_1/3, CS 014564-014573) [V code path, D semantics]

Sanity-checks the constants read in stage 5 (zero =&gt; branch to `CPU_UNAVA1` /
`CPU_UNAVA2` which record unavailability codes 0o211/0o212 [D]), then:

```
MM,PUWP := 3      (WIP_PGU constant)   - page-unit working pointer [D]
MM,PSTP := 2      (PSTBASE constant)   - physical segment table pointer [D]
```

These are the two MMS base registers the ND-500 line uses for address
translation (PSTP is the Physical Segment Table Pointer in the ND-500 reference
model). The emulator currently latches them in the identity-MMS register bank.

### 7. ACCP interrogation and CPUPAR report (CPU_READ, CS 017130-) [V]

The boot performs a command/response conversation with the ACCP over the Access
Module (AIB/AOB with the AOBF/AIBF flags). Observed traffic, validated in
`BootTests` against the stub controller:

| Direction | Value | Meaning |
|---|---|---|
| CPU -&gt; ACCP | `2` | ASTS_BADAP command — reply is THREE words (status words) [V count, D meaning] |
| CPU -&gt; ACCP | `1` | Second interrogation command, three-word reply [V count, OPEN meaning] |
| CPU -&gt; ACCP | `3` | Third command, one-word reply [V count, OPEN meaning] |
| CPU -&gt; ACCP | `0x8030` | SOMB — start of multibyte frame [V] |
| CPU -&gt; ACCP | `04 06 83 01 00` | Frame header/parameters [V values, D layout] |
| CPU -&gt; ACCP | `0x38` | **The baked CPU model byte** (control-store word 7 low byte, read back through the EXUC constant trick) [V] |
| CPU -&gt; ACCP | `0x0B 0xD3` | Frame trailer bytes [V values, OPEN meaning] |
| CPU -&gt; ACCP | `0x8020` | EOMB — end of multibyte frame [V] |

The command protocol shape [V]: `ACCP_RDYW` waits for AIBF clear (`ACCP_WAITO`),
sets MOD bit 0o27 during the exchange, writes the command through `ACCP_WRITE`,
waits for consumption, clears the MOD bit, then `ACCP_WAITI` polls AFLAG until
AOBF sets. Each reply word is fetched by `ACCP_READ` (poll AOBF, read AOB).
**Multi-word replies have no intervening command** — the ACCP refills AOB as soon
as the microprogram's read clears AOBF. This is why the Access Module exposes an
`OnAobRead` event: the controller tops up the buffer on consumption.

### 8. Mailbox activation and park (INIT_SAM_4, CS 014574-014605) [V]

Reads the `START_MESS` constant (0x2000 — the image-fixed mailbox global header
base), `PRNOWR`, `UNLOCK_QUE` (unlocks the message queue), and jumps to **IDLE**
at CS `024670` (0x29B8) — the mailbox poll loop where the CPU spends its life
waiting for doorbells. Boot complete.

## Emulator support added for boot (2026-07-20)

- `A,MIC,CNT32` / `D,MIC,CNT32` (select 135): free-running counter register.
- `A,MIC,MISTS` / `D,MIC,MISTS` (select 128): internal status register.
- `AccessModule.OnAobRead` event + stub top-up delivery for multi-word replies.

## Open items

- Meaning of interrogation commands 1 and 3 and the reply word layout [OPEN] —
  needs the ACCP 68000 firmware side or the ND-05.020.01 ACCP chapter.
- `MM,PUWP` / `MM,PSTP` real translation semantics [D] — wired as latches only;
  the MMS translation model is the next milestone (cross-check against the
  nd500x C emulator's PST/PTE walker).
- Frame trailer bytes `0x0B 0xD3` [OPEN] (length/checksum candidates).
