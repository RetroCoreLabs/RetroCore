# VS Code DAP Adapter Compliance Harness

Integration notes for running the RetroCore DAP server against VS Code's
debug-adapter compliance tooling.

## Quick-start

1. Pick an in-proc or TCP DAP session. The simplest is the `DapSmokeRunner`
   tool: `dotnet run -c Release --project src/Apps/DapSmokeRunner -- --all-transports`.

2. For VS Code, run the server over stdio. Example adapter entry point:

```csharp
using RetroCore.Debugger.Dap.Server;

var machine = /* your machine factory */;
using DapDebugSession session = new DapDebugSession();
session.Attach(machine);
session.StartStdio();                 // reads stdin / writes stdout
// Adapter blocks inside the stdio transport's read pump; process exits when stdin closes.
System.Threading.Thread.CurrentThread.Join();
```

Configure a VS Code launch.json entry:

```jsonc
{
  "version": "0.2.0",
  "configurations": [
    {
      "name": "RetroCore DAP",
      "type": "retrocore",
      "request": "launch",
      "program": "${workspaceFolder}/path/to/rom.bin",
      "stopOnEntry": true
    }
  ]
}
```

And a minimal `package.json` contributing the debug adapter:

```json
{
  "contributes": {
    "debuggers": [
      {
        "type": "retrocore",
        "label": "RetroCore Emulator",
        "program": "dotnet",
        "args": ["path/to/adapter.dll"]
      }
    ]
  }
}
```

## What VS Code exercises

VS Code's internal [adapter-compliance tester](https://github.com/microsoft/vscode-debugadapter-node)
drives the full handshake:

1. `initialize` — expects capabilities struct back, then the `initialized` event.
2. `launch` / `attach` — expects success. A launched program waits for step 4.
3. `setBreakpoints` / `setInstructionBreakpoints` — expects verified bp list + `breakpoint` events.
4. `configurationDone` — expects success; the launched program starts.
5. `threads`, `stackTrace`, `scopes`, `variables` — populated inspection flow.
6. Execution control: `continue`, `next`, `stepIn`, `stepOut`, `pause` —
   each followed by a matching `stopped`/`continued` event.
7. `disconnect` — expects `terminated` event.

## Known compatibility points

| Area | Status |
|------|--------|
| Content-Length framing | Spec-compliant (`\r\n\r\n` separator, UTF-8 body). |
| camelCase JSON | Applied via shared `DapJsonOptions`. |
| Enum wire strings | `[EnumMember(Value=…)]` preserves spec strings including `"function breakpoint"` (space retained). |
| Capabilities struct | 44 flags, parity-tested against libdap. |
| Reverse requests | `runInTerminal` / `startDebugging` are implemented on the session API but **in-proc only** for v1; the TCP server transport needs `BroadcastRequest` to carry them on the wire. |

## Running against a third-party compliance tester

1. Install [debug-adapter-mock-tester](https://www.npmjs.com/package/vscode-debugadapter-testsupport) (or similar).
2. Launch the adapter as a child process with stdio piped.
3. Run the scripted test flows — they expose `DebugClient` from the above package.

## Known gaps

- Reverse requests aren't forwarded on TCP. If VS Code uses `runInTerminal`
  over TCP (non-default), the adapter will time out. Mitigation: start via
  stdio as documented above.
- Source-line breakpoints (`setBreakpoints` on a real source) need symbols with
  line numbers on the CPU. Without them each breakpoint comes back with
  `verified: false` and a message that says why.
- `exceptionInfo.breakMode` always returns `"always"` — real adapters with
  exception-filter support override.
