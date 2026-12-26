# Test and build failures seen during the .NET 10 conversion (2026-09-30)

Every project now targets `net10.0`. This is the list of everything that did not go green
while checking that move, to be looked at and fixed afterwards.

How each item was checked: the failing test (or project) was re-run **on its own**, twice -
once on an untouched checkout of the commit before the conversion (net9.0), once on the
converted tree (net10.0).

## A. Fails the same way on .NET 9 - broken before the conversion

| What | Where | Failure (identical on net9.0 and net10.0) |
|---|---|---|
| `AunFourWay_Outbound_ScoutAckedLocally_DataSentAsAun_FinalAckOnRemoteAck` | `src/Buses/RetroCore.Buses.Econet/tests/EconetAunGatewayTests.cs:90` | `Expected: not null  But was: null` |
| `Sun4c_DrawsThroughTheAvaloniaHost` | `src/Apps/RetroCore.Desktop.Tests/AvaloniaHostMachineBootTests.cs` | no frame published in 90 s (test text itself says KNOWN BLOCKED) |
| `Sun4m_DrawsThroughTheAvaloniaHost` | `src/Apps/RetroCore.Desktop.Tests/AvaloniaHostMachineBootTests.cs` | frames all black (test text itself says KNOWN BLOCKED) |

## B. Failed only in the full-suite run - pass alone on both .NET 9 and .NET 10

The full run (`dotnet test Nuget/RetroCore.slnx`) ran about 80 test assemblies at once
while Visual Studio was also building. These tests passed when run alone, on both runtimes.

| What | Where | Full-run failure | Alone |
|---|---|---|---|
| `Overhead_RealGenericTracer_Ring500` | `src/CPU/RetroCore.CPU.Intel8080/tests/Cpu8080PerfTests.cs` | 291 724 instr/s, needs > 300 000 | pass (net9 + net10) |
| `Overhead_RealGenericTracer_Ring500` | `src/CPU/RetroCore.CPU.MC68K/tests/MC68KPerfTests.cs` | 141 134 instr/s, needs > 300 000 | pass (net9 + net10) |
| `Overhead_RealGenericTracer_Ring500` | `src/CPU/RetroCore.CPU.SPARC/tests/SPARCPerfTests.cs` | failed in the second full run (after the test-tooling update) | pass (net10) |
| `AdbPicFirmware_InPlaceSwap_ClearsAdbStall` | `src/Machines/Apple/RetroCore.Machines.MacIIci/tests/MacIIciMilestoneSequenceTests.cs` | hit the 300 s timeout | pass, ~3.5 min (net9 + net10) |
| `MacIIci_PaintsItsDesktop` | `src/Apps/RetroCore.Desktop.Tests/MachineFramePublishTests.cs` | engine raised a notice | pass (net9 + net10) |
| `TheDefaultRamSize_StillPaintsTheDesktop` | `src/Apps/RetroCore.Desktop.Tests/MacIIciRamSizeDiagTests.cs` | painted nothing at 8 MB | pass (net9 + net10) |
| `WithItsRomLoadedAndReLatched_TheMacActuallyDraws` | `src/Apps/RetroCore.Desktop.Tests/MacRomLoadOnAttachTests.cs` | painted nothing | pass (net9 + net10) |

Open question for these: the speed and timeout gates depend on machine load, and the three
Mac IIci display tests go wrong when the box is busy. Either is worth a look on its own.

## C. Projects that do not build - same errors on .NET 9

None of these is in `RetroCore.sln` or `Nuget/RetroCore.slnx`.

| Project | Error (identical before the conversion) |
|---|---|
| `Emulated.Assembler/Emulated.Assembler.ND100` (and `ND100ASM`, which uses it) | CS1061: `ND100Parser.LineContext` has no `constant` / `literals` / `instruction` - visitor code and generated grammar disagree |
| `src/Hosting/RetroCore.Transports.Tcp/tests` | NU1903 as error: `SSH.NET` 2024.2.0 has known high-severity advisories (GHSA-mggc-4xg6-vcxf, GHSA-q939-rpr3-3284) |
| `src/eng/_template/tests` | NUnit2007 as error in the placeholder test (actual value is a constant) |
| `TestSAM` | CS1061: `MemoryBuilder` has no `WithAddressDecoder` |
| `TestDragon32Complete.csproj` (repo root) | 1604 errors - it sits at the repo root and so compiles every `.cs` file below it |

## D. Build machine note

`Emulated.UI.Blazor` sets `RunAOTCompilation=true`, so it needs the `wasm-tools` workload
for the .NET 10 SDK (without it: NETSDK1147). With the workload installed, the whole of
`RetroCore.sln` builds with 0 errors.

## Not run yet

The legacy test projects (`Emulated.Tests*`) were built but not run on .NET 10.
