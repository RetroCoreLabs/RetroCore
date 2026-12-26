# Mac IIci — Handoff (2026-05-18 PM)

Brief for the next LLM (or human) picking up the MacIIci boot work.

## TL;DR — where we are

- Goal: get the Macintosh IIci NuGet machine package to boot all the way
  to the **Happy Mac** icon when running the real `368CADFE` ROM.
- Current state: **POST passes**, HW_Init phases run through **Phase 19**.
  Boot then stalls in an outer cycle that has NOT yet reached
  **Phase 7 SCC Init**, **Phase 10 ADB Init**, **DiagMonitor_Entry**, or
  HappyMac.
- The 2026-05-18 PM session focused on the RTC chip. Two concrete bugs
  were fixed (CE polarity inversion + empty-PRAM "dead battery"
  retry), and an `UseHostClock=true` default was added so the RTC reads
  the host wall-clock. RTC trace test confirms **bidirectional byte
  exchange with the BIOS** now — that was the gate that opened.
- Next concrete step: **wire `AppleADBModem` into `MacIIciMachine`** in
  place of the stub `ADBModem` (which is actually a CUDA chip used by
  different Macs). Already-tested class exists at
  `src/Chips/RetroCore.Chips.Apple/src/ADB/AppleADBModem.cs`
  with 25 green unit tests.

## Hard scope reality (do NOT overpromise this to the user)

Reaching the Happy Mac icon is a **multi-session porting effort**, not
a single-conversation task. After the immediate ADB wiring, you still
have **SCC init**, **NCR5380 SCSI bus enumeration**, and **RBV
ScrnBase low-memory polling for the live framebuffer** — and several
of those will need Ghidra-level disassembly of the 1989 ROM. Plan
small, ship one commit per landed change, and update this file's
"Done" list as you go.

## Repo coordinates

