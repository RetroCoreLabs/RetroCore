# First start

RetroCore holds no Norsk Data software: the programs are your own files, with the ending `.dom`. The machine needs no ROM
files.

## Run one program

```
machine.create nd500
nd500.domain.load program.dom
machine.run
```

## The SINTRAN command line

```
machine.create nd500
nd500.shell.serve
```

The console then shows a SINTRAN command line. Type `LOGIN SYSTEM` first, and `HELP` for the commands.
`LIST-FILES` lists the files, and `EXIT` ends it. With `--port 5001` it is on that TCP port, for a telnet program.
