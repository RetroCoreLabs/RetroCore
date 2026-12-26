# Am7990 LANCE — RetroCore vs MAME functional-correctness audit

**Full path:** `E:\Dev\Repos\Ronny\RetroCore\src\docs\lance-mame-comparison.md`
**Date:** 2026-05-27
**Our impl:** `src\Chips\RetroCore.Chips.Amd\src\Am7990Lance.cs` (+ `Am7990Enums.cs`)
**MAME reference:** `E:\Dev\Emulators\mame\src\devices\machine\am79c90.cpp` / `.h` (`am7990_device_base`)
**Driver oracle (the actual Sun-3 consumer):** NetBSD `sys\dev\ic\lance.c` + `am7990.c` at `E:\Dev\Emulators\os\netbsd`

## Verdict

Our `Am7990Lance` is a faithful, near-line-for-line port of MAME's
`am7990_device_base` and is **functionally correct for the Sun-3 big-endian
use case**. The two highest-risk areas are confirmed correct:

- **CSR0 write-1-to-clear** of the interrupt/error bits matches MAME exactly
  (`Am7990Lance.cs:633` vs `am79c90.cpp:578`).
- **BSWP big-endian DMA byte ordering** (Sun-3-critical) is **byte-identical**
  to MAME (`Lance.cs:1413-1497` vs `cpp:741-828`).

A LANCE-comparison agent produced a 12-row divergence list. After investigating
the two it ranked highest **against the actual SunOS/Sun-3 driver source**, both
resolved **in favour of our implementation** — i.e. blindly "matching MAME"
would have introduced regressions. Details below.

## Investigated — our behaviour is correct; MAME diverges (do NOT change)

### 1. LADRF multicast hash bit orientation — OUR CODE IS CORRECT
- Ours (`Lance.cs:~1230`): index = `crc >> 26`.
- MAME (`cpp:857`): index = `63 - (crc >> 26)` — with an **identical** 64-bit
  filter assembly (`cpp:719` == `Lance.cs:725-728`).
- Driver oracle — NetBSD `lance.c:lance_setladrf` (599-605), used by the Sun-3
  `le`/am7990 driver:
  ```c
  crc = ether_crc32_le(addr, 6);    // standard reflected CRC-32 == our Crc32
  crc >>= 26;                         // 0..63
  af[crc >> 4] |= 1 << (crc & 0xf);  // SETS linear bit (crc>>26)
  ```
  The driver **sets** the bit our chip **checks** (`crc>>26`). MAME checks the
  opposite bit (`63-x`) under the same filter layout, so MAME diverges from the
  real driver. **Verdict: keep `crc>>26`.** Verified the CRC matches too — our
  `Crc32` (poly `0xEDB88320`, init `0xFFFFFFFF`, final `~`) == MAME
  `crc32_creator::simple` == NetBSD `ether_crc32_le`.
- Locked in by the (non-tautological) test
  `AddressFilter_LADRF_Hash_AcceptsMatching_RejectsNonMatching` — a `63-x` chip
  fails it. Comment added citing the driver.

### 2. TX polling model — OUR DEMAND-POLL IS SUFFICIENT
- Ours: poll the TX ring only on TDMD/STRT (`_txPollPending`, `Lance.cs:418-431`).
- MAME: also runs a continuous 1600µs autonomous TX poll (`cpp:88-89`).
- Driver oracle — NetBSD `am7990.c:am7990_start` writes `CSR0 = INEA|TDMD`
  after queueing **every** transmit descriptor (am7990.c:~524). So a demand poll
  always fires; TX cannot stall for the Sun-3. MAME's periodic poll is a
  non-required superset (covers hypothetical drivers that set OWN without TDMD).
  **Verdict: keep demand-poll.** Comment added documenting the trigger that
  would justify adding the periodic poll.

## Confirmed-correct (matches MAME) — selected

