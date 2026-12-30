# Machine help: how it works

Each machine has its own help inside RetroCore and retrocore-cli. This note says where the text lies, how it is
written and how it is shown.

## Where the help is

- The help is compiled into the machine's package, and so into both programs. There is no file beside the program, and
  nothing is written to disk to show it.
- Scripts are not in the program. They lie in `src/docs/machines/<family>/scripts/`, and the help links to them on GitHub.

## Chapters

The names and the order are fixed (`MachineHelpChapters`). A machine shows only the chapters it has.

| Key | Title | Text |
|---|---|---|
| `about` | About this machine | `about.md`; without it, the description from the metadata |
| `start` | First start | `start.md` |
| `media` | Disks, floppies, tapes and cartridges | `media.md` |
| `cards` | Cards in the slots | `cards.md` |
| `install` | Install the operating system | `install.md` |
| `login` | Log in | `login.md` |
| `network` | Network | `network.md` |
| `problems` | Problems | `problems.md` |
| `reference` | ROMs, folders, options and keys | generated, no file |

`reference` is made from `[MachineRom]`, `[MediaDirectory]`, `[MachineOption]` and the keyboard layout. These facts are
not written by hand anywhere else. The keys need a machine that runs, because the layout belongs to the machine object.

## Help sets

A help set is a folder of chapter files. A machine names its sets on its class:

```csharp
[MachineHelp("Sun", "Sparcstation")]
```

For each chapter the text of the sets is put together in that order. The set `Sun` holds the network text of every Sun; the set
`Sparcstation` adds to that chapter and holds the rest of the SPARCstations. No text is copied.

- One machine: `src/Machines/<Maker>/<Package>/src/Help/<Set>/*.md`
- Shared by several packages: `src/Machines/<Maker>/Help/<Set>/*.md`

The project file compiles a set in with one line. The logical name is what the program looks for:

```xml
<EmbeddedResource Include="..\..\Help\Sparcstation\*.md" LogicalName="MachineHelp/Sparcstation/%(Filename)%(Extension)" />
```

## Text that fits several machines

The files must read well on GitHub too, so the marks are HTML comments, which GitHub does not show.

| Mark | Meaning |
|---|---|
| `<!--=name-->Sun SPARCstation LX<!--/-->` | GitHub shows the text between the marks. The program puts the machine's own name there. |
| a line `<!--only: sun4m-ss10, sun4m-ss20-->` ... a line `<!--end-->` | The lines between are shown only for these machine ids. |
| a line `<!--=roms-->` ... a line `<!--/-->` | The program puts the list of ROM files there, made from `[MachineRom]`: name, size, MD5. GitHub shows the lines between. |
| `<!--only: sun4m-lx-->` inside a table row | The row is shown only for these machine ids. |

Fields: `name`, `id`, `start` (the command `machine.start <id>`), `rom` (the first required ROM file), and `folder` with a sub-folder, such as `folder:ROMs` for
`Machines/Sun4m/ROMs`. When the text between the marks is in backticks, the new text is too.

## Markdown

`HelpMarkdownReader` (in `RetroCore.Machines.Base`) reads the part of Markdown the help uses: headings, paragraphs,
lists, tables, code blocks, bold, italic, inline code, links and pictures. No package is added for it.

- A link to a file of the help (`install.md`, `../Sparcstation/install.md`) opens that chapter.
- Every other link is a full `https://` address and opens in the browser.
- A picture is a link too: the exe does not carry pictures.

`HelpConsoleText` writes the same document as plain text, 78 columns wide. `HelpDocumentView` (in the desktop app)
draws it with theme colours and gives every code block a Copy button.

## Opening by itself

`MachineHelpAtStart` holds the rule for both programs, `config.json` holds what has been shown:

- `HelpShownMachineIds`: the machines whose help has opened by itself in RetroCore.
- `HelpLineShownMachineIds`: the machines for which retrocore-cli has printed its line.
- `HelpAtStartOff`: the box "Do not show again" is ticked. It holds for all machines and both programs.

Only a machine with a written chapter opens its help by itself; the generated page alone is not worth it.
The help never opens in a run with `--script`, `--mcp` or `--console`, nor in tests. retrocore-cli prints one line instead
of a window. After that the help is on demand: the Help menu, the ? button by the machine, and `machine.help`.
A run with `--dap` is treated as one with `--mcp`: a debugger waits for the machine.

## Commands

| Command | Does |
|---|---|
| `machine.help` | The chapters of the machine that runs |
| `machine.help install` | One chapter of the machine that runs |
| `machine.help sun4m-lx install` | One chapter of a machine that need not run; `all` prints every chapter |
| `ui.help.open [id] [chapter]`, `ui.help.close` | The help window |
| `ui.help.atstart on\|off` | The box "Do not show again" |

## Rules for the text

- Short, commands first, normal technical words.
- Every step was tried by somebody, or the text says "Not tested".
- No fact the metadata has.

## Tests

- `MachineHelpTests` in `RetroCore.Machines.Base`: marks, Markdown, console text.
- `AppSettingsTests` in `RetroCore.Hosting.Machines`: the rule for opening.
- `MachineHelpWindowTests` in the desktop tests: the window, its links, its box and the first start.
- `EveryMachineHelpTests` in the desktop tests: every set a machine names is there, every field is known, every link
  leads to a chapter or is a full address.
- `SingleFileHelpTests` (on request): publishes both programs as one file and reads the help out of them while they run.
