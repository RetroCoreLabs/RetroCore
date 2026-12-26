# Changelog

## 0.1.0 (unreleased)

- `InstantTiming`: disk commands, seeks and erases end after zero machine time, with the same
  status bytes in the same order as the real timing; the rotation model runs on the disk's own
  time (`Now`). Off by default in the device; the machine's `disk-speed` setting turns it on.

- Sleeps on the scheduler (`IWakeableDevice`) until its next event; the machine time of every event
  is unchanged.

- 3990: Define Extent, Locate Record, Locate Record Extended, the domain writes, Write Track and
  Read Track, the chaining rules, Seek and Recalibrate endings, the mount status, Reset Allegiance,
  Sense Subsystem Status, Set Subsystem Mode, Read Configuration Data, Diagnostic Control, and Read
  Device Characteristics for every volume size.
- All control units: Write Home Address, special home addresses (3375, 3380, 3390), the buffered
  log of the 3880 and 3990, the unit check of a full usage counter, read-only volumes of every
  drive, Space Count with wrong lengths, system reset with a saved seek. One not-modeled stop is left
  (see the README).

- Record overflow (3330, 3340, 3350, 2311, 2314): overflow segments are found by Search ID and
  read and written across the head switch; Write Special CKD is built; file protected and end
  of cylinder end an overflow with operation incomplete and the restart code. The overflow
  flag is the top bit of the count's cylinder in the image (as found on the TK5 paging
  volume). Fixes the 131 unit checks (no record found) on the TK5 paging volume 248.
- New drive profiles: 3330-11, 3340 (35 and 70 MB modules), 3375 on the 3880; 2314 with its
  own storage control; 2311 on a 2841; 3350 on a 3830 Model 2. The 2314 and 2841 have the
  six-byte sense, their own command tables and the last-record capacity rule.
- The 3375 raises attention, device end and unit exception when it becomes ready (GA26-1661-9
  p 2-5), as the 3380 does.

- First version: 3330, 3350, 3380 and 3390 drives on 3830-1 / 3880 / 3990, control, search,
  read, write and sense commands, rotational timing from the manuals.
- 3990: 32-byte Sense, 12-byte Sense ID and Read Device Characteristics for 3390 models 1-3,
  from the StorageTek 9500 SVA Reference MP4005C (a 3990-3 compatible control unit's manual).
- 3880 extra commands from GA26-1661-9: Read Device Characteristics (Figure 4-4, with the
  Extended Attachment or the speed matching buffer), Define Extent, Locate Record, Write Update
  Data, Write Update Key and Data, Write CKD Next Track (speed matching buffer), Set and Sense
  Path Group ID and Suspend Multipath Reconnection (dynamic path selection), Unconditional
  Reserve. The features are settable on the profile, off by default (chosen).
- 3990 path commands, Reserve sense and Space Count past the last record from the SVA
  reference MP4005C pp 67-78 and 235-236.
- 3380 on a 3880: invalid command is format 0 message 0 (GA26-1661-9 p 12-12), was message 1.
- 3880: Seek Head after a Seek whose arm motion has not started keeps the saved cylinder and
  takes the new head (GA26-1661-9 pp 4-6 and 4-9). Was a not-modeled stop in the TK5 boot.
