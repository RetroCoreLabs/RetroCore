# DAP Test Coverage — Critical Review + Complete TODO

**Date:** 2026-04-17
**Scope:** `RetroCore.Debugger.Dap.{Protocol,Server,Client}` + `Dap.Parity.Tests`
**Reference:** <https://microsoft.github.io/debug-adapter-protocol/specification>
**Verdict:** _Coverage is broad but thin. 230 "passing tests" overstates confidence. See §7 for the honest scorecard._

---

## 1. What we actually have (honest inventory)

### Protocol — 151 tests but only ~45 are substantive

| File | Tests | What it actually proves |
|------|-------|-------------------------|
| `Enums/EnumWireFormatTests.cs` | 28 | **6 of 16 enums** hit. Missing: `DapEvaluationContext`, `DapVariableFilter`, `DapThreadEventReason`, `DapModuleEventReason`, `DapBreakpointEventReason`, `DapPresentationHintKind`, `DapVisibility`, `DapScopeName`, `DapInvalidatedArea`. `DapPresentationHintAttribute` has 3 flags tests but doesn't cover every single-flag round-trip. |
| `Framing/ContentLengthFramingTests.cs` | 9 | Solid — single/concat/partial/malformed/zero/UTF-8. |
| `Messages/DapMessageParserTests.cs` | 7 | Dispatch on type discriminator. OK. |
| `Types/DapWireTypeRoundTripTests.cs` | 106 | **Default-instance round-trip only.** Instantiates a DTO with the parameterless ctor and round-trips. A DTO with a wrong `[JsonPropertyName]` passes because the default value still round-trips (`null == null`, `0 == 0`). **This does not validate field names, casing, or nested structure.** |
| `PlaceholderTests.cs` | 1 | Assembly-name sanity check. |

### Server — 16 tests, most cover the happy path

| File | Tests | Gaps |
|------|-------|------|
| `EndToEndTests.cs` (InProcess) | 10 | Only 5 handlers touched (Initialize, Threads, Continue, Pause, SetInstructionBreakpoints). No error paths, no argument validation, no state transitions. |
| `TcpEndToEndTests.cs` | 4 | Same 5 handlers via TCP loopback. |
| `StdioEndToEndTests.cs` | 2 | Initialize + Threads only. |
| `PlaceholderTests.cs` | 1 | Assembly-name sanity. |
| **No tests for** | | 25 of 30 handlers: Launch, Attach, ConfigurationDone, Disconnect, Terminate, Restart, Next, StepIn, StepOut, SetBreakpoints, SetFunctionBreakpoints, SetExceptionBreakpoints, SetDataBreakpoints, DataBreakpointInfo, StackTrace, Scopes, Variables, SetVariable, Evaluate, ReadMemory, WriteMemory, Disassemble, Modules, LoadedSources, Source, ExceptionInfo, SymbolList, ConsoleEnable, ConsoleWrite, Cancel. |

### Client — 13 tests

| File | Tests | Gaps |
|------|-------|------|
| `DapClientTests.cs` | 5 | Dispatch + seq + timeout + one typed event + pending-count. |
| `PendingRequestRegistryTests` (same file) | 4 | Solid, thread-safe covered. |
| `DapHistoryManagerTests` (same file) | 3 | Ring-buffer semantics. |
| **No tests for** | | Any transport in isolation except InProcess. TcpTransport / StdioTransport / NamedPipeTransport / UnixSocketTransport have **zero direct tests** on the client side. Also: no convenience-method test (does `client.Continue()` actually shape the args correctly?). |

### Parity — 9 tests

| File | Tests | What it proves |
|------|-------|----------------|
| `CapabilitiesParityTests.cs` | 1 | Every libdap `DAP_CAP_*` has a property on C# `Capabilities`. Good. |
| `CommandsParityTests.cs` | 2 | Every libdap command + event has a C# constant. Good. |
| `ScenarioReplayTests.cs` | 6 | 6 happy-path scenarios via InProcess only. **No wire-byte comparison against real libdap transcripts** — the original plan called this the "gold standard" and it isn't implemented. |

