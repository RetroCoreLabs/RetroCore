# RetroCore.Machines.ND500

The Norsk Data ND-500 as a machine of its own. It runs ND-500 programs without an ND-100: the SINTRAN III
monitor calls a program makes are answered by the emulator.

In `retrocore-cli`:

```
machine.create nd500
```

`help` then lists the ND-500 commands. No Norsk Data software is in the package; the programs are the
user's own files.

An ND-100 with ND-500 or ND-5000 processors on its bus, running SINTRAN III, is the package
`RetroCore.Machines.ND100`.

## License

The package code is MIT, see [LICENSE](LICENSE).
