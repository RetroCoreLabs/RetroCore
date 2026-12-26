# OS boot tests: what each one really proves (audit, 2026-10-29)

An OS boot test is only proof when it shows what a person would see:

- a guest frame saved as a PNG, with a measured share of pixels that differ from the
  background and more than one colour; or
- the serial console reaching `login:`, a login, a shell prompt and a command's output.

"A frame arrived", "one pixel is not black", "PC is not zero" or "N non-zero video RAM
bytes" pass on a machine that is running garbage. This list names the tests that pass on
that kind of evidence. **Nothing outside Sun-4m was changed**; this is the list to work from.

Sun-4m is done in the same change: `Machines.Sun4m/tests/FrameProof.cs` saves the frame,
measures it, fails a black or one-colour screen, and copies a passing frame into
`Machines.Sun4m/screenshots/` for the README.

## How to read it

- Paths are relative to `Nuget/`; `Machines.` is short for `RetroCore.Machines.`.
- **+Ign** - the test calls `Assert.Ignore` when its ROM, disk or image is missing, so on a
  box without the media it skips and proves nothing. The verdict is what it checks when the
  media is there.
- **Expl** - `[Explicit]`, runs only by name.
- Classified from the `Assert` lines and helper conditions; not every body was read in full.

## HIDDEN - pass or skip without proving anything

| Test | What | Why |
|---|---|---|
| Machines.Sun4c/tests/Sun4cSS1PlusBootTests.cs:104 `SS1Plus_Boot_ReachesPostMainInit` | SS1+ PROM | `[Ignore]`d |
| Machines.C128/tests/C128NativeBootTests.cs:40 `NativeBoot_RealRoms_BestEffort_ReachesReady` | BASIC 7 | ends in `Assert.Pass` or ignores itself; never fails. Expl |
| Machines.MacIIci/tests/MacIIciBootExplorationTests.cs:5923 `RealRom_Boot_*` (about 12 tests) | Mac IIci | always `Assert.Pass`, report only. Expl |
| UI.RetroCore.Tests/Avalonia/MacFinderScreenshotTests.cs:76 `Screenshot_EachMac_ThroughTheRealDisplayControl` | Finder | `Assert.Pass`; its own note says every capture is black. Expl |
| UI.RetroCore.Tests/AvaloniaHostMachineBootTests.cs:1072 `Report_Cpm80`, :1090 `Report_RiscV64DebianDesktop` | report only | Expl |

## WEAK - pass on evidence garbage would also produce

