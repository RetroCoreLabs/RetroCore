# RetroCore.Machines.Accp

Norsk Data Samson ACCess Processor (ND-324716 / PCB 5616), the ND-5000's access processor and
octobus controller, as a machine of its own: an MC68000 with 128 KB of EPROM at `$000000`, 32 KB of
SRAM at `$110000` and an SCN2681 DUART console at `$DD0000`. It boots the real card firmware, and
the firmware's own self-test output is the test oracle.

## ROMs

**The card firmware, `octo.bin`** (the "SAMSON ACCESS PROCESSOR" program). It is in the repository,
built in as `AccpRom.Octo` in `src/Rom/AccpRom.cs`; nothing is read from the RetroCore machines
folder and there is no ROM slot. Another image can be given with `AccpMachineConfig.RomPath`; it
must be exactly 131,072 bytes, or the machine stops with an error.

- What it is: the two AM27C512 EPROMs of the card, labelled 51200J (even bytes) and 51201J (odd
  bytes), merged into one image.
- Size 131,072 bytes, MD5 `39a21c86a74bfedfc0b996de7f5adb63`, SHA-1
  `be7c6eeb64e421fdced3df9522684ed8fc20db35`, SHA-256
  `0ea81716ad81984b64675e9a8cceb6c1909ab299be0048857c58f85c3479c5f1` (the SHA-256 is also the
  `Sha256` constant in the code).
- Where it came from: copied from the NDInsight repository
  (`Installation/Communication/OctobusAccp/eprom/octo.bin`), whose READMEs call it a physical
  EPROM dump and describe how the two chips were merged and checked. **Who read the chips, and from
  which card, is not recorded** (checked the code, the two NDInsight READMEs and its git history,
  the commit that brought the file here, `e1cec9a7c`, and the ACCP plans in
  `src/docs`). There is no public copy to search for.
- Licence: not known (Norsk Data's copyright).

## License

The package code is MIT — see the repository root. That licence does not cover the firmware image.

## Test reports

Every long `[Explicit]` test of this package (a boot, an install, a ROM start-up) writes a Markdown report of its last run, passed or failed, to `Machines\Accp\Reports\<test name>.md` in the RetroCore media folder, with its settings, steps, measurements, the reason it passed or failed, and links to its pictures (`Machines\Accp\Screenshots\`), recordings and logs. See [OS-Test-Reports.md](../docs/OS-Test-Reports.md).
