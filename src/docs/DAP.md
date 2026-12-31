# RetroCore.Debugger.Dap — Ecosystem README

Debug Adapter Protocol (DAP) implementation for the RetroCoreLabs Emulation
ecosystem. Three NuGet packages split along clean tiers, five transports,
100% command coverage against the DAP 1.62 spec, parity-tested against the
`libdap` C reference library.

- **Spec:** <https://microsoft.github.io/debug-adapter-protocol/specification>
- **Reference C library:** <https://github.com/RetroCoreLabs/libdap> (local checkout `~/repos/libdap`)

---

## Table of contents

1. [What this is](#1-what-this-is)
2. [Package layout](#2-package-layout)
3. [Quick start](#3-quick-start)
4. [Installation](#4-installation)
5. [Transports](#5-transports)
6. [Attaching a server to a MachineBase](#6-attaching-a-server-to-a-machinebase)
7. [Writing a client](#7-writing-a-client)
8. [Convenience wrappers](#8-convenience-wrappers)
9. [Events](#9-events)
10. [Reverse requests](#10-reverse-requests)
11. [Command coverage](#11-command-coverage)
12. [libdap parity](#12-libdap-parity)
13. [VS Code integration](#13-vs-code-integration)
14. [Extension points](#14-extension-points)
15. [Testing](#15-testing)
16. [Performance](#16-performance)
17. [Design decisions](#17-design-decisions)
18. [File & namespace layout](#18-file--namespace-layout)
19. [Building & running tests](#19-building--running-tests)
20. [Contributing](#20-contributing)
21. [License](#21-license)

---

## 1. What this is

A production-quality DAP server + client for C# emulator projects. Designed
for the RetroCore NuGet ecosystem but usable by any .NET 9 consumer.

**Key properties:**

- **Attachable** — `DapDebugSession.Attach(MachineBase)` auto-wires into the
  CPU's existing debugger hooks (`IDebuggerHost`, `ICpuTracer`,
  `IWatchpointManager`, bus-memory-accessed events). No per-machine plumbing.
- **Transport-agnostic** — one session, five transports (in-process / TCP /
  stdio / Unix socket / named pipe). Same handler code serves all of them.
- **Zero `Emulated.*` coupling** — the NuGet ecosystem is one-way-isolated
  from the legacy `Emulated.*` DAP module. No shared types, no
  `ProjectReference` crossing the boundary.
- **553 tests green**, including real TCP loopback round-trips, adversarial
  stream tests, concurrency stress (1000 × 8 threads), libdap parity
  fixtures, and scripted scenario replay.
- **Full DAP 1.62 command surface** — every request dispatched, every event
  emittable, every capability flag modelled.
- **libdap parity extensions** — virtual/physical address-space data
  breakpoints, `consoleEnable`/`consoleWrite`/`symbolList` custom commands.

---

## 2. Package layout

```
Abstractions + Common + CPU.Base + Machines.Base + Debugger.Abstractions
          │
          ▼
    Dap.Protocol          ← pure DTOs, enums, constants, framing
          │
   ┌──────┴──────┐
   ▼             ▼
Dap.Server   Dap.Client    ← never reference each other; both talk via
                              IDapRequestSink (in-proc seam in Protocol)
```

| Package | Tier | Role |
|---------|------|------|
| `RetroCore.Debugger.Dap.Protocol` | 1 | Pure contracts — every DTO, enum, constant, Content-Length framer, `JsonSerializerOptions`, transport interfaces. |
| `RetroCore.Debugger.Dap.Server` | 3 | `DapDebugSession` + 5 `IDapServerTransport` impls + 30 request handlers. Attaches to `MachineBase` via existing `AttachDebugger` hook. |
| `RetroCore.Debugger.Dap.Client` | 3 | `DapClient(IDapTransport)` + 5 transport impls + typed convenience wrappers + 17 named-delegate event sinks. Does NOT reference Server. |
| `RetroCore.Debugger.Dap.Parity.Tests` | test | Fixture-driven cross-package regression suite against `libdap` + DAP 1.62. |
| `src/Apps/DapSmokeRunner` | tool | End-to-end smoke binary that drives the same scenario across every transport and asserts identical observable state. |

---

## 3. Quick start

### Server side — attach to any `MachineBase`

```csharp
using RetroCore.Debugger.Dap.Server;

MachineBase machine = /* your Cpm80Machine / Tiki100Machine / ... */;

DapDebugSession session = new DapDebugSession(new DapSessionOptions
{
    AdapterId = "retrocore",
    ServerName = "RetroCore DAP",
});

session.Attach(machine);               // auto-wires cpu.Debugger, cpu.Tracer, bus.MemoryAccessed
session.StartTcp(port: 4711);          // optional — for external clients (VS Code)
// session.StartStdio();               // alternative — child-process adapter mode
// session.StartNamedPipe("retrocore-dap");
// session.StartUnixSocket("/tmp/retrocore.sock");
```

### Client side — same binary, direct dispatch

```csharp
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Client.Convenience;

IDapTransport transport = new InProcessTransport(session);
DapClient client = new DapClient(transport);
transport.Open();

var caps = client.Initialize("retrocore");
client.SetInstructionBreakpoints(new InstructionBreakpoint { InstructionReference = "0x0100" });
client.Launch(stopOnEntry: true);
client.ConfigurationDone();

client.Stopped += body => Console.WriteLine($"paused: {body.Reason}");

client.Continue();
```

### Client side — remote over TCP

```csharp
IDapTransport transport = new TcpTransport("127.0.0.1", 4711);
DapClient client = new DapClient(transport);
transport.Open();
// Same API — identical semantics over the wire.
```

---

## 4. Installation

```bash
# Just the DTOs + framer (shared)
dotnet add package RetroCore.Debugger.Dap.Protocol

# Server — for emulator hosts that want to expose a debug session
dotnet add package RetroCore.Debugger.Dap.Server

# Client — for debug front-ends (UI debuggers, CLI tools, test harnesses)
dotnet add package RetroCore.Debugger.Dap.Client
```

**Requirements:** .NET 9. `Nullable` enabled. Zero external runtime
dependencies beyond `System.Text.Json` (transitive through .NET 9 BCL).

---

## 5. Transports

| Transport | Server class | Client class | Use case |
|-----------|--------------|--------------|----------|
| **In-process** | implicit via `IDapRequestSink` on `DapDebugSession` | `InProcessTransport(IDapRequestSink)` | Same binary — UI debuggers, smoke tests. Zero JSON, zero sockets, zero extra threads. |
| **TCP** | `TcpServerTransport` + `TcpServerConnection` | `TcpTransport(host, port)` | Remote debugging (VS Code default). Multi-client broadcast supported. |
| **Stdio** | `StdioServerTransport` | `StdioTransport` | Child-process adapter mode. VS Code's default `type` launch. |
| **Named pipe** | `NamedPipeServerTransport(name)` | `NamedPipeTransport(name, server=".")` | Cross-process local IPC, cross-platform via `System.IO.Pipes`. |
| **Unix socket** | `UnixSocketServerTransport(path)` | `UnixSocketTransport(path)` | POSIX IPC — Linux/macOS + Windows 10+ (AF_UNIX). |

All non-in-proc transports share the same Content-Length framing
(`Framing/ContentLengthReader` + `ContentLengthWriter`) and message parser
(`Framing/DapMessageParser`). Transport choice doesn't affect handler logic.

### When to pick what

- **In-process** is the right default for same-binary debuggers (Avalonia
  UI, CLI tools, smoke tests). Lowest latency, zero allocation for the JSON
  round-trip.
- **TCP** is right when the debugger lives in a separate process but the
  same host — most common for VS Code attaching to a running emulator.
- **Stdio** is right when VS Code launches the adapter as a child process
  (the default "launch" flow).
- **Named pipe** is the cross-platform IPC option when stdio is unsuitable
  (e.g., the adapter wants to keep stdin/stdout for the debuggee).
- **Unix socket** is the POSIX-native option where `AF_UNIX` is available.
  Has lower overhead than TCP on localhost.

---

## 6. Attaching a server to a `MachineBase`

`DapDebugSession` implements six interfaces in one class, so attaching is a
single call:

```csharp
DapDebugSession session = new DapDebugSession();
session.Attach(machine);
```

Internally this calls `machine.AttachDebugger(session)` which:

1. Sets `cpu.Debugger = session` → CPU calls `session.ShouldBreak(pc)` at
   every instruction fetch (returns `true` when PC is in the breakpoint
   table; O(1) dictionary lookup).
2. Sets `cpu.Tracer = session` → CPU routes `ICpuTracer.Trace(evt, stage,
   sb)` to the session, which emits `output` events when `stage ==
   AfterExecution` and the StringBuilder is non-empty.
3. Subscribes `session.OnPhysicalMemoryAccessed` to `bus.MemoryAccessed` →
   watchpoint flow via `IWatchpointManager`.
4. `DapDebugSession` additionally subscribes to `cpu.StopModeChanged` (the
   new event added to `CpuBase` for this ecosystem) so any CPU stop
   transition emits a matching `stopped` event.

Detach is symmetric:

```csharp
session.Detach();     // unwires every subscription
session.Dispose();    // detach + stop transports
```

**Invariants tested:** 100× attach/detach round-trip leaves no residual
subscribers. `Attach` throws `InvalidOperationException` on double-attach.
`Dispose` detaches automatically.

---

## 7. Writing a client

### Raw API

```csharp
DapResponse resp = client.SendRequest("initialize", new InitializeRequest
{
    AdapterId = "my-adapter",
}, timeoutMs: 5000);
if (resp.Success)
{
    var caps = DapClient.DeserializeBody<Capabilities>(resp);
}
```

### Typed convenience wrappers

```csharp
using RetroCore.Debugger.Dap.Client.Convenience;

Capabilities caps = client.Initialize("my-adapter");
client.SetInstructionBreakpoints(
    new InstructionBreakpoint { InstructionReference = "0x0100" },
    new InstructionBreakpoint { InstructionReference = "0x0200" });
ReadMemoryResponseBody mem = client.ReadMemory("0x1000", count: 256);
StackTraceResponseBody frames = client.StackTrace(threadId: 1);
VariablesResponseBody vars = client.Variables(scopes.Scopes[0].VariablesReference);
EvaluateResponseBody eval = client.Evaluate("PC");
```

Every DAP 1.62 command has a typed wrapper — `Initialize`, `Launch`,
`Attach`, `ConfigurationDone`, `Disconnect`, `Terminate`, `Restart`,
`Continue`, `Next`, `StepIn`, `StepOut`, `Pause`, `StepBack`,
`ReverseContinue`, `Goto`, `RestartFrame`, `SetInstructionBreakpoints`,
`SetBreakpoints` (via raw send), `SetFunctionBreakpoints`,
`SetDataBreakpoints`, `DataBreakpointInfo`, `SetExceptionBreakpoints`,
`Threads`, `TerminateThreads`, `StackTrace`, `Scopes`, `Variables`,
`SetVariable`, `Evaluate`, `SetExpression`, `ReadMemory`, `WriteMemory`,
`Disassemble`, `Modules`, `LoadedSources`, `Source`, `ExceptionInfo`,
`StepInTargets`, `GotoTargets`, `Completions`, `BreakpointLocations`,
`Cancel`, `SymbolList`, `ConsoleEnable`, `ConsoleWrite`.

### Request correlation & timeouts

`DapClient` assigns a monotonically-increasing `seq` to every outgoing
request and blocks the caller's thread on a `ManualResetEventSlim` until the
matching response arrives (or the timeout expires). Responses with an
unknown `request_seq` are silently discarded — forward-compat with
adapter-specific extensions.

Default timeout is 5000 ms, override per-call or via `DapClientOptions`:

```csharp
DapClient client = new DapClient(transport, new DapClientOptions
{
    DefaultRequestTimeoutMs = 30_000,
});
```

---

## 8. Convenience wrappers

`DapClientConvenience` is a static class of extension methods — import with
`using RetroCore.Debugger.Dap.Client.Convenience;`. Each
method:

- Takes strongly-typed parameters (no string commands, no raw dicts).
- Shapes the request body into the matching typed DTO.
- Deserialises the response body into the matching typed response DTO when
  the command has a typed body.
- Returns the typed body (or a plain `DapResponse` for stub commands the
  generic base adapter marks "not implemented").

Every wrapper has unit-test coverage (30 tests) asserting it sends the
correct command string and passes arguments through unchanged.

---

## 9. Events

17 DAP events, each with a typed event body DTO and a typed C#
named-delegate event on `DapClient`:

| DAP event | Client-side event | Body type |
|-----------|-------------------|-----------|
| `initialized` | `Initialized` (no body) | — |
| `stopped` | `Stopped` | `StoppedEventBody` |
| `continued` | `Continued` | `ContinuedEventBody` |
| `terminated` | `Terminated` | `TerminatedEventBody` |
| `exited` | `Exited` | `ExitedEventBody` |
| `thread` | `ThreadChanged` | `ThreadEventBody` |
| `output` | `Output` | `OutputEventBody` |
| `breakpoint` | `BreakpointChanged` | `BreakpointEventBody` |
| `module` | `ModuleChanged` | `ModuleEventBody` |
| `loadedSource` | `LoadedSource` | `LoadedSourceEventBody` |
| `process` | `ProcessStarted` | `ProcessEventBody` |
| `capabilities` | `CapabilitiesChanged` | `CapabilitiesEventBody` |
| `progressStart` | `ProgressStart` | `ProgressStartEventBody` |
| `progressUpdate` | `ProgressUpdate` | `ProgressUpdateEventBody` |
| `progressEnd` | `ProgressEnd` | `ProgressEndEventBody` |
| `invalidated` | `Invalidated` | `InvalidatedEventBody` |
| `memory` | `MemoryChanged` | `MemoryEventBody` |

Subscribe with standard `+=`:

```csharp
client.Stopped += body => Console.WriteLine($"stopped at thread {body.ThreadId}: {body.Reason}");
client.Output += body => Console.Write(body.Output);
client.BreakpointChanged += body => Console.WriteLine($"bp {body.Breakpoint.Id}: {body.Reason}");
```

### Server-side event emission

```csharp
session.EmitEvent(new DapEvent
{
    Event = DapEventNames.Stopped,
    Body = new StoppedEventBody { Reason = DapStopReason.Breakpoint, ThreadId = 1 }
});
```

Emitted events are broadcast to the in-process client and to every
connected TCP/pipe/socket client simultaneously.

**Auto-emission:** `stopped` (on CPU `StopModeChanged`), `continued` (on
`Continue` request), `initialized` (after `Initialize` response),
`terminated` (on `Disconnect`), `process` (on `Launch`), `breakpoint`
(new/removed on `SetInstructionBreakpoints`), `output` (routed from
`ICpuTracer.Trace` pipeline).

An event that a request causes is sent after the answer to that request.

**The program that runs the machine** sets `session.MachineHost` to an
`IDapMachineHost`. A request is then worked out while the machine stands
between two slices, and a stop or a step holds the machine or lets it run.
`EmulationEngine` does this by itself.

**Steps:** `next` in front of a call runs the subroutine to its end, and
`stepOut` runs until the subroutine has returned. Both end in the frame they
began in, also when a subroutine calls itself. With source lines in the
symbols, `next` and `stepIn` go to another line; `granularity: "instruction"`
makes them one instruction. A step while the machine runs is refused.

**Launch:** the program is loaded at `launch` and starts at `configurationDone`.

---

## 10. Reverse requests

DAP reverse requests (`runInTerminal`, `startDebugging`) flow
server → client → server's waiting response slot.

Server side issues a reverse request and blocks until the client replies
(or the timeout expires):

```csharp
DapResponse result = session.SendReverseRequest(DapCommands.RunInTerminal,
    new RunInTerminalRequest { Kind = "integrated", Cwd = "/tmp" },
    timeoutMs: 5000);

if (result.Success)
{
    var body = DapClient.DeserializeBody<RunInTerminalResponseBody>(result);
    Console.WriteLine($"spawned pid {body.ProcessId}");
}
```

Client side handles the incoming reverse request and replies:

```csharp
client.ReverseRequestReceived += req =>
{
    if (req.Command == DapCommands.RunInTerminal)
    {
        int pid = /* spawn terminal */;
        client.RespondToReverseRequest(new DapResponse
        {
            RequestSeq = req.Seq,
            Command = req.Command,
            Success = true,
            Body = new RunInTerminalResponseBody { ProcessId = pid },
        });
    }
};
```

**Transport note:** reverse requests route through the in-proc seam today.
Wire-format broadcast over TCP is not yet implemented (needs a
`BroadcastRequest` method on `IDapServerTransport` — contributions welcome).

---

## 11. Command coverage

### DAP 1.62 — 42 requests, all dispatched

| Category | Commands |
|----------|----------|
| Session | `initialize`, `launch`, `attach`, `configurationDone`, `disconnect`, `terminate`, `restart` |
| Execution | `continue`, `next`, `stepIn`, `stepOut`, `pause`, `stepBack`, `reverseContinue`, `goto`, `restartFrame` |
| Breakpoints | `setBreakpoints`, `setFunctionBreakpoints`, `setExceptionBreakpoints`, `setDataBreakpoints`, `dataBreakpointInfo`, `setInstructionBreakpoints`, `breakpointLocations` |
| Inspection | `threads`, `terminateThreads`, `stackTrace`, `scopes`, `variables`, `setVariable`, `evaluate`, `setExpression`, `exceptionInfo`, `stepInTargets`, `gotoTargets`, `completions` |
| Memory/source/modules | `source`, `loadedSources`, `modules`, `readMemory`, `writeMemory`, `disassemble`, `cancel` |
| Reverse (server→client) | `runInTerminal`, `startDebugging` |

**All 42 commands are wired into the dispatcher.** Commands the generic
base adapter doesn't usefully implement (step-back, etc.) return `success=false` with an adapter-specific message instead of
the generic "Command not supported" fallback. Machine-specific adapters
override the dispatch switch to handle them.

### libdap custom extensions — 3 requests

| Command | Purpose |
|---------|---------|
| `consoleEnable` | Toggle I/O capture on a terminal device (emulator-specific). |
| `consoleWrite` | Send input to a captured terminal — plain text or hex-encoded bytes. |
| `symbolList` | Fetch the adapter's currently-loaded symbol table. |

### RetroCore custom requests

| Command | Purpose |
|---------|---------|
| `listProcessors` | The processors of the machine: name, thread id, clock, and the kinds of program number each one has, with the number of the program that runs now. |
| `listInstructionBreakpoints`, `listDataBreakpoints` | The break points as they are set now. |
| `setBreakpointEnabled` | One break point off and on again. |

### Where a break point is: address space, level, processor and program

The address of an instruction break point (`instructionReference`) and of a data break point (`dataId`) is written

```
[processor/][space:]address[@level][#program]
```

| Part | Values | Meaning |
|------|--------|---------|
| `processor/` | a name from `listProcessors` | The processor that must use the address: `z80/0x1300`, `drive8/0xEB00`. Left out: the processor of the `threadId` 1, which is the one the connection is for. |
| `space:` | `virt:` or `V:`, `phys:` or `P:`, `ispace:` or `I:`, `dspace:` or `D:` | Virtual is the address the program uses, and the default. Physical is the address after translation: an instruction break point stops when the instruction is fetched from that physical address, whatever virtual address the program used. Without address translation both are the same. `ispace:` and `dspace:` are the instruction and the data space of the ND-100. |
| `address` | hexadecimal with `0x`, or decimal | |
| `@level` | 0 to 15 | The program level of the ND-100. |
| `#program` | a number, or `kind:number` | Stop only while that program runs: `0x2000#3`, `0x2000#context:3`. |

A chip that reads or writes memory by itself can stand in the place of the processor on a data break point:
`VIC-II/phys:0x0400` stops when the video chip of a C64 reads that byte, `Expansion/phys:0x0400` when a card in the
expansion port reads or writes it, and `any/phys:0x0400` whoever does it. Without a name only the processor counts,
because a video chip reads its picture all the time. A chip puts its addresses on the bus itself, so it takes `phys:`
and no level or program. The text of the stop names the chip. The C64 has these names now; the chips of other machines
have none yet.

A processor tells its programs apart by a number it holds in a register:

| Processor | Kind | Number |
|-----------|------|--------|
| Sun-2, Sun-3, Sun-4c, Sun-4m | `context` | the context register of the MMU |
| 68030 | `root` | the address in the CPU root pointer |
| 386 and later, paging on | `directory` | the page directory's address in CR3 |
| System/370, translation on | `segtable` | the segment table's address in control register 1 |
| RISC-V, translation on | `root` | the page table's address in satp |
| ND-100 | `level`, `ring` | the program level (the same as `@level`) and the ring |

A break point bound to a program does not stop while the processor has no such number, for example a 386 with
paging off. The other processors do not tell programs apart and refuse the part.

The same can be sent in fields. A field and the text that say different things are refused.

| Field | On | Same as |
|-------|----|---------|
| `addressSpace`: `virtual`, `physical`, `ispace`, `dspace` | instruction and data break points | `space:` |
| `pil` | instruction and data break points | `@level` |
| `processor` | instruction, data, source and function break points | `processor/` |
| `program`: number or text | instruction, data, source and function break points | `#program` |

```json
{ "breakpoints": [
    { "instructionReference": "phys:0x5000" },
    { "instructionReference": "0x40010", "program": "context:3" },
    { "instructionReference": "z80/0x1300" } ] }
```

The answer says what was set, in `addressSpace`, `pil`, `program` and, on a machine with several processors,
`processor`. The `instructionReference` of an instruction break point in the answer is the whole address, and can be
sent again as it is.

What a processor cannot do is answered with `verified: false` and the reason in `message`. Among them: `dspace:` for an
instruction; `phys:` on the ND-500, and on the 6809 above FFFF; `@level` where there are no levels; a
program where the processor has none; a processor that is not there, or that is being debugged over its own port.

The `initialize` answer announces the parts: `supportsBreakpointAddressSpace`, `supportsBreakpointProcessor`,
`supportsBreakpointProgram`, `supportsListProcessorsRequest`. A client that does not know them loses nothing.

### Threads

`threads` answers one thread for each processor of the machine. Thread 1 is the processor the connection is for.
`stackTrace`, `next`, `stepIn`, `stepOut` and `goto` take the `threadId`, and `stopped` tells which processor stopped.
The machine stands still as a whole: when one processor stops, the others do too, and `continue` starts all of them.
A connection to a processor's own port sees that processor alone. See
[multi-cpu-dap-debugging.md](multi-cpu-dap-debugging.md).

---

## 12. libdap parity

Parity is verified by the `Dap.Parity.Tests` project via fixture files
extracted from the C reference library
(`~/repos/libdap/libdap/include/`):

| Fixture | Asserted | Test |
|---------|----------|------|
| `libdap_capabilities.json` | Every `DAP_CAP_*` resolves to a `Capabilities` property. | `CapabilitiesParityTests` |
| `libdap_commands.json` | Every libdap command name resolves to a `DapCommands` constant. | `CommandsParityTests` |
| `libdap_events.json` | Every libdap event name resolves to a `DapEventNames` constant. | `CommandsParityTests` |
| `libdap_stop_reasons.json` | Every libdap stop reason wire-string is an `[EnumMember]` on `DapStopReason`. | `WireStringParityTests` |
| `libdap_output_categories.json` | Every libdap output category resolves on `DapOutputCategory`. | `WireStringParityTests` |
| `scenarios/*.jsonl` | Scripted transcripts — each client request produces a matching response. | `WireByteReplayTests` |

The JSONL transcripts are seed fixtures documenting the expected protocol
handshake — regenerate against a live `libdap/dap_mock_server` to tighten
byte-level parity.

---

## 13. VS Code integration

Full recipe in `DOCS/DAP_VSCODE_COMPLIANCE.md`.

**TL;DR** — ship a tiny adapter executable that does:

```csharp
using RetroCore.Debugger.Dap.Server;

var machine = /* your factory */;
using DapDebugSession session = new DapDebugSession();
session.Attach(machine);
session.StartStdio();                      // VS Code launches us as a child process
System.Threading.Thread.CurrentThread.Join();
```

Configure `package.json` to contribute the adapter with `"program": "dotnet"`
and `"args": ["path/to/adapter.dll"]`. Then a VS Code launch.json entry
with `"type": "retrocore"` hooks it all up.

---

## 14. Extension points

### Adding a new handler (machine-specific)

Subclass `DapDebugSession` and override a private dispatch member, or
attach to the request pipeline:

```csharp
public sealed class MyMachineSession : DapDebugSession
{
    // Override the dispatch of a spec-stub command to provide real behaviour.
    // Pattern: subscribe to your own event and forward from a custom override.
    // The current dispatcher is private — for now, a simpler pattern is to
    // handle the command client-side or extend DapDebugSession with a
    // public virtual Dispatch hook. See CONTRIBUTING.md.
}
```

### Custom capabilities

```csharp
DapSessionOptions options = new DapSessionOptions
{
    AdapterId = "my-adapter",
    Capabilities = new Capabilities
    {
        SupportsConfigurationDoneRequest = true,
        SupportsInstructionBreakpoints = true,
        SupportsRestartRequest = true,
        SupportsStepBack = true,            // flip on if your machine does reverse execution
        SupportsLogPoints = true,
    }
};
DapDebugSession session = new DapDebugSession(options);
```

### Custom CPU tracer output

`DapDebugSession` implements `ICpuTracer.Trace(in evt, stage, sb)`. When
the CPU's `TracingEnabled = true` and `Tracer != null`, every executed
instruction produces an `output` event with `category=stdout` and the
formatted trace line. Override by providing your own tracer on
`cpu.Tracer` instead of delegating to the session.

### Adding a transport

Implement `IDapServerTransport` on the server side and `IDapTransport` on
the client side. Share the Protocol package's `ContentLengthReader/Writer`
and `DapMessageParser` for framing. No other plumbing required —
`DapDebugSession` accepts the new transport via the same
`Start(onRequest)` pattern.

---

## 15. Testing

**553 tests, all green.**

| Suite | Tests | Covers |
|-------|-------|--------|
| `CPU.Base.Tests` | 41 | `StopModeChanged` event + existing regressions. |
| `Dap.Protocol.Tests` | 305 | 91 enum wire-format + 9 framing + 7 parser + 91 populated DTO round-trip + 106 default-instance round-trip + 1 smoke. |
| `Dap.Server.Tests` | 121 | 6 handler-category fixtures (30 handlers × 3–7 cases), 10 attach/detach, 9 stopped-event matrix, 3 concurrency, 7 event-emission, 1 multi-client broadcast, 3 reverse-request, 16 transport e2e (InProc + TCP + Stdio). |
| `Dap.Client.Tests` | 73 | 12 core, 4 registry, 3 history, 30 convenience, 10 spec-stub convenience, 5 TCP transport, 3 Stdio transport, 2 NamedPipe transport, 2 UnixSocket transport, 4 TCP adversarial stream. |
| `Dap.Parity.Tests` | 13 | 1 capability parity, 2 command/event parity, 2 wire-string parity, 6 scenario replay, 2 wire-byte replay. |
| **DapSmokeRunner** | PASS | Multi-transport end-to-end scenario with state equivalence. |

### Running everything

```powershell
# From the repo root
dotnet test src/Debugger/RetroCore.Debugger.Dap.Protocol/RetroCore.Debugger.Dap.Protocol.sln -c Release
dotnet test src/Debugger/RetroCore.Debugger.Dap.Server/RetroCore.Debugger.Dap.Server.sln     -c Release
dotnet test src/Debugger/RetroCore.Debugger.Dap.Client/RetroCore.Debugger.Dap.Client.sln     -c Release
dotnet test src/tests/RetroCore.Debugger.Dap.Parity.Tests/RetroCore.Debugger.Dap.Parity.Tests.csproj -c Release

# Smoke runner
dotnet run -c Release --project src/Apps/DapSmokeRunner/DapSmokeRunner.csproj
```

### Test fakes

All handler tests use:

- `FakeBus` — no-op `ISystemBus` for session-construction tests.
- `ProgrammableBus` — 64 KB byte-array backing; raises `MemoryAccessed`
  on every access. Used for `readMemory`/`writeMemory`/`disassemble`
  round-trips and watchpoint flow.
- `ProgrammableCpu` — minimal `CpuBase` subclass with public `TriggerStop`,
  `TriggerResume`, `TriggerAccount` helpers.
- `ProgrammableRegisters` — `RegistersBase` with `[Register]`-decorated A,
  B, C, SP so `scopes`/`variables`/`setVariable`/`evaluate` handlers
  round-trip real data.
- `ProgrammableMachine` — `MachineBase` that ties them all together.

Write the equivalent in your own test project for machine-specific tests.

---

## 16. Performance

### Hot-path characteristics

- `DapDebugSession.ShouldBreak(pc)` — single dictionary `ContainsKey`.
  Marked `AggressiveInlining`. With zero breakpoints, the CPU's
  `Debugger == null ? :` gate skips the call entirely.
- `ICpuTracer.Trace` — when `Tracer == null || !TracingEnabled`, the CPU
  skips both the trace-event construction and the call. Branch-predictable
  off path.
- Bus-level watchpoint fire — `OnPhysicalMemoryAccessed` is a single
  dictionary scan; with zero watchpoints the call is a no-op return.

### Benchmarks

`src/Debugger/RetroCore.Debugger.Dap.Protocol/benchmarks/` has a
BenchmarkDotNet project with four framing+parser benchmarks:

- `ContentLengthWriter_WriteSampleBody`
- `ContentLengthReader_ReadSampleBody`
- `DapMessageParser_ParseSampleRequest`
- `DapMessageParser_SerializeSampleRequest`

Run:

```powershell
# From the repo root
dotnet run -c Release --project src/Debugger/RetroCore.Debugger.Dap.Protocol/benchmarks/RetroCore.Debugger.Dap.Protocol.Benchmarks.csproj
```

Record median ns/op from `BenchmarkDotNet.Artifacts/` into
`perf-history/<machine>.baseline.json` per the format documented in
`perf-history/README.md`. Regression policy: flag when current run
exceeds baseline × 1.5.

---

## 17. Design decisions

### Why three packages?

Two (Server + Client) would force every client-only consumer (UI
debuggers, CLI tools) to pull the full server with its reflection-driven
handler dispatch, all five server transports, and the machine-base
dependency. Three packages let a client-only consumer publish a much
smaller assembly.

The third package, `Protocol`, is the shared seam. Both Server and Client
reference it; neither references the other. The in-proc transport talks
through `IDapRequestSink` defined in Protocol — Client never sees a Server
type.

### Why named delegates instead of `Action<>`/`Func<>`?

Project-wide rule. Named delegates give subscribers meaningful parameter
names at the call site and keep IntelliSense readable. 17 named event
delegates live in `Dap.Client.Events`, each one-liner.

### Why `DapDebugSession` implements six interfaces?

Minimises the number of objects the host has to juggle. One session
object is the server, the watchpoint manager, the call-stack tracker,
the memory-hook provider, the CPU tracer, and the in-proc request sink.
Attaching is one call. Detaching is one call. Disposing is one call.

### Why reuse the existing `MachineBase.AttachDebugger(IDebuggerHost)`?

It already existed when the DAP work started, and it already wires
`cpu.Debugger`/`cpu.Tracer`/`bus.MemoryAccessed`. Adding a parallel
attach mechanism would be duplication. The only additive change needed
was `CpuBase.StopModeChanged` so the session could observe CPU stops
without polling.

### Why no LINQ, no `foreach`, no closures on hot paths?

Project-wide rule — avoids enumerator allocations and captured-variable
heap allocations on the CPU loop. The DAP server isn't strictly on the
CPU hot path (it's driven by human-scale request rates), but the CPU's
`ShouldBreak(pc)` and `Tracer.Trace(…)` call sites *are*. Keeping the
whole codebase consistent avoids accidental LINQ leaks into hot
territory.

### Why Microsoft.SourceLink.GitHub?

Inherited from the shared `src/eng/build/Directory.Build.props`.
Consumers of published packages can step into source during debugging.

---

## 18. File & namespace layout

### `RetroCore.Debugger.Dap.Protocol`

```
src/
├── DapProtocolAssemblyMarker.cs
├── Messages/                    — DapMessage, DapRequest, DapResponse, DapEvent
├── Constants/                   — DapCommands, DapEventNames, DapErrorCodes, DapProtocolVersion
├── Enums/                       — 16 enums with [EnumMember] wire strings
├── Types/                       — 20 complex DTOs (Capabilities, Thread, StackFrame, ...)
├── Requests/                    — 30 request DTOs
├── Events/                      — 17 event body DTOs
├── Responses/                   — 23 typed response body DTOs
├── Transport/                   — IDapTransport, IDapServerTransport, IDapRequestSink, IDapResponseWriter + named delegates
├── Framing/                     — ContentLengthReader, ContentLengthWriter, DapMessageParser
└── Serialization/               — DapJsonOptions, JsonStringEnumConverterWithValue, DapWireTypeAttribute

benchmarks/                      — BenchmarkDotNet framing benchmarks
perf-history/                    — Committed baselines per reference hardware

tests/
├── Enums/                       — Wire-format tests for all 16 enums
├── Types/                       — Default + populated DTO round-trip
├── Messages/                    — DapMessageParser dispatch
├── Framing/                     — Content-Length partial-read, malformed, large, etc.
└── fixtures/                    — Golden inputs
```

### `RetroCore.Debugger.Dap.Server`

```
src/
├── DapDebugSession.cs           — Master class, 6 interfaces on one type
├── DapSessionOptions.cs         — Capabilities + adapter-id + server-name
├── DapServerAssemblyMarker.cs
├── Breakpoints/
│   └── DapBreakpointTable.cs    — O(1) PC-keyed hot-path lookup
├── CallStack/
│   └── DapCallStackTracker.cs
├── Hosting/
│   └── StopReasonMapper.cs      — CPU StopMode → DAP stop reason
└── Transport/
    ├── TcpServerTransport.cs    + TcpServerConnection.cs
    ├── StdioServerTransport.cs
    ├── NamedPipeServerTransport.cs
    └── UnixSocketServerTransport.cs

tests/
├── Fakes/                       — ProgrammableBus/Cpu/Registers/Machine + FakeMachine
├── Handlers/                    — Per-category handler tests (Session/Execution/Breakpoint/Inspection/Memory/CustomAndSource/SpecStub)
├── Events/                      — StoppedEventMatrix + BreakpointAndOtherEventTests
├── Lifecycle/                   — AttachDetachTests
├── Concurrency/                 — 1000 req × 8 thread stress, pause/continue race, seq uniqueness
├── Transport/                   — MultiClientBroadcastTests
└── *EndToEndTests.cs            — InProc + TCP + Stdio happy-path walkthroughs
```

### `RetroCore.Debugger.Dap.Client`

```
src/
├── DapClient.cs                 — Transport-agnostic entry, 17 typed event pass-throughs, reverse-request handler
├── DapClientOptions.cs
├── DapClientAssemblyMarker.cs
├── Correlation/                 — PendingRequestRegistry + PendingRequestSlot
├── Events/                      — DapEventDispatcher + 17 named delegates
├── Convenience/                 — DapClientConvenience extension class
├── History/                     — DapHistoryManager ring buffer
└── Transport/
    ├── InProcessTransport.cs
    ├── TcpTransport.cs
    ├── StdioTransport.cs
    ├── NamedPipeTransport.cs
    └── UnixSocketTransport.cs

tests/
├── Fakes/                       — FakeRequestSink
├── Convenience/                 — SpecStubConvenienceTests
├── Transport/                   — TcpTransportTests, TcpAdversarialStreamTests, StdioTransportTests, NamedPipeTransportTests, UnixSocketTransportTests
├── ConvenienceTests.cs          — 30 tests against every DapClientConvenience method
└── DapClientTests.cs            — Core + PendingRequestRegistry + DapHistoryManager
```

### `RetroCore.Debugger.Dap.Parity.Tests`

```
fixtures/
├── libdap_capabilities.json
├── libdap_commands.json
├── libdap_events.json
├── libdap_stop_reasons.json
├── libdap_output_categories.json
└── scenarios/
    ├── cold_start.jsonl
    └── breakpoint_workflow.jsonl

tests/
├── Fakes/
├── CapabilitiesParityTests.cs
├── CommandsParityTests.cs
├── WireStringParityTests.cs
├── ScenarioReplayTests.cs       — Programmatic scenarios driven through the full stack
└── WireByteReplayTests.cs       — JSONL transcript replay
```

---

## 19. Building & running tests

All commands run from the repo root:

```powershell
# Build every package
dotnet build src/Debugger/RetroCore.Debugger.Dap.Protocol/RetroCore.Debugger.Dap.Protocol.sln -c Release
dotnet build src/Debugger/RetroCore.Debugger.Dap.Server/RetroCore.Debugger.Dap.Server.sln     -c Release
dotnet build src/Debugger/RetroCore.Debugger.Dap.Client/RetroCore.Debugger.Dap.Client.sln     -c Release

# Test everything + smoke
dotnet test src/Debugger/RetroCore.Debugger.Dap.Protocol/RetroCore.Debugger.Dap.Protocol.sln -c Release
dotnet test src/Debugger/RetroCore.Debugger.Dap.Server/RetroCore.Debugger.Dap.Server.sln     -c Release
dotnet test src/Debugger/RetroCore.Debugger.Dap.Client/RetroCore.Debugger.Dap.Client.sln     -c Release
dotnet test src/tests/RetroCore.Debugger.Dap.Parity.Tests/RetroCore.Debugger.Dap.Parity.Tests.csproj -c Release
dotnet run  -c Release --project src/Apps/DapSmokeRunner/DapSmokeRunner.csproj
```

All builds enforce:

- `TreatWarningsAsErrors=true`
- `GenerateDocumentationFile=true` (CS1591 enforced on all public
  members)
- `Nullable=enable`
- Deterministic SourceLink-enabled packages

`dotnet format --verify-no-changes` must be clean before commit.

---

## 20. Contributing

- Read `DOCS/CSharp_Coding_Standards.md` first — the hard rules.
- Hard rules specific to DAP: no LINQ, no `foreach`, no `Action<>`/`Func<>`
  events, named delegates only, no FluentAssertions, NUnit directly.
- New DAP command or event → DTO in `Protocol/Requests` or
  `Protocol/Events`, mark with `[DapWireType("…")]`, add to `DapCommands`
  or `DapEventNames`, add dispatch arm in `DapDebugSession.Dispatch`, add
  convenience method in `DapClientConvenience`, add tests per category.
- New enum → file in `Protocol/Enums`, every member `[EnumMember(Value=…)]`,
  add to `EnumWireFormatTests` or `RemainingEnumWireFormatTests`.
- Breaking change → bump major version in all three package csprojs and
  write a `CHANGELOG.md` entry.

---

## 21. License

MIT — see each package's `LICENSE` file. Copyright © 1985–2026 Ronny
Hansen / RetroCore Labs.

---

## Appendix A — related documents

All paths are repo-relative from the root.

| Path | Purpose |
|------|---------|
| `DOCS/DAP.md` | **This file — ecosystem overview.** |

| `DOCS/DAP_VSCODE_COMPLIANCE.md` | VS Code adapter integration recipe. |
| `src/Debugger/RetroCore.Debugger.Dap.Protocol/src/docs/README.md` | Packed into `.nupkg`. |
| `src/Debugger/RetroCore.Debugger.Dap.Server/src/docs/README.md` | Packed into `.nupkg`. |
| `src/Debugger/RetroCore.Debugger.Dap.Client/src/docs/README.md` | Packed into `.nupkg`. |
| `src/tests/RetroCore.Debugger.Dap.Parity.Tests/README.md` | Parity suite overview. |
| `src/Apps/DapSmokeRunner/README.md` | Smoke runner usage. |