| Test | What | What it checks |
|---|---|---|
| Machines.Sun2/tests/Sun2_120BootTests.cs:79 `Boot_ReachesPromMonitor` | Sun-2/120 PROM | boot state, timer, video RAM bytes above 0 |
| Machines.Sun2/tests/Sun2_120BootTests.cs:185 `ColdResetAfterBanner_ReachesTheBannerAgain` | PROM banner | 2000+ non-zero video RAM bytes, no text |
| Machines.Sun2/tests/Sun2_120BootTests.cs:211 `ResetAfterBanner_PromReentersItsMonitorBelowTheBanner` | PROM | video RAM byte counts |
| Machines.Sun2/tests/Sun2_120BootTests.cs:258 `Sun2_50_Boot_ReachesPromMonitor` | Sun-2/50 PROM | boot-state flag. Expl |
| Machines.Sun3/tests/Sun3_60BootTests.cs:101 `Boot_ReachesNormalEnableMode` | Sun-3/60 PROM | enable register value |
| Machines.Sun3/tests/Sun3_60_BootWithSunosImageTests.cs:76 `Boot_WithImage_ReachesNormalEnableMode` | SunOS disk | enable register only. +Ign |
| Machines.Sun3/tests/Sun3_60_ConsoleOutputDuringBootTests.cs:44 `DefaultBwConsole_OutputGoesToFramebuffer_NotSerial` | PROM | pixels above 0 |
| Machines.Sun4c/tests/Sun4cDisplayCardTests.cs:186 `OpenBoot29_WithTheTurboGxPlus_DrawsOnTheCard` | OpenBoot 2.9 | no fault, two "does not contain" checks, lit bytes above 0. Expl; Inconclusive on missing PROM |
| Machines.Dragon/tests/Dragon64Os9BootTests.cs:58 `Boot_NitrOS9_FromDrive0_ReachesOs9` | NitrOS-9 | 10+ modules found in memory. +Ign |
| Machines.Dragon/tests/Dragon32ExtendedBootTests.cs:25, Dragon64ExtendedBootTests.cs:85 `BootRun_VdgRendersAtLeastOneFrame` | BASIC | frame count above 0 |
| Machines.Dragon/tests/Dragon64ExtendedBootTests.cs:58 `BootRun_LargeBatchRun_MakesSteadyProgress` | BASIC | instruction and frame counts |
| Machines.PCAT/tests/PcAtSeaBiosBootTests.cs:138 `Boot_386_real_bios_puts_text_on_screen` | 386 BIOS | non-blank cells above 0. +Ign |
| Machines.Coco/tests/CocoBootTests.cs:68 `RealRom_BootsToRenderedScreen` | Color BASIC | more than 1 colour. +Ign |
| Machines.Coco/tests/Coco3BootTests.cs:158 `LegacyVideo_RendersBannerToFramebuffer` | CoCo 3 | more than 1 colour. +Ign |
| Machines.ZXSpectrum/tests/ZXSpectrumBannerTests.cs:35 `Spectrum48K_Boots_BannerRenderedToScreen` | 48K | 50+ non-zero bytes. +Ign |
| Machines.ZXSpectrum/tests/ZXSpectrum128Tests.cs:122 `Spectrum128K_BootsItsMenu_NotDerailedTo48Basic` | 128K menu | 100+ menu pixels. +Ign |
| Machines.AtariST/tests/AtariSTBootProgressTests.cs:135 `Boot_RendersNonBlackFramebuffer_WithContent` | TOS 2.06 | white above 0, dark above 1000. +Ign |
| Machines.AtariST/tests/AtariSTEmuTosBootProgressTests.cs:113 `Boot_RendersNonBlackFramebuffer_WithContent` | EmuTOS | white above 1000, dark above 100. +Ign |
| Machines.Tiki100/tests/Tiki100BootTests.cs:71 `Boot_WithoutDisks_GeneratesNonBlackFramebuffer` | Tiki-100 | non-zero pixels above 0 |
| Machines.Tiki100/tests/Tiki100BootMilestoneTests.cs:36, :121 | Tiki-100 | PC and FDC milestones (:121 +Ign) |
| Machines.M68000/tests/Machine68000FramebufferTest.cs:23 `Boot_RendersBannerToFramebuffer` | Tiny BASIC | non-black above 0 |
| Machines.BBCMicro/tests/HostIntegrationTests.cs:82 `Host_ParameterlessCtor_BootsAndRendersWithoutExplicitReset` | MOS | a frame and any lit pixel. +Ign |
| Machines.C128/tests/C128RealBootTests.cs:56 | C128 | PC not zero, non-black above 0. +Ign |
| Machines.C128/tests/C128VdcDisplayTests.cs:82 `Vdc_AfterBoot_FramebufferIsNonBlank` | VDC | any non-blank pixel. +Ign |
| UI.RetroCore.Tests/MachineFramePublishTests.cs:120, :133, :153 | IIci, Classic, Sun-2 | no notice, lit above 0 |
| UI.RetroCore.Tests/MacIIciRamSizeDiagTests.cs:127 `TheDefaultRamSize_StillPaintsTheDesktop` | IIci | lit above 0 |
| UI.RetroCore.Tests/Sun2HostResetTests.cs:43 | Sun-2 | 2000+ video RAM bytes. +Ign |
| UI.RetroCore.Tests/Sun4cMachinesInTheHostTests.cs:62 `EverySun4cModel_StartsThroughTheHost_WithItsProm_AndRuns` | Sun-4c | instructions above 0 |

## STRONG - on pixels

- Machines.Sun3/tests/Sun3_60_ColorDisplayTests.cs:173, :280 - Sun logo pixels at a fixed spot match exactly.
- Machines.AtariST/tests/AtariMegaSTBlitterBootTests.cs:115 - black under 90%, white plus other over 10%. +Ign
- Machines.MacClassic/tests/MacClassicBootTests.cs:184 - `IsFinderDesktop(frame)`; how it decides was not read. +Ign
- Machines.ZXSpectrum/tests/ZXSpectrum128Tests.cs:210 - the screen changes after typing. +Ign
- Machines.C64/tests/C64BootTests.cs:63 - blue background and 200+ text pixels; borderline. +Ign

## STRONG - on text

Sun-2 SunOS 2.0 and 4.0.3 to `login:` (+Ign); Sun-3 SunOS 4.1.1 to `login:` (Expl, +Ign);
RISC-V xv6, NuttX, Linux, Debian and the XFCE desktop (mostly Expl); NitrOS-9 and DragonDOS;
PC-DOS prompts (+Ign; the bare "COMMAND" match is loose); BBC MOS banners; Apple II DOS 3.3;
CoCo 3 BASIC and NitrOS-9; C64 and C128 banners and CP/M `A>`; Commodore LCD; M68000 Tiny
BASIC; ACCP firmware prompt; PC/XT test boot-sector markers (not a real OS).

## What this means

- About 32 WEAK and 6 HIDDEN entries.
- About 40 of the strong tests skip with `Assert.Ignore` when the media is missing, so a
  plain run on a box without media proves none of them.
- Every Linux, Debian, SunOS 4.1.1, xv6 and C128 CP/M test is `[Explicit]`, so the default
  test run proves none of those boots.
- No SINTRAN / ND-100 machine test package was found, and no OS boot tests under AppleI,
  Generic68K, Generic8080 or CpmZ80.
