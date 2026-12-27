# RetroCore.Machines.Accp

Norsk Data Samson ACCess Processor (ND-324716 / PCB 5616), the ND-5000's access processor and
octobus controller, as a machine of its own: an MC68000 with 128 KB of EPROM at `$000000`, 32 KB of
SRAM at `$110000` and an SCN2681 DUART console at `$DD0000`. It boots the real card firmware, and
the firmware's own self-test output is the test oracle.

## ROMs

**The card firmware, `octo.bin`** (the "SAMSON ACCESS PROCESSOR" program). It is **not in the
package**. The user puts the file `octo.bin` in `<data folder>/Machines/Accp/ROMs`; the machine
finds it through its one required ROM slot, `eprom`. With the file missing or wrong the EPROM is
empty, the slot is reported in the machine's ROM report, and the host shows which file to put
where instead of a running machine. Another image can be given with `AccpMachineConfig.RomPath`;
it must exist and be exactly 131,072 bytes, or the machine stops with an error.

- What it is: the two AM27C512 EPROMs of the card, labelled 51200J (even bytes) and 51201J (odd
  bytes), merged into one image.
- Size 131,072 bytes, MD5 `39a21c86a74bfedfc0b996de7f5adb63`, SHA-1
  `be7c6eeb64e421fdced3df9522684ed8fc20db35`, SHA-256
  `0ea81716ad81984b64675e9a8cceb6c1909ab299be0048857c58f85c3479c5f1` (the MD5 is the one the
  slot checks; the SHA-256 is checked by `AccpBootTests`).
- **Who read the chips, and from which card, is not recorded.**
- Licence: not known (Norsk Data's copyright).

## License

The package code is MIT — see the repository root. That licence does not cover the firmware image.

## Test reports

Every long `[Explicit]` test of this package (a boot, an install, a ROM start-up) writes a Markdown report of its last run, passed or failed, to `Machines\Accp\Reports\<test name>.md` in the RetroCore media folder, with its settings, steps, measurements, the reason it passed or failed, and links to its pictures (`Machines\Accp\Screenshots\`), recordings and logs. See [OS-Test-Reports.md](../../../docs/OS-Test-Reports.md).
