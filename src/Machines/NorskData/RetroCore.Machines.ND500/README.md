# RetroCore.Machines.ND500

The Norsk Data ND-500 as a machine of its own. It runs ND-500 programs without an ND-100: the SINTRAN III
monitor calls a program makes are answered by the emulator.

In `retrocore-cli`:

```
machine.create nd500
```

`help` then lists the ND-500 commands. No Norsk Data software is in the package; the programs are the
user's own files.

## Debug a program

`dap.start 4711` opens a port for a debugger that speaks the Debug Adapter Protocol, such as Visual Studio
Code. Its `launch` loads a domain file (`.DOM`) into domain 1, ready at its start address. Segment files the
domain needs must lie beside it.

The names come from the domain file, where the linker left them. Break points on a source line need the
program compiled with debug information and linked with `ndlink -m NAME.map`; keep the map beside
`NAME.DOM`. The command `nd500.domain.load` reads the same names.

An ND-100 with ND-500 or ND-5000 processors on its bus, running SINTRAN III, is the package
`RetroCore.Machines.ND100`.

## License

The package code is MIT, see [LICENSE](LICENSE).
