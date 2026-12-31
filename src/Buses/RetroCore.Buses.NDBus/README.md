# RetroCore.Buses.NDBus

The input/output bus of the Norsk Data ND-100 and the cards that sit on it.

| Cards | Classes |
|---|---|
| Terminals, printer, clock | `NDBusTerminal`, `NDBusLinePrinter`, `NDBusRTC` |
| Floppy, tape and paper tape | `NDBusFloppyDMA`, `NDBusFloppyPIO`, `NDBusMagTape`, `NDBusPapertapeReader`, `NDBusPaperTapeWriter` |
| Disks | `NDBusDiscControllerSMD`, `NDBusDiscControllerWinchester`, `NDBusDiscControllerHawk`, `NDBusDiscControllerSCSI` |
| Networks | `NDBusHDLC`, `NDBusEthernetII`, `NDBusSyncModem` |
| ND-500 and ND-5000 | `NDBusND500IF` (the ND-500 interface), `NDBusOctobus` (the Octobus) |

Every card is an `NDBusDeviceBase`. `NDBusInterruptLines` gathers the interrupts the cards ask for and
gives them to the processor. The complete computer is the package `RetroCore.Machines.ND100`.

## License

The package code is MIT, see [LICENSE](LICENSE).

Parts of this package come from [MAME](https://github.com/mamedev/mame), each under its own licence: see
[THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
