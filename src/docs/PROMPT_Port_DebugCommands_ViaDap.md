# Task: Port legacy `DebugCommands.*` into `Cli.BuiltInCommands` — BUT routed through the DAP interface, never directly

You are porting ~30 legacy files (≈16 K lines) of CLI debug commands into the modern NuGet CLI framework. **Every port MUST route through the DAP protocol layer — not directly into `CpuBase` / `MachineBase` / breakpoint managers.** When DAP doesn't yet support a feature the user needs, you STOP and surface a proposal before writing anything that bypasses DAP.

If you catch yourself writing `_cpu.Something(...)` or `machine.Bus.ReadMemory(...)` inside a command handler, you are off course — the design calls for `_dap.SendRequest(new ReadMemoryRequest { ... })`.

---

## 1. Background — why this exists, and why DAP-only

### The legacy

`E:/Dev/Repos/Ronny/RetroCore/Emulated.Debugger/` contains the legacy debugger's CLI. ~30 `DebugCommands.*.cs` files totalling ≈16 K lines, covering: memory dump & MMU-aware reads, disassembly, assembly, breakpoints (execution, data, conditional), watchpoints, registers, symbols, single-step / step-in / step-out / step-over / continue / reset, call-stack, instruction history, trace filters, script run/stop, emulation speed / turbo, hardware device info, machine-specific (ND100, ND500, PDP, C64) inspection commands.

It was written **before** RetroCore had a DAP server. Commands call `cpu.SomeMethod(...)`, `machine.ReadMemory(...)`, `debugger.AddBreakpoint(...)` directly. That was the right call at the time — no alternative existed.

### The NuGet side now

`Nuget/RetroCore.Debugger.Dap.*` exists:

- `Dap.Protocol` — 47 typed request classes (`ReadMemoryRequest`, `DisassembleRequest`, `ContinueRequest`, `SetInstructionBreakpointsRequest`, `EvaluateRequest`, `StackTraceRequest`, `ScopesRequest`, `VariablesRequest`, `SetBreakpointsRequest`, etc.) + matching response / event types.
- `Dap.Server` — `DapDebugSession` with a `SendRequest(DapRequest) : DapResponse` method. Its `Dispatch(...)` (line 316 of `DapDebugSession.cs`) already implements ~30 DAP command handlers — including `ReadMemory`, `WriteMemory`, `Disassemble`, `Continue`, `Pause`, `Next`/`StepIn`/`StepOut`/`StepBack`/`ReverseContinue`, `StackTrace`, `Scopes`, `Variables`, `SetVariable`, `Evaluate`, `SetInstructionBreakpoints`, `SetBreakpoints`, `SetFunctionBreakpoints`, `SetDataBreakpoints`, `DataBreakpointInfo`, `SetExceptionBreakpoints`, `Modules`, `LoadedSources`, `ExceptionInfo`, `SymbolList`.
- `Dap.Cli` — exposes `dap.start`, `dap.stop`, `dap.status`. That's all it does today.

### The design rule for this port

**DAP becomes the single abstraction over the debugger.** CLI commands are thin adapters that translate user-typed text into a typed `DapRequest`, call `_session.SendRequest(req)`, and render the `DapResponse.Body` as a table / list / hex dump. UI hosts (retrocore-cli, Avalonia host, future remote hosts) all talk the same DAP protocol. No command reaches past DAP into `CpuBase` directly. Ever.

### What to do when DAP can't express something

Some legacy commands need facts DAP doesn't model — typical examples:

- MMU-mapped reads (legacy `M!` / `MP`) where the address-translation is machine-specific.
- Physical vs virtual memory dumps (ND500 has both).
- Symbol lookup at an arbitrary address (DAP has `SymbolList` but likely not "what's at PC").
- Assembler (`A` / `ASM` / `ASM!`) — DAP has no request type.
- Trace filter toggles that legacy CLI drives (`TRACE ON`, `TRACE PC=XXXX`).
- Conditional / hit-count breakpoints that legacy has but DAP's stubs may not expose.

