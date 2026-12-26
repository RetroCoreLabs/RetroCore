# Memory limit

One RetroCore process may use 4 GB of memory. The same check runs in the window app
(`retrocore`), the command-line program (`retrocore-cli`) and the test runs, because a test
process once grew to 17.8 GB unseen (2026-12-02).

## What is measured

The private bytes of the process: the memory the system has promised to this process alone.
Not the working set, which shrinks when Windows moves pages out to disk while the program still
holds them. Not the .NET heap, which leaves out native memory (Skia bitmaps, SDL, sound, graphics
drivers). The check is `MemoryLimitMonitor` in `RetroCore.Common`: one thread,
one reading a second, nothing in the emulation loop.

## The programs

| Use | What happens |
|---|---|
| 75 % | a warning in the window, the console and the log |
| 100 % | the running machine is paused and a message says why; nothing is lost |

The pause is the ordinary one: the run flag goes off and the machine stops at the end of its slice,
on its own thread. Carry on with Continue (window) or `machine.run`, or save and close.

**When it pauses again.** After the user carried on, the machine is paused again only when use has
grown by another 25 % of the limit (1 GB at 4 GB) above what was in use then. When use falls below
70 % of the limit everything starts over. A new limit starts over too.

With no machine running there is nothing to pause: the message still comes.

## Settings

| Where | Setting | Lasts |
|---|---|---|
| window app | Settings > Machines (stored on Save), key `memory-limit-mb` in `preferences.txt` | saved |
| window app, retrocore-cli | `--memory-limit <MB>` | this run |
| both, console or startup script | `memory.limit <MB>` | this run / every start of that machine |
| test run | run setting `MemoryLimitMb` | this run |

## Test runs

Nobody is there to ask, so the test process writes the limit, the use and the running tests to
standard error and ends itself; `dotnet test` prints that text, says "Test Run Aborted" and exits
with an error. Set another limit with a `.runsettings` file:

```xml
<RunSettings>
  <TestRunParameters>
    <Parameter name="MemoryLimitMb" value="8192" />
  </TestRunParameters>
</RunSettings>
```

The code is `eng/test-helpers/TestRunMemoryLimit.cs`. `eng/build/TestRunMemoryLimit.targets`
compiles it into every test project under `Nuget` that uses NUnit and `RetroCore.Common`
(`Machines.Base` and `CPU.Base` bring it), so a new test project gets it by itself. Test projects
without that reference cannot run a machine and do not get it. The legacy `Emulated.*` test projects
outside `Nuget` are not covered.
