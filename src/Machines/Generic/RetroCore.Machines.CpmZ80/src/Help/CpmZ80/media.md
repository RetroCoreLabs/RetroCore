# Disks

## Make a CP/M disk

CP/M needs the files `cpm22.sys`, `cpm_loader.bin` and `z80_cbios.bin` in the ROMs folder.

1. Make an empty file of 539,136 bytes. On Windows: `fsutil file createnew cpm.img 539136`. On Linux:
   `truncate -s 539136 cpm.img`.
2. Start the machine with it. `--install-cpm` writes CP/M on an empty disk and leaves any other disk alone. Give the whole
   path of the file:

```
machine.start cpmz80 --args "--install-cpm --disk 0=cpm.img"
```

3. Type `cpm` and Enter in the monitor. `A>` is CP/M. `dir` lists the files.

What you save is in the file. Next time, start without `--install-cpm`.

Drives B to D are `--disk 1=`, `--disk 2=` and `--disk 3=`. Not tested by hand.