When you hit one of these, DO NOT write a back-door that calls `machine.Bus.ReadMemory()` "just this once". Instead:

1. Stop the port of that command.
2. Record a proposal in `DOCS/DAP_Extensions_Needed.md` (create the file). Each proposal: legacy command, what it needs, recommended DAP extension (either a new command in the `DapCommands` constants + new request/response types in `Dap.Protocol`, OR a new non-DAP-standard command like `custom/mmuMap` that follows DAP's request/response envelope).
3. Move on to the next command.
4. At the end, deliver the proposal list to the user for approval. DAP extensions get done in a separate pass.

---

## 2. Scope — which legacy files are in, which are out

### IN scope (port these)

Generic debugger commands — map to a new `DebugCommandModule` (or `CpuCommandModule`, see §3.1) in `Cli.BuiltInCommands`:

| Legacy file | Lines | Commands — what to port |
|---|---|---|
| `DebugCommands.DebugStepper.cs` | 2626 | `step` / `next` / `stepout` / `continue` / `pause` / `reset` / `run` → DAP Continue, Next, StepIn, StepOut, Pause, Restart. Skip any ND100-specific stepping (that's in `DebugStepper.ND100` — out of scope). |
| `DebugCommands.AdvancedBreakpoints.cs` | 904 | `break <addr>` / `break clear` / `break list` / `break cond <n> <expr>` / `break hit <n> <count>` → DAP `SetInstructionBreakpoints`. Conditional / hit-count: propose DAP extension if current DAP stub doesn't support. |
| `DebugCommands.CodeAnalysis.cs` | 1011 | `disasm` / `D` / `D <addr> <count>` → DAP `Disassemble`. |
| `DebugCommands.MemoryMap.cs` | 925 | `M` / `mem <addr> <len>` / `dump` → DAP `ReadMemory`. Physical/virtual/MMU variants → propose DAP extension. |
| `DebugCommands.RegisterInfo.cs` | 518 | `regs` / `regs <name> <value>` → DAP `Scopes` + `Variables` (registers are "Registers" scope) + `SetVariable`. |
| `DebugCommands.Devices.cs` | 1793 | `devices list` / `device status <name>` → DAP `Modules` (each chip = one module). Write-access (poke I/O port): propose DAP extension. |
| `DebugCommands.Emulation.cs` | 334 | `turbo on/off` / `speed <hz>` → currently local CpuTickState in retrocore-cli; migrate into generic `CpuBase.TurboMode` + a new DAP "custom/setSpeed" extension OR keep local to the runner (user decision — propose both). |
| `DebugCommands.History.cs` | 302 | `history` / `history <n>` → reads CpuBase's trace ring. No DAP request type exists. Propose `custom/traceRing` DAP extension. |
| `DebugCommands.Help.cs` | 722 | Already covered by `Cli.Core`'s built-in `help`. **SKIP.** |
| `DebugCommands.Misc.cs` | 149 | `hex` / `dec` / `oct` number-format toggle. Host-local, not DAP. Skip unless user asks. |
| `DebugCommands.Log.cs` | 67 | `log on/off` → host-local. Skip. |
| `DebugCommands.Scripts.cs` | 1262 | Already covered by `Cli.Scripting`. **SKIP.** |
| `DebugCommands.Machines.cs` | 1093 | Already covered by `MachineCommandModule` in `Cli.BuiltInCommands`. **SKIP.** |

### OUT of scope (do NOT port — flag only)

- `DebugCommands.ND.cs` (2918 lines), `DebugCommands.PDP.cs` (172), `DebugCommands.DebugStepperND100.cs` (285), `DebugCommands.SimhSync.cs` (477), `DebugCommands.Mon.cs` (725) — all ND / PDP / SIMH-specific. Those machines aren't in the NuGet ecosystem yet. When they're ported, these go into machine-specific packages, not `Cli.BuiltInCommands`. Flag as "out of scope for this task — defer".

---

## 3. What to produce

### 3.1 File layout

Create a new command module family in `Cli.BuiltInCommands`:

```
src/Commands/RetroCore.Commands.BuiltIn/src/Modules/
  DebugCommandModule.cs              (new — cpu.* / break.* / step.* / mem.* / disasm.* / regs.*)
```

Rationale for ONE module: the legacy split-by-file was organizational, not architectural. The DAP-routed versions are all thin wrappers around `_session.SendRequest(...)` — keeping them in one file makes the DAP-dispatch pattern obvious and avoids 10 near-empty files. Split later if the file exceeds ~1000 lines.

**Command names** — pick canonical forms, not the short legacy letters:

| Command | DAP request |
|---|---|
| `cpu.regs` | `Scopes` + `Variables` on the Registers scope |
| `cpu.regs.set <name> <value>` | `SetVariable` |
| `cpu.pc` | `Variables` on Registers scope, filtered to PC (or keep as a thin client-side convenience wrapping `Variables`) |
| `cpu.step` | `StepIn` |
| `cpu.next` | `Next` (step-over) |
| `cpu.stepout` | `StepOut` |
| `cpu.stepback` | `StepBack` (returns "not supported" by default — DAP reverse execution is optional) |
| `cpu.continue` | `Continue` |
| `cpu.pause` | `Pause` |
| `cpu.stack` | `StackTrace` |
| `mem.read <addr> [--count N]` | `ReadMemory` |
| `mem.write <addr> <bytes-hex>` | `WriteMemory` |
| `mem.dump <addr> [--count N]` | `ReadMemory` + local hex+ASCII formatter (same shape as the existing demo `cpu.mem`) |
| `disasm [--addr X] [--count N]` | `Disassemble` |
| `break.set <addr>` | `SetInstructionBreakpoints` (add to the current set) |
| `break.clear [--addr X]` | `SetInstructionBreakpoints` (remove one / all) |
| `break.list` | client-side cache (we sent the list; no DAP query) OR `Evaluate` with a custom expression — propose the cleanest version to the user |
| `break.func <name>` | `SetFunctionBreakpoints` |
| `watch.set <addr>` | `SetDataBreakpoints` |
| `watch.clear` | same |
| `eval <expr>` | `Evaluate` |
| `modules` | `Modules` |
| `sources` | `LoadedSources` |

**DO NOT** use single-letter commands (`D`, `M`, `B`). Tab-complete makes longer names free; the demo already has `cpu.mem` / `cpu.regs` from prior work.

### 3.2 Module shape

The module ctor takes a `DapDebugSession` via `ICommandContext.Services`. There's a design choice here:

1. **Direct**: inject `DapDebugSession` concrete. Simple. But `DebugCommandModule` then lives in a package that references `Dap.Server`.
2. **Interface**: define `IDapRequestSink { DapResponse SendRequest(DapRequest); }` in `Dap.Protocol` (if it isn't there already — check first with grep), inject that. `DebugCommandModule` only depends on `Dap.Protocol`.

Pick (2) if `IDapRequestSink` already exists. Otherwise pick (1) and note it for cleanup. Do not invent a new interface silently.

### 3.3 Handler pattern — the only shape allowed

```csharp
[Command("cpu.step", Description = "Step one instruction (DAP StepIn).")]
public void CpuStep(ICommandContext ctx)
{
    if (!_session.IsAttached) { ctx.Output.WriteError("No machine attached."); return; }
    DapRequest req = new DapRequest
    {
        Command = DapCommands.StepIn,
        Arguments = new StepInArguments { ThreadId = 1 },
    };
    DapResponse resp = _session.SendRequest(req);
    if (!resp.Success)
    {
        ctx.Output.WriteError("DAP StepIn failed: " + (resp.Message ?? "(no message)"));
        return;
    }
    ctx.Output.WriteLine("Stepped.");
}
```

If a command writes code that touches `_session.Machine.Cpu` or `_session.Machine.Bus`, the PR is rejected. The boundary is enforced.

### 3.4 When DAP returns `Success = false, Message = "Command not supported"`

Don't fall back to direct access. Write the command handler anyway (calls DAP, gets `unsupported`, prints the message to the user), and add the command to `DOCS/DAP_Extensions_Needed.md`. User decides whether to extend DAP next.

---

## 4. Files you'll touch / create

### Create
- `src/Commands/RetroCore.Commands.BuiltIn/src/Modules/DebugCommandModule.cs`
- `src/Commands/RetroCore.Commands.BuiltIn/tests/DebugCommandModuleTests.cs` (use the existing test fakes at `src/Commands/RetroCore.Commands.BuiltIn/tests/Fakes.cs`)
- `DOCS/DAP_Extensions_Needed.md` — running log of gaps

### Modify
- `src/Commands/RetroCore.Commands.BuiltIn/src/RetroCore.Commands.BuiltIn.csproj` — add the needed DAP reference (Protocol or Server per §3.2 decision).
- `src/Apps/RetroCore.Cli/Program.cs` — register `DapDebugSession` (or wrapper) via `ExtraServices` so the new module's ctor injection resolves it.
- `src/Apps/RetroCore.Cli/CpuDebugCommandModule.cs` — **delete** once the generic module is ready; its role was an interim stand-in. The generic replacement lives in the shared package.

### Read-only reference (do not modify)
- `Emulated.Debugger/DebugCommands.*.cs` — legacy source, the thing being ported semantically.
- `src/Debugger/RetroCore.Debugger.Dap.Protocol/src/Requests/*.cs` — typed request DTOs.
- `src/Debugger/RetroCore.Debugger.Dap.Server/src/DapDebugSession.cs` — the dispatch target.

---

## 5. Ambiguities — ASK before choosing

Post your answers as a numbered list in your FIRST message; wait for the user before writing any code.

1. **Module split** — single `DebugCommandModule` (§3.1) or multiple (`CpuCommands`, `MemoryCommands`, `BreakpointCommands`)?
2. **Dependency layer** — does `IDapRequestSink` exist in `Dap.Protocol` today? (Run: `grep -rn "interface IDapRequestSink" src/Debugger/RetroCore.Debugger.Dap.Protocol/src/`.) If yes, inject it. If no, propose creating it there vs injecting the concrete `DapDebugSession`.
3. **Command naming** — confirm `cpu.*` / `mem.*` / `break.*` / `watch.*` / `disasm` / `eval` / `modules` (§3.1 table) or propose changes.
4. **`break.list`** — is there a DAP way to query current breakpoints, or does the client maintain a local mirror of what it sent? (Hint: the DAP protocol makes the client authoritative — `SetBreakpoints` REPLACES the list. So `break.list` reads a client-side mirror. Confirm pattern.)
5. **Non-DAP host-local commands** (`hex` / `dec` / `log on/off`) — skip entirely in this pass, or ship as explicitly-host-only `host.*` commands?
6. **`cpu.step` threadId** — all NuGet machines are single-thread (thread ID 1). Hardcode or expose `--thread`? Recommend hardcode for the 8-bit machines, expose later when multi-core ports arrive.

---

## 6. Outcome — what "done" looks like

1. `DebugCommandModule.cs` builds and ships with ≥20 commands listed in §3.1's table.
2. Every single command dispatch goes through `_session.SendRequest(dapRequest)`. Zero direct CpuBase / MachineBase / Bus access in command handlers.
3. `DOCS/DAP_Extensions_Needed.md` populated with every legacy feature that hit a DAP gap, with the proposed extension shape for each (new command name, arg DTO shape, response DTO shape). User will approve these in a follow-up.
4. The interim demo-local `retrocore-cli/CpuDebugCommandModule.cs` is removed; its users (the demo) automatically inherit the generic module because `CliIntegrationBootstrap` already reflects over `Cli.BuiltInCommands`.
5. Existing tests pass: `Cli.BuiltInCommands` 28+/28+ (grows by the new tests you write), `Cli.Hosts.Sdl2` 31/31, Dragon 69/69, Tiki 22/22, AppleII 15/15.
6. Commit with: "Port legacy DebugCommands.* into DAP-routed DebugCommandModule (Cli.BuiltInCommands)".

---

## 7. Validation — how to prove correctness

### Unit tests (add to `Cli.BuiltInCommands.Tests`)

Use the existing `FakeSession` / `RecordingContext` / `RecordingSink` fakes at `src/Commands/RetroCore.Commands.BuiltIn/tests/Fakes.cs`. Introduce a `FakeDapSession : IDapRequestSink` (or equivalent) that records every request and returns canned responses.

Per command, verify:
- **Request shape** — fake DAP records the exact `DapRequest.Command` string + typed arguments.
- **Response mapping** — given a canned `DapResponse.Body`, the command output includes the expected fields (e.g. `cpu.step` on success prints "Stepped. PC = 0x....").
- **Error path** — when DAP returns `Success=false`, the command writes to `ctx.Output.WriteError`.
- **Unsupported path** — when DAP returns "Command not supported", the command writes a clear error and suggests the DAP extension proposal document.

Concrete test names:
- `Step_SendsStepInRequest_WithThreadId1`
- `Continue_SendsContinueRequest`
- `Pause_WhenDetached_WritesError_NoDapRequest`
- `MemRead_SendsReadMemoryRequest_WithParsedAddress`
- `MemDump_FormatsResponseAsHexAndAscii`
- `Disasm_SendsDisassembleRequest_WithAddrAndCount`
- `Regs_SendsScopesThenVariables_ForRegistersScope`
- `BreakSet_SendsSetInstructionBreakpoints_WithAccumulatedList`
- `BreakList_ReturnsClientSideMirror`
- `Eval_SendsEvaluateRequest_EchoesResult`
- `UnsupportedCommand_WritesClearError_DoesNotFallback`

### Integration smoke

Build the retrocore-cli. Launch. `machine.start dragon32`. Open overlay:

```
cpu.pause
cpu.regs          → Table of PC, A, B, X, Y, S, DP, CC values via DAP.
disasm            → 10 instructions at PC via DAP.
mem.read 0x8000 32 → Hex dump via DAP.
cpu.step          → PC advances.
cpu.step          → PC advances.
cpu.continue      → auto-tick resumes.
cpu.pause         → stop again.
break.set 0xA000  → set via DAP.
cpu.continue      → runs until the breakpoint triggers.
```

If any of those commands print "Command not supported" from DAP, that's expected for the gap cases — note them and move on.

---

## 8. What to return to the user

1. Commit SHA.
2. Summary:
   - Files added (list).
   - Files modified (list).
   - Files removed (`retrocore-cli/CpuDebugCommandModule.cs`).
   - Tests added (count).
   - Commands ported (list with `command → DapCommands.Foo` mapping).
3. Contents of `DOCS/DAP_Extensions_Needed.md` (or a link to it + counts).
4. Answers to §5.
5. Any divergence from legacy behaviour, with rationale. If zero, say so.

---

## 9. Hard rules — violating any voids the PR

- **DAP or nothing.** Command handlers send DAP requests. They do NOT call `CpuBase`, `MachineBase`, `Bus`, or any debugger manager directly.
- When DAP can't do something, WRITE IT DOWN in `DOCS/DAP_Extensions_Needed.md`; never paper over it with direct access.
- Port legacy BEHAVIOUR, don't copy legacy STRUCTURE. The one-file-per-command-family split is legacy organization; it doesn't survive the port.
- No LINQ, no `foreach`, no `async`/`await`, no `Silk.NET`.
- No `Microsoft.Extensions.Logging` — use `RetroCore.Common.Logger` if logging needed.
- One public type per file, filename matches type.
- `dotnet format` clean before commit.
- Tests are real — no `Assert.Pass()` filler.
- No Claude/AI attribution in commits.

Begin by (a) reading the legacy `DebugCommands.DebugStepper.cs` + `DebugCommands.MemoryMap.cs` + `DebugCommands.CodeAnalysis.cs` to internalise the semantics, (b) reading `src/Debugger/RetroCore.Debugger.Dap.Server/src/DapDebugSession.cs` lines 316–431 to see exactly which DAP commands are already implemented vs stubbed, (c) posting your §5 answers, (d) waiting.
