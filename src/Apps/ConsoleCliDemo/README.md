# ConsoleCliDemo

> See [`src/machine-run.md`](../../machine-run.md) for the full inventory of machine-launch entry points, and the `src/Makefile` for `make console` shortcut.

Runnable sample wiring every `RetroCore.Cli.*` package together:
Abstractions → Core → Scripting → Console → Console.Spectre →
BuiltInCommands.

## Build + run

```powershell
cd E:\Dev\Repos\Ronny\RetroCore\src\Apps\ConsoleCliDemo
dotnet run
```

Or run with a startup script:

```powershell
dotnet run -- scripts/hello.ini
```

## What to try inside the REPL

- `help` — category-grouped command list.
- `help demo.add` — detailed help for one command.
- `demo.ping`, `demo.add 5 7`, `demo.table`.
- `machine.select nd500` — activates the `nd500.*` commands.
- `nd500.status` — works only after selecting the ND-500 machine.
- `machine.select none` — deactivates ND-500 commands.
- `nd500.status` again — now returns a "Module inactive" result.
- `debug.modules` — inspect which modules are active.
- `script.run scripts/hello.ini` — run the bundled script.
- `exit`.

## License

MIT
