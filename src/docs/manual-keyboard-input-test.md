# Manual keyboard-input test procedure

Self-contained walk-through for testing the `kb.queue` / `kb.paste` / `console.queue` / `input.mode` plumbing on every machine in the retrocore-cli catalogue. The **PRIMARY INVARIANT**:

> `kb.queue` and `kb.paste` MUST deliver every character to the guest on EVERY machine that implements `IInputMachine`.

Mode only affects live SDL typing — `kb.queue` is mode-independent by construction (PasteQueue → `TextInput`, and machines never gate `TextInput`). Test both modes anyway as a regression guard.

Companion to `retrocore-keyboard-input` skill (architecture + unit tests).
Re-run after any touch to `IInputMachine` / `PasteQueue` / `MachineInputHelper` / `InputCommandModule`.

---

## Setup (do this once)

1. Open a PowerShell terminal at `E:\Dev\Repos\Ronny\RetroCore\Nuget`.
2. Build the runner Release:

   ```powershell
   dotnet build RetroCore.Cli\RetroCore.Cli.csproj -c Release
   ```

3. Launch with the MCP server:

   ```powershell
   .\RetroCore.Cli\bin\Release\net9.0\retrocore-cli.exe --mcp
   ```

   - SDL window opens. The Cli overlay (`cli>` prompt) is closed at start; press **F12** to open it.
   - MCP listens on `localhost:46000` (cli_run / cli_commands / cli_output).
   - Press **F12** to toggle the overlay open/closed. Closed = keys go to the machine. Open = keys edit the cli line.

4. Sanity-check `machine.list` from the overlay (type `machine.list`, ENTER). Should show: `applei  appleii  cpm80  dragon32  dragon64  generic8080  macIIci  sun3  sun4m  tiki100`.

---

## Per-test recipe (this is the loop; run it for every machine below)

Type each command at the `cli>` prompt (overlay open) unless noted otherwise.

```text
1. machine.stop                                 # detach whatever is running
2. machine.start <id>                           # boot the target machine
                                                # (may take seconds-to-minutes; wait for the welcome screen)
3. input.status                                 # must report  host=text, machine=ASCII
4. kb.queue "<expected to appear>\r"           # programmatic injection, ASCII mode
   <wait 2-5 sec>                              # for the guest to echo
   PRESS PRINT-SCREEN OR USE host.screenshot   # capture proof
5. input.mode matrix                            # flip both layers to matrix
6. input.status                                 # must report  host=matrix
7. kb.queue "<different expected text>\r"      # programmatic injection, MATRIX mode
   <wait 2-5 sec>
   CAPTURE SCREEN AGAIN                         # both screens MUST show the text
8. input.mode text                              # reset to default before next machine
```

If step 4 shows the text but step 7 doesn't — **THAT IS THE INVARIANT BREAKING.** Note which machine. The bug is either in the machine's `InjectText` (or absent override → silent drop) or in `PasteQueue.Tick` (regressed to call `TextInput`).

For machines with both a framebuffer AND a console (Sun-3 / Sun-4m), do steps 4 and 7 again after `console.show <port>` to validate the console pipeline. Also test `console.queue "text\r"` separately — that's a different path (not via `IInputMachine`, but the user wants it working too).

---

## Per-machine cheat-sheet

Each entry: how to start, when to start typing, what to type, where to see it.

### 1. Dragon 32 (`dragon32`) — matrix machine, easy baseline