- Working tree: `E:\Dev\Repos\Ronny\RetroCore`
- Branch: `master` (user works directly on master)
- Machine package: `src\Machines\Apple\RetroCore.Machines.MacIIci\`
- RTC chip: `src\Chips\RetroCore.Chips.Apple\src\RTC\MacRTC.cs`
- ADB Modem (NEW, ready to wire): `…\Chips.Apple\src\ADB\AppleADBModem.cs`
- ADB Modem (OLD CUDA stub, currently wired): `…\Chips.Apple\src\ADB\ADBModem.cs`
- Boot exploration tests: `…\Machines.MacIIci\tests\MacIIciBootExplorationTests.cs`
- Real ROM (auto-skip if missing): `C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\Macintosh\Roms`
- README (just created): `…\Machines.MacIIci\README.md`
- TODO (canonical status + roadmap): `…\Machines.MacIIci\TODO.md`

## What was committed this session

| Commit | Description |
|--------|-------------|
| `0318d3fe2` | MacRTC CE polarity fix + PRAM defaults (got RTC bytes flowing) |
| `5332e10ea` | MacRTC `UseHostClock` compile-time feature + 6 tests |
| `bd01ba3c8` | Flip `UseHostClock` default to `true` |
| `46bc09d78` | MacIIci README documenting MacRTC wiring + host-clock default |
| `34b96be45` | Update TODO roadmap (done/left); sync PORT-STATUS |

Earlier in this session a separate stream also landed:
- `AppleADBModem` class + 25 unit tests (NOT yet wired into the machine)
- I/O rebase to NetBSD `IOBase = 0x50F00000`
- `ExecuteOneSafe` line-A trap routing

## Boot landmark map (from `MacIIciBootExplorationTests.cs`)

`RealRom_Boot_TracePcLandmarks` walks 200 M instructions and records
which of these ROM offsets the PC visits. Use it as the primary boot
regression signal.

```
0x0008C  Phase 1 POST_Start         ✅ reached
0x02E00  Phase 2 POST_Main          ✅ reached
0x02F18  Phase 3 DecoderInfo        ✅ reached
0x008E0  Phase 4 Dispatcher         ✅ reached
0x007C0  Phase 5 Early HW Init      ✅ reached
0x00A70  Phase 6 Memory Test        ✅ reached
0x44424  Phase 7  SCC Init          ❌ NOT yet
0x443F6  Phase 8  SCC TX Test       ❌ NOT yet
0x44480  Phase 9  VIA Timer         ❌ NOT yet
0x444D2  Phase 10 ADB Init          ❌ NOT yet ← biggest next signal
0x0010E  Phase 11 Config Store      ✅ reached (but outer cycle still spins)
0x00128  Phase 13 VIA/RBV Init      ✅ reached
0x00182  Phase 19 Exception Vectors ✅ reached
0x434E4  DiagMonitor_Entry          ❌ NOT yet
0x43DCE  BP0 DiagMon poll loop      ❌ NOT yet
```

Note: the high-water PC pre-RTC-fix was `0x46382` (past Phase 19). The
RTC fix may have advanced this — **run the landmark test once first to
get a fresh baseline before assuming**. The 1 B-instruction variant
(`RealRom_Boot_LandmarkProgress_Over1BInstructions`) takes ~10 minutes;
the 200 M-instruction `RealRom_Boot_TracePcLandmarks` takes ~30-90 s
and is what you should use iteratively.

## Hard rules — read these BEFORE touching code

- `C:\Users\ronny\.claude\CLAUDE.md` and `E:\Dev\Repos\Ronny\RetroCore\CLAUDE.md` are LAW.
- **Absolute honesty.** "I don't know" beats a plausible guess.
- **NO LINQ, NO `foreach`, NO `dynamic`, NO closures on hot paths.** Use index `for`, `Span<T>`, named delegates.
- **NEVER patch the ROM** to skip past a failing test. Always find what
  value the ROM expects, then fix the chip / bus so it returns that
  value. ROM-bypass hacks are forbidden.
- **NEVER modify a passing unit test** to match new code — if tests fail
  after a code change, the CODE is wrong.
- **PowerShell on Windows.** No bash drive changes. `cd /e/...` does not
  switch drives in MINGW bash.
- **NEVER mention Claude/AI in git commit messages.** Absolute, non-negotiable.
- **PORT-STATUS sync is mandatory** after any TODO change:
  `pwsh src\eng\scripts\sync-port-status.ps1`
  (drift detection = check; add `-Sync` to push TODO fences into PORT-STATUS).
- **NEVER mark a machine "Done"** unless boot reaches a verified late-POST or
  banner anchor that a regression test locks in. "Builds + smoke tests pass" is NOT done.
- **Logger only** — never `Console.WriteLine`. Use
  `RetroCore.Common.Logger.Log(msg, Logger.LogLevel.XXX)`.
- Member ordering in classes: fields → constants → delegates → events →
  ctors → properties → public methods → private methods → nested types.
- Use named delegates (e.g. `public delegate void TextOutput(string id, int n, byte d)`),
  never bare `Action` or `EventArgs`.

## Concrete next task — wire `AppleADBModem` into MacIIciMachine

### What to read first

1. `src\Chips\RetroCore.Chips.Apple\src\ADB\AppleADBModem.cs`
   — public surface: `SetViaState(byte newaction)`, `OnByteFromHost(byte)`,
   `OnDataToHost` event, `OnIrqChanged` event, `Clock(int)`.
2. `src\Chips\RetroCore.Chips.Apple\src\ADB\ADBModem.cs`
   — the CURRENTLY-wired CUDA stub. See `ReadPortBBits()` for what
   the current wiring expects.
3. `src\Machines\Apple\RetroCore.Machines.MacIIci\src\MacIIciMachine.cs`
   — search for `_adbModem`. Existing wiring at lines ~344-362 already
   handles PB4-5 → `SetViaState` and OR's the modem's IRQ bit into VIA1
   Port B input.
4. The 25 passing tests in
   `src\Chips\RetroCore.Chips.Apple\tests\AppleADBModemTests.cs`
   show the exact protocol semantics.

### What to do

1. Swap the field type:
   - `private readonly ADBModem _adbModem;` → `private readonly AppleADBModem _appleAdbModem;`
   - Update the `BuildBundle`, `Build()`, ctor, and `AdbModem` property accordingly.
2. Wire VIA1 ↔ AppleADBModem:
   - VIA1 PB4-5 output → `_appleAdbModem.SetViaState((byte)((data >> 4) & 0x03));`  (already done)
   - VIA1 shift register OUT (CB2) → `_appleAdbModem.OnByteFromHost(b)`. You will
     need to expose a `byte` output event from `MOS6522VIA`'s SR — check
     `src\Chips\RetroCore.Chips.Motorola\src\VIA\MOS6522VIA.cs` for
     existing surface; if it doesn't fire one yet, add one named-delegate event
     (NOT `Action<byte>`).
   - `_appleAdbModem.OnDataToHost += b => _via1.InjectShiftRegisterInput(b);`
     Again, may require adding a method on the VIA to push a byte into its SR
     so the host's SR-read returns it.
   - `_appleAdbModem.OnIrqChanged += asserted => { /* OR into PB3 input,
     active LOW → set bit3 to 0 when asserted */ };` — replace the
     current `(adbBits & 0xFE) | rtcBit` line so PB3 reflects the new modem's
     IRQ instead of the old stub's `_irqPending`.
3. Don't forget `Clock()` — current `MacIIciMachine` calls
   `_adbModem.Clock(elapsed)` somewhere; mirror that on `_appleAdbModem`.
4. Build clean, run the **full** MacIIci test suite, then run
   `RealRom_Boot_TracePcLandmarks` and report which new landmark
   crosses (or doesn't).
5. Commit as one focused commit. Update TODO `### ✅ Done in this iteration`
   and run `pwsh src\eng\scripts\sync-port-status.ps1 -Sync`.

