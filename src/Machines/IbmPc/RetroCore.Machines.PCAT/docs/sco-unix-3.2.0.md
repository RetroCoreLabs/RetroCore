# SCO UNIX 3.2.0

[Back to the index](README.md)

SCO UNIX System V/386 Release 3.2.0 (1989, The Santa Cruz Operation) is AT&T's System V
Release 3.2 for the 386, with SCO's own additions. It installs from 5.25-inch 1.2 MB floppies:
N1 to N5 (the installation set) and B1 to B8 (the base utilities). The base system has no
TCP/IP (that was a separate product), so there is no network test on this page.

## Status

| Board | Status | Test |
|---|---|---|
| 286 | cannot run (needs a 386) | |
| 386 | not tested | |
| 486 plain | not tested (the Bochs BIOS starts no OS today, see the index) | |
| 486 CS4031 | green: installs from its floppies onto a blank 68 MB disk, starts from the hard disk, root logs in and `uname -a` answers (35 min, passed 2026-11-23); the kept disk starts and logs in alone in `PcAtOtherOsBootTests.ScoUnix320_InstalledDisk_StartsAndLogsIn` (4 min) | `PcAtOtherOsBootTests.ScoUnix320_OnAmi486Board_InstallsFromFloppies_AndStartsFromTheHardDisk` |

## Media

From the Internet Archive item `scounix-system-v386-release-3.2-operating-system-disk-images`
(SCO UNIX System V/386 Release 3.2 operating system disk images). The item page states no
licence. Its notes say disk B3 has one bad sector and that the set was tested on a real 486;
the install here reads B3 without an error. The serial number `SOT552746` and activation key
`cpstnkko` came with the set. The install uses these, renamed here:

| File | Folder | Size | SHA-256 |
|---|---|---|---|
| `sco-unix-3.2.0-n1.img` | `Media/Disks/` | 1 228 800 | `b9bd40b3b303c70a3355d1f3f7aeabff3e1f0a28e518615bb3281268640b6501` |
| `sco-unix-3.2.0-n2.img` | the same | 1 228 800 | `d5fd9ce1e02006ff4e8b5c2b3d348281f232a8725fb0579ab80fa23fa46a311a` |
| `sco-unix-3.2.0-n3.img` | the same | 1 228 800 | `4492876ee09bc39ab0007276ecc46f5e9ec27647a925648b4c42515e6de6cf95` |
| `sco-unix-3.2.0-n4.img` | the same | 1 228 800 | `1bba1cc9a1d0e376e190c6f3da13c345483197a72eb16da3205f605d210529cb` |
| `sco-unix-3.2.0-n5.img` | the same | 1 228 800 | `2c4286ae36bcab2062db6daa171762f4f57a1fa9a22c3f4134ba263191a9aea3` |
| `sco-unix-3.2.0-b1.img` | the same | 1 228 800 | `00a784121ad4b5a35068c72b9ed0cd9075a9e0890730da542667a19a199c4f90` |
| `sco-unix-3.2.0-b2.img` | the same | 1 228 800 | `06a00373769dd0e769ca8fae6cbc016545eb5228f244d06950a932e711214aa6` |
| `sco-unix-3.2.0-b3.img` | the same | 1 228 800 | `621cd5a56811ec4e872bb2d996391ba5cc3fb253bf40f474cf52a63e11dd84ba` |
| `sco-unix-3.2.0-b4.img` | the same | 1 228 800 | `6b48d69e5dd92afdbb11e2460a1366bcdbebc633ce7d660382deb7caac1e9327` |
| `sco-unix-3.2.0-b5.img` | the same | 1 228 800 | `1a57298623492636a6ddfeb8bca28c5c14d30ef94faaf079a2d1760d5a20055e` |
| `sco-unix-3.2.0-b6.img` | the same | 1 228 800 | `ac235cd4f1a5240e2b81e892d9aa8c00546dacb08fa03b12dd6710cbf5027e11` |
| `sco-unix-3.2.0-b7.img` | the same | 1 228 800 | `af3ae9c00aed9d6dae74c10e9b0758906c753dbc97880c0582d0bb9ff691a81a` |
| `sco-unix-3.2.0-b8.img` | the same | 1 228 800 | `4a2993b5d77eeae57914f321e37cfc6e35a840341551e8d49065cfc223860ce2` |

The same item also has the extended utilities (X1 to X10) and two more disks (UFA1, UFA2);
they are copied to `Media/Disks/` with their names (`sco-unix-3.2.0-x1.img` and so on) but no
test uses them yet.

## BIOS settings