- **Start:** `machine.start dragon32`
- **Ready when:** `(C) 1982 DRAGON DATA LTD ... OK` banner appears (~2 sec).
- **Test text (ASCII):** `kb.queue "PRINT 2+3\r"` → expect `5` then `OK` below the echoed `PRINT 2+3`.
- **Test text (matrix):** `kb.queue "PRINT 7*8\r"` → expect `56` then `OK`.
- **Notes:** Reference baseline — should always work. If this fails, the foundation is broken (don't bother with others until fixed).

### 2. Dragon 64 (`dragon64`) — matrix machine, near-identical to Dragon 32

- **Start:** `machine.start dragon64`
- **Ready when:** Dragon 64 banner.
- **Test:** same `PRINT` lines as Dragon 32.

### 3. Apple I (`applei`) — latch machine

- **Start:** `machine.start applei`
- **Reset:** Apple I starts with screen garbage. Press **Home** (after closing overlay with **F12**) to RESET. Or use `host.key home` from the cli. Cursor should be alone on a black screen.
- **Test text (ASCII):** `kb.queue "HELLO FROM KB QUEUE\r"` → expect the same text on the screen.
- **Test text (matrix):** `kb.queue "MATRIX MODE OK\r"` → expect the same text echoed below.
- **Notes:** Apple I has no mode distinction; `input.status` will continue to say `machine=ASCII` even after `input.mode matrix`. That is correct — the harmless default. The invariant is "chars are delivered in both modes," not "machine reports a different mode."

### 4. Apple II (`appleii`) — latch machine

- **Start:** `machine.start appleii`
- **Ready when:** Applesoft BASIC prompt `]`.
- **Test text (ASCII):** `kb.queue "PRINT 2+3\r"` → expect `5` then `]`.
- **Test text (matrix):** `kb.queue "PRINT 9*6\r"` → expect `54` then `]`.

### 5. TIKI-100 (`tiki100`) — matrix machine (Norwegian Z80)

- **Start:** `machine.start tiki100`
- **Ready when:** TIKI-100 boot banner.
- **Test text (ASCII):** depends on what the boot ROM exposes; try `kb.queue "DIR\r"` or `kb.queue "?2+3\r"` for the Z80 monitor.
- **Test text (matrix):** any second different string.
- **Notes:** If the boot ROM puts you at a CP/M-style A> prompt, use `kb.queue "USER 0\r"`.

### 6. Generic 8080 (`generic8080`) — console / character-stream

- **Start:** `machine.start generic8080`
- **Ready when:** Tiny BASIC prompt (`OK` or `>`).
- **Test text (ASCII):** `kb.queue "PRINT 2+3\r"` → expect `5`.
- **Test text (matrix):** `kb.queue "PRINT 8/2\r"` → expect `4`.

### 7. CP/M 80 (`cpm80`) — console-only (no `IInputMachine`)

- **Start:** `machine.start cpm80`
- **Console:** `console.show` (cpm80 exposes a `console` port).
- **Note:** CPM80 does NOT implement `IInputMachine` — `kb.queue` does NOT apply. **Test `console.queue` instead:**
- **Test text (ASCII):** `console.queue "DIR\r"` → reports `queued N bytes into the console`. Verify with `console.stats` — `Paste queued` should drop to 0, `RX accepted` should rise. The BdosTrap kind on the current build doesn't render to the VT100 surface (known limitation), but the byte path is exercised. **A successful test here is `console.stats` showing the bytes drained, NOT a visible echo.**
- **Test text (matrix):** the mode is irrelevant for `console.queue` (which bypasses `IInputMachine`). Run the same command after `input.mode matrix` — bytes should still drain.

### 8. Mac IIci (`macIIci`) — ADB scancode-stream

- **Start:** `machine.start macIIci`
- **Ready when:** Mac IIci ROM banner — System 7 startup ("Welcome to Macintosh"), or the Sad Mac screen if the boot disk is missing.
- **Test text (ASCII):** depends on what's on screen. At a Finder window: `kb.queue "abc"` — chars feed into the ADB ring buffer; what the guest does with them depends on the focus. At a Sad Mac / kernel debugger prompt: `kb.queue "g\r"` (continue). The cleanest assertion is that the unit tests (`MacIIciKeyboardInputTests`) all pass — those prove the bytes reach the ADB ring buffer in both modes. The live screen behavior depends on Mac OS focus state which is outside the keyboard plumbing's responsibility.
- **Test text (matrix):** `input.mode matrix` then `kb.queue "xyz"` — same caveat. Bytes WILL reach the ADB ring buffer (invariant guaranteed by unit tests). Visible effect depends on the guest.
- **Notes:** Mac IIci is in the same class as MacClassic and AtariST (scancode-stream, no per-machine mode distinction). `input.status` reports `machine=ASCII` regardless. The 10 unit tests in `MacIIciKeyboardInputTests` lock the invariant; this manual test confirms the SDL → bootstrap → InjectText → ADB ring path is intact end-to-end.

### 9. Sun-3 (`sun3`) — scancode-stream + mode distinction (the canonical test)

- **Start:** `machine.start sun3 --display=serial-a`  (uses ttya as console — faster boot to first text)
- **Show console:** `console.show ttya`
- **Ready when:** Sun-3/60 PROM banner prints `Sun Workstation`, then `Self Test ...` lines, then the SunOS bootloader, then the kernel banner, then `login:` (full boot to login takes ~1-10 minutes). **For a quick test, just wait for the PROM banner (~30 sec) and use the PROM `ok>` prompt.**
- **Test text (ASCII), at PROM `ok>`:** `kb.queue "?\r"` → PROM prints its help text.
- **Test text (matrix), at PROM `ok>`:** `input.mode matrix` then `kb.queue "version\r"` → PROM prints its version string.
- **At `login:`** (if you wait that long): `kb.queue "root\r"` (ASCII) → username echoes; `input.mode matrix` then `kb.queue "root\r"` again → should also echo (mode-independent invariant).
- **Notes:** **THIS IS THE CANONICAL CASE.** Sun-3 was the originally-broken machine. The unit tests lock the regression; this manual test confirms the live SDL → bootstrap → InjectText → SCC RX → guest path is intact end-to-end.

### 10. Sun-4m (`sun4m`) — SPARC, scancode-stream

- **Start:** `machine.start sun4m`  (needs OpenBIOS at `%MyDocuments%\RetroCore\Machines\Sun4m\openbios-sparc32.bin`)
- **Show console:** `console.show ttya` (OpenBIOS routes default to keyboard; ttya is fallback).
- **Ready when:** OpenBIOS banner + `0 >` (Forth prompt).
- **Test text (ASCII):** `kb.queue "banner\r"` → OpenBIOS reprints its banner.
- **Test text (matrix):** `input.mode matrix` then `kb.queue ".version\r"` → version string.
- **Notes:** If OpenBIOS isn't installed, the machine won't boot to text. Skip and note as setup-dependent.

---

## Reporting template (fill in after running each machine)

Copy this into wherever you're tracking results (issue, commit message, manual log):

```
Manual keyboard test — 2026-MM-DD — <your name>

| Machine     | ASCII kb.queue works | Matrix kb.queue works | Notes / screenshot file |
|-------------|----------------------|-----------------------|--------------------------|
| dragon32    | ✅ / ❌              | ✅ / ❌                | dragon32-ascii.png, dragon32-matrix.png |
| dragon64    | ✅ / ❌              | ✅ / ❌                |                          |
| applei      | ✅ / ❌              | ✅ / ❌                |                          |
| appleii     | ✅ / ❌              | ✅ / ❌                |                          |
| tiki100     | ✅ / ❌              | ✅ / ❌                |                          |
| generic8080 | ✅ / ❌              | ✅ / ❌                |                          |
| cpm80       | n/a (console.queue: ✅ / ❌) | n/a            | invariant via console.stats |
| macIIci     | ✅ / ❌              | ✅ / ❌                | unit tests lock the invariant; visible echo depends on guest focus |
| sun3        | ✅ / ❌              | ✅ / ❌                | screenshot at PROM and/or login |
| sun4m       | ✅ / ❌ / setup       | ✅ / ❌ / setup        | OpenBIOS required        |
```

Any ❌ in the ASCII or Matrix column for a machine that implements `IInputMachine` is a P0 invariant violation. File a bug; reference the `retrocore-keyboard-input` skill.

---

## Useful cli commands during testing

- `machine.list` — show every machine the runner knows about.
- `machine.start <id>` — attach + run.
- `machine.stop` — detach the current machine before switching.
- `input.status` — print `host=<text|matrix>, machine=<ASCII|Matrix>` and whether SDL_TEXTINPUT pass-through is enabled.
- `input.mode text|ascii|matrix` — flip both layers.
- `kb.queue "text"` — programmatic injection. Supports `\r \n \t \\ \"` escapes.
- `kb.paste` — paste the host clipboard (same path as `kb.queue`).
- `kb.load <path>` — type the contents of a text file (binary files refused with a heuristic).
- `console.show [port]` — render a console port as VT100 in the SDL window.
- `console.list` — list ports the attached machine exposes.
- `console.queue "text"` — drip-feed text into the active console port (independent of keyboard).
- `console.paste` — paste clipboard into the active console.
- `console.stats [port]` — TX emitted / RX accepted / RX rejected / Paste queued counters.
- `host.screenshot [filename]` — save the current SDL window to a PNG (written on the next frame).
- `host.key <key-name>` — synthesise a single keystroke (RESET on Apple I = `host.key home`).
- `host.overlay.hide` / `host.overlay.show` — toggle the cli overlay programmatically.

If the SDL window is unresponsive while you type, press **F12** to close the overlay (machine takes keys) or **F12** again to open it (cli takes keys).

---

## Auto-detecting a regression in the future

The five tests below (per machine) lock in the invariant. Re-run them — they should always be green:

```powershell
dotnet test src\Machines\Sun\RetroCore.Machines.Sun3\tests\RetroCore.Machines.Sun3.Tests.csproj --filter "FullyQualifiedName~Sun3MachineInputTests"
dotnet test src\Machines\Sun\RetroCore.Machines.Sun4m\tests\RetroCore.Machines.Sun4m.Tests.csproj --filter "FullyQualifiedName~Sun4mKeyboardInputTests"
dotnet test src\Machines\Apple\RetroCore.Machines.MacClassic\tests\RetroCore.Machines.MacClassic.Tests.csproj --filter "FullyQualifiedName~MacClassicKeyboardInputTests"
dotnet test src\Machines\Atari\RetroCore.Machines.AtariST\tests\RetroCore.Machines.AtariST.Tests.csproj --filter "FullyQualifiedName~AtariSTKeyboardInputTests"
dotnet test src\Machines\Apple\RetroCore.Machines.MacIIci\tests\RetroCore.Machines.MacIIci.Tests.csproj --filter "FullyQualifiedName~MacIIciKeyboardInputTests"
dotnet test src\Core\RetroCore.Machines.Base\tests\RetroCore.Machines.Base.Tests.csproj --filter "FullyQualifiedName~MachineInputHelperTests"
```

Six suites, ~47 tests total, fast (< 5 sec). If any goes red, the invariant has regressed and the manual procedure above will confirm it on real hardware.

Add new per-machine tests to this list whenever you wire `IInputMachine` on a new machine. The skill `retrocore-keyboard-input` describes the test shape (six tests per machine).
