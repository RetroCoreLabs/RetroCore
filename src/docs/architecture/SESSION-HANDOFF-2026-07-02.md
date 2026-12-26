# SESSION HANDOFF — IEC device-slots + printer shipped; Thread A disassembly captured (2026-07-02)

**Full path:** `E:\Dev\Repos\Ronny\RetroCore\src\docs\architecture\SESSION-HANDOFF-2026-07-02.md`

Single entry point for the next session. Two things happened this session:
- **Thread B (IEC device slots) + a machine-agnostic printer feature: DONE, tested, live-verified, committed to master.**
- **Thread A (C128 CP/M `A>`): still the open blocker.** The requested KERNAL disassembly of the post-TPA stall region is now captured below — start here.

Standing constraints (unchanged, non-negotiable): **NO LINQ, NO `foreach`**; Windows PowerShell/cmd; **never mention Claude/AI in git commits**; **never mention MAME/VICE in shipped code/commits** (clean-room, cite behaviourally); keep/add comments generously; **always validate, never assume**; **commit to master, never branch** (user directive); after `Machines.*` changes run `pwsh src\eng\scripts\sync-port-status.ps1`; give full paths for `.md` files; named delegates only (no `EventArgs` / `event Action`). Tests build the whole graph — **run test suites SEQUENTIALLY** (`-maxcpucount:1`, one project at a time); three concurrent `dotnet test` builds OOM this machine.

---

## PART 1 — What shipped this session (Thread B + printer)

Two commits on **master** (nothing else swept in — the repo has many unrelated dirty files, they were left alone):
- `7abdf0c2c` feat(iec): device slots, printer capture, and Avalonia device/printer windows
- `593b38c55` test(c64): deterministic IEC printer capture + PDF render

### Feature summary
A standard, persistent way to populate the Commodore IEC serial bus, plus a machine-agnostic printer surface, wired through the CLI and the Avalonia UI.

- **Abstractions** (`RetroCore.Abstractions/src/`):
  - `Storage/IStorageChangeNotifier.cs` — `StorageChanged` push so hosts auto-refresh.
  - `Machines/IMachineState.cs` — `IMachineStateWriter/Reader` + `DictionaryMachineState`.
  - `Iec/IecDeviceKindInfo.cs` — kind catalogue POCO + `IecDeviceCategory`.
  - `Iec/IIecBusMachine.cs` — `IecDeviceSlotInfo` + the attach/detach/list surface.
  - `Printing/IPrinterMachine.cs` — `IPrinterDevice` (Name/GetText/Lines/ToPdf/Clear/LinePrinted) + `IPrinterMachine`.
- **Machines.Base** (`MachineBase.cs`, `StorageSlotRegistry.cs`): `StorageChanged` event raised on register/unregister/mount/unmount + forwarded; `protected RaiseStorageChanged()`; generic persisted-state hook (`Write/ReadPersistentState`, `PersistentStateDirty`, `MarkPersistentStateDirty`, public `Save/LoadPersistentState`).
- **Devices.IEC**: `IecDeviceFactory.cs` (catalogue `1541/1571/1581/lle1571/dir/printer-mps803` → concrete classes), `IecBusManager.cs` (address→kind map, attach/detach, persistence — delegate-based, NO Machines.Base dep). `Lle1571Drive.ResolveDefaultRom()` exposed. `IECPrinter` implements `IPrinterDevice`.
- **C64 / C128** machines: implement `IIecBusMachine` + `IPrinterMachine`; default four 1541s (no regression); accept an MPS-803 printer at devices 4-7; C128 `lle1571` attach carries the validated burst + `Z80FirstBoot` wiring; C64 excludes `lle1571` (non-burst bus).
- **CLI** (`MachineCommandModule.cs`): `machine.iec.list / attach / detach`.
- **Avalonia** (`RetroCore.Desktop`): `StorageWindow` auto-refresh; new `IecDevicesWindow.cs` (kind-per-address, attach/detach, mount via unified storage path); new `PrinterWindow.cs` (works across all machines, Save as Text/PDF); menu items + VM/`IShellInteraction` wiring; per-machine config `State` section + bridge in `MainWindow.axaml.cs` (`RestoreMachineMedia` / `PersistMachineState`).
- **Launcher**: `RetroCore.UI.Sdl2/start-c128cpm.bat` — `machine.create c128` → `iec.attach 8 lle1571` → `mount drive <cpm.d64>` → `run`.

