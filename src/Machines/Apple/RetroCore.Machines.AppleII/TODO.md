# TODO — RetroCore.Machines.AppleII

```status
package: RetroCore.Machines.AppleII
phase: done
boots: yes
tests: see `dotnet test`
blocker: —
```

**Status:** Done — on master, regression gate met.
**Wave:** Already done
**Briefing:** —
**Owner:** —
**Last update:** 2026-05-17

Apple II machine port (MOS6502 + DOS 3.3 / ProDOS via Disk II expansion card).

## Follow-up work (if any)

- The Disk II's open points: access time at instruction start, quarter-track head, the drive
  lamp's one-second run-down, writing, drive 2, flux tracks (Nuget/BUGS.md, row "Apple II Disk II:
  what is not modelled").