What to set in each board's BIOS setup for the disks on this page. Once a board has saved its
BIOS settings it keeps them when another disk is mounted, as a real board does, so they must
match the disk (the desktop app's status line says when they do not). How to open each
board's setup, and where the settings are kept, is in the [index](README.md#bios-settings-and-the-setup-programs).

| Board | Hard disk C: | Floppy drive A: | Boot order | Other |
|---|---|---|---|---|
| `pcat486-cs4031` | type 36: 1024 cylinders, 8 heads, 17 sectors (68 MB) | 1.2 MB (the disks are 5.25-inch) | A:, C: for the installation (the test sets it); either order for the installed disk | |

The other boards were not tried with SCO UNIX 3.2.0.

## Setups

| Setup | Board | What it holds |
|---|---|---|
| SCO UNIX 3.2.0 | `pcat486-cs4031` | C: `sco-unix-3.2.0.img` (the installed system, type 36), standard cards. SCO starts by itself; log in as `root` with password `retro1x9`. |
| SCO UNIX 3.2.0 - starts the installer | `pcat486-cs4031` | C: `sco-unix-3.2.0-install.img` (blank, 68 MB), N1 in A:, standard cards. Put in the other disks when asked; see the installation below. |

Both carry BIOS settings saved by the board's setup program in the install test: a type 36
disk as C:, a 1.2 MB drive A:, and A: before C:.

How to pick a setup, how to reset its hard disk, and the list of all of them: [Setups](README.md#setups-every-one-by-board).

## Try it yourself

```
retrocore-cli --machine pcat486-cs4031
machine.mount hdd <a copy of sco-unix-3.2.0.img>
```

The BIOS needs drive A: set to 1.2 MB and C: to type 36 (or use the setup above). Left alone at
the `Boot` prompt, SCO starts by itself and goes to multi-user; Enter at that prompt starts it
in single-user mode instead, where Ctrl+D goes on and Enter keeps the time. The login is `root`,
password `retro1x9`. Type `shutdown -g0 -y` and wait for "Safe to Power Off" before you
stop the machine.

## The installation

What the test types, in order. C: is a blank 68 MB disk (type 36).

1. N1 in A:. Enter at `Boot`. N2 when asked ("Insert N2 (Filesystem) floppy"), Enter.
2. Keyboard 1 (American). Disk set-up 2 (Automatic Installation), `y`. SCO makes its partition,
   scans the disk, makes the root file system and swap. Enter at "Press <Return> to reboot",
   and the machine is switched off at "Safe to Power Off".
3. Switched on again with N1 in A:. Enter at `Boot`, Enter at "floppy door is closed".
4. B1 to B8 in turn, then N1, N2 and N3 again, Enter after each. Each disk takes some minutes.
5. Serial number `SOT552746`, activation key `cpstnkko`. Time zone: not in North America,
   `GMT`, 0 hours west, no summer time.
6. N5 when asked (N4 is never asked for). Option 1 (finish installation) twice; 1 to pick the
   root password, `retro1x9` twice. Enter at "Press <Return> to reboot the newly installed
   system", and the machine is switched off at "Safe to Power Off".
7. Switched on again with no floppy. Nobody answers the `Boot` prompt, so SCO starts by itself
   ("Autoboot") and goes straight to multi-user. `root` / `retro1x9`; `uname -a` prints
   `unix scosysv 3.2 2 i386`.

The test keeps the disk as `HardDisks/unittest-sco-unix-3.2.0.img` (SHA-256 of the copy made
on 2026-11-23 `ec7f654e2018338eb23d151baf67f1d693a2c6518d31dbb03a89ccd97d9004c3`), 71 303 168 bytes; `sco-unix-3.2.0.img` is the setup's copy of it.

## Known problems

- **The machine is switched off between the parts of the install, not restarted by SCO.**
  SCO's kernel sends the printer port an INIT pulse of 2.3 us each time it starts (port 37Ah
  written 08h then 0Ch, 13 instructions apart). The printer behind the port asks for more than
  50 us and the book does not say what it does with less, so the emulator stops with "not
  modeled yet" ([BUGS.md](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/BUGS.md), parallel printer row, item 6). Just after power-on
  the port already holds INIT low, so the first start after switching on is not affected; a
  restart without switching off is. Switch the machine off at "Safe to Power Off" rather than
  pressing a key to restart.

## Pictures

The install, from the test:

![Boot prompt](images/sco-unix-3.2.0/install/01-boot.png)
![Keyboard](images/sco-unix-3.2.0/install/02-keyboard.png)
![Disk set-up](images/sco-unix-3.2.0/install/03-disk-set-up.png)
![Disk ready](images/sco-unix-3.2.0/install/04-disk-ready.png)
![Base disks](images/sco-unix-3.2.0/install/05-base-disks.png)
![Serial number](images/sco-unix-3.2.0/install/06-serial-number.png)
![Disk usage](images/sco-unix-3.2.0/install/07-disk-usage.png)
![Installed](images/sco-unix-3.2.0/install/08-installed.png)
![Login](images/sco-unix-3.2.0/install/09-login.png)
![Shell](images/sco-unix-3.2.0/install/10-shell.png)