### Validation done
- Builds: all affected projects 0 warnings/0 errors (under `TreatWarningsAsErrors`).
- Tests (sequential): **Devices.IEC 78/78, C64 87/87 (incl. new `PrinterCaptureTests` 4/4), C128 45/45 (+1 skipped)**.
- `sync-port-status.ps1`: in sync.
- **Live-verified in the running Avalonia app** (screenshots): booted C64, opened IEC Devices window (four 1541s, correct catalogue dropdown, no lle1571), attached MPS-803 at device 4, typed a real `PRINT#4` job via the **paste queue** (raw SendKeys drops keys — use the paste queue / `Set-Clipboard` + Edit▸Paste), saw the two lines captured in the Printer window, and exported a valid PDF through the Save-as-PDF dialog.

### Open follow-ups (polish, all optional)
- Printer **graphics** (MPS bit-image → raster in PDF) — deferred by design ("text now, graphics later").
- Adopt `IPrinterMachine` on serial/parallel-printer machines (Tiki100, PC-LPT) so the same window shows their output.
- `machine.iec print <dev#> save <file>` CLI verb (list/attach/detach exist; flush verb doesn't).
- Commodore LCD (design step 7): bridge VIA0 PB(3-5) ↔ a new `IECBus`, then the same catalogue/windows apply.
- Flip `iec-device-slots-design.md` status to "implemented".

---

## PART 2 — Thread A (C128 CP/M `A>`): the open blocker + NEW disassembly

**Unchanged from the prior handoff** (`c128-cpm-and-iec-slots-HANDOFF-2026-06-27.md`, still authoritative for full context): CP/M Plus **fully signs on** over the genuine-ROM 1571 + burst (VDC 80-col, through `58K TPA`). After TPA the **8502 sticks in a KERNAL loop `$E3E6-$E55F` and never hands back to the Z80** to start the CCP. The drive sweeps the whole disk (tracks 18↔1); reads succeed (sync found, IDs match) — so it's a **terminate/hand-back** failure, not a read failure. `start-c128cpm.bat` now makes the LLE 1571 attachable in production, so it reaches this same milestone; it does NOT reach `A>` until this bug is fixed.

### NEW artifact — disassembly of the stall region `$E3E6-$E560`
C128 `kernal.bin` (16 KB = `$C000-$FFFF`; file offset = addr − `$C000`). Produced this session via the `CpuMOS6502Disassembler` (a throwaway NUnit harness, since deleted). This is the region the prior handoff asked for:

```
$E3E6  LDA $DD00        ; read CIA2 port A (IEC lines: PA6=CLK-in, PA7=DATA-in)
$E3E9  CMP $DD00        ; debounce — re-read, require two equal samples
$E3EC  BNE $E3E6
$E3EE  ASL A            ; shift PA7 (DATA-in) into carry
$E3EF  BCC $E425        ; DATA-in == 0  -> escape the bit loop (control/EOI path at $E425)
$E3F1  ROR $95          ; rotate received bit into byte accumulator zp $95
$E3F3  BCS $E3FA
$E3F5  JSR $E560        ; (just past dump end; $E557-$E55F = release/assert DATA)
$E3F8  BNE $E3FD
$E3FA  JSR $E557        ; $E557: LDA $DD00 / AND #$DF / STA $DD00  -> release DATA-out (bit5)
$E3FD  JSR $E545        ; $E545: LDA $DD00 / AND #$EF / STA $DD00  -> clear CLK-out (bit4)
$E400  NOP*4
$E404  LDA $DD00
$E407  AND #$DF         ; clear DATA-out
$E409  ORA #$10         ; set CLK-out
$E40B  STA $DD00
$E40E  DEC $A5          ; $A5 = bit counter
$E410  BNE $E3E6        ; loop until 8 bits received
$E412  TXA / PHA / LDX #$22 / JSR $E569 ...   ; byte assembled -> caller
...
$E545  LDA $DD00 / AND #$EF / STA $DD00 / RTS   ; CLK low
$E54E  LDA $DD00 / ORA #$10 / STA $DD00 / RTS   ; CLK high
$E557  LDA $DD00 / AND #$DF / STA $DD00 / RTS   ; DATA release (bit5=0)
```
(Full 120-line listing was captured to `%TEMP%\c128-kernal-stall-disasm.txt` during the run; regenerate with the harness pattern below if needed.)

### Analysis (what I can VERIFY from the code; NOT yet proven against our model)
- The polled hardware is **CIA2 port A (`$DD00`)** — the **standard/slow IEC lines** (PA4 CLK-out, PA5 DATA-out, PA6 CLK-in, PA7 DATA-in). This is a **software bit-banged fast-serial byte receive**: read DATA-in bit (ASL→carry), rotate into `$95`, toggle CLK, decrement bit-counter `$A5`, repeat 8×.
- Escape from the bit loop is at **`$E3EF BCC $E425`** — when DATA-in samples as **0** at that point (a control/EOI/terminate condition), it branches to `$E425` (→ `JSR $F757`, `JMP $E535`) instead of continuing to receive.
- **This receive loop works** (prior handoff: sync found, bytes accumulate) — the bug is the OUTER CP/M `$315x` RAM disk-helper re-requesting sectors forever, i.e. the terminate condition at `$E3EF`/`$E425` (or the outer loop) is never satisfied.

### The sharp new question for next session (unverified — do NOT assume)
This KERNAL loop reads **CIA2 `$DD00`** (slow IEC lines), but our production burst wiring (from the test harness, now in `C128Machine.WireLleBurst`) cross-feeds **CIA1** (`_cia1.OnSdrWrite ↔ lle.Cia.DeliverFastSerialByte`, whole-byte mode). **Confirm which channel CP/M's post-TPA transfer actually uses.** Two possibilities:
1. If the transfer here is genuinely CIA2 bit-banged, then whether the LLE 1571 drive is toggling the CIA2 DATA/CLK lines this loop reads — and whether it ever drives DATA-in=0 at `$E3EF` to signal terminate — is the crux. Check the drive-side signalling into CIA2, and whether our model asserts the terminate.
2. If it's really CIA1 burst and this `$DD00` loop is just the KERNAL's fast-serial capability probe / a fallback, then trace how control leaves it.

### Thread A — next steps (in order)
1. **Dump the live `$315x` RAM caller** (the CP/M 8502-side disk helper) during a run — that outer loop decides re-read vs terminate. The test harness (`Lle1571IecTests.Diag_C128_CpmAutoBoot_RealDisk`) already dumps rich state to `%TEMP%\lle1571-c128-cpm-*.txt`; add a disassembly of `$3150-$3180`ish from live RAM at the stall.
2. Determine whether the 8502 is reading CIA2 (`$DD00`) or the CIA1 burst path at the stall, and whether our LLE drive drives the corresponding DATA-in=0 terminate. Compare to a reference behaviourally (clean-room).
3. Separately: the long-run testhost crash (≥~60k `host.Run(2000)` iters → StackOverflow/AccessViolation) is still UNDIAGNOSED; bump iters + `--blame-crash-dump-type full`.

### How to regenerate the disassembly (harness pattern — it was deleted)
An NUnit test in `RetroCore.CPU.MOS6502/tests` extending `Cpu6502TestFixture`: read `kernal.bin` (walk up to `Emulated.Machines/ROMS/C128Roms/kernal.bin`), `Bus.Load((ushort)addr, romByte)` for the range, then `Cpu.Disassembler.Disassemble(start, end)` → sort keys → print `"$XXXX  <line>"`. `Bus.Load(addr, params byte[])`, `Cpu.Disassembler.DisassembleSingleInstruction(addr)`, and `Cpu.Disassembler.Disassemble(start,end)` are the APIs.

---

## Key paths / artifacts
- C128 KERNAL: `E:\Dev\Repos\Ronny\RetroCore\Emulated.Machines\ROMS\C128Roms\kernal.bin` (16 KB, `$C000-$FFFF`). Stall = `$E3E6-$E55F` (offset `$23E6-$2560`).
- 1571 ROM: `C:\Users\ronny\OneDrive\Documents\RetroCore\Drives\1571\ROMs\1571-rom.310654-05.bin` (32 KB). `Lle1571Drive.ResolveDefaultRom()` resolves it.
- CP/M disk: `C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\C128\Disks\cpm.system.622-3282252.d64`.
- RetroCore config root: `C:\Users\ronny\OneDrive\Documents\RetroCore\` (`config.json` global; `Machines/<Folder>/config.json` per machine — the IEC map persists in the `State` section).
- The only working CP/M wiring harness: `RetroCore.Devices.IEC/tests/Lle1571IecTests.cs` → `Diag_C128_CpmAutoBoot_RealDisk`.
- Prior handoff (full Thread-A context + burst round log): `c128-cpm-and-iec-slots-HANDOFF-2026-06-27.md`, `c128-lle1571-HANDOFF.md`; design: `iec-device-slots-design.md`.
- The Avalonia app assembly is `retrocore.exe` (window title "RetroCore") at `RetroCore.Desktop\bin\Debug\net9.0\retrocore.exe`; it boots `config.Global.LastMachineId` (default `appleii`).
