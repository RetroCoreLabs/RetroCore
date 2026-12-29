# Problems

## The terminal program shows a picture and no logon

Press Enter: MVS writes its logon screen after the first key.

## "IEF244I" or "IEF371I" in the MVS log

A device a job wants is not in the device list. The
[README](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/Ibm/RetroCore.Machines.S370/README.md#installing-tk5) has the list TK5 needs.

## The machine stops

The program loaded a wait state with interrupts off: that is how a program ends on this machine. The debugger shows the PSW.
