# Wiring `MicroStateTrace` into `CpuND5000UC.Tick()` — the two hunks, kept here on purpose

**Why this file exists.** `MicroStateTrace.cs` and `MicroStateTraceTests.cs` are complete and green
(5 tests), but they need two small hunks in `CpuND5000UC.cs` to compile, and **that file could not be
committed on 2026-08-24**: it carried 11 changed hunks of which only 2 were mine — the other 9 belong
to another session working in the same tree. Staging it would have swept their unfinished work into
my commit, which the project's shared-tree rule forbids.

So the two hunks are written out here in full. If they are ever lost (a `git checkout` of
`CpuND5000UC.cs` by the other session would take them silently), they can be re-applied in a minute
without re-deriving anything. **Delete this file once the wiring is committed.**

---

## Hunk 1 — the field, immediately BEFORE the `/// <summary>` block of `Tick()`

Place it after the `DataResolveLog` declaration and before Tick's own doc comment. **Do not insert it
between Tick's doc comment and Tick itself** — that detaches the comment and the build fails with
CS1591 (missing XML comment on a public member). That mistake was made once already.

```csharp
        /// <summary>
        /// Optional microword-by-microword state-change trace. Null (the default) means no tracing
        /// and costs one null test per Tick. See <see cref="MicroStateTrace"/> for what it records
        /// and - just as important - what it does NOT record.
        /// </summary>
        public MicroStateTrace? StateTrace;
```

## Hunk 2 — capture the before-image, at the TOP of `Tick()`

Immediately after the `if (State.Stopped != 0) { return; }` guard, before any other work in Tick:

```csharp
            // Capture the before-image for the state trace. Taken AFTER the stopped-check so a halted
            // CPU produces no lines, and BEFORE any of this Tick's own work so nothing is missed.
            int traceCs = State.Mpc;
            if (StateTrace != null)
            {
                StateTrace.Begin(this);
            }
```

## Hunk 3 — emit the line, at the END of `Tick()`

Immediately before the closing `State.Mpc = next;` of `Tick()` (the sequencer has chosen `next` by
then, which is what lets the trace show where control actually goes):

```csharp
            // Emit the state-change line for the word that just ran, now that the sequencer has
            // chosen the next address (so the trace shows where control actually goes).
            if (StateTrace != null)
            {
                StateTrace.End(this, traceCs, in word, next);
            }
```

---

## Verifying after re-applying

```
dotnet test src/CPU/RetroCore.CPU.Microcode.ND5000UC/tests/RetroCore.CPU.Microcode.ND5000UC.Tests.csproj \
  -p:UseSharedCompilation=false --filter "FullyQualifiedName~MicroStateTrace"
```
Expect **5 passed**. One of them (`Trace_DoesNotChangeExecution`) asserts the CPU ends in an identical
state traced vs untraced — if that fails, the hunks are in the wrong place.
