# Problems

## The screen stays black

The BIOS file is missing or it is the wrong one: `machine.rom` in the console shows what each ROM slot holds.
<!--only: pcxt-->
The IBM BIOS is two files: both must be there.
<!--end-->

## The machine does not start from the floppy

- The floppy must be in drive A (unit 0) before the start. Press "Reset" after you put it in.
<!--only: pcxt-->
- The XT reads floppies of up to 720 KB, and with the BIOS of 1982 up to 360 KB.
<!--end-->
<!--only: pcat486-->
- This machine reads 360 KB floppies only.
<!--end-->
<!--only: pcat286, pcat386, pcat486-cs4031-->
- The BIOS settings must name the size of the floppy: [The BIOS settings](../../RetroCore.Machines.PCAT/src/Help/Pcat/start.md#the-bios-settings).
<!--end-->

<!--only: pcat286, pcat386, pcat486-cs4031-->
## The BIOS does not find the disk

The messages are: "C: drive error", "DISK BOOT FAILURE", "Diskette drive type not configured" and "DISKETTE DRIVES OR TYPES
MISMATCH ERROR".

The drive types saved in the BIOS settings are not those of the disks that are in. `machine.slots` in the console names
them. Empty the settings and put the disk in while the machine is off:

```
machine.nvram.clear
machine.poweroff
machine.mount hdd "mydisk.img"
machine.poweron
```

Tried on the 80286 and the 80386 machine with a hard disk. A disk put in with the "Disks" window stays in: leave the third
line out (not tested).
<!--end-->

<!--only: pcat486-cs4031-->
Then set the drives as [the first time](../../RetroCore.Machines.PCAT/src/Help/Pcat/start.md#the-bios-settings).
<!--end-->

## The mouse does not move

<!--only: pcxt-->
This machine has no mouse.
<!--end-->
<!--only: pcat286, pcat386, pcat486-->
There is no mouse until "Configure" has `mouse` = COM1. The system needs a driver for a Microsoft serial mouse.
<!--end-->
<!--only: pcat486-cs4031-->
The mouse is a Microsoft serial mouse on COM1. The system needs a driver for it; Windows has one. **Ctrl+Alt+G** gives the
mouse back to your computer.
<!--end-->
