# First start

## The ROM files

RetroCore holds no ROM files. Put them in the folder <!--=folder:ROMs-->`Machines/BBCMicro/ROMs`<!--/--> of the RetroCore data
folder. Make the folder when it is not there. All BBC machines share it. The
[table of the ROM files](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/Acorn/RetroCore.Machines.BBCMicro/README.md#roms) says where each one can be
found.

<!--=roms-->
The program shows the file names, the sizes and the MD5 sums here. In the console: `machine.help bbcmicro start`.
<!--/-->

## Start the machine

Choose "<!--=name-->BBC Micro Model B<!--/-->" in the machine list and press Start. In the console:
<!--=start-->`machine.start bbcmicro`<!--/-->.

BASIC is ready at once, with the `>` sign.

## Keys

| BBC | PC |
|---|---|
| BREAK | Pause |
| DELETE | Backspace |
| COPY | End |
| SHIFT LOCK | left Alt |

BASIC and the commands are typed in capital letters. CAPS LOCK is on after the start.

<!--only: bbcmaster128-->
SHIFT and a letter gives a small letter until CAPS LOCK is pressed.

## Start-up settings

The machine keeps its start-up settings in a memory with a battery. Change them in "Configure", then press
"Save + reboot". In the console:

```
machine.option disk-system adfs --restart
machine.setup.save
```

| Setting | Page | At first | As Acorn sold it |
|---|---|---|---|
| `disk-system` | Media | DFS | ADFS |
| `start-from-disk` | Media | off | off |
| `capitals` | General | capitals, small letters with SHIFT | capitals only |
| `bell` | General | loud | quiet |
| `screen-mode` | General | 7 | 7 |
| `interlace` | General | on | off |
| `second-processor` | General | on | off |
| `printer` | Printers | parallel port | no printer |
| `serial-speed` | Ports | 1200 | 1200 |
| `serial-format` | Ports | 8 bits, no parity, 1 stop bit | 8 bits, no parity, 2 stop bits |

To start the machine as Acorn sold it:

```
machine.start bbcmaster128 --args "--disk-system=adfs --capitals=on --bell=quiet --interlace=off --second-processor=off --printer=none --serial-format=8n2"
machine.setup.save
```

`*CONFIGURE` typed in the machine changes the same memory, and `*STATUS` shows what is in it. Such a change stays.
"Configure" does not show it: there you see what was last chosen there. Choosing another value there writes that one
setting into the memory and leaves the others alone. To give the memory every value of "Configure" again, type
`machine.nvram.clear`, then press "Power Off" and "Power On".
<!--end-->
