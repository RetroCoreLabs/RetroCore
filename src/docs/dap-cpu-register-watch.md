Break when a CPU register changes, matches a value, or has a specific bit flip. This is
provided by `CpuBase` for every CPU — no per-CPU code. A register watch rides on the standard
data-breakpoint flow (registers are DAP variables):

1. `dataBreakpointInfo` with the register `Name` (e.g. `A`) → the server returns a `reg:A` dataId.
2. `setDataBreakpoints` with that dataId and an optional `condition`.

The condition is parsed server-side (single source of truth). Grammar:

| Condition | Meaning |
|---|---|
| *(empty)* | break on any change to the register |
| `== 0x42` | break when the value equals (also `!=`, `<`, `>`, `<=`, `>=`) |
| `& 0xF0 == 0x40` | masked value match |
| `bit 7 -> 1` | break when bit 7 goes 0→1 (also `set`) |
| `bit 7 -> 0` | break when bit 7 goes 1→0 (also `clear`) |
| `bit 7 changed` | break on either edge of bit 7 |

Value-match fires on the edge into the matching state; the baseline is primed when the watch is
armed. Sampling is at the instruction boundary in `CpuBase.CheckBreakpointAndHaltIfHit` — when no
register watch is armed it costs a single predicted-false bool test, so the no-debugger hot path
is unchanged. Firing emits a `stopped` event with reason `dataBreakpoint` and the armed watch id.

CLI: `watch reg:A == 0x42` / `watch reg:A bit 7 -> 1`. GUI: right-click the register →
Register watch… (value editor + clickable bit grid).
