# Tapes

The steps on this page are not tested by hand yet.

Tapes are recorded sound: `.wav` files in the folder <!--=folder:Media/Tapes-->`Machines/AppleI/Media/Tapes`<!--/--> of the
RetroCore data folder.

The tape recorder needs the program of the cassette card: `aci.rom`, 256 bytes, in the ROM folder.

1. Type `C100R`. The program of the cassette card starts and shows `*`.
2. Type the addresses to read, for example `E000.EFFFR`.
3. Put the tape in: "Disks", or `machine.mount tape "basic.wav"`. It plays at once.

To record, put in a file name that does not exist: that is an empty tape. Not tested by hand.

## The keys of the recorder

The window "Disks" has a row under the tape with the keys of a cassette recorder. Each key is also a command for the
console.

| In the row | Command | What it does |
|---|---|---|
| rewind | `tape.rewind` | winds the tape back to its start |
| play | `tape.play` | plays on from where the tape stands |
| stop | `tape.stop` | holds the tape until play. On an empty tape it stops the recording and writes it to the file |
| record | `tape.record` | goes on recording after stop. Only there for an empty tape |
| wind to the end | `tape.end` | winds the tape to its end |
| the bar | `tape.seek 1:30` | shows where the tape is, in time. Drag it to move the tape |
| the box "go to" | `tape.seek 90` | type a time (`90` or `1:30`) and press Enter |

- Under the bar: the time and the length of the tape and what the recorder is doing. `tape.status` says the same in the
  console.
- The computer does not switch the motor of this recorder: a tape plays from the moment it goes in, whether or not the
  computer listens.
- An empty tape records from the moment it goes in, and cannot be wound. A tape with something on it is only played.

The keys were not tried by hand in the window; the recorder behind them and the row are tested.
