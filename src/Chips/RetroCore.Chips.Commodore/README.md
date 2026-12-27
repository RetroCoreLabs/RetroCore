# RetroCore.Chips.Commodore

The custom chips of the Commodore Amiga, original chip set (OCS):

| Chip | Class | What it does |
|---|---|---|
| Agnus 8371 | `Agnus8371` | Beam position, who gets each memory slot, copper, blitter, bitplane fetch |
| Denise 8362 | `Denise8362` | Turns bitplane words into dots and colours |
| Paula 8364 | `Paula8364` | Interrupts, serial port, disk and sound registers |

`AmigaRegisterBus` is the register window at `$DFF000`. The processor and Agnus both write
through it, so every chip that listens to a register gets each write.

One `Tick` of each chip is one colour clock, which is one memory slot. Register them with the
scheduler in the order Agnus, Denise, Paula.

Not built yet: sprites, sound output, disk transfer, NTSC line lengths, the enhanced chip set.

## License

MIT License, see [LICENSE](LICENSE).
