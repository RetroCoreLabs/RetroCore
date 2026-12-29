# Problems

## "REQUIRED ROM MISSING"

The screen names the file and the folder where it looked. Put the file there, then press "Power Off" and "Power On".
"Reset" and "Power Cycle" do not look for the file again.

## "Timeout waiting for ARP/RARP packet"

The machine tries to start from the network. Turn `diag-switch?` off: [First start](start.md#3-make-it-start-from-the-disk).

If it was off before, the setup was not saved: [Keep the settings](start.md#4-keep-the-settings).

## The machine does not find the disk or the CD

The disk must be on target 3 and the CD on target 6, with "CD-ROM" in the first list of its row.

## The pointer does not move in SunView

Move the mouse for a second after SunView starts. When RetroCore does not take the mouse, click in the picture of the
machine.

## The mouse is gone

RetroCore gave it to the machine. **Ctrl+Alt+G** gives it back.

## The clock is some hours wrong

The time zone is not Greenwich Mean Time: [the first questions](install.md#3-the-first-questions-of-the-new-system).

## SunOS checks and repairs the disk at the start

The program was closed without `halt`. Let it finish.

## The disk of another machine does not start

SunOS is made for one family: a disk installed on a Sun-4c machine does not start on a Sun-4m machine, or the other way
round. Machines of one family can start from the same disk.

## Messages that are not a fault

| Message | Why |
|---|---|
| `corrupt label - wrong magic number` | the disk is new and has no label yet |
| `sr0: Unrecongized Vendor` | SunOS does not know the name of the CD drive. It works |
| `unknown host` | SunOS looks names up in `/etc/hosts` only: [Names from the internet](network.md#names-from-the-internet-dns) |
| `le0: RARP timed out.` | SunOS has no network address stored: [Network](../Sun/network.md). It goes on after a while |
