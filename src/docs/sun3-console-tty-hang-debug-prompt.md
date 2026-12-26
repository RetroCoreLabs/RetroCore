# [RESOLVED 2026-05-27] Prompt: Debug Sun-3 keyboard-dies-after-console.show/console.hide

> ## STATUS: RESOLVED — DO NOT USE THIS PROMPT AS AN OPEN BUG BRIEFING
>
> Root cause fixed in commit **`f8fa5da29`** ("Sun-3: fix Z8530 RR2
> no-interrupt-pending code -> stops IPL-6 keyboard storm"). The
> `Z8530SCC.ReadRegister2` path was returning the WR2 vector modified by
> the "Ch B Tx Buffer Empty" status code (000) when NO interrupt was
> pending — SunOS read that as a real Tx-empty interrupt and entered an
> IPL-6 storm that masked subsequent keyboard receive interrupts. The
> fix returns the "special receive / no interrupt pending" status code
> (011) when nothing is pending, and `Sun3Machine.OnCpuInterruptAcknowledged`
> no longer fabricates a console `InterruptAck` (Sun-3 IPL-6 is
> autovectored, not IACK-driven).
>
> **Regression guard:** `Z8530SCCTests.ReadRR2_OnChannelB_NoInterruptPending_ReturnsSpecialReceiveNullCode`
> in `src\Chips\RetroCore.Chips.Zilog\tests\`.
>
> **Status anchors:**
> - `src\Machines\Sun\RetroCore.Machines.Sun3\TODO.md` (status fence)
>   — "blocker: none for keyboard at multi-user (keyboard input verified
>   reaching guest at `login:`, 2026-05-27)".
> - `src\PORT-STATUS.md` Sun-3 entry — same line.
> - `Sun3MachineInputTests` 10/10 passing.
>
> **Only remaining keyboard TODO:** F11 / Stop-A (L1-A) — a missing NMI-key
> feature, not a regression.
>
> The original briefing below is kept as historical context for the
> investigation methodology; do not treat it as an active bug.

---

> **You are NOT to start patching code when you read this. Your first job
> is to read §1-§3, then either (a) request the empirical repro data
> described in §6 from the user, or (b) propose ONE specific investigation
> with file:line citations, and wait for approval. Do not speculate-then-fix.**

---

## 0. Hard rules (CLAUDE.md — non-negotiable)

Read `E:\Dev\Repos\Ronny\RetroCore\CLAUDE.md` and
`C:\Users\ronny\.claude\CLAUDE.md` before touching anything.
Summary of the rules that bit the previous LLM most:

- **Absolute honesty.** When you don't know something, say "I don't know"
  — don't fill the gap with plausible-sounding explanations. Don't hedge
  with "likely" or "probably" to disguise a guess as knowledge. The
  previous LLM burned a long session chasing a wrong "IRQ-storm" theory
  because it speculated instead of saying "I don't know" and asking for
  data.
- **No LINQ, no `foreach`, no `async/await/Task/ValueTask`, no
  `Silk.NET`, no `Microsoft.Extensions.Logging`.** Use `Logger.Log` (the
  project's own logger).
- **No `event Action<...>`** — declare named delegates.
- **C# member ordering**: fields → constants → delegates → events → ctors
  → properties → public methods → protected → internal → private → nested.
- **XML doc comments on every public type/member; inline `//` on
  non-obvious lines.** (Overrides "default to no comments".)
- **Always full paths** for every file referenced or created
  (especially `.md`).
- **Never modify existing unit tests to make code changes pass.** If
  tests fail, the code is wrong.
- **Never mention Claude / AI / "co-authored-by" in git commits.**
- **Only fix the new NuGet (`Nuget\RetroCoreLabs.*\` and `Nuget\Tools\*`).
  Do not touch `Emulated.*` legacy.**
- **No test programs outside the unit-test projects.** No scratch console
  apps.
- **Always run `dotnet build` and the relevant `dotnet test` before
  declaring done.** Compilation success ≠ feature success.
- **Always refresh the Sun-3 disk image before asking the user to test.**
  Copy from the read-only master at
  `C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\Sun3\Media\Disks\org\HD0.sun360.sunos-4-1-1.img`
  into the working copy at
  `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Sun\RetroCore.Machines.Sun3\test-fixtures\HD0.sun360.sunos-4-1-1.img`.
  **Never touch the `\org\` master — it is read-only and exists only to
  re-copy after working-copy corruption.** SCSI write path can corrupt
  the working copy.
- **No assumptions — when in doubt, ASK.**

---

## 1. The bug — symptom

After this sequence in the retrocore-cli SDL2 host running a Sun-3/60 booted
to SunOS 4.1.1 multi-user `login:` prompt:

1. **`console.show ttya`** (or `console.show`, defaults to ttya).
2. User types a few characters at the VT100 view (those characters go
   into ttya RX FIFO).
3. **`console.hide`** — the VT100 renderer detaches, the framebuffer
   should return.

After step 3 the user reports:

- **The Sun keyboard no longer accepts input.** Typing at the bwtwo
  framebuffer login prompt does nothing.
- **F12 (the CLI overlay toggle) responds *very* slowly.** The host's
  event loop feels starved.

Both symptoms appear together. Neither was present before the
`console.show / console.hide` cycle.

---

## 2. What has already been ruled out (do NOT re-investigate these)

The previous session wrote a definitive diagnostic test
(`Sun3_60_ConsoleTtyaRxStormDiagnosticTests.cs`) that boots the machine
to multi-user, then injects 5 bytes ("root\n") into the ttya RX FIFO
directly via `TryQueueReceiveData(channelA: true, b)` and runs 200 M
instructions post-injection.

Results — **all verified empirically, not just by reading code**:

| Hypothesis | Status | Evidence |
|---|---|---|
| Chip fires RX-IRQ despite WR1 RIE=0 | RULED OUT | At multi-user, ttya WR1 = `0x00` (RIE disabled). Post-injection IRQ rise count = 0. |
| Chip keeps RR3 asserted after FIFO drain | RULED OUT | `Z8530SCC.cs:418-425` clears `RR3.ChannelX_Rx` when FIFO drains; `Channel.cs:178-192` pops and clears `RR0.RxCharAvail`. |
| Vt100Renderer leaves subscriptions on Detach | RULED OUT | `Vt100Renderer.cs:96-98` unsubscribes both `OnByteOutput` and `OnBytesOutput`, nulls `_attached`. |
| Sdl2FramebufferBlitter thrashes textures | RULED OUT | One destroy+recreate per surface change at most; texture is reused on subsequent frames. |
| Render loop picks wrong surface after hide | RULED OUT | `Program.cs:903-907`: when `consoleSurface=null` after hide, falls to framebuffer path cleanly. |
| ConsoleAutoAttach holds stale state after hide | RULED OUT | `HideConsole() → DetachRenderer()` nulls both `_renderer` and `_console`. |
| Old `PrimaryConsole` double-routing bug | FIXED THIS SESSION | The KEYDOWN / KEYUP / TEXTINPUT handlers in retrocore-cli `Program.cs` now route exclusively (console XOR keyboard, never both). |

**SunOS source confirmed by reading sundev/zs_async.c / zs_common.c**:
when a channel has no driver attached, SunOS either disables RIE (so
RX bytes silently pile up) or runs `zsnull_intr` which reads and
discards `zscc_data` per byte. So **storm-via-typing-at-unattended-ttya
is impossible on real hardware AND on our chip**. The cause is somewhere
else.

If your investigation re-derives any of the above as the root cause, you
are wrong. The empirical test refutes it. Re-read §2.

---

## 3. Confirmed environment

- **Machine**: `Sun3Machine.cs` ID = `sun3`, default variant `60`
  (Sun-3/60, MC68020 16.67 MHz, 24 MB RAM, IDPROM 0x17, bwtwo
  framebuffer at PA `0xFF000000`).
- **Guest**: SunOS 4.1.1 booted to multi-user (`login:` prompt visible
  on bwtwo, hostname `italy`). This is the same kernel + disk image
  combination that works in the legacy emulator
  (`Emulated.Machines.Sun.Sun3.MachineSun3`) without issue.
- **Host**: `src\Apps\RetroCore.Cli` (SDL2 + Cli framework). Recent
  fixes in this session:
  - Exclusive keyboard XOR console routing in the three SDL event handlers.
  - `CliIntegrationBootstrap.cs:201` now pre-registers
    `MachineCommandModule` with `IMachineRunControl` so
    `machine.create` actually pauses.
- **Disk image**: 1 GiB working copy at
  `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Sun\RetroCore.Machines.Sun3\test-fixtures\HD0.sun360.sunos-4-1-1.img`
  — read-only master at
  `C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\Sun3\Media\Disks\org\HD0.sun360.sunos-4-1-1.img`.
- **Working directory for the SDL runner**: it resolves relative paths
  against `E:\Dev\Repos\Ronny\RetroCore\src\Apps\RetroCore.Cli`, **not**
  against the machine package. Use absolute paths when mounting.

---

## 3.5 Boot recipe (do this EXACTLY)

### Step 3.5.1 — refresh the working disk image from the read-only master

**ALWAYS DO THIS FIRST**, before every manual boot test and before every
session you ask Ronny to test in. The Sun-3 SCSI write path can corrupt
the working copy; a stale corrupted disk wastes Ronny's time.

**Read-only master (NEVER write to this, NEVER mount this):**

```
C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\Sun3\Media\Disks\org\HD0.sun360.sunos-4-1-1.img
```

**Working copy (this is what gets mounted, this is what gets corrupted):**

```
E:\Dev\Repos\Ronny\RetroCore\src\Machines\Sun\RetroCore.Machines.Sun3\test-fixtures\HD0.sun360.sunos-4-1-1.img
```

**PowerShell refresh command** (this is Windows; do not use bash `cp` — see
`CLAUDE.md`):

```powershell
Copy-Item -Force `
  "C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\Sun3\Media\Disks\org\HD0.sun360.sunos-4-1-1.img" `
  "E:\Dev\Repos\Ronny\RetroCore\src\Machines\Sun\RetroCore.Machines.Sun3\test-fixtures\HD0.sun360.sunos-4-1-1.img"
```

If you have git-bash available and prefer it:

```bash
cp -f \
  "/c/Users/ronny/OneDrive/Documents/RetroCore/Machines/Sun3/Media/Disks/org/HD0.sun360.sunos-4-1-1.img" \
  "/e/Dev/Repos/Ronny/RetroCore/src/Machines/Sun/RetroCore.Machines.Sun3/test-fixtures/HD0.sun360.sunos-4-1-1.img"
```

The image is 1 GiB; the copy takes ~5-15 seconds on a local SSD. Verify
the timestamp on the working copy matches "just now" before you proceed.

The working copy is gitignored — it lives in the repo tree but is NOT
checked in. The `\org\` master lives in OneDrive and is the only
authoritative source.

### Step 3.5.2 — start retrocore-cli

From an OS shell:

```powershell
cd E:\Dev\Repos\Ronny\RetroCore\src\Apps\RetroCore.Cli
dotnet run
```

(Or build once and run the binary from `bin\Debug\net9.0\`.) The window
opens with "Press F12 to open the CLI." in the centre.

### Step 3.5.3 — boot Sun-3 from SCSI

Press `F12` to open the CLI overlay, then **one** of these two flows:

**Flow A — mount inline at start (one command):**

```text
cli> machine.start sun3 --args "--hdd=0=E:\Dev\Repos\Ronny\RetroCore\src\Machines\Sun\RetroCore.Machines.Sun3\test-fixtures\HD0.sun360.sunos-4-1-1.img"
```

Important details:
- The path **MUST be absolute**. The CLI host resolves relative paths
  against `src\Apps\RetroCore.Cli\`, not against the Sun-3 package, so
  `test-fixtures\...` would resolve wrong.
- The legacy form is **`--hdd=UNIT=path`** — unit `0` is the SCSI boot
  disk. A bare `--hdd=path` (no unit) is silently dropped by
  `StorageArgParser.TryParseLegacyFlag` (no `=` after the prefix →
  returns false → ignored → machine starts with no disk).
- The `--hdd=…` flag **MUST** live inside `--args "…"` — `machine.start`
  itself only recognises `--args`; a bare `--hdd=` at the `machine.start`
  level is dropped by the option parser.

**Flow B — attach paused, mount, then run (preferred for debugging):**

```text
cli> machine.create sun3
cli> machine.mount hdd E:\Dev\Repos\Ronny\RetroCore\src\Machines\Sun\RetroCore.Machines.Sun3\test-fixtures\HD0.sun360.sunos-4-1-1.img 0
cli> machine.slots
cli> machine.run
```

`machine.create` keeps the CPU paused so the mount lands before the PROM
runs. `machine.slots` shows the mount table — verify `hdd 0 …
mounted (rw) … 1,073,741,824 B` before `machine.run`.

`machine.create` requires the host to have an `IMachineRunControl`
registered. retrocore-cli registers one (`Program.cs:144-150` →
`DemoMachineRunControl`); the bootstrap was recently fixed at
`CliIntegrationBootstrap.cs:201` to pre-register `MachineCommandModule`
with the gate. If you see the warning
`this host doesn't expose a run-control gate`, the CPU will tick
before your mount — confirm the bootstrap fix is built into the binary
you are running.

### Step 3.5.4 — wait for multi-user `login:`

The boot takes ~30-90 seconds of wall time depending on host CPU. The
sequence:

1. Sun PROM banner → `MC68020 CPU, MC68881 FPU`, RAM count, etc.
2. SunOS kernel banner → `SunOS Release 4.1.1 …`, hostname `italy`.
3. `fsck` runs against the filesystems.
4. Multi-user init → typical Sun "starting daemons" lines.
5. `login:` prompt appears on the bwtwo framebuffer.

At this point typing should produce echoed characters at the `login:`
prompt — the keyboard SCC is wired and routing works. **This is the
known-good baseline.** Any deviation (no echo, screen black, kernel
panic) means the disk was corrupted or the build is broken; restart
from §3.5.1 with a fresh copy.

### Step 3.5.5 — reproduce the bug

Once at `login:`:

```text
cli> console.show ttya
```

Type a character at the VT100 view that appears. Then:

```text
cli> console.hide
```

Try to type at the (now restored) bwtwo `login:` prompt. Try `F12`.
Capture symptoms as listed in §6.

---

## 4. Architecture brief — what to know before debugging

- **Two SCCs.** `_sccConsole` (zs0) hosts ttya (channel A) + ttyb
  (channel B). `_sccKeyboard` (zs1) hosts the Sun keyboard (channel A) +
  the Sun mouse (channel B). Both share IPL 6 through the
  `Sun3InterruptRegister` aggregator.
- **Sun-3 keyboard path**: SDL key event → `Sun3Machine.KeyDown(HostKey)` →
  `SunKeyboardMapper.MapHostKeyToSun(...)` → Sun scancode byte →
  `_sccKeyboard.TryQueueReceiveData(channelA: true, scancode)` → RX FIFO
  → IRQ if WR1 RIE set → SunOS keyboard driver reads RR8.
- **Console (ttya) path**: SDL key event → if `console.show ttya` is
  active → `_ttya.TryWriteByte(b)` → `Z8530ChannelConsole` → SccConsole
  RX FIFO. When `console.hide`, this path becomes null and keystrokes
  flow to the keyboard path instead.
- **Renderer**: `Vt100Renderer` subscribes to ttya's `OnByteOutput` to
  render TX bytes. `console.show` attaches it; `console.hide` detaches
  it.
- **Dual-surface machines** (`IGraphicsMachine` + `IConsoleHost`) like
  Sun-3 do *not* auto-attach the console renderer at machine.start;
  `console.show` must be explicit.

---

## 5. The remaining suspects (hypotheses worth investigating)

The previous LLM listed these as the unexplored paths. **Do not
investigate them blindly — pick the one with the strongest empirical
backing once §6 data is in.**

| # | Suspect | Why it might matter |
|---|---|---|
| H1 | `SDL_StartTextInput` / `SDL_StopTextInput` state | If text input was stopped during the show/hide sequence and never re-started, `SDL_TEXTINPUT` events stop firing — printable chars never reach the keyboard SCC. But that wouldn't explain F12 slow. |
| H2 | `TerminalDisplay` framebuffer GC pressure / disposal | The Vt100Renderer wraps a `TerminalDisplay` (80×24 cells, 16×20 glyph each = 1280×480 ARGB buffer = ~2.5 MB). If `Detach` nulls the *renderer* but the inner `TerminalDisplay` lingers because nothing disposed it, that's not a hang — but it could affect GC cadence and stall frames intermittently. |
| H3 | `Sun3InterruptRegister` aggregator state | The aggregator combines IPL-6 from both SCCs. If `console.show` arms an event subscription that survives `console.hide` and keeps re-evaluating IPL state, the SDL render thread could be racing the CPU loop. |
| H4 | `Sun3Machine` key-state tracking | If `KeyDown` was called for a key while console.show was active (it should *not* have been — the new code routes exclusively), the keyboard SCC might think a key is held. But our exclusive routing means no `KeyDown` ever reached the keyboard chip during console.show. Verify by adding a one-shot counter. |
| H5 | The CPU is now stuck in a different ISR | The diagnostic test verified ttya doesn't storm. But maybe something *else* changed during console.show — e.g. the renderer's history replay subscribed to `OnByteOutput` and the unsubscribe order matters; or the Detach event is fired on the wrong thread. |
| H6 | SDL event-queue starvation from a per-frame allocation | `ConsoleAutoAttach.TickPaste()` runs every frame (retrocore-cli `Program.cs:764`). It should be no-op when `_pasteQueue` is empty, but verify. |
| H7 | Texture leak (despite §2 verdict). | The blitter destroys its prior `_texture` when dimensions change. But the renderer's `TerminalDisplay` also allocates its own ARGB buffer. Verify no SDL handle leak across show/hide cycles. |

Each of these is a *guess* until empirical data narrows it down.

---

## 6. **EMPIRICAL DATA TO REQUEST FROM RONNY BEFORE GUESSING**

Do NOT start patching code. Ask Ronny for these — in this exact order
so you don't have to round-trip:

1. **Repro confirmation**: does
   `machine.start sun3 --args "--hdd=0=<absolute path>"` →
   wait for multi-user `login:` → `console.show ttya` → type 1 character
   → `console.hide` → broken? **Or does it take more than 1 character
   to trigger?** Determinism gate.
2. **`console.stats` output** after the symptom appears. This reveals
   actual FIFO state: TX history, RX accepted/rejected, paste queue
   depth.
3. **Visual state on screen after `console.hide`**: is the bwtwo
   framebuffer back? Is the cursor blinking at the `login:` prompt? Or
   is the screen frozen on the last VT100 frame? Or black?
4. **Does `machine.reset` recover?** Answers: is the broken state in
   the host (renderer / SDL / aggregator) or in the guest (kernel ISR /
   chip)? If reset recovers, the guest is fine and we look at the host.
   If reset *also* hangs F12, the host is the hang.
5. **Does F12 eventually open the overlay**, or is it stuck forever?
   "Slow" is a clue; "never" is a different clue.
6. **Counter-test**: boot Sun-3 to login, **do not run `console.show`** at
   all, and just type at the login prompt. Does keyboard input work?
   (Establishes baseline — if even *that* now broken, my exclusive-routing
   fix this session introduced a regression and we look at
   `Program.cs:489-513` first.)
7. **Counter-test**: boot Sun-3 to login, `console.show ttya`, do NOT
   type anything, then `console.hide`. Does keyboard work afterward?
   (Tells you whether typing into ttya is the trigger, or just opening
   the renderer at all is.)

When you have those 7 data points, formulate one specific hypothesis
with file:line citation and propose either a code change or a further
diagnostic test before patching.

---

## 7. Tooling pointers

- **Add an NUnit test** if your hypothesis is testable headlessly. The
  fixture pattern is in
  `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Sun\RetroCore.Machines.Sun3\tests\Sun3_60_ConsoleTtyaRxStormDiagnosticTests.cs`.
  Boots to multi-user takes ~4.5 minutes.
- **Run a single test**:
  ```
  cd /e/Dev/Repos/Ronny/RetroCore/src/Machines/Sun/RetroCore.Machines.Sun3/tests
  dotnet test --no-build --filter "FullyQualifiedName~MyNewDiag" --logger "console;verbosity=detailed"
  ```
- **Diagnostic accessors already on `Z8530SCC`**: `DiagInterruptPendingByte`,
  `DiagChannelA_WR1`, `DiagChannelB_WR1`, `DiagChannelA_FifoCount`,
  `DiagChannelB_FifoCount`, `DiagWR9`, `IrqRiseTotalCount`,
  `IrqFallTotalCount`, `IrqRiseSourceCounts[4]`, `WriteDataCount_ChA`,
  `WriteDataCount_ChB`, `WriteDataHistogram_ChA[256]`,
  `DiagCheckIrqAlreadyAssertedCount`. Use these.
- **Inspecting host-side state at runtime**: there is currently no easy
  way short of adding a diagnostic command (e.g. `host.diag` in
  `retrocore-cli`). If you need one, justify it before adding — it counts
  as test infrastructure, not production code.

---

## 8. Files of interest

### Host (retrocore-cli)

- `E:\Dev\Repos\Ronny\RetroCore\src\Apps\RetroCore.Cli\Program.cs` —
  SDL event loop, KEYDOWN / KEYUP / TEXTINPUT routing (lines 476-585),
  `Render()` (line 877+), per-frame `TickPaste` (line 764).
- `E:\Dev\Repos\Ronny\RetroCore\src\Apps\RetroCore.Cli\ConsoleAutoAttach.cs`
  — `OnMachineAttached`, `ShowConsole`, `HideConsole`,
  `AttachRenderer`, `DetachRenderer`, `TickPaste`.
- `E:\Dev\Repos\Ronny\RetroCore\src\Apps\RetroCore.Cli\ConsoleCommandModule.cs`
  — the `console.show / hide / list / stats / paste / copy / attach / detach`
  commands.

### Chip + renderer

- `E:\Dev\Repos\Ronny\RetroCore\src\Chips\RetroCore.Chips.Zilog\src\SCC\Z8530\Z8530SCC.cs`
- `E:\Dev\Repos\Ronny\RetroCore\src\Chips\RetroCore.Chips.Zilog\src\SCC\Z8530\Channel.cs`
- `E:\Dev\Repos\Ronny\RetroCore\src\Chips\RetroCore.Chips.Terminal\src\Renderers\Vt100Renderer.cs`
- `E:\Dev\Repos\Ronny\RetroCore\src\Chips\RetroCore.Chips.Terminal\src\Terminals\TerminalDisplay.cs`
  (~2.5 MB ARGB buffer per renderer instance)

### Machine

- `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Sun\RetroCore.Machines.Sun3\src\Sun3Machine.cs`
  — `KeyDown` / `KeyUp` (input path), `IConsoleHost.PrimaryConsole`
  (= `_ttya`), `Sun3InterruptRegister` aggregator wiring, IPL-6
  ACK path.
- `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Sun\RetroCore.Machines.Sun3\src\Sun3InterruptRegister.cs`
  (or wherever the aggregator lives) — `SetSccKeyboardPending`,
  `SetSccConsolePending`, `OnIplChanged`, `NotifyCpuAcknowledged`.

### Reference

- `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Sun\RetroCore.Machines.Sun3\tests\Sun3_60_ConsoleTtyaRxStormDiagnosticTests.cs`
  — the empirical test that ruled out the chip-storm hypothesis. Read
  it for the harness pattern.
- `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Sun\RetroCore.Machines.Sun3\tests\Fixtures\Sun3TestFixtureFactory.cs`
  — how the test boots the machine.
- The legacy working emulator (do **not** modify it, only read for
  comparison): `E:\Dev\Repos\Ronny\RetroCore\Emulated.Machines\68K\` and
  the Sun-3 host code path. Tells you what *should* happen.

---

## 9. Acceptance criteria

Before declaring this fixed:

1. **Repro deterministically** at least 5 times in a row.
2. **A regression test exists** in the Sun-3 test project that exercises
   the console.show → type → console.hide → keyboard-input cycle. The
   test must FAIL on `master` before your fix, and PASS after. Cite it
   in the PR / commit.
3. **Root cause is named with file:line citations**, not "probably a
   GC pause" or "could be SDL". A named line of code or a named missing
   teardown.
4. **F12 responsiveness after the cycle is indistinguishable from
   before** in a manual repro.
5. **`Sun3_60_BootWithSunosImageTests.cs` and
   `Sun3_60_ConsoleTtyaRxStormDiagnosticTests.cs` still pass.**
6. **No existing test was modified** to make your fix pass.
7. **Build clean, `dotnet format` clean, PORT-STATUS in sync via
   `pwsh src\eng\scripts\sync-port-status.ps1`**.
8. **TODO.md + Nuget/MACHINES-STATUS.md updated** in the SAME commit
   as the fix.
9. **No mention of Claude / AI in the commit.**

---

## 9.5 Diagnostic instrumentation — keep while debugging, remove after fix

The codebase currently contains two TIERS of diagnostic code. Know which
is which before you touch anything.

### Tier A — KEEP (general-utility, zero-cost, permanent)

These were added during this debug session but are **general-purpose
SCC inspection hooks** that any future SCC investigation will want.
They expose internal state through read-only properties — zero impact
on the hot path, no allocations, no logging. Leave them in even after
this bug is fixed.

`E:\Dev\Repos\Ronny\RetroCore\src\Chips\RetroCore.Chips.Zilog\src\SCC\Z8530\Z8530SCC.cs`:

- `HasPendingInterrupt` (line ~1099) — current `CurrentIRQStatus`
- `DiagInterruptPendingByte` (line ~1102) — RR3 bitmask as a byte
- `DiagChannelA_WR1`, `DiagChannelB_WR1` (~1108, ~1111) — raw WR1 byte per channel
- `DiagChannelA_FifoCount`, `DiagChannelB_FifoCount` (~1114, ~1117) — RX FIFO depths
- `DiagWR9` (~1120) — master interrupt control byte

### Tier B — REMOVE after the bug is found and fixed

These are noisy, write to a hardcoded filesystem path, or add
increment instructions on every keystroke / every IRQ raise. They were
added during active debugging to capture per-event traces. **Once the
root cause is named and a regression test is in place, delete them in
the same PR as the fix.**

#### B1 — File-system logging in `Sun3Machine.cs`

Path: `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Sun\RetroCore.Machines.Sun3\src\Sun3Machine.cs`

Every `System.IO.File.AppendAllText(@"C:\temp\kbddiag.txt", …)` call
(~lines 717, 776, 845-846, 855-856, 1649-1650, 1660-1661, 1678-1679)
must go. They:
- Write to a hardcoded Windows path (`C:\temp\…`) — breaks portability.
- Open / append / close the file synchronously per event — terrible for
  hot-path or multi-threaded use.
- Pollute the disk with stale traces nobody cleans up.

Removal: delete each `AppendAllText` block and the surrounding
`try {} catch {}` wrappers (if any). If you still need the data, route
it through `Logger.Log(..., Logger.LogLevel.Device)` instead.

#### B2 — Per-event counters in `Sun3Machine.cs`

Public mutable fields (~lines 1627, 1629, 1631):

- `Sun3MachineKeyDownCount`
- `Sun3MachineKeyUpCount`
- `Sun3MachineKeyFifoAcceptCount`

…and their `++` increment sites in `KeyDown` / `KeyUp`. These were
added to count actual host-event firings; once the bug is named they
serve no purpose. Delete the fields and the increment statements
together.

#### B3 — Per-event counters in `Z8530SCC.cs`

Path: `E:\Dev\Repos\Ronny\RetroCore\src\Chips\RetroCore.Chips.Zilog\src\SCC\Z8530\Z8530SCC.cs`

Public mutable fields and arrays (~lines 181-185, 916-920, 1105):

- `IrqRiseSourceCounts[6]` (per-RR3-source rise tallies)
- `IrqRiseTotalCount`, `IrqFallTotalCount` (total IRQ edge tallies)
- `WriteDataCount_ChA`, `WriteDataCount_ChB` (CPU writes-to-data per channel)
- `WriteDataHistogram_ChA[256]` (byte-value histogram of CPU data writes to ChA)
- `DiagCheckIrqAlreadyAssertedCount`

…and their increment sites in `WriteData` (~926, 933) and `CheckIrq`
(~1054, 1060-1066, 1081). These add several `inc` instructions per
data write and per IRQ edge — measurable on hot paths. Delete them
once the root cause is named.

**Note: the `Diag*` properties in Tier A read `regs.…` directly and do
NOT depend on any of these counters. Removing Tier B does not break
Tier A.**

### Tier C — REMOVE EVEN BEFORE THE FIX if you don't need them

- Subscriber `OnInterruptChanged` handlers in `Sun3Machine` constructor
  that just write to `C:\temp\kbddiag.txt` (~lines 845-856). If you don't
  read the resulting log file, delete the subscription. They cost a
  filesystem write per IRQ edge.

### Cleanup checklist (run BEFORE committing the bug fix)

1. `grep -rn "kbddiag\|AppendAllText.*temp" src\Machines\Sun\RetroCore.Machines.Sun3\src` returns nothing.
2. `grep -nE "Sun3MachineKey(Down|Up|FifoAccept)Count" src\Machines\Sun\RetroCore.Machines.Sun3\src\Sun3Machine.cs` returns nothing.
3. `grep -nE "IrqRiseSourceCounts|IrqRiseTotalCount|IrqFallTotalCount|WriteDataHistogram|WriteDataCount_Ch[AB]|DiagCheckIrqAlreadyAsserted" src\Chips\RetroCore.Chips.Zilog\src` returns nothing.
4. `dotnet build` clean across `Nuget\` solution.
5. `dotnet test --filter "FullyQualifiedName~Sun3"` green.
6. Manual boot via §3.5.3 reaches multi-user `login:` and the bug
   does NOT reproduce.

---

## 10. First reply checklist

1. Confirm you've read both `CLAUDE.md` files.
2. Confirm you've read §2 (the ruled-out hypotheses) and won't
   re-derive them.
3. Ask Ronny for the §6 empirical data points (all 7, in one message,
   so he doesn't have to round-trip).
4. **Stop. Wait for the data. Then propose one hypothesis with citations,
   not a fix.**
