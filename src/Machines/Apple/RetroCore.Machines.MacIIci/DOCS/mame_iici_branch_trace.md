# MAME IIci branch-direction reference trace

**Goal:** settle, on a *real* IIci (MAME), the two fork directions our boot turns
on — the PA0 gate at `0x408411B0` and the USP-bit27 gate at `0x40842E7C` — and
whether MAME ever reaches the SCC monitor.

**Oracle:** MAME 0.244 `maciici` at `F:\Prog\Mame_0244` with the `368CADFE` ROM
split into its 4 chips (see the `reference_mame_maciici_oracle` note). The 68030
executes in the upper ROM mirror, so the live PCs below match ours exactly
(`0x408xxxxx`).

Run:
```
mame64 maciici -debug -debugscript iici_branch.txt
```

## iici_branch.txt (adapt register/read syntax to your MAME build)

```
; --- PA0 gate (0x411B0): does MAME take BNE to 0x411E0, or fall through to 0x411B8? ---
bpset 0x408411b0,1,{printf "PA0 gate: VIA1 PortA(0x50F01E00) = %02X (PA0=%d)\n", b@0x50f01e00, b@0x50f01e00 & 1; g}
bpset 0x408411e0,1,{printf "  -> took 0x411E0 (PA0=1: cache + ROM-checksum 0x44690 path)\n"; g}
bpset 0x408411b8,1,{printf "  -> took 0x411B8 (PA0=0: display/test path)\n"; g}

; --- ROM checksum result (0x411FC): D6==0 = pass ---
bpset 0x408411fc,1,{printf "ROM checksum result: D6 = %08X (%s)\n", d6, d6==0 ? "PASS" : "FAIL"; g}

; --- USP-bit27 monitor gate (0x42E7C) ---
bpset 0x40842e7c,1,{printf "USP-bit27 gate: USP = %08X (bit27=%d)\n", usp, (usp >> 27) & 1; g}
bpset 0x40842e8a,1,{printf "  -> USP bit27 CLEAR -> SCC-init -> MONITOR\n"; g}
bpset 0x408416c0,1,{printf "  -> USP bit27 SET -> normal ROM-scan continuation\n"; g}

; --- terminal: did MAME reach the monitor at all? ---
bpset 0x40842aa4,1,{printf "*** MAME reached the SCC Test-Manager monitor (0x42AA4) ***\n"; g}
```

## What each outcome means

| MAME observation | Conclusion |
|---|---|
| `0x411B0`: PortA bit0 = **0** (falls through to `0x411B8`) | our strap `0xC7` is wrong; PA0 should read **0** here (decode/strap bug). Fix the producer; do NOT just force `0xC6`. |
| `0x411B0`: PortA bit0 = **1** (takes `0x411E0`), checksum **PASS**, and MAME **never** hits `0x42AA4` | PA0=1 is correct; MAME **does not reach** `0x42E76` on the boot path → the divergence is a chip read **between `0x41202` and `0x42E76`** that we get wrong (our boot wrongly enters the test-manager). This is the bug to hunt. |
| `0x42E7C`: MAME USP bit27 = **1** | MAME selected a bit-17 descriptor (a path we don't take) → trace back to the descriptor/box-ID source. |
| MAME **does** reach `0x42AA4` | the monitor is expected with no boot device / headless — then our problem is elsewhere (unlikely given MAME boots to desktop). |

## Notes / caveats
- `b@addr` / `d@addr` and the register names (`d6`, `usp`) follow MAME's standard
  68k debugger expression syntax; if your build differs, adjust (e.g. `usp` may
  need `m68k.usp` or a `state` query). Memory reads through `0x50F01E00` may be
  side-effecting via the VIA — prefer a non-side-effecting read form if available.
- We (RetroCore side) can live-trace the same PCs with `PA0=1` on demand to
  confirm whatever you find, and diff branch-for-branch from `0x41202`.