### Smoke runner
`Apps/DapSmokeRunner` — drives InProcess + TCP, asserts parity. **PASS**. But compares only event count, breakpoint count, capabilities-accepted — not actual event content or response bodies.

---

## 2. What the DAP 1.62 spec requires

### Requests — 42 total

Session: `initialize`, `launch`, `attach`, `configurationDone`, `disconnect`, `terminate`, `restart`

Execution: `continue`, `next`, `stepIn`, `stepOut`, `stepBack`, `reverseContinue`, `restartFrame`, `goto`, `pause`

Breakpoints: `setBreakpoints`, `setFunctionBreakpoints`, `setExceptionBreakpoints`, `dataBreakpointInfo`, `setDataBreakpoints`, `setInstructionBreakpoints`, `breakpointLocations`

Inspection: `threads`, `terminateThreads`, `stackTrace`, `scopes`, `variables`, `setVariable`, `evaluate`, `setExpression`, `exceptionInfo`, `stepInTargets`, `gotoTargets`, `completions`

Memory/source/modules: `source`, `loadedSources`, `modules`, `readMemory`, `writeMemory`, `disassemble`, `cancel`

Reverse (server → client): `runInTerminal`, `startDebugging`

### Events — 17

`initialized`, `stopped`, `continued`, `exited`, `terminated`, `thread`, `output`, `breakpoint`, `module`, `loadedSource`, `process`, `capabilities`, `progressStart`, `progressUpdate`, `progressEnd`, `invalidated`, `memory`

### Wire-format invariants

- `seq` is monotonically increasing per sender
- `request_seq` in response must match originating request's `seq`
- `type` discriminator is always `"request"`, `"response"`, or `"event"`
- Content-Length frames: header block terminated with `\r\n\r\n`
- JSON body is camelCase
- Enums serialize to the specific wire strings (`"function breakpoint"` with a space, etc.)
- Flags enums serialize as string arrays

---

## 3. Answer to "do we need a test machine"

**No — we don't need a real CPU emulator.** The existing `FakeBus + FakeCpu + FakeMachine` is the right pattern but needs to be **beefed up**:

### What the current fakes do NOT support (and must)

1. **FakeBus has no actual memory backing** — `ReadMemory` always returns 0, `WriteMemory` is a no-op. So `readMemory` / `writeMemory` / `disassemble` can only be tested for wire-format correctness, not round-trip correctness.
2. **FakeCpu has no CpuRegisters population** — `Variables` handler returns an empty list because there are no `[Register]` properties to reflect over. Can't test the register-variables flow.
3. **FakeCpu can't simulate a CALL/RET sequence** — can't test `StackTrace` beyond "one frame at PC".
4. **FakeBus doesn't fire `MemoryAccessed`** — watchpoint-fire flow is untested.
5. **No way to trigger the trace pipeline** — `ICpuTracer.Trace → output event` is implemented but untested.

### Proposed `TestMachine` / `TestCpu` / `TestBus` (one file each, in Parity.Tests so all test projects can share)

- **`ProgrammableBus`** — byte array `_mem[65536]`, `ReadMemory`/`WriteMemory` hit it, raises `MemoryAccessed`. Call `Load(addr, bytes)` in test setup.
- **`ProgrammableCpu`** — extends `CpuBase`, has a concrete `Registers` class with 6 `[Register]` properties (A, B, C, PC, SP, FLAGS) so the reflection path populates. Exposes `TriggerCall(caller, target, ret)` and `TriggerReturn(to)` that invoke the session's `ICallStackTracker` (via the host's `_callStack` after `Attach`).
- **`ProgrammableMachine`** — ties them together.

Takes ~60 lines. Unlocks 80% of the missing handler tests.

---

## 4. Complete TODO — what must land to claim "comprehensive coverage"

### 4.1 Protocol package

