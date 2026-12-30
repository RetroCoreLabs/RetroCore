Break when a CPU register changes, matches a value, or has a specific bit flip. A register
watch is delivered through the standard data-breakpoint flow (registers are DAP variables):

1. `dataBreakpointInfo` with the register `Name` (e.g. `USP`) → the server returns a
   `reg:USP` dataId.
2. `setDataBreakpoints` with that dataId and an optional `condition` string.

The condition is parsed **server-side** (single source of truth — CLI and GUI clients just
pass the string through). Grammar:

| Condition | Meaning |
|---|---|
| *(empty)* | break on any change to the register |
| `== 0x50000204` | break when the value equals (also `!=`, `<`, `>`, `<=`, `>=`) |
| `& 0xFF == 0x42` | masked value match |
| `bit 27 -> 1` | break when bit 27 goes 0→1 (also `set`) |
| `bit 27 -> 0` | break when bit 27 goes 1→0 (also `clear`) |
| `bit 27 changed` | break on either edge of bit 27 (also bare `bit 27`) |

Semantics: value-match fires on the **edge into** the matching state (it won't re-fire while
the condition stays true); the baseline is primed when the watch is armed, so a change on the
very first executed instruction is caught. Sampling happens at the instruction boundary inside
`CpuBase.CheckBreakpointAndHaltIfHit` — when no register watch is armed it costs a single
predicted-false bool test, so the no-debugger hot path is unchanged. Firing emits a `stopped`
event with reason `dataBreakpoint` carrying the armed watch id.

Example (the original motivating case — break when `USP` becomes `0x50000204`):

```
USP == 0x50000204      # via the GUI "Break when value…" or CLI: watch reg:USP == 0x50000204
USP bit 27 -> 1        # via the GUI "Break on bit…" or CLI: watch reg:USP bit 27 -> 1
```
