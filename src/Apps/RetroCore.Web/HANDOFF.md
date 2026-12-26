# RetroCore WASM Front End — HANDOFF

Full path: `E:\Dev\Repos\Ronny\RetroCore\src\Apps\RetroCore.Desktop.Wasm\HANDOFF.md`

A browser (Blazor WebAssembly) front end for the RetroCore C# emulators. Runs the **same**
UI-neutral `RetroCore.Hosting` engine the Avalonia/SDL2 hosts use; the only difference is
the engine is driven single-threaded from `requestAnimationFrame` (the browser has no background thread).

---

## 1. Project shape (READ FIRST)

- **One project now.** `RetroCore.Hosting.Machines.WASM` (the host-glue library) was **merged into this
  app** (2026-06-25) — the app was its only consumer. The 7 glue files live in `Host\`:
  `RetroCoreWasmHost.cs` (composition root), `BrowserDapTransport.cs`, `BlazorDisplaySurface.cs`,
  `BrowserKeyMap.cs`, `WasmConsole.cs`, `WasmMachineFactory.cs`, `WasmRomStager.cs`.
  - ⚠ Those files still use namespace `RetroCore.Hosting.Machines.Wasm` (kept to avoid `using` churn).
    Slightly odd inside a `UI.RetroCore.Wasm` project; rename later if desired.
- **SDK:** `Microsoft.NET.Sdk.BlazorWebAssembly`, `net9.0`, `InvariantGlobalization`.
- **Refs:** Hosting + Cli.Hosts.Abstractions + Cli.Hosts + the machine packages (see `.csproj`).

### Build / run / test (all scripts in this folder)

| Command | What |
|---|---|
| `.\run-fast.ps1` | **AOT publish + serve — FULL SPEED. Use this.** (~15-20 min build) |
| `.\run.ps1` | interpreted `dotnet run` — fast rebuild, ~20× slower runtime |
| `.\scripts\stage-wasm-assets.ps1` | copy ROMs from `%Documents%\RetroCore\Machines\*\ROMs` → `wwwroot\retrocore-assets` + manifest. **Defaults to the app's machines** (`-All` for everything, `-Machines a,b` explicit). |

> ⚠ **`dotnet run --no-build` serves STALE output** (cost hours of confusion this session). For an
> iteration that must reflect a code change, use a plain `dotnet run` (it rebuilds + re-stages). Always.

> ⚠ AOT publish is **CPU-heavy** — it competes with the running emulator on the user's box (the C64
> drops to ~0.7 MHz while a publish runs). Don't publish while the user is using the app.

---

## 2. Architecture in one screen

- **Engine driving:** `EmulationEngine.TickFrame()` (added for WASM) is called from `requestAnimationFrame`
  (`wwwroot/retrocore.js` RAF loop → `Home.OnAnimationFrame`). It is a **wall-clock CYCLE-paced governor**:
  accrues owed cycles from real elapsed time, runs whole frames, subtracts ACTUAL cycles consumed → locks
  to the rated clock (~1 MHz/50 FPS for C64) independent of monitor refresh. `TickOnce` already gates on
  `_autoRun` (so `SetAutoRun(false)` freezes the CPU in WASM — used by the debugger).
- **Host (`RetroCoreWasmHost`):** owns the engine, `MachineCatalogue` (empty paths — discovers machines
  from already-loaded assemblies forced in via `Program.cs` `machineAssemblies` list), `MachineSession`,
  display surface, ROM stager, CLI bootstrap, DAP tunnel, terminal/serial bridges.
- **Video:** engine publishes ARGB triple-buffer → host swizzles to RGBA → `retrocore.js` `putImageData`.
- **Audio:** `AudioPump.Fill` pull model → JS `ScriptProcessorNode` ring (main thread).
- **Input:** char keyboard (printable → `EnqueueText`, else `EnqueueKey`); JS skips forwarding when
  `typingInField()` so CLI/forms don't reach the guest.
- **Assets:** see `docs\WASM-ASSET-MODEL.md` — machines read `System.IO` from MEMFS; host fetches ROMs
  over HTTP into MEMFS **on demand at boot**; disks/carts mount from upload as in-memory streams.
- **JS interop:** one `window.retrocore` IIFE in `wwwroot/retrocore.js`. `Home.razor` is the only page.

---

## 3. What's done + verification status (be honest with the next dev)

| Feature | State | Verified how |
|---|---|---|
| Machine gallery, boot, on-demand ROMs | DONE | live (C64/BBC boot, render) |
| Real-time cycle governor | DONE | live (C64 ~1 MHz independent of RAF) |
| Char keyboard, audio, fullscreen, reset/power-cycle | DONE | live |
| Disks/cartridges + drag-drop | DONE | live (mount/insert) |
| Virtual keyboard | DONE | live |
| Top menu (Machines / View / Disks / Cartridges / …) | DONE | live |
| View → Chips / Display info / About (build+version) | DONE | live |
| View → CLI (live REPL, **Tab completion**, **pop-out window**) | DONE | live (`machine.list`, Tab) |
| Resizable side panels | DONE | live (drag 460→610) |
| **Debugger P1** (registers/disasm/memory/stack) | DONE | live (C64: PC, 19 regs, 44 disasm) |
| **Debugger P2** (continue/break/step/restart) | DONE | live (pause freezes, step advances) |
| **Debugger P3** (breakpoints/watch/CPU-trace) | DONE | live (bp toggle, watch, 200 trace lines) |
| **DAP tunnel P4** (external VS Code via gateway :4711) | DONE | live (mock gateway: initialize round-trip + event + **split-frame** reassembly) |
| **Terminal bridge** (char devices over gateway 0x01/0x02) | PARTIAL | register live-verified; **byte round-trip NOT observed** (no staged console machine emits — see gaps) |
| **Web Serial P5** (`navigator.serial`) | SCAFFOLD | compiles + menu renders; **UNVERIFIED** (needs Chrome + gesture + hardware) |
| Asset model + persistence options | DOCUMENTED | `docs\WASM-ASSET-MODEL.md` |

**Verification method used throughout:** headless Puppeteer (`scratchpad/*.js`) + a Node `ws` mock
gateway. Read GROUND TRUTH (main-window stats / raw snapshot JSON), not the lagging debugger UI.

---

## 4. The debugger (the big piece) — how it works

Spec derived from the Avalonia debugger: `docs\WASM-DEBUGGER-SPEC.md` (3-agent extraction of
`RetroCore.Desktop\Debugger\`).

- **Architecture:** the debugger window is a **dumb HTML page** (`wwwroot/debugger-popout.html`, no WASM
  runtime) that talks to the main window over a **BroadcastChannel** (`retrocore-debugger`). The main
  window runs the real `DapDebugSession` (via `DebugGate`) and relays snapshots / executes commands. This
  sidesteps the cross-window second-WASM-instance problem. (The CLI pop-out uses the same pattern,
  channel `retrocore-cli`.)
- **Data:** `Host.DebuggerSnapshot(memHex)` reads directly from `CpuBase` (regs/disasm/memory/stack) →
  JSON. `Host.DebuggerCommand("continue"|"pause"|"step"|"restart")`, `DebuggerToggleBreakpoint`,
  `DebuggerAddWatch/RemoveWatch`, `DebuggerSetTrace`. All mirror the Avalonia `DapSession`.
- **GOTCHA (cost hours):** with the debug session attached, per-instruction `ShouldBreak` makes the
  **interpreted** CPU crawl (~0.06 MHz), the long frames block the single thread, so the debugger window's
  poll→snapshot **starves and shows a stale (paused) state though the machine resumed.** AOT fixes the
  slowness. When debugging WASM control flow, read main-window MHz as ground truth, not the debugger UI.
- **Trace ring GOTCHA:** the ring is only a SINK — nothing records unless `cpu.TracingEnabled=true` AND a
  `Tracer` is bound (`cpu.CreateDisassemblyTracer()`), not just `EnableTraceRingBuffer`.

---

## 5. Transports (DAP tunnel + terminal + serial)

Reference brief: `BROWSER-TRANSPORTS-TASK.md` (note: it still names the old `Cli.Hosts.WASM`).
Tested Python gateway: `..\Apps\WebSocketGateway\retrocore_gateway.py` (WS :8765 emulator, TCP :5001
terminals, DAP :4711). Frames: `0x01/0x02` term in/out, `0x30/0x31` DAP in/out, JSON `register`.

- **DAP tunnel (DONE):** `DapDebugSession.AddTransport/RemoveTransport` (new public seam) + new
  `Host/BrowserDapTransport.cs` — a PUSH-driven `IDapServerTransport` (`FeedBytes` + incremental
  Content-Length framer, since WebSocket frames don't align to DAP messages). Registered on the SAME
  session as the in-window debugger → an external VS Code is a 2nd client. **View → Gateway** connects.
- **Terminal bridge (PARTIAL):** `Host.GatewayRegisterJson()` enumerates `CharacterDevices.Devices`,
  subscribes `OnByteOutput`→`0x02`; `FeedTerminal(id,data)`→`TryWriteBytes`. Register verified; byte
  round-trip not observed (no staged console-emitting machine).
- **Web Serial (SCAFFOLD):** `Host.SerialConnect/Disconnect/Feed` + `retrocore.js`
  `serialConnect/serialWrite/serialDisconnect` (`navigator.serial`). **View → Web Serial**. Unverified.
- **Decision:** implemented as **host-level bridges**, NOT the brief's per-device
  `WebSocketGatewayTransport : IConsoleTransport` in `Transports.Tcp #if BROWSER`. Functionally
  equivalent; simpler given the shared WebSocket + JS-interop seam. Refactor to the brief's structure if
  alignment matters.

---

## 6. Known gaps / next work (priority order)

1. **Stage a console machine to live-test the terminal byte round-trip.** Blocked because: no staged
   machine auto-emits to a char device (C64/BBC/ZX use framebuffers); CP/M emits only when a loaded `.com`
   calls BDOS AND has **no `.com` load path in WASM** (doesn't implement `IProgramLoadable`); CP/M's
   assets aren't staged anyway. Fix = give CP/M an `IProgramLoadable` `.com` drop path (a real feature
   too), or add a CP/M system image to the staged set.
2. **IndexedDB persistence (recommended).** Today MEMFS + mount streams are per-session (wiped on reload).
   `docs\WASM-ASSET-MODEL.md §6` lays out the plan: IndexedDB asset cache (uploaded disks + ROMs survive
   reload, offline boot) → OPFS-backed writable disks → PWA/Cache API → localStorage config.
3. **CP/M / PC-AT ROM sourcing.** CP/M won't boot (no staged system). **PC/AT now stages a BIOS** (14
   files from Documents) so the csproj "can't get a BIOS" comment is stale — PC/AT may POST; verify.
4. **Web Serial runtime verification.** Needs Chrome/Edge + a click + a real/loopback serial port.
5. **ZX / C128 black-screen** (lower priority; pre-existing, may be confounded by in-flight machine edits).
6. **Azure Static Web App deploy** — `DEPLOY.md` + `deploy/azure-static-web-apps.yml`; user provides the
   token + workflow placement.
7. **Optional:** refactor transports to the brief's `IConsoleTransport` structure; rename the `Host\`
   namespace; build the full debugger parity set (Console REPL / DAP log / threads / presets — Avalonia
   has them, WASM has the core).

---

## 7. Hard-won gotchas (don't relearn these)

- `dotnet run --no-build` serves stale output — always fresh `dotnet run` to verify a change.
- Host was `AddSingleton` but depends on the **scoped** `HttpClient` → "Cannot resolve scoped service from
  root" **blanks the page under `dotnet run`** (Dev validates scopes) but AOT-publish (Prod) tolerates it.
  Host is now **`AddScoped`** (one scope in WASM = effectively singleton).
- "No machines discovered" → must force-load machine packages BY NAME (`machineAssemblies` in
  `Program.cs`); the compiler elides unreferenced assemblies and there's no `GetEntryAssembly` scan.
- `RomManager.ComputeMd5` → browser SubtleCrypto has **no MD5**; it try/catches to `string.Empty`. Use
  SHA-256 for any new integrity work.
- `SoundMixer.StartStatisticsMonitor` Thread.Start is try/catch'd (PlatformNotSupported in WASM).
- Never kill processes by name (Chrome!). Only kill tracked PIDs. (User was burned once.)
- `dotnet run` interpreted boot in headless Puppeteer is slow (~20-30s) — set generous waits.

---

## 8. Doc map

| Doc | Subject |
|---|---|
| `HANDOFF.md` (this) | overall state + next work |
| `docs\WASM-ASSET-MODEL.md` | how machines get ROMs/disks + persistence/improvement options |
| `docs\WASM-DEBUGGER-SPEC.md` | debugger spec (from Avalonia) + phased plan |
| `BROWSER-TRANSPORTS-TASK.md` | transports brief (P4/P5) — names the old lib (stale) |
| `DEPLOY.md` | Azure Static Web App deploy |
| memory `project_wasm_blazor_host.md` | the running detailed log of this work |
