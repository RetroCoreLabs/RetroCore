# Reports of the OS and screen tests

Every long OS/screen test (an `[Explicit]` test that boots or installs a real system, or starts a
BIOS or PROM and reads its screen) writes a Markdown report when it ends, passed or failed. The
report is written for a person and for an LLM alike: what was set up, what was sent, what was
seen, what was measured against what, and why the test passed or failed, with links to every
picture, film, recording and log of the run.

Short unit tests (not `[Explicit]`) write no report.

## Where the files go

In the computer's temporary folder (`%TEMP%` on Windows, `/tmp` on Linux), under
`RetroCoreTestReports\<machine>`. No report is written in the user's RetroCore folder, which holds the
user's own machines. The temporary folder may be emptied by the system: copy a report you want to keep.

| What | Where | Kept |
|---|---|---|
| The report | `Reports\<test name>.md` | the last run only, overwritten |
| Logs of the run (port, DSP, ATAPI, screen logs) | `Reports\<test name>-files\` | the last run |
| Pictures of the steps, the last screen | `Screenshots\<test name>\` (or the test's own run folder under `Screenshots`) | the last run |
| The slide show (`steps.gif`) and the film (`film.gif`) | copied into `Screenshots\<test name>\` when the report is written | the last run |
| Sound recordings | `Recordings\<name>.wav`; a recording that fails a check is `<name>-RED.wav` | the last run |

Every link in a report is relative to the report, so the machine folder can be moved or copied
whole. None of these folders is in git.

## What a report holds

- the title with PASS or FAIL, the reason (the failure message, or "Every check passed."),
  the machine, the test class, and when the run started and ended;
- the machine and its options: test name and arguments, machine class, BIOS, board, extended
  memory, the card in each ISA slot, video card (whatever the test or its helpers record);
- the media used (the original image; the run itself always works on a temp copy);
- each step: what was sent (keys, clicks, a floppy change, a reset), what was seen, and a picture;
- each measurement: what, the value it must have, the value found, pass or fail;
- recordings with rate, length and peak read from the `.wav` file, and how they compared with
  the source sound;
- pictures, films, logs, the text of the last screen, and any other file the run saved into the
  machine's `Screenshots` or `Recordings` folder.

## How a test project gets it

The code is one file, `src/eng/test-helpers/OsTestReport.cs`, compiled into a test project
by `src/eng/build/tests.Directory.Build.props`. A project turns it on in its `.csproj`:

```xml
<!-- The machine's folder under Machines: compiles the report in and puts it on every test. -->
<OsTestReportMachine>Sun4m</OsTestReportMachine>
```

or, to name the machine by its class, `<UseOsTestReport>true</UseOsTestReport>` and one line in a
test file:

```csharp
[assembly: RetroCore.Testing.OsTestReport(typeof(RetroCore.Machines.PCAT.PcAt386Machine))]
```

From then on every `[Explicit]` test in the project writes its report. The report is written in
the attribute's `AfterTest`, which NUnit calls after the test whatever its outcome, so a failed
run is reported too.

A test, or a helper it uses, adds to the report through `OsTestReport.Current` (null when no
report is being written, so each call is `OsTestReport.Current?.…`):

| Call | What it records |
|---|---|
| `Option(name, value)` | a setting of the run |
| `Media(what, path)` | a disk, CD or tape image used |
| `Step(sent, seen, picture)` | one step; a picture from elsewhere is copied into the test's Screenshots folder |
| `SaveScreen(display, name)` | saves the display's frame now as `NN-name.gif` (any machine with a display chip) and returns its path |
| `Measure(what, expected, found, passed)` | one measurement |
| `Picture(path, caption)` | a picture |
| `Film(path, caption)` | an animated GIF, copied when the report is written so it holds every frame |
| `Recording(path, what, match)` | a `.wav`; rate, length and peak are read from the file |
| `Log(path, what)` | a log, copied beside the report |
| `ScreenText(caption, text)` | the text of a screen, shown as it is |
| `Note(text)` | a line of free text |

Shared helpers already fill most of this in: the PC/AT `GuestDesktopDriver` (each key, click and
saved frame becomes a step; the slide show and film are linked), the PC/AT OS boot watcher in
`PcAtOtherOsBootTests` (each step with a picture, the last screen, the screen log), `PcAtTestBios`
and `AmiCs4031Setup` (BIOS, board, memory), `PcFamilyReport` (PC/AT and PC/XT cards), and the
frame check `FrameProof` (picture plus its two measurements).

## Test projects that write reports

PC/AT, PC/XT, Apple II, Atari ST, BBC Micro, C128, C64, CoCo, Commodore LCD, Mac Classic family,
Mac IIci, RISC-V, Sun-2, Sun-3, Sun-4c, Sun-4m, TDV-2215, ACCP. The two Mac packages share the
`Macintosh` machine folder.

The unit tests of the report itself are `OsTestReportTests` in the Machines.Base tests.