#### Enum wire-format (P0 — trivially easy, must do)
- [ ] `EnumWireFormatTests.EvaluationContext_RoundTrip` — 5 values (watch, repl, hover, clipboard, variables)
- [ ] `EnumWireFormatTests.VariableFilter_RoundTrip` — indexed, named
- [ ] `EnumWireFormatTests.ThreadEventReason_RoundTrip` — started, exited
- [ ] `EnumWireFormatTests.ModuleEventReason_RoundTrip` — new, changed, removed
- [ ] `EnumWireFormatTests.BreakpointEventReason_RoundTrip` — new, changed, removed
- [ ] `EnumWireFormatTests.PresentationHintKind_RoundTrip` — 11 values
- [ ] `EnumWireFormatTests.PresentationHintAttribute_EachSingleFlag_RoundTrip` — test each of 9 flags individually
- [ ] `EnumWireFormatTests.Visibility_RoundTrip` — 5 values
- [ ] `EnumWireFormatTests.ScopeName_RoundTrip` — 4 values + the `Other` free-form fallback
- [ ] `EnumWireFormatTests.InvalidatedArea_RoundTrip` — 4 values
- [ ] `EnumWireFormatTests.UnknownWireString_DeserializesToDefault` — guardrail so new libdap values don't silently break

#### Real DTO round-trip (P0 — the 106 tests today are near-useless)
- [ ] Replace `DapWireTypeRoundTripTests` with a **populated-instance** version. For each wire type, build an instance with every field set to a distinctive non-default value (string `"x_" + fieldName`, int = hash of field name, bool = true, etc.), serialize, deserialize, assert field-by-field equality via reflection.
- [ ] **Golden-JSON tests** per DTO — hand-written JSON fixtures stored under `tests/fixtures/dtos/{TypeName}.json`, deserialize → assert a reference instance, then serialize → string-compare against fixture. Catches forgotten `[JsonPropertyName]` attributes. **This is the single most valuable missing test.**
- [ ] `Capabilities_AllFlagsTrue_RoundTrips` — set every 44 flag to true.
- [ ] `Capabilities_AllFlagsFalse_SerializesAsEmptyObject_WithCurrentOptions` — document current null-omission behaviour.

#### Framing (P1 — already decent, plug holes)
- [ ] `ContentLengthReader_MultipleHeaders_ToleratesExtras` — simulate adapter that includes custom headers
- [ ] `ContentLengthReader_CaseInsensitiveContentLength` — `content-length:`, `CONTENT-LENGTH:`
- [ ] `ContentLengthReader_OversizedBody_Throws` — adversarial e.g. `Content-Length: 2147483647`
- [ ] `ContentLengthWriter_ParallelCallsOnSameStream_NotTorn` — pipe through stream, 8 writer threads, 10K writes each, reader must reassemble intact
- [ ] `ContentLengthWriter_BinaryCleanBody` — 256-byte body with every byte value 0..255 round-trips
- [ ] `DapMessageParser_EmptyBody_Throws`
- [ ] `DapMessageParser_WrongTypeDiscriminator_Throws`

### 4.2 Server package

#### Per-handler tests (P0 — biggest gap)
One `[TestFixture]` per handler, 3-6 cases each.

- [ ] `InitializeHandlerTests`
  - Returns capability set
  - Emits `initialized` event **after** the response (ordering matters per spec)
  - Missing `adapterID` argument still succeeds
- [ ] `LaunchHandlerTests`
  - `stopOnEntry=true` results in a `stopped` event with reason `entry`
  - `noDebug=true` honored
  - Emits `process` event with `startMethod=launch`
- [ ] `AttachHandlerTests`
  - Succeeds when machine attached
  - Fails cleanly when no machine
- [ ] `ConfigurationDoneHandlerTests` — always returns success
- [ ] `DisconnectHandlerTests`
  - Emits `terminated` event
  - `terminateDebuggee=true` invokes machine reset
  - `restart=true` preserves session state
- [ ] `TerminateHandlerTests` — succeeds, machine stays attached
- [ ] `RestartHandlerTests`
  - Calls `machine.Reset()`
  - Clears breakpoint table
  - Clears call-stack tracker
- [ ] `ContinueHandlerTests`
  - Clears CPU `StopMode`
  - Emits `continued` event
  - Returns `allThreadsContinued=true`