### Definition of done for this task

- Build: 0 errors.
- All MacIIci tests still pass (25 currently).
- All AppleADBModem tests still pass (25 currently).
- `RealRom_Boot_TracePcLandmarks` either crosses **Phase 10 ADB Init
  (ROM+0x444D2)** or — if it doesn't — produces a diagnostic that
  identifies exactly which step the new wiring tripped over (eg "modem
  asserts IRQ but VIA1 PB3 mask is wrong", or "SR data goes out but
  modem never sees `OnByteFromHost`").
- TODO.md `### ✅ Done` updated.
- `pwsh src\eng\scripts\sync-port-status.ps1` reports "in sync".

## Things NOT to do this session

- Do not try to "just also fix" SCC/SCSI/RBV in the same commit.
  One blocker per commit; the chain is too long to bundle.
- Do not refactor the legacy `Emulated.HW` Mac code — only the new
  `Nuget/RetroCore.*` tree is in scope.
- Do not add `Microsoft.Extensions.Logging` or `Silk.NET.*` — both banned.
- Do not introduce `async`/`await`/`Task` — banned project-wide.
- Do not delete files / do `git reset --hard` / `git push --force` /
  `git commit --amend` without explicit user OK.
- Do not run `--no-verify`.

## How to ask for help if stuck

- The user is reachable; ask before guessing about chip semantics.
- For Mac hardware reference, sources on disk:
  - MAME: `E:\Dev\Emulators\mame` (key: `mame/apple/maciici.cpp`)
  - NetBSD mac68k: `E:\Dev\Emulators\os\netbsd`
  - TME: `E:\Dev\Emulators\68k\SUN\tme-0.8` (also has Apple chip refs)

## Sanity check on takeover

Before doing anything else, the takeover LLM should:

```powershell
# verify the repo state matches this handoff
cd E:\Dev\Repos\Ronny\RetroCore
git log --oneline -8
# expected: 34b96be45 at top, then 46bc09d78, bd01ba3c8, 5332e10ea, 0318d3fe2, ...

# verify no other shells are hanging the test DLLs
Get-Process -Name testhost,dotnet,VBCSCompiler -ErrorAction SilentlyContinue

# build the package
dotnet build src/Machines/Apple/RetroCore.Machines.MacIIci/src/RetroCore.Machines.MacIIci.csproj --nologo

# run the fast subset
dotnet test src/Machines/Apple/RetroCore.Machines.MacIIci/tests/RetroCore.Machines.MacIIci.Tests.csproj --nologo -m:1
```

If all green, proceed to the wiring task above.
