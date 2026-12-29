# Tapes

The steps on this page are not tested by hand yet.

Tapes are recorded sound: `.wav` files in the folder <!--=folder:Media/Tapes-->`Machines/AppleI/Media/Tapes`<!--/--> of the
RetroCore data folder.

The tape recorder needs the program of the cassette card: `aci.rom`, 256 bytes, in the ROM folder.

1. Type `C100R`. The program of the cassette card starts and shows `*`.
2. Type the addresses to read, for example `E000.EFFFR`.
3. Put the tape in: "Disks", or `machine.mount tape "basic.wav"`. It plays at once.

To record, put in a file name that does not exist: that is an empty tape. Not tested by hand.