- [ ] `PauseHandlerTests`
  - Sets `StopMode.PAUSED`
  - Does NOT emit `stopped` synchronously (the `StopModeChanged` event does)
- [ ] `NextHandlerTests` — clears stop mode, emits `stopped` with reason `step`
- [ ] `StepInHandlerTests` — same + respects `granularity`
- [ ] `StepOutHandlerTests` — same
- [ ] `SetInstructionBreakpointsHandlerTests`
  - Verified when parseable, unverified when not
  - Replaces existing set (not additive)
  - Rejects malformed `instructionReference`
  - `offset` correctly applied to final address
  - Stable id across requests (use same address twice)
  - Emits `breakpoint` event on change (currently **not implemented** — will need code)
- [ ] `SetBreakpointsHandlerTests` — returns empty-verified list in base (symbol-map adapters override)
- [ ] `SetFunctionBreakpointsHandlerTests` — same
- [ ] `SetExceptionBreakpointsHandlerTests` — accepts filters, returns success
- [ ] `SetDataBreakpointsHandlerTests`
  - Virtual vs physical routing into `IWatchpointManager`
  - `accessType` Read/Write/ReadWrite
  - Parseable `dataId`
- [ ] `DataBreakpointInfoHandlerTests`
  - Echoes `name` as `dataId`
  - Returns all 3 `accessTypes`
- [ ] `StackTraceHandlerTests`
  - Empty stack → one frame (current PC)
  - Deep stack (5 CALL sites) → 6 frames in correct order
  - `startFrame`/`levels` paging
  - `totalFrames` matches actual count
- [ ] `ScopesHandlerTests` — returns single "Registers" scope with reference 1
- [ ] `VariablesHandlerTests`
  - Registers reference returns populated list (needs `ProgrammableCpu` with `[Register]` props)
  - Unknown reference → empty list
  - `filter=indexed`/`named` honored
- [ ] `SetVariableHandlerTests`
  - Writes numeric literal
  - Writes hex literal
  - Rejects non-existent register name
  - Rejects non-parseable value
- [ ] `EvaluateHandlerTests`
  - Register name → value
  - Numeric literal → value
  - Unknown → success=false
  - Different `context` values (watch/repl/hover) all succeed
- [ ] `ReadMemoryHandlerTests`
  - Round-trips 256 bytes through `ProgrammableBus`
  - Base64-encodes correctly
  - `offset` honored
  - Negative `offset` honored (spec allows)
  - `count=0` returns empty data
- [ ] `WriteMemoryHandlerTests`
  - Round-trips via `ProgrammableBus.ReadMemory`
  - `bytesWritten` matches input length
  - Malformed base64 → success=false
  - `allowPartial` behavior
- [ ] `DisassembleHandlerTests`
  - Returns exact `instructionCount` rows
  - Addresses monotonically increasing
  - Resolves symbols when `resolveSymbols=true`
- [ ] `ThreadsHandlerTests` — returns single thread id=1
- [ ] `ExceptionInfoHandlerTests` — returns cpu stop reason, exception type
- [ ] `ModulesHandlerTests` — empty list in base
- [ ] `LoadedSourcesHandlerTests` — empty list in base
- [ ] `SourceHandlerTests` — empty content in base
- [ ] `SymbolListHandlerTests` — empty list in base
- [ ] `ConsoleEnableHandlerTests` — accepts both enable/disable
- [ ] `ConsoleWriteHandlerTests` — accepts text and hex-encoded input
- [ ] `CancelHandlerTests` — returns success (no-op in base)
- [ ] `UnknownCommand_ReturnsNotSupportedError` — already covered

#### Missing handlers entirely (P1 — currently fall through to "not supported")
- [ ] `StepBack` / `ReverseContinue` — currently not in dispatch table even as stubs
- [ ] `Goto` / `GotoTargets` — not dispatched
- [ ] `RestartFrame` — not dispatched
- [ ] `SetExpression` — not dispatched
- [ ] `StepInTargets` — not dispatched
- [ ] `Completions` — not dispatched
- [ ] `TerminateThreads` — not dispatched
- [ ] `BreakpointLocations` — not dispatched
- [ ] `RunInTerminal` / `StartDebugging` — reverse requests, no framework to emit them
- [ ] Add dispatch stubs returning `success=false, message="not supported by this adapter"` + add one test per stub

