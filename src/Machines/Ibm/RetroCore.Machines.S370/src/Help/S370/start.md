# First start

A new machine has nothing to start from. Install MVS first.

## MVS 3.8 (TK5)

TK5 is a ready MVS system, free to download, from [prince-webdesign.nl](https://www.prince-webdesign.nl/tk5). A script gets it and
makes a copy to run. It needs PowerShell 7 and lies in
[scripts](https://github.com/RetroCoreLabs/RetroCore/tree/main/src/Machines/Ibm/RetroCore.Machines.S370/scripts):

```
pwsh install-tk5.ps1 -RunCopy my-tk5 -MachineFolder "FOLDER/Machines/S370"
```

FOLDER is the RetroCore data folder. The script writes `Media/my-tk5/tk5-start.cli`, which has all the disks and settings.
Start it:

```
retrocore-cli --script tk5-start.cli
```

Then connect a 3270 terminal program to port 3271 of this computer. Press Enter for the logon screen. Not tested by hand.

## The keys of the operator

| Command | Key |
|---|---|
| `s370.load` | Load: start the system from the device in the option `ipl-device` |
| `s370.start` | Start |
| `s370.interrupt` | Interrupt |
| `s370.request 009` | REQUEST on the console typewriter |

## Your own program

`machine.load "program.core"` puts a program in memory from address 0, and starts it with the PSW that lies there.
