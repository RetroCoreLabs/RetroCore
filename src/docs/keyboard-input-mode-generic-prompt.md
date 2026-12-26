# Prompt: Make keyboard/console text input generic + ASCII-default across ALL machines

> Read `E:\Dev\Repos\Ronny\RetroCore\CLAUDE.md` and `C:\Users\ronny\.claude\CLAUDE.md`
> first. Hard rules that bite here: **no LINQ, no `foreach`, no `async/await`,
> no `event Action<>` (use named delegates), full XML doc comments, full file
> paths in all reports, NEVER modify a unit test to make code pass, run
> `dotnet build` + the relevant `dotnet test` and report real results, never
> mention AI/Claude in commits.** Only touch the new NuGet ecosystem
> (`Nuget\RetroCoreLabs.*`, `Nuget\Tools\*`) — never `Emulated.*` legacy.

## Goal (the requirement, verbatim intent from the user)

Make these behaviours **work, generically, for every machine**, and **prove
each with unit tests**:

1. **`kb.queue` and `kb.paste` inject text into the attached machine's keyboard**
   and the characters actually reach the guest (echo at a prompt / land in the
   guest's input buffer).
2. **Queue/paste text to a console port works** (`console.paste`, and ideally a
   `console.queue`-style path) — bytes reach the console chip's RX FIFO.
3. **The keyboard mode is switchable between "ascii" and "matrix" at any time.**
   - **"ascii" = text mode**: the characters from the host PC keyboard are sent
     to the guest *as the correct characters* (layout-correct). **This is the
     DEFAULT.** (The user confirmed: "ascii mode" == the existing `text` mode.)
   - **"matrix" mode**: physical key *positions* (for games / raw scancode use).
4. **`kb.queue` / `kb.paste` must work in BOTH ascii and matrix mode** — i.e.
   programmatic text injection is independent of the physical-key routing mode.
5. All of the above is a **generic requirement for ALL machines**, not a
   per-machine special case.

## Why this prompt exists (what was already found — do NOT re-derive)

While fixing an unrelated Sun-3 SCC interrupt bug, `kb.queue` was found to be a
**no-op on the Sun-3**: it reported "queued N char(s)" but nothing reached the
guest. Root: the Sun-3 defaults to a **Matrix** keyboard mode and routes
`kb.queue` through `IInputMachine.TextInput`, which the Sun-3 **gates off in
Matrix mode** (to avoid double-typing — see the design tension below). So
programmatic injection silently dies. The host-level input mode is *already*
`text` by default (`input.status` => "text"), and physical typing works — but
`kb.queue`/`kb.paste` don't, and there's no single coherent "ascii vs matrix"
switch that also keeps `kb.queue`/paste working. This needs a designed,
generic fix — not a per-machine patch.

## Current architecture (read these, then decide whether to improve it)

### Two separate "mode" concepts today (this is part of the problem)
- **Host-level input routing**: `InputModeState` + `input.mode` / `input.status`
  in `src\Commands\RetroCore.Commands.BuiltIn\src\Modules\InputCommandModule.cs`.
  Values: `text` (layout-correct chars) vs `matrix` (physical positions).
- **Machine-level keyboard mode** (only some machines): e.g. the Sun-3
  `Sun3Machine._keyboardMode` (`KeyboardMode.Matrix` default / `Typewriter`) in
  `src\Machines\Sun\RetroCore.Machines.Sun3\src\Sun3Machine.cs`, set via
  `--keyboard=matrix|typewriter`. These two are NOT unified.

### The SDL host event routing (the double-type tension)
`src\Apps\RetroCore.Cli\Program.cs` SDL handlers (search `SDL_KEYDOWN`,
`SDL_TEXTINPUT`): a single physical printable keypress emits **BOTH** a
`KEYDOWN` and a `SDL_TEXTINPUT`. In `text` mode:
- For `IMatrixKeyboardMachine`: `KEYDOWN` is **suppressed** for char-producing
  keys and the char arrives via `SDL_TEXTINPUT` -> `QueueChar` (layout-correct,
  handles Shift synthesis).
- For other machines (e.g. Sun-3, which is `IInputMachine` but not a matrix
  machine): `KEYDOWN` fires `KeyDown()` **and** `TEXTINPUT` fires `TextInput()`.
  To avoid the char being typed twice, the Sun-3 `TextInput()` no-ops in Matrix
  mode. **That no-op is what also swallows `kb.queue`/`kb.paste`** (which call
  `TextInput` with no paired `KeyDown`).

### The injection helpers and command surface
- `src\Core\RetroCore.Machines.Base\src\MachineInputHelper.cs`:
  `InjectLive(machine, char)` and `InjectBatch(machine, text, PasteQueue)`.
  Matrix machines -> `IMatrixKeyboardMachine.QueueChar`; latch/other
  `IInputMachine` -> `TextInput` (live) or `PasteQueue` -> `TextInput` (batch).
- `kb.*`: `src\Commands\RetroCore.Commands.BuiltIn\src\Modules\KeyboardCommandModule.cs`
  (`kb.queue`, `kb.load`, `kb.paste`) -> `MachineInputHelper.InjectBatch`.
- `console.*`: `src\Apps\RetroCore.Cli\ConsoleCommandModule.cs` (`console.paste`,
  `console.copy`, `console.stats`) -> `ConsoleAutoAttach.EnqueuePaste` ->
  drip-feed via `IMachineConsole.TryWriteByte` -> chip RX FIFO.
- Input contracts: `src\Core\RetroCore.Machines.Base\src\IInputMachine.cs`
  (`KeyDown`/`KeyUp`/`TextInput`) and `IMatrixKeyboardMachine.cs` (`QueueChar`).

### Machines to cover (inventory them yourself — this list may be stale)
Search `Nuget\RetroCore.Machines.*` for `: IInputMachine`,
`: IMatrixKeyboardMachine`, `IConsoleHost`, `KeyDown(`, `TextInput(`,
`QueueChar(`. Known: Sun-3 (`IInputMachine`, has Matrix/Typewriter mode);
Apple I/II (latch `IInputMachine`); Dragon 32/64 + C64-style (matrix); CPM80
(console-only). Confirm the full set.

## What to deliver

1. **Inventory & analysis** (a short markdown report, full path quoted): for
   every machine, how it currently handles `KeyDown`/`KeyUp`/`TextInput` /
   `QueueChar`, whether it has a machine-level keyboard mode, and how
   `kb.queue`/`kb.paste`/`console.paste` behave on it today (works / no-op /
   wrong). State which are broken.

2. **A coherent design** (analyse reuse BEFORE coding — base class vs interface
   vs per-machine; boilerplate -> base, capability -> interface in
   `Abstractions`). The design must give:
   - **One** "input mode" concept the user can switch at will, **ascii(text)
     default**, matrix optional. Decide whether to unify the host `input.mode`
     and the machine-level keyboard mode, or cleanly layer them. Don't leave two
     contradictory mode knobs.
   - A **mode-independent programmatic text-injection path** so `kb.queue` /
     `kb.paste` always deliver the characters regardless of matrix/ascii mode
     (decouple injection from the physical-key double-type guard). Physical
     typing must still NOT double-type.
   - `console.paste` (and a queue path) working to console ports.
   - Improve the architecture if the two-mode tangle warrants it — but justify
     changes and keep every machine booting.

3. **Implementation across all machines**, following the coding standards.
   Preserve comments when refactoring. Use named delegates, no LINQ/foreach,
   full XML docs.

4. **Unit tests proving each requirement on representative machines** (at
   minimum one matrix machine, one latch machine, and the Sun-3
   `IInputMachine`+mode machine):
   - `kb.queue`/`kb.paste` deliver text in **ascii** mode (chars reach the
     guest input path).
   - `kb.queue`/`kb.paste` deliver text in **matrix** mode.
   - Mode switch at runtime takes effect.
   - ascii is the default.
   - console paste/queue reaches the console chip RX.
   - Physical-key typing does NOT double-type in either mode.
   Reuse the existing test doubles where possible
   (`src\Commands\RetroCore.Commands.BuiltIn\tests\Fakes.cs`,
   `MachineInputHelperTests.cs`, `KeyboardCommandModuleTests.cs`).

5. **Build + test green**: `dotnet build` the affected solutions with **0
   warnings**; run the affected `dotnet test` projects and report real pass
   counts. Do NOT weaken or delete an existing test to pass.

## Validation harness available (optional, powerful)
`src\Apps\RetroCore.Cli` exposes an MCP server (`dotnet run -c Release --mcp`,
port 46000) and these debug commands you can drive over MCP to validate on a
real booted machine: `host.key`/`host.type` (inject real SDL keystrokes),
`host.screenshot` (PNG of the window), `host.overlay.show/hide`, plus
`kb.queue`/`kb.paste`/`console.paste`/`input.mode`. See
`src\docs\` and the `retrocore` MCP. (Unit tests are the deliverable;
this is just for live spot-checks.)

## Constraints / cautions
- The Z8530 SCC and `Chips.Zilog` are being actively reworked by another agent —
  avoid editing `Chips.Zilog` unless strictly necessary, and coordinate.
- ASCII-default must not regress any machine's boot or break the Sun-3 keyboard
  (it currently boots SunOS 4.1.1 to multi-user `login:` and the keyboard works;
  there is a regression test path via the Sun-3 boot fixture — keep it green).
- Commit with explicit pathspec (`git commit -m ... -- <paths>`), not `git add`
  then `git commit` — parallel agents race the index. No AI attribution in
  commit messages. Update each touched package's `TODO.md` + `src\PORT-STATUS.md`
  in the same commit, and `dotnet format` before committing.

## First reply
Produce the inventory & analysis (deliverable 1) and a proposed design
(deliverable 2) with file:line citations BEFORE writing implementation code.
Then implement + test.