| Area | Citation |
|---|---|
| RAP mask to 2 bits | `Lance.cs:526` vs `cpp:699` |
| CSR0 W1C clear mask (BABL/CERR/MISS/MERR/RINT/TINT/IDON) | `Lance.cs:633` vs `cpp:578` |
| STOP priority + device reset | `Lance.cs:622-630` vs `cpp:570-575` |
| ERR/INTR derivation | `Lance.cs:675-685` vs `cpp:660-670` |
| INIT requires STOP; sets IDON/INIT | `Lance.cs:638-650` vs `cpp:581-597` |
| Init-block field layout (mode/PADR/LADRF/RDRA/TDRA, LE words) | `Lance.cs:714-736` vs `cpp:712-724` |
| BSWP big-endian DMA | `Lance.cs:1413-1497` vs `cpp:741-828` |
| TX walk / OWN / chaining / BUFF\|UFLO / babble | `Lance.cs:867-941` vs `cpp:351-442` |
| RX walk / OWN / STP/ENP / OFLO / MISS | `Lance.cs:1046-1149` vs `cpp:178-309` |
| Interrupt edge (INEA-gated assert/deassert) | `Lance.cs:1251-1297` vs `cpp:132-155` |
| Ring-mask wrap (`(1<<n)-1` ≡ MAME `~(1<<n)` for power-of-two sizes) | verified equivalent |

## Intentional divergences (correct for our FCS-stripping backend — documented, NOT changed)

These are deliberate adaptations: our network backends deliver/expect frames
**without** the 4-byte Ethernet FCS, whereas MAME carries the FCS. Reverting
them to "match MAME" would break the Sun-3 `le` driver, which is coded around
the FCS-stripped convention.

| # | Divergence | Why kept |
|---|---|---|
| 3 | RX CRC/FCS check skipped (never sets RMD1.CRC) | Backends strip FCS; there is no FCS to validate. |
| 5 | RX MCNT write-back is `+4` | SunOS `if_le.c` subtracts 4 (the FCS it assumes is present). Matches the driver, not MAME. |
| — | TX FCS append gated by `!DTCR` only | Backend appends/handles FCS; Am7990 ADD_FCS bit (C-LANCE only) is irrelevant to NMOS Sun-3. |

## Open low-priority items (NOT applied — would need care / risk regressions)

| # | Item | Why not applied now |
|---|---|---|
| 2 | Runt discard | MAME drops `length < 64` (incl. FCS). Our frames are FCS-stripped, so the equivalent threshold is `< 60`; applying MAME's literal `< 64` would drop valid 60-byte frames. Low value; leave until a guest needs it. |
| 4 | CSR1/2/3 read while running | MAME returns bus-float; we return the live latch. Harmless (SunOS doesn't read these while running) and arguably more useful for debugging. |
| 6/7 | Loopback length validation (8..32) / buffer size | Internal-loopback diagnostic path. Could matter for the Sun-3 PROM loopback POST; revisit if that POST misbehaves. |
| 11 | C-LANCE CSR3 interrupt-mask bits in `CheckInterrupts` | Dead on Am7990 (CSR3 masked to `0x0007`), already commented "Am7990 masks always 0". Behaviour-neutral. |

## Cannot-verify without runtime
- Definitive proof of LADRF orientation would be a SunOS multi-user multicast
  join (e.g. NIS / IP multicast) — but the driver-source evidence above is
  strong and our test locks the driver convention in.
- That `initialized` (ours) and MAME `m_idon` never desync across an
  INIT→STOP-without-clear→INIT sequence.

## Changes made by this audit (all non-behavioural)
- `Am7990Lance.cs`: citation comments on the LADRF check and the TX-poll site
  recording the driver-verified rationale.
- `Am7990LanceTests.cs`: comment on the LADRF test explaining it locks in the
  driver (`crc>>26`) orientation and guards against a MAME-style `63-x` change.
- This document.

No emulation behaviour was changed: the audit's headline "fixes" were verified
to be either already-correct (LADRF, TX-poll) or intentional backend
adaptations (FCS handling). Amd tests: 55 pass / 4 pre-existing skips.
