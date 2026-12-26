# Unresolved Analysis — Mac IIci ROM

---

## SCC monitor

| Item | Location | Notes |
|------|----------|-------|
| D7 bit 21 | `*B` handler @ `0x42B5C` | Set/cleared around bus-related command; purpose unknown |
| D7 bit 22 set path | Upstream of monitor | Documented as used for VIA1 T2 timeout; **who sets it?** |
| Per-command handlers | `0x42B3C`..`0x42D68` | Many handler entry points fall inside Ghidra mixed code/data; need `clear_listing` + function recreate per handler |
| `*D` dump format | `0x42B74` | Strings `HDSD` / `HDSDm` embedded; exact output format not fully traced |
| Binary TechStep packets | — | **No evidence** in `SCC_Monitor_ParseReceivedByte` path; may exist elsewhere in ROM |
| `*L` command | `0x42B3C` | 4 hex args; likely logic-board query — handler not fully decoded |

---

## POST / boot

| Item | Location | Notes |
|------|----------|-------|
| Failing `0xFDxx` descriptor | `POST_DispatchTests` re-entry | Which test sets D2 after `POST_NormalBootEntry` returns — **blocks Phase 4 in emulator** |
| `FUN_40044690` | `0x44690` | Primary chip-init dispatcher (Phase 4.8) |
| Legacy `0x50F00000` vs `0x50000000` | Chip pointer tables | IIci has no I/O mirroring; POST_Test01 classifies model |

---

## Hardware MMIO

| Address | Issue |
|---------|-------|
| `0x50F00000` | ROM tables use legacy alias; real IIci VIA1 at `0x50000000` per macemu reference |
| RBV | `0x50026000` vs stale `0x50F24000` in shared ROM sources |

See `MMIO_MAP.md` and `EMULATOR_MISMATCHES.md`.
