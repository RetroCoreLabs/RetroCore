# Adapters.Console.Zilog — TODO

```status
package: RetroCore.Adapters.Console.Zilog
phase: initial extraction
boots: n/a (adapter package)
tests: covered indirectly by Sun3 + Sun4m consumer tests; no package-local suite yet
blocker: none
```

**Status:** Extracted from `Machines.Sun3` + `Machines.Sun4m`. Both
consumers now reference this package; the per-machine `Z8530ChannelConsole.cs`
files are gone.

**Last update:** 2026-05-19

## Backlog

- [ ] Move package-local tests in here (today they live in the
      Sun-3 / Sun-4m consumer test suites). Want a tiny `Z8530SCC`
      stand-up so the adapter has its own gates.
- [ ] When the next SCC consumer ports (Mac SE/30 / NeXT / Atari TT)
      add it to the "Consumers" table in `docs/README.md` and confirm
      the wiring pattern still fits.

## Out of scope

- No `Z8530TransmitTransport` / `Z8530ReceiveTransport` here — Layer-3
  transports live in `Transports.*`, they speak `IMachineConsole`, and
  they don't care which chip produced the port.
- No history buffering, no echo, no line discipline. That's
  `Machines.Base.Console.HistoryBufferedConsole` and friends.