#### Event-emission tests (P0 — today only 1 event path is tested)
- [ ] `InitializedEvent_FiredOncePerInitialize`
- [ ] `StoppedEvent_MappingMatrix` — one `[TestCase]` per `StopMode` value verifying correct `DapStopReason`
- [ ] `ContinuedEvent_FiredOnContinue`
- [ ] `ContinuedEvent_FiredOnStep` — step also resumes briefly; verify semantics match spec
- [ ] `TerminatedEvent_FiredOnDisconnect`
- [ ] `ExitedEvent_FiredWhenDebuggeeExits` (requires machine shutdown path — new hook)
- [ ] `BreakpointEvent_FiredWhenBreakpointStateChanges` — e.g. verified flips true→false
- [ ] `ModuleEvent_FiredOnModuleLoadUnload` (new — requires module tracking)
- [ ] `LoadedSourceEvent_FiredOnSourceLoadChange` (new — requires source tracking)
- [ ] `ThreadEvent_FiredOnThreadCreateExit` (single-threaded — verify started event fires on Launch)
- [ ] `OutputEvent_FromTraceLine` — enable CPU tracer, run one instruction, assert output event received
- [ ] `OutputEvent_Categories` — stdout/stderr/console/telemetry/important/progress/log all round-trip
- [ ] `CapabilitiesEvent_FiredWhenAdapterUpdatesCaps`
- [ ] `ProgressEvents_StartUpdateEnd_InOrder`
- [ ] `InvalidatedEvent_AreasRespected`
- [ ] `MemoryEvent_FiredOnPhysicalWrite` (watchpoint flow)

