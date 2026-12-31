# <!--=name-->Sun SPARCstation LX<!--/-->

<!--only: sun4m-lx-->
The SPARCstation LX (Sun 4/30) has a 50 MHz microSPARC processor, 32 MB of memory and a colour screen on the board, the
GX.

Tried: SunOS 4.1.4 installed from its CD on a new disk, the first login, `halt`, a second start,
the window systems SunView and OpenWindows, and the network.

Sound: `cat file.au > /dev/audio` plays, and a program can record from `/dev/audio`. SunOS takes u-law and A-law at
8000 Hz mono only; 16-bit samples, mono or stereo, from 5.5 to 48 kHz. Other kinds get "Invalid argument" from SunOS.
Tried: playing all three kinds, two programs after each other, and recording. Not tested: stopping a program while it
plays.
<!--end-->
<!--only: sun4m-ss5-->
The SPARCstation 5 has an 85 MHz microSPARC-II processor. Its colour screen is a TurboGX+ card, which needs a ROM of
its own.

Tried: SunOS 4.1.4 from a disk installed on another Sun-4m machine: login, `halt` and a second start.
Not tested: the installation, SunView, OpenWindows and the network. There is no sound.
<!--end-->
<!--only: sun4m-ss4-->
The SPARCstation 4 has a 110 MHz microSPARC-II processor and a colour screen on the board, the TCX.

Tried: SunOS 4.1.4 from a disk installed on another Sun-4m machine: login, `halt` and a second start.
Not tested: the installation, SunView, OpenWindows and the network.
<!--end-->
<!--only: sun4m-ss10-->
The SPARCstation 10 has a 40 MHz SuperSPARC processor and 64 MB of memory.
<!--end-->
<!--only: sun4m-ss20-->
The SPARCstation 20 has a 50 MHz SuperSPARC II processor and 64 MB of memory.
<!--end-->
<!--only: sun4m-ss10, sun4m-ss20-->
The board's own screen is not built. A TurboGX+ card stands in for it, which needs a ROM of its own.

Tried: SunOS 4.1.4 from a disk installed on another Sun-4m machine: login, `halt`, a second start, and
SunView with the mouse. Not tested: the installation, OpenWindows and the network.

The option `jit` makes the machine faster: it runs the processor's instructions as code of this computer's own
processor. It is on by itself on Linux with an x86-64 processor. On Windows it is off, because nobody has tried it
there yet; `true` switches it on. On macOS and on ARM processors it does nothing. The Sun runs the same programs in
the same way with it off.
<!--end-->
<!--only: sun4m-ss10-->

Sound: `cat file.au > /dev/audio` plays, and a program can record u-law at 8000 Hz from `/dev/audio`; both tried. SunOS
takes u-law and A-law at 8000 Hz mono only; other kinds get "Invalid argument" from SunOS. A recording of 16-bit
stereo at 44.1 kHz was not right.
<!--end-->
<!--only: sun4m-ss20-->

Sound: the machine has the sound chips of the SPARCstation 10. Not tested with SunOS.
<!--end-->
<!--only: sun4c-->
The SPARCstation 2 (Sun 4/75) has a 40 MHz SPARC processor and 32 MB of memory. Its colour screen is a cgthree card,
which needs a ROM of its own.

Tried: SunOS 4.1.4 installed from its CD, login, `halt`, a second start, and ping, telnet and finger
over the network. Not tested: SunView and OpenWindows.
<!--end-->
<!--only: sun4c-ipx-->
The SPARCstation IPX (Sun 4/50) has a 40 MHz SPARC processor, 32 MB of memory and a colour screen on the board, the GX.

Tried: SunOS 4.1.4 from a disk installed on the SPARCstation 2: login, `halt` and a second start.
Not tested: the installation, SunView, OpenWindows and the network.
<!--end-->
<!--only: sun4c-ss1-->
The SPARCstation 1 (Sun 4/60) has a 20 MHz SPARC processor and 16 MB of memory. Its colour screen is a cgthree card,
which needs a ROM of its own.
<!--end-->
<!--only: sun4c-ss1p-->
The SPARCstation 1+ (Sun 4/65) has a 25 MHz SPARC processor and 16 MB of memory. Its colour screen is a cgthree card,
which needs a ROM of its own.
<!--end-->
<!--only: sun4c-ipc-->
The SPARCstation IPC (Sun 4/40) has a 25 MHz SPARC processor, 16 MB of memory and a black-and-white screen on the board.
<!--end-->
<!--only: sun4m-classic-->
The SPARCclassic (Sun 4/15) is not finished, and no ROM file was at hand to try it with.
<!--end-->
<!--only: sun4c-ss1, sun4c-ss1p, sun4c-ipc, sun4m-classic-->
**SunOS is not tested on this machine.** The steps are the ones that work on the SPARCstation 2 and LX.
<!--end-->

## From nothing to a login

1. [First start](start.md): the ROM file, and the setting that makes it start from the disk.
2. [Disks and the CD](media.md): a new disk and the SunOS CD.
3. [Install SunOS](install.md).
4. [Log in](login.md), and stop SunOS before you close the program.
5. [Network](../Sun/network.md): telnet, ftp and the internet.
