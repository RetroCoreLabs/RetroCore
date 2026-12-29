# First start

## 1. The ROM file

RetroCore holds no ROM files. Put the boot ROM of the <!--=name-->Sun SPARCstation LX<!--/--> in the folder
<!--=folder:ROMs-->`Machines/Sun4m/ROMs`<!--/--> of the RetroCore data folder. Make the folder when it is not there.

<!--=roms-->
The program shows the file name, the size and the MD5 here, for the machine you read about. In the console:
`machine.help sun4m-lx start`.
<!--/-->

<!--only: sun4c, sun4c-ss1, sun4c-ss1p-->
The screen card needs its ROM too: `sunw,501-1415.bin`, 2,048 bytes, MD5 `40ed1f26309a4584a19903f2120cdc44`, in the same
folder. Without it the text comes on Terminal 1 (ttya).
<!--end-->

## 2. Start the machine

Choose "<!--=name-->Sun SPARCstation LX<!--/-->" in the machine list and press Start. In the console:
<!--=start-->`machine.start sun4m-lx`<!--/-->.

<!--only: sun4m-ss10, sun4m-ss20-->
Without the ROM of the screen card, or with `slot0` to `slot3` all set to `empty`, the text comes on Terminal 1 (ttya).
Type in the Display tab.
<!--end-->

A new machine prints this, and then tries to start from the network, where nobody answers:

```
Incorrect configuration checksum;
Setting NVRAM parameters to default values.
Setting diag-switch? NVRAM parameter to true
...
Timeout waiting for ARP/RARP packet
```

This is right. The settings memory (NVRAM) is empty, so the ROM fills in its own settings, and with `diag-switch?` on it
starts from the network.

## 3. Make it start from the disk

Needed once for each machine, not for each disk.

1. Click in the picture of the machine, so that it gets the keys.
2. Hold **F11** and press **A**. F11 is the Stop key of the Sun keyboard, and Stop-A stops the ROM. It answers `ok`.
<!--only: sun4c, sun4c-ipx-->
   A SPARCstation 2 or IPX answers `>` the first time. Type `n` and Return; then it says `ok`.
<!--end-->
3. Type:

```
setenv diag-switch? false
```

`printenv boot-device` shows where it starts from: `disk`, which is SCSI target 3.

## 4. Keep the settings

RetroCore keeps the settings memory in a file that follows the setup of the machine, together with its disks. Save the
setup in "Configure", page "Setups", button "Save over", or choose "Save them" when you close the program. With "Throw
them away" the next start is that of a new machine again.

## Screen cards

<!--only: sun4c, sun4c-ss1, sun4c-ss1p, sun4c-ipc, sun4c-ipx, sun4m-lx, sun4m-ss4, sun4m-ss5, sun4m-ss10, sun4m-ss20-->
"Configure" has one setting for each free slot of the machine, `slot0` to `slot3`: `empty`, `cgthree` or `turbogx+`. Each
card is a screen of its own, with its own tab. The card needs its ROM file in the ROM folder:

| Card | File |
|---|---|
| `cgthree` | `sunw,501-1415.bin` |
| `turbogx+` | `sunw,501-2253.bin` |
<!--end-->
<!--only: sun4c-ss1p-->
The SPARCstation 1+ takes no `turbogx+`: its boot ROM cannot start one.
<!--end-->
<!--only: sun4m-classic-->
This machine has no slot settings.
<!--end-->

Next: [Disks and the CD](media.md).
