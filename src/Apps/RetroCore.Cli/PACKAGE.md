# retrocore

RetroCore's emulated computers in one window with a command line: the command-line edition of
[RetroCore](https://github.com/RetroCoreLabs/RetroCore). It runs the same machines with the same
commands and the same settings folder as the RetroCore desktop app, in one SDL3 window. A command
line drops down over the picture with F12.

## Install

It needs the .NET 11 runtime (or SDK).

```
dotnet tool install -g retrocore --prerelease
```

Update it with `dotnet tool update -g retrocore --prerelease`; remove it with
`dotnet tool uninstall -g retrocore`.

## Run

```
retrocore                    open the window; F12 opens the command line
retrocore --machine c64      start a machine at once
retrocore --home <folder>    use another data folder for this run
retrocore --mcp              let other programs send commands (a local MCP server)
retrocore --help             every option
```

At the command line:

- `help` shows the commands as a menu; `help <command>` explains one.
- `machine.list` lists the machines; `machine.start <id>` starts one.
- `storage` shows where the data folder and each machine's folders are.
- `exit` closes the window.

Tab completes names; the up and down arrows walk through earlier commands.

## ROM files

Most machines need the ROM files of the real computer, and those are not in this package. A
machine that misses one says which file it wants and in which folder. `storage` shows the folders.

## Licence

MIT. Source, documentation and the desktop app: <https://github.com/RetroCoreLabs/RetroCore>
