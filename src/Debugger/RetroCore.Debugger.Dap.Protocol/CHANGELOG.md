# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/).

## [0.1.0] - Unreleased

### Added

- `addressSpace`, `pil`, `processor` and `program` on `InstructionBreakpoint`, `DataBreakpoint` and `Breakpoint`;
  `processor` and `program` on `SourceBreakpoint` and `FunctionBreakpoint`. All are optional.
- The request `listProcessors`, and four capabilities that announce all this.
- `DataBreakpoint.HasAccessType` tells whether the client gave an access type; the standard lets it leave that out.
- **Messages** — `DapMessage`, `DapRequest`, `DapResponse`, `DapEvent` base shapes with camelCase JSON mapping.
- **Constants** — `DapCommands` (43 entries), `DapEventNames` (17 entries), `DapErrorCodes` (13 entries including libdap-parity `UnknownError` / `NotActive`), `DapProtocolVersion`.
- **Enums** — 16 real enums with `[EnumMember(Value=...)]` wire strings: `DapStopReason`, `DapOutputCategory`, `DapEvaluationContext`, `DapVariableFilter`, `DapThreadEventReason`, `DapModuleEventReason`, `DapBreakpointEventReason`, `DapDataAccessType`, `DapDataAddressSpace` (libdap virtual/physical extension), `DapPresentationHintKind`, `DapPresentationHintAttribute` (flags), `DapVisibility`, `DapScopeName`, `DapInvalidatedArea`, `SteppingGranularity`, `ExceptionBreakMode`.
- **Types** — 20 complex DTOs: `Capabilities` (44 flags), `Thread`, `StackFrame`, `Source`, `Scope`, `Variable`, `VariablePresentationHint`, `Breakpoint`, `SourceBreakpoint`, `FunctionBreakpoint`, `DataBreakpoint`, `InstructionBreakpoint`, `DisassembledInstruction`, `ValueFormat`, `StackFrameFormat`, `ExceptionFilterOptions`, `ExceptionOptions`, `ExceptionPathSegment`, `Checksum`, `Module`, `ExceptionBreakpointFilter`, `ColumnDescriptor`.
- **Requests** — 30 request DTOs (standard DAP + libdap extensions: `consoleEnable`, `consoleWrite`, `symbolList` + reverse requests `runInTerminal`, `startDebugging`).
- **Events** — 17 event body DTOs (`StoppedEventBody`, `ContinuedEventBody`, `OutputEventBody`, `TerminatedEventBody`, `ExitedEventBody`, `ThreadEventBody`, `ModuleEventBody`, `BreakpointEventBody`, `ProcessEventBody`, `CapabilitiesEventBody`, `ProgressStart/Update/End`, `InvalidatedEventBody`, `LoadedSourceEventBody`, `MemoryEventBody`).
- **Responses** — 23 typed response body DTOs.
- **Transport contracts** — `IDapTransport`, `IDapServerTransport`, `IDapRequestSink`, `IDapResponseWriter` + 4 named delegates.
- **Framing** — `ContentLengthReader`, `ContentLengthWriter` (`Span` + `stackalloc`), `DapMessageParser` with discriminated polymorphic deserialisation.
- **Serialization** — `DapJsonOptions` (camelCase, null-omission), `JsonStringEnumConverterWithValue<T>` + factory that honours `[EnumMember]` for both single-string and `[Flags]` string-array enums, `DapWireTypeAttribute` marker for reflection-driven round-trip tests.

### Verified

- 151 tests green — 28 enum wire-format + 9 Content-Length framing + 7 message parser dispatch + 1 package smoke + 106 generic DTO round-trip.
- Build passes warning-free under `TreatWarningsAsErrors=true`.
