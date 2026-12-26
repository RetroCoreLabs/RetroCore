# Console auto-reply

Written 2026-12-02. Status: built.

## What it is

The host watches what a machine prints on one of its consoles and, when a rule's text
appears, types the rule's reply into that console, as an operator at the console would.
First use: unattended MVS (TK5) IPLs on the S/370, where MVS prints
`IEA101A SPECIFY SYSTEM PARAMETERS FOR RELEASE 03.8 .VS2` on the 3215 at 009 and waits for
a reply. It works the same for any machine's console: a SINTRAN `ENTER USER NAME:`, a Unix
`login:`, a boot loader prompt.

## The command (both hosts)

```
console.auto-reply add <console> "<text to wait for>" "<reply>" [once|always] [delay=<ms>] [eol=cr|lf|crlf|none]
console.auto-reply list
console.auto-reply remove <number>
console.auto-reply clear
```

- `<console>`: a name from `console.list` (`3215-009`, `tty0`, ...).
- The text is matched exactly, case included, also when the machine prints it in pieces.
- The reply is typed as written, then the Enter key. `eol=cr` is the default: CR is what the
  Enter or Return key of a terminal sends, and what the 3215 takes as its END key. `""` is an
  empty reply: only the Enter key.
- `once` (default): the rule answers the first time, then stays in the list as done.
  `always`: every time.
- `delay=<ms>`: machine time between seeing the text and typing the reply. Default none,
  because a typed line waits in the console's input until the guest reads it. A machine
  without a machine clock (no device scheduler) refuses a delayed rule.
- Nothing starts by itself: there are no built-in rules. The rules belong to the running
  machine and end with it, so a machine that should always answer has the lines in its
  startup script (`startup-<id>.cli`, run by both hosts after every start). The startup script
  is the `.ini` line; the command's description is the help line (`help console.auto-reply`).

## Where it lives

| Piece | Package | What |
|---|---|---|
| `ConsoleAutoReply`, `ConsoleAutoReplyRule` | Machines.Base (`Console/`) | The rules, the matching and the typing. Shared by every machine. |
| `MachineBase.AutoReplies` | Machines.Base | One per machine, made on first use. |
| `MachineBase.DrainConsoleInput` | Machines.Base | Types the replies that are due (machine thread). |
| `ConsoleAutoReplyCommandModule` | Cli.Hosts (`Console/`) | The `console.auto-reply` command; registered by `CliIntegrationBootstrap`, so the desktop app and retrocore-cli both have it. |

A machine supplies only its consoles. Nothing in a machine package knows about auto-replies.

## How it works

- **Watching.** A rule subscribes to the console's `IConsoleOutputActivity.OnBytesEmitted`.
  That event only observes, on every output path, so a rule takes no bytes away from a
  renderer or transport on the same console (the delivery events `OnByteOutput` /
  `OnBytesOutput` cannot be used for this: a burst goes to `OnBytesOutput` only, when it has
  a subscriber). A console without that surface is refused when the rule is added.
  `MachineConsole` and `HistoryBufferedConsole` have it.
- **Matching.** The text is turned into bytes with the console's own `Encoding` and matched
  byte by byte with a prefix table (Knuth-Morris-Pratt), so a text split across writes, or
  following a near miss of itself, still matches. Matches do not overlap.
  EBCDIC consoles: the 3215 already gives the host UTF-8 text (code page 037 is turned into
  Unicode in the device), so rules are written in plain text.
- **Typing.** The machine is one thread. A sighting only queues the reply. The reply is typed
  by `ConsoleAutoReply.Deliver`, which `MachineBase.DrainConsoleInput` calls on the machine
  thread at the top of every run slice (both hosts call it there), before the consoles' own
  queued input is handed to their chips. So a reply never reaches a chip from inside that
  chip's own write, and arrives the way typed input from a terminal does. A reply the console
  cannot take yet (its input queue full) stays queued for the next slice.
- **Threads.** Commands add and remove rules on the command thread while the machine thread
  matches and types. One lock covers the rules and the queue; the chip is never called while
  it is held.
- **Finding the console.** The command looks the name up in the machine's character devices
  (the desktop host registers the history-buffered ports there through
  `MachineBase.InitializeActivity`), and otherwise in the machine's own ports
  (`IConsoleHost.Consoles`): retrocore-cli does not run `InitializeActivity`, so there the
  character devices can be empty. Both objects announce the same output.

## TK5

TK5's start scripts (in `mvs-tk5.zip`: `mvs.bat`, `mvs_ipl`, `scripts/ipl.rc`,
`scripts/SCR101A_default`, `scripts/SCR101A_specific02`, `scripts/SCR00010A`,
`scripts/shutdown` and the scripts it calls) answer with Hercules' message watcher (`hao`).
The full list, and the startup-script block that does the same here, is in
`src/Machines/Ibm/RetroCore.Machines.S370/README.md`, section "Unattended MVS IPL".

## Tests

- `Machines.Base/tests/Console/ConsoleAutoReplyTests.cs`: once, always, text in pieces, a
  near miss, two consoles, remove and clear, delay in machine time, no clock, a console that
  cannot be watched, a full input queue, and `DrainConsoleInput`.
- `Cli.Hosts/tests/ConsoleAutoReplyCommandTests.cs`: the command through the shared bootstrap
  (the stack both hosts build): help line, add/list/remove/clear, refused lines, startup
  script lines, and the registered (history-buffered) console.
- `RetroCore.Machines.S370/tests/S370ConsoleAutoReplyTests.cs`: a program writes IEA101A to
  the 3215 at 009 and reads; the rule types the reply and the 3215 ends the read with the
  reply in storage (no TK5 volume used).