#### Attach / detach lifecycle (P0 — zero coverage today)
- [ ] `Attach_WhenAlreadyAttached_Throws`
- [ ] `Attach_WiresCpuDebugger`
- [ ] `Attach_WiresCpuTracer`
- [ ] `Attach_WiresBusMemoryAccessed_WhenWatchpointManagerImplemented`
- [ ] `Attach_SubscribesToStopModeChanged`
- [ ] `Detach_UnwiresEverything` — assert machine.Debugger is null AND no residual event subscribers (reflect over `Bus.MemoryAccessed`'s invocation list)
- [ ] `AttachDetach_100x_NoLeak` — run in a loop, assert no residual subscribers after each cycle
- [ ] `Dispose_WhenAttached_DetachesFirst`

#### Concurrency (P1)
- [ ] `SendRequest_1000x_FromMultipleThreads_NoDeadlock`
- [ ] `PauseContinue_AlternatingFromMultipleThreads` — prove no cross-thread contamination
- [ ] `EventsOnOneThread_RequestsOnAnother_NoTearing`
- [ ] `TcpTransport_Broadcast_WhileMultipleClientsConnect` — verify no message loss

#### Transport correctness (P0)
Each of the 5 transports needs per-transport integration tests that hit:
- [ ] Reconnect after peer close
- [ ] Partial read across TCP segments (adversarial stream)
- [ ] Write during peer-closed state — must not throw to caller
- [ ] Large message (>64KB body)
- [ ] Multiple messages in one TCP packet
- [ ] Message split across packets

Transport-by-transport (currently only TCP has 4 tests):
- [ ] `TcpServerTransportTests` — dedicated file, not mixed with e2e
- [ ] `InProcessTransportTests`
- [ ] `StdioServerTransportTests` — anonymous-pipe driven
- [ ] `NamedPipeServerTransportTests` — platform-gated
- [ ] `UnixSocketServerTransportTests` — platform-gated (`[Platform("Linux,macOS,Windows10OrHigher")]`)

#### Wire-format equivalence (P0)
- [ ] `InProcessAndTcp_ProduceSameResponseShape` — for each handler, send request via both transports, deserialize responses, assert byte-canonicalized JSON equal (modulo seq). Catches divergences between in-proc direct-dispatch and TCP JSON round-trip.

### 4.3 Client package

#### Core (P0)
- [ ] `DapClient_DisposeWithPendingRequests_AllFail`
- [ ] `DapClient_TransportClosedMidRequest_PendingFails`
- [ ] `DapClient_SendRequestAfterDispose_Throws`
- [ ] `DapClient_ReceivesResponseForUnknownSeq_Discarded` (guardrail — currently silently ignored)
- [ ] `DapClient_ConcurrentSendRequests_1000x_NoDeadlock`

#### Event dispatcher (P0)
- [ ] `EventDispatcher_EachOf17Events_RoutedToCorrectHandler` — one `[TestCase]` per event name
- [ ] `EventDispatcher_SubscriberThrows_DoesNotBreakOtherSubscribers` (document and test error semantics — currently unclear)
- [ ] `EventDispatcher_UnknownEventName_SilentlyIgnored` (forward-compat)
- [ ] `EventDispatcher_BodyAsJsonElement_Deserializes` — raw JsonElement from JSON transport
- [ ] `EventDispatcher_BodyAsTypedObject_PassesThrough` — in-proc where body is already typed

#### Convenience wrappers (P0 — currently zero tests)
One test per convenience method (40+ methods in `DapClientConvenience`). Minimum:
- [ ] `Initialize_PassesAdapterIdAsExpected`
- [ ] `Launch_PassesStopOnEntry_NoDebug_Program`
- [ ] `Continue_DefaultThreadIdIs1`
- [ ] `Next_DefaultGranularityIsNull_ButAcceptsOverride`
- [ ] `SetInstructionBreakpoints_PassesParamsArrayCorrectly`
- [ ] `SetDataBreakpoints_PassesAccessTypeAndAddressSpace`
- [ ] `DataBreakpointInfo_MapsAddressSpaceToLibdapMode` — `Physical` → `"physical"`
- [ ] `ReadMemory_PassesCountAndOffset`
- [ ] `WriteMemory_PassesBase64Payload`
- [ ] `Disassemble_PassesInstructionCountAndResolveSymbols`
- [ ] `ConsoleEnable_PassesTerminalAndEnable`
- [ ] `ConsoleWrite_PassesHexFlag`
- [ ] etc. (one per method)

#### Per-transport client tests (P0 — currently only InProcess)
- [ ] `TcpTransport_OpenConnect_SendRecv_Close`
- [ ] `TcpTransport_ConnectToNonexistentPort_ThrowsCleanly`
- [ ] `TcpTransport_ReceivedPartialMessage_BuffersCorrectly`
- [ ] `TcpTransport_PeerDisconnectMidRead_FiresClosed`
- [ ] `StdioTransport_SendReceive_OverAnonymousPipes`
- [ ] `StdioTransport_PeerExit_FiresClosed`
- [ ] `NamedPipeTransport_ConnectTimeout`
- [ ] `UnixSocketTransport_ConnectToMissingPath_ThrowsCleanly`

#### History (P1 — ring buffer covered, but not recording from DapClient itself)
- [ ] `DapClient_ConnectedHistoryManager_RecordsEveryMessage` — currently the client doesn't auto-record into history. Decide: does `DapClient` own the history or is it opt-in? Document the choice and test.

### 4.4 Parity package

#### Must-add (P0)
- [ ] **Wire-byte replay** — actually capture JSONL transcripts from libdap's `dap_mock_server` over a scripted scenario. Store under `fixtures/scenarios/*.jsonl`. For each transcript, feed the request bytes verbatim into the C# server, assert responses are JSON-structurally equal to the libdap response (ignore `seq`, sort keys, strip whitespace). **This is the gold standard that isn't implemented.**
- [ ] `libdap_error_codes.json` fixture + parity test — every libdap `DAPError` has a matching C# constant.
- [ ] `libdap_output_categories.json` + parity test.
- [ ] `libdap_stop_reasons.json` + parity test (verify spaces preserved in `"function breakpoint"`).

#### Scenario coverage expansion (P1)
Current 6 scenarios are happy paths. Add:
- [ ] `Scenario_ErrorCases` — unknown command, malformed JSON, oversized body, seq out of order
- [ ] `Scenario_DisconnectMidSession` — client disconnects without configurationDone; server must clean up
- [ ] `Scenario_ReconnectAfterDisconnect` — new TCP client after previous one dropped
- [ ] `Scenario_MultipleClients_OnTcp` — two TCP clients simultaneously; events broadcast to both
- [ ] `Scenario_LongTranscript` — 1000 requests to shake out memory leaks (`ManualResetEventSlim` disposal etc.)
- [ ] `Scenario_CancelMidRequest` — fire `cancel` against an in-flight long request

### 4.5 Testing infrastructure (P0 — prerequisite for all of §4.2)

Create `src/Debugger/RetroCore.Debugger.Dap.Server/tests/Fakes/Programmable*.cs` (or share via Parity) :

- [ ] `ProgrammableBus` — 64 KB backing array, `Load(addr, byte[])` helper, fires `MemoryAccessed` on every read/write
- [ ] `ProgrammableCpu` — subclasses `CpuBase`, owns `ProgrammableRegisters` with `[Register]` properties for A, B, C, PC, SP, FLAGS, exposes `TriggerCall/Return` helpers, `SetRegister(name, value)` for test setup
- [ ] `ProgrammableRegisters` — extends `RegistersBase` with 6 attributed properties
- [ ] `ProgrammableMachine` — ties them together

Estimate: ~150 LOC, unblocks most handler-level tests.

### 4.6 CPU.Base (regression — not DAP but needed)

- [ ] `CpuBase_RegistersBase_ReflectsAttributedProperties_IntoRegisterInfo` — already covered in existing tests, but would need extension to test `GetRegisterByName` against a type with multiple `[Register]` properties and verify the writes via reflection actually persist.

---

## 5. How the tests should be organized

```
src/Debugger/RetroCore.Debugger.Dap.Protocol/tests/
├── Enums/                  (16 enum-level tests)
├── Types/                  (one class per DTO, populated-instance + golden-JSON)
├── Messages/               (framing + parser)
├── Framing/                (Content-Length)
└── fixtures/dtos/          (hand-written golden JSON per DTO)

src/Debugger/RetroCore.Debugger.Dap.Server/tests/
├── Fakes/                  (Programmable{Bus,Cpu,Machine,Registers})
├── Handlers/
│   ├── SessionHandlerTests.cs       (initialize, launch, attach, cfgDone, disconnect, terminate, restart)
│   ├── ExecutionHandlerTests.cs     (continue, next, stepIn, stepOut, pause, stepBack, reverseContinue, goto)
│   ├── BreakpointHandlerTests.cs    (all 5 setXxx + dataBreakpointInfo + breakpointLocations)
│   ├── InspectionHandlerTests.cs    (threads, stackTrace, scopes, variables, setVariable, evaluate, setExpression, exceptionInfo)
│   ├── MemoryHandlerTests.cs        (readMemory, writeMemory, disassemble)
│   ├── SourceHandlerTests.cs        (source, loadedSources, modules)
│   └── CustomHandlerTests.cs        (consoleEnable, consoleWrite, symbolList)
├── Events/
│   ├── StoppedEventEmissionTests.cs
│   └── … one per event
├── Transport/
│   ├── TcpServerTransportTests.cs
│   ├── StdioServerTransportTests.cs
│   ├── NamedPipeServerTransportTests.cs
│   └── UnixSocketServerTransportTests.cs
├── Lifecycle/
│   └── AttachDetachTests.cs
└── Concurrency/
    └── RaceConditionTests.cs

src/Debugger/RetroCore.Debugger.Dap.Client/tests/
├── Fakes/
├── Core/
│   └── DapClientTests.cs
├── Correlation/
├── Events/
│   └── DapEventDispatcherTests.cs
├── Convenience/
│   └── DapClientConvenienceTests.cs  (one [Test] per wrapper method)
├── Transport/
│   ├── TcpTransportTests.cs
│   ├── StdioTransportTests.cs
│   ├── NamedPipeTransportTests.cs
│   └── UnixSocketTransportTests.cs
└── History/

src/tests/RetroCore.Debugger.Dap.Parity.Tests/
├── Fakes/
├── fixtures/
│   ├── dtos/
│   ├── scenarios/           (*.jsonl libdap transcripts)
│   ├── libdap_capabilities.json     ✓ present
│   ├── libdap_commands.json         ✓ present
│   ├── libdap_events.json           ✓ present
│   ├── libdap_error_codes.json      — missing
│   ├── libdap_output_categories.json — missing
│   └── libdap_stop_reasons.json     — missing
└── tests/
    ├── CapabilitiesParityTests.cs   ✓
    ├── CommandsParityTests.cs       ✓
    ├── ScenarioReplayTests.cs       ✓ (but happy-path only)
    └── WireByteReplayTests.cs       — missing (gold standard)
```

---

## 6. Volume estimate

| Category | Current | Proposed target | Delta |
|----------|---------|-----------------|-------|
| Enum wire-format | 28 | ~120 | +90 |
| DTO golden-JSON + populated round-trip | 0 (the 106 default-instance tests are near-useless) | ~200 (one per wire type × 2) | +200 |
| Per-handler | 5 of 30 | 30 handlers × avg 5 cases = ~150 | +145 |
| Per-event emission | 1 | 17 × avg 2 = ~35 | +34 |
| Per-transport | 6 (mostly TCP) | 5 transports × ~10 cases = ~50 | +44 |
| Convenience wrappers | 0 | ~40 | +40 |
| Concurrency | 0 | ~10 | +10 |
| Lifecycle | 1 | ~10 | +9 |
| Parity — wire-byte replay | 0 | ~15 scenarios | +15 |
| **Grand total** | **230** | **~830** | **+600** |

---

## 7. The honest scorecard

| Dimension | Grade | Reasoning |
|-----------|-------|-----------|
| Protocol DTO completeness | B+ | All DTOs present with `[JsonPropertyName]`, but no real validation that the JSON wire is actually correct for populated instances. |
| Protocol enum wire strings | C | Only 6 of 16 enums have wire-format tests. |
| Server handler breadth | D | 30 handlers, 5 tested. 83 % untested. |
| Server event emission | D | 17 events, 1 tested path. |
| Server transport correctness | C+ | TCP + Stdio round-trip proved; NamedPipe and Unix socket entirely untested. Edge cases untested. |
| Client core | B | Correlation, timeout, event routing, history — solid. |
| Client transport isolation | F | 4 of 5 client transports have zero direct tests. |
| Client convenience wrappers | F | 40+ extension methods, zero tests. |
| Concurrency | F | Zero. The plan said 1000× continue/pause; never implemented. |
| libdap parity | B | Capability/command/event name parity done. Wire-byte transcript parity — the real gold standard — not done. |
| End-to-end integration | C | DapSmokeRunner PASS but only compares counts, not actual payload content. |

**Overall: coverage is _breadth-first and shallow_.** The package will survive a demo but would fail the first real DAP compliance test suite run by an external client (e.g., VS Code's debug adapter compliance harness).

---

## 8. Recommended priority order if implementing

1. **Week 1**: ProgrammableBus/Cpu/Machine fakes → unlocks everything else
2. **Week 1**: Enum wire-format (+90 tests, ~2 hours)
3. **Week 1**: Populated-instance DTO round-trip + golden-JSON fixtures (+200 tests, ~1 day — this is **the** highest-value missing test)
4. **Week 2**: Per-handler tests, grouped by category (+150 tests, ~3 days)
5. **Week 2**: Per-event emission matrix (+34 tests, ~1 day)
6. **Week 3**: Per-transport isolation tests, all 5 (+44 tests, ~2 days)
7. **Week 3**: Client convenience wrapper tests (+40 tests, ~1 day; this is mostly mechanical)
8. **Week 4**: Concurrency + lifecycle tests (~20 tests)
9. **Week 4**: Parity wire-byte transcripts from libdap — build `dap_mock_server` on WSL, capture, replay. ~2 days.

Ship as `v0.2` of each package after step 5. Tag `v1.0` once 7–9 land.
