# SCSI Tape & CD-ROM Correctness Audit — RetroCore vs. MAME

Read-only audit. Compares RetroCore's ported SCSI tape and CD-ROM device
emulation against the MAME reference sources from which they were ported.

Reference files:
- RetroCore tape: `E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\Common\SCSI\SCSITape.cs`
- RetroCore tape image: `E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\Common\SCSI\SCSITapeFile.cs`
- RetroCore CD-ROM: `E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\Common\SCSI\SCSICDROM.cs`
- RetroCore base: `E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\Common\SCSI\SCSIFullDevice.cs`
- RetroCore enums: `E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\Common\SCSI\SCSIEnums.cs`
- RetroCore config: `E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\Common\SCSI\SCSIDeviceConfig.cs`
- MAME tape: `E:\Dev\Emulators\mame\src\devices\bus\nscsi\tape.cpp` / `tape.h`
- MAME CD-ROM: `E:\Dev\Emulators\mame\src\devices\bus\nscsi\cd.cpp` / `cd.h`
- MAME shared: `E:\Dev\Emulators\mame\src\devices\machine\nscsi_hle.cpp`

**Important architectural note:** RetroCore's `SCSITape` is a near-verbatim port
of MAME `nscsi_tape_device`. RetroCore's `SCSICDROM` is **NOT** a port of MAME
`nscsi_cdrom_device` — it is an independent, config-driven implementation closer
to the legacy `scsicd.cpp`/TME lineage. CD-ROM findings below therefore compare
*behaviour and SCSI correctness* against MAME, not line-for-line porting fidelity.

---

## Summary

Counts by classification:

- **Correctness bugs (a): 9**
- **Intentional/benign simplifications (b): 12**
- **Unclear — needs human (c): 5**

Highest-severity bugs:
1. TAPE `MODE SENSE(6)` is mis-routed to `handle_request_sense` (T-1).
2. TAPE `WRITE(6)` / `WRITE FILEMARKS` / `ERASE` are stubbed out (`#if _later_`) (T-2).
3. TAPE `MODE SELECT(6)` silently accepts illegal density/blocks fields MAME rejects (T-3).
4. CD-ROM `REQUEST SENSE` returns an all-zero buffer — discards real sense data (C-1).
5. CD-ROM `READ(6)/READ(10)` only fetch the *first* sector then claim GOOD (C-2).

---

## Tape findings

### T-1 (BUG) — MODE SENSE(6) routed to REQUEST SENSE handler
- RetroCore: `SCSITape.cs:207-209` — in `scsi_command()`, the early switch does
  `case SCSICommands.SC_MODE_SENSE_6: handle_request_sense(lun); return;`
- MAME: `tape.cpp:117-120` — the early switch only intercepts `SC_INQUIRY` and
  `SC_REQUEST_SENSE`; `SC_MODE_SENSE_6` falls through to `handle_mode_sense_6()`
  (`tape.cpp:145`).
- What differs: RetroCore intercepts `MODE SENSE(6)` (opcode 0x1A) *before* the
  tape-change logic and dispatches it to `handle_request_sense`, returning sense
  data instead of mode pages. The real `handle_mode_sense_6()` (`SCSITape.cs:565`)
  is still reachable via the *second* switch (`SCSITape.cs:248`), but the first
  switch's `return` means it is never reached. Note MAME intercepts `SC_REQUEST_SENSE`
  here; RetroCore's first switch has no `SC_REQUEST_SENSE` case at all (it relies on
  the base `scsi_command` for that), and instead wrongly put `SC_MODE_SENSE_6`.
- Classification: **(a) correctness bug.** A host issuing MODE SENSE(6) to the tape
  gets REQUEST SENSE data. Almost certainly a copy/paste error (0x1A vs 0x03).

### T-2 (BUG) — WRITE(6), WRITE FILEMARKS, ERASE are no-ops (stubbed)
- RetroCore: `handle_write_6` body is entirely `#if _later_` (`SCSITape.cs:1219-1251`);
  `continue_handling_write_6` likewise (`SCSITape.cs:1253-1293`); `handle_write_filemarks`
  likewise (`SCSITape.cs:1295-1338`); `handle_erase` likewise (`SCSITape.cs:680-705`).
  They are dispatched (`SCSITape.cs:252,262,263`) but do nothing — no status is
  completed, no error reported.
- Also `tape_file.write_block` / `write_filemarks` / `erase` are stubs returning
  `tape_status.EOM` / nothing (`SCSITapeFile.cs:436-446`).
- MAME: fully implemented (`tape.cpp:442-464` erase, `tape.cpp:800-867` write_6 +
  continue, `tape.cpp:869-907` write_filemarks).
- What differs: A WRITE(6)/ERASE/WRITE FILEMARKS to the RetroCore tape returns with
  **no `scsi_status_complete` call at all**, leaving the SCSI state machine hung
  (the dispatch `return`s without queuing a status phase).
- Classification: **(a) correctness bug** for any writer. Mitigated by the fact that
  both supported image formats (split-file, CPTP) are read-only, so MAME would have
  hit `report_read_only()` first via `is_read_only()`. But RetroCore never reaches that
  guard — it just falls into the empty stub. A host that issues WRITE will hang rather
  than receive DATA PROTECT. **Recommend at minimum: call `report_read_only()`** in
  these stubs until real write support lands.

### T-3 (BUG) — MODE SELECT(6) block descriptor: accepts fields MAME rejects
- RetroCore: `continue_handling_mode_select_6` (`SCSITape.cs:470-493`).
- MAME: `continue_handling_mode_select_6` (`tape.cpp:300-319`).
- Differences:
  - MAME rejects non-zero `density_code` with `report_bad_pl_field()`
    (`tape.cpp:305-306`). RetroCore **accepts** it (comment at `SCSITape.cs:478`:
    "Accept density code … Sun PROMs send non-zero").
  - MAME rejects non-zero `blocks_num` (`tape.cpp:308-309`). RetroCore **ignores** it
    (`SCSITape.cs:479`).
  - MAME rejects `block_len == 0` with `report_bad_pl_field()` (`tape.cpp:311-312`).
    RetroCore instead silently substitutes the current `m_fixed_block_len`
    (`SCSITape.cs:480-481`).
- Classification: **(b) intentional simplification** — the deviations are explicitly
  commented as Sun-PROM compatibility relaxations. Flagged because they are real
  behavioural divergences from MAME that a future NuGet port must consciously keep or
  drop. The trailing-byte tolerance in the page loop (`SCSITape.cs:497-506`) is a
  similar intentional relaxation vs MAME's strict `report_bad_pl_len()` (`tape.cpp:323-324`).

### T-4 (BUG) — Tape-changed reporting suppresses UNIT ATTENTION
- RetroCore: `SCSITape.cs:229-238` — on `m_tape_changed`, it clears the flag and
  returns **GOOD** (no `report_medium_changed()`).
- MAME: `tape.cpp:132-138` — on `m_tape_changed`, if a tape is present it calls
  `report_medium_changed()` (UNIT ATTENTION, ASC 0x28).
- Classification: **(b) intentional** — heavily commented as a Sun-2/Sun-3 PROM
  workaround (the PROM treats sense key 6 as "device not found"). Real divergence;
  document it.

### T-5 (BUG) — `read_block` buffer-size argument differs from MAME
- RetroCore: `continue_handling_read_6` calls `read_block(m_rw_buf, m_rw_req_block_len)`
  (`SCSITape.cs:880`).
- MAME: calls `read_block(m_rw_buf.get(), m_rw_buf_size)` (`tape.cpp:573`).
- What differs: MAME passes the **full buffer size** so the image layer can report a
  true over-length record (`block_len > m_rw_req_block_len`) and MAME then flags ILI.
  RetroCore passes `m_rw_req_block_len`, so the image read is **pre-clamped** to the
  requested length. Consequence: RetroCore's over-length detection
  (`over = block_len > m_rw_req_block_len`, `SCSITape.cs:888`) can essentially never
  fire for the CPTP/split-file readers, because `ReadBlockCptp` itself clamps to
  `bufSize` (`SCSITapeFile.cs:677-679`) and `ReadBlockSplitFile` reads at most `bufSize`
  (`SCSITapeFile.cs:480`). Over-length records are silently truncated and reported OK
  instead of CHECK CONDITION/ILI.
- Classification: **(a) correctness bug** (behavioural divergence in the ILI/over-length
  path). Commented as deliberate (`SCSITape.cs:877-879`) but the comment does not
  acknowledge that it disables over-length detection.

### T-6 (BUG) — `report_bad_len` for under-length transfers actual data; MAME does not
- RetroCore: on under-length without suppress, sets `m_rw_len = block_len` to transfer
  the partial data, then reports (`SCSITape.cs:891-905`), and uses sense key
  **NO_SENSE** (`SCSIFullDevice.cs:781-794`).
- MAME: on `over || (under && !suppress)` it does **not** transfer data — it sets
  `m_rw_pending=false` and calls `report_bad_len(over, …)` (`tape.cpp:580-583`), and
  `report_bad_len` uses sense key **SK_ILLEGAL_REQUEST** with `SKC_NO_ADDITIONAL_SENSE_INFORMATION`
  (`nscsi_hle.cpp:541-548`).
- What differs: (1) RetroCore transfers the short record's data to the host before
  reporting; MAME reports the error and transfers nothing more. (2) RetroCore uses
  sense key **0x00 (NO SENSE)**; MAME uses **0x05 (ILLEGAL REQUEST)**.
- Classification: **(a) correctness bug** vs MAME, but **intentional** per the
  RetroCore comments (`SCSITape.cs:891-905`, `SCSIFullDevice.cs:789-793`) which argue
  the SCSI-2 ILI semantics (data IS valid, NO SENSE + ILI bit) are the correct reading
  and that MAME's `SK_ILLEGAL_REQUEST` was wrong, and that the Sun-3 boot block depends
  on receiving the partial data. This is a deliberate, documented deviation. Per
  SCSI-2 §10.2.4, RetroCore's NO_SENSE+ILI reading is arguably the *more* correct one,
  but it is a divergence from the reference and must be preserved consciously.

### T-7 (BUG) — `set_sense_data` clears only byte 0, not the whole buffer
- RetroCore: `SCSIFullDevice.cs:667-670` — the clearing loop writes
  `scsi_sense_buffer[0] = 0` **18 times** (always index 0), so bytes 1-17 are never
  cleared between commands.
- MAME: `set_sense_data` uses `std::fill_n(m_scsi_sense_buffer, 18, 0)` clearing all 18.
- What differs: stale sense bytes (e.g. byte 3-6 INFO from a previous error, byte 12/13
  ASC/ASCQ) can leak into a subsequent sense response when the new condition does not
  overwrite them. The code does set bytes 0, 2, 3-6, 7, 12-13 afterward, so the
  practical leak is byte 1 and bytes 8-11/14-17 (command-specific / sense-key-specific
  fields), which are normally 0 — but the off-by-design loop is clearly a bug.
- Classification: **(a) correctness bug.** `scsi_sense_buffer[i] = 0` was intended.

### T-8 (BENIGN) — INQUIRY allocation-length clamp differs
- RetroCore: `scsi_data_in(0, alloc_len)` — uses the raw allocation length
  (`SCSITape.cs:422`).
- MAME: `scsi_data_in(SBUF_MAIN, std::min(36, alloc_len))` (`tape.cpp:260`).
- What differs: if a host requests `alloc_len > 36`, RetroCore transfers `alloc_len`
  bytes (reading past the 36 it filled, into stale `scsi_cmdbuf` content), whereas MAME
  caps at 36. The 4096-byte `scsi_cmdbuf` (`SCSIFullDevice.cs:76`) avoids an overflow,
  but extra bytes are garbage. Most hosts request exactly 36 or fewer.
- Classification: **(a) minor correctness bug** (over-transfer of stale bytes). Low risk.

### T-9 (BENIGN) — INQUIRY identity strings differ (config-driven)
- RetroCore default vendor/product/revision: `"RETRO"` / `"SCSI tape drive"` / `"1.00"`
  (`SCSITape.cs:411-413`); MAME: `"MAME"` / `"SCSI tape drive"` / `"1.0"` (`tape.cpp:253-255`).
  PDT byte = 0x01, removable bit 0x80, version 0x02, response format 0x02, additional
  length 32 all match (`SCSITape.cs:397-401` vs `tape.cpp:248-252`).
- RetroCore additionally supports config override of version/response-format/strings
  (`SCSITape.cs:399-414`).
- Classification: **(b) intentional.** Identity branding only.

### T-10 (BUG) — INQUIRY does not set peripheral-qualifier 0x7f for bad LUN
- RetroCore: always sets PDT byte to `0x01` regardless of LUN (`SCSITape.cs:394-397`,
  explicitly commented "Always report as tape … always respond on whatever LUN").
- MAME: `m_scsi_cmdbuf[0] = (lun == 0) ? 0x01 : 0x7f;` (`tape.cpp:248`).
- Classification: **(b) intentional** — documented Sun single-LUN workaround. Divergence
  from SCSI-2 §7.5.3 / MAME; preserve consciously.

### T-11 (BENIGN) — LUN rejection removed
- RetroCore: never calls `report_bad_lun` for non-zero LUN; comment at `SCSITape.cs:239-241`.
- MAME: `if (lun) return report_bad_lun(cmd, lun);` (`tape.cpp:139-140`).
- Classification: **(b) intentional** Sun-PROM workaround.

### T-12 (UNCLEAR) — `locate_block` filemark accounting
- RetroCore: `tape_file.locate_block` decrements the loop counter on a FILEMARK
  (`i--; continue;`, `SCSITapeFile.cs:319-324`), so filemarks don't count toward the
  block index.
- MAME: `locate_block` is implemented in the image layer (`util/tape_file_interface`),
  not visible here.
- Classification: **(c) unclear — needs human.** Cannot verify against MAME's image-layer
  block-numbering semantics without reading MAME's `simh_tape_image`/`tape_file_interface`.

### T-13 (UNCLEAR) — `space_blocks_reverse` split-file uses a hard-coded 512-byte stride
- RetroCore: `SCSITapeFile.cs:424-430` seeks `reqBlocksNum * 512` bytes backward and
  returns OK unconditionally — independent of the actual variable record sizes and
  ignoring filemark boundaries.
- Classification: **(c) unclear — needs human.** This is RetroCore's own image-layer
  heuristic with no MAME counterpart at this layer; correctness depends on the tape
  geometry. Likely wrong for variable-length records, but not a direct MAME comparison.

---

## CD-ROM findings

(RetroCore `SCSICDROM` is an independent implementation, not a port of MAME
`nscsi_cdrom_device`. Findings are SCSI-correctness comparisons.)

### C-1 (BUG) — REQUEST SENSE returns an all-zero buffer
- RetroCore: `CommandRequestSense` does `scsi_sense_buffer.fill(0, 18, 0)` then
  transfers it (`SCSICDROM.cs:298-306`) — **discarding** any sense data set by a prior
  failing command (e.g. the UNIT ATTENTION set in `DeviceReset`, `SCSICDROM.cs:83`,
  or the ILLEGAL REQUEST set by READ/MODE SENSE failures).
- MAME: `nscsi_full_device::handle_request_sense` transfers the *populated*
  `m_scsi_sense_buffer` without clearing it (`nscsi_hle.cpp:641-651`); sense is set by
  `sense()`/`report_condition` and read back here.
- What differs: RetroCore's CD-ROM can never communicate *why* a command failed — the
  host always reads sense key 0x00. After `DeviceReset` the power-on UNIT ATTENTION
  (ASC 0x29) is also lost. Note the base class already provides a correct
  `handle_request_sense` (`SCSIFullDevice.cs:914-933`) that the tape uses; the CD-ROM
  overrode it with a broken version.
- Classification: **(a) correctness bug.** Should transfer `SBUF.SBUF_SENSE` as-is, like
  the base/MAME.

### C-2 (BUG) — READ(6)/READ(10) only read the first sector, then report GOOD
- RetroCore: `CommandRead6`/`CommandRead10` call `ReadBlock(_lba)` once
  (`SCSICDROM.cs:316`, `:336`), and if that single sector read succeeds, queue
  `scsi_data_in(SBUF_DATA, _blocks * SectorBytes)` and complete GOOD. Subsequent sectors
  are fetched lazily in `scsi_get_data` (`SCSICDROM.cs:101-113`) which, on a failed
  per-sector `ReadBlock`, returns 0x00 with **no error reporting**.
- MAME: does not pre-read in `scsi_command`; it queues `scsi_data_in(2, blocks*bytes_per_block)`
  and reads each sector in `scsi_get_data`, zero-filling on read error but logging it
  (`cd.cpp:341-356`, `:489-501`, `:195-205`). MAME also returns GOOD and lazy-reads — so
  the *lazy* model matches.
- What differs: the practical divergence is the **error model**: RetroCore decides
  success/failure based only on sector 0. If sectors 1..N-1 fail, the host silently gets
  zeros. If sector 0 fails, RetroCore reports CHECK CONDITION with ASC 0x24 INVALID FIELD
  IN CDB (`SCSICDROM.cs:323-326`) — wrong sense; a read failure should be MEDIUM ERROR
  (ASC 0x11) or LBA OUT OF RANGE (ASC 0x21), not INVALID FIELD IN CDB.
- Classification: **(a) correctness bug** (wrong sense code on read failure; no error for
  mid-transfer failures). The lazy-read-zeros-on-error behaviour itself matches MAME.

### C-3 (BUG) — TEST UNIT READY returns CHECK CONDITION with no sense set
- RetroCore: `SCSICDROM.cs:134-137` — `scsi_status_complete(HasMedia()? GOOD : CHECK_CONDITION)`
  but does **not** call `sense(...)` to populate NOT READY / MEDIUM NOT PRESENT.
- MAME: `return_no_cd()` sets `sense(false, SK_NOT_READY, SK_ASC_MEDIUM_NOT_PRESENT)`
  *then* completes CHECK CONDITION (`cd.cpp:309-313`, `:333-339`).
- What differs: RetroCore reports CHECK CONDITION without sense; combined with C-1
  (REQUEST SENSE returns zeros) the host can never learn the medium is absent.
- Classification: **(a) correctness bug.**

### C-4 (BENIGN) — INQUIRY layout and PDT
- RetroCore: PDT byte built from config (`SCSIDeviceType.CDROM` = 0x05), removable bit
  forced on (`SCSICDROM.cs:39-43`, `SCSIDeviceConfig.cs:249-259`), version/response-format
  from config (default 0x02/0x02). Additional length byte set to **52**
  (`SCSIDeviceConfig.cs:262`).
- MAME: PDT 0x05, removable 0x80, compliance byte (0x00 for generic Sony, model-specific
  for others), response format 0x02, **additional length 0x20 (32)** (`cd.cpp:387-391`),
  plus `inquiry_data` at byte 7 for some models (`cd.cpp:392`).
- What differs: additional-length **52 vs 32**, and RetroCore does not populate byte 7
  (`inquiry_data`). 52 implies 56 bytes total; RetroCore fills a 56-byte buffer and clamps
  the transfer to 56 (`SCSICDROM.cs:285-294`). Hosts that trust the additional-length will
  read 56 bytes; MAME advertises 36. Not wrong per se (additional length is the device's
  choice) but divergent.
- Classification: **(b) benign**, but the additional-length value is **(c) unclear** —
  see C-9.

### C-5 (BENIGN/UNCLEAR) — READ TOC is synthetic single-track
- RetroCore: `CommandReadTOC` (`SCSICDROM.cs:480-555`) hard-codes a single data track
  (track 1, ADR/control 0x14) plus lead-out, for formats 0 and 1 only; other formats →
  CHECK CONDITION INVALID FIELD IN CDB.
- MAME: reads real track layout from the image (`cd.cpp:767-901`), supports the SFF8020
  legacy format field in byte 9 (`cd.cpp:798-799`), MSF vs LBA addressing
  (byte1 bit1, `cd.cpp:793`), and returns the *full* TOC data length even when clamped.
- Differences that matter:
  - RetroCore **ignores the MSF bit** (byte 1 bit 1) entirely — always returns LBA
    addresses. MAME honours it (`cd.cpp:851-852`).
  - RetroCore ignores the SFF8020 legacy format in byte 9.
  - RetroCore reports a single fixed track regardless of the actual image.
- Classification: **(b) intentional simplification** for data-only CD images, but the
  **MSF-bit ignore is (c) unclear/needs-human** — a host requesting MSF TOC gets LBA
  values, which will misparse. Flag if any target machine issues READ TOC with MSF=1.

### C-6 (BUG) — READ SUB-CHANNEL is a fixed stub
- RetroCore: `CommandReadSubChannel` always returns a 4-byte "no audio status" header
  (`SCSICDROM.cs:557-570`), ignoring the allocation length in bytes 7-8, the SubQ bit
  (byte 2 bit 6), the MSF bit, and the parameter-list/track fields.
- MAME: full implementation honouring alloc length, MSF, SubQ, and CD-position reporting
  (`cd.cpp:696-765`).
- What differs: RetroCore transfers a 4-byte response regardless of the requested
  `alloc_length`; a host expecting a 16-byte current-position response (subq+param 1)
  gets a truncated header. No audio support.
- Classification: **(a) correctness bug** for any audio-aware host; **(b) benign** for
  data-only use. The 4-byte transfer not matching the requested alloc length is the
  concrete defect.

### C-7 (BENIGN) — READ CAPACITY returns blocks-from-geometry, not image lead-out
- RetroCore: returns `DiskSizeInBlocks - 1` from CHS geometry (or 0)
  (`SCSICDROM.cs:349-358`, `SCSIDeviceConfig.cs:219-226`). `DiskSizeInBlocks` already
  subtracts 1, then the code subtracts 1 again (`totalBlocks > 0 ? totalBlocks - 1 : 0`)
  → **off-by-one** (returns last-LBA = geometry-product − 2).
- MAME: `image->get_track_start(0xaa) * (sector/block) - 1` — the actual disc lead-out
  minus 1 (`cd.cpp:477-482`).
- What differs: (1) source of capacity (config geometry vs image); (2) a likely
  **double −1 off-by-one** in RetroCore. `DiskSizeInBlocks` getter returns `total-1`
  (already "last block"), and READ CAPACITY subtracts 1 again.
- Classification: **(a) correctness bug** (off-by-one) layered on a **(b) benign** design
  difference. Verify intended semantics of `DiskSizeInBlocks` vs READ CAPACITY's
  "last LBA".

### C-8 (BENIGN) — MODE SENSE pages are a different (TME/Apple-flavoured) set
- RetroCore: pages 0x01, 0x0D, 0x0E, 0x2A, 0x30 (`SCSICDROM.cs:360-478`); block descriptor
  density from config; mode-data-length byte at offset 0.
- MAME: pages 0x00, 0x01, 0x02, 0x0E, 0x30 (Apple), 0x31 (BlueSCSI) (`cd.cpp:537-638`).
- What differs: RetroCore implements page 0x0D (CD-ROM parameters) and 0x2A (capabilities)
  that MAME's nscsi/cd does not; MAME implements 0x00/0x02/0x31 that RetroCore does not.
  Page 0x0E (audio control) present in both but with different payloads. Both honour
  page 0x3f (all pages) and 0x30 Apple magic.
- Classification: **(b) intentional** — different but plausible page set. Note RetroCore's
  page 0x0E byte 2 = 0x04 vs MAME's `(1<<2)|(sotc<<1)`; RetroCore ignores SOTC. Benign.

### C-9 (UNCLEAR) — INQUIRY additional-length 52 vs MAME 32
See C-4. Whether advertising 56-byte INQUIRY data (additional length 52) is intended or a
copy from the legacy HD path is **(c) unclear — needs human.** The comment at
`SCSIDeviceConfig.cs:262` ("we use 52 to match existing code") suggests it was inherited,
not deliberate for CD-ROM.

### C-10 (BENIGN) — START/STOP UNIT and PREVENT/ALLOW always GOOD
- RetroCore: `SCSICDROM.cs:167-175` — both always complete GOOD; PREVENT/ALLOW does not
  record the removal-prevented state.
- MAME: START/STOP GOOD (`cd.cpp:420-424`); PREVENT/ALLOW records
  `m_removal_prevented` (`cd.cpp:689-693`).
- Classification: **(b) benign** — state not enforced anywhere.

### C-11 (BENIGN) — media-change / UNIT ATTENTION not reported on commands
- RetroCore: sets UNIT ATTENTION sense only in `DeviceReset` (`SCSICDROM.cs:83`) and never
  re-checks `sequence_counter` per command.
- MAME: checks `sequence_counter != image->sequence_counter()` at the top of every command
  and reports UNIT ATTENTION (`cd.cpp:320-330`).
- What differs: RetroCore does not detect mid-session media changes for the CD-ROM. (And
  the reset-time UA is then lost via C-1.)
- Classification: **(a) correctness bug** for removable-media change detection;
  combined with C-1 it is fully non-functional. (Listed benign-leaning because most
  target use mounts a fixed image.)

---

## Common / INQUIRY findings

### X-1 (BUG) — `set_sense_data` writes a 16-bit INFO into a 32-bit field as `(ushort)`
- RetroCore: `scsi_sense_buffer.put_s32be(3, (ushort)data.info)` (`SCSIFullDevice.cs:687`).
  The cast to `ushort` truncates the signed 32-bit INFO/residual to 16 bits and loses the
  sign for negative residuals.
- MAME: `put_s32be(&m_scsi_sense_buffer[3], s.info)` with `s32 info` (full 32-bit signed)
  (`set_sense_data`, nscsi_hle).
- What differs: large residuals (>65535) or negative residuals (reverse SPACE) are
  corrupted in the sense INFO field. Tape SPACE / READ residuals can exceed 16 bits.
- Classification: **(a) correctness bug.**

### X-2 (BENIGN) — `scsi_command_done` (CDB length) table differs slightly
- RetroCore: groups 0/3/6/7 = 6 bytes, 1/2 = 10, 4 = 16, 5 = 12 (`SCSIFullDevice.cs:560-571`).
- MAME base: same grouping (`nscsi_hle.cpp:364+`); MAME CD-ROM additionally treats
  `0xd0` group (ZuluSCSI toolbox) as 10 bytes (`cd.cpp:175-185`).
- What differs: RetroCore does not special-case the toolbox 0xD0 commands (RetroCore CD-ROM
  doesn't implement them anyway). Group 0x80-0xFF vendor commands map to 6/12/etc by the
  group bits — same as MAME's default. Benign.
- Classification: **(b) benign.**

### X-3 (BENIGN) — base `TEST_UNIT_READY` uses ASC 0x3A correctly; CD-ROM override does not
- The base `SCSIFullDevice.scsi_command` TEST UNIT READY path sets
  `sense(false, SK_NOT_READY, 0x3A)` then CHECK CONDITION (`SCSIFullDevice.cs:885-898`) —
  this matches MAME's `report_no_medium` semantics. The CD-ROM's *override* (C-3) bypasses
  this. Noted for cross-reference: the correct pattern already exists in the base class.
- Classification: informational.

### X-4 (UNCLEAR) — REQUEST SENSE not intercepted in tape's first switch
- RetroCore tape `scsi_command` first switch handles INQUIRY and (wrongly) MODE_SENSE_6
  but not REQUEST SENSE (`SCSITape.cs:202-213`). REQUEST SENSE (0x03) therefore falls
  through the tape-change logic into the second switch's `default` → `base.scsi_command()`
  → base `handle_request_sense` (`SCSIFullDevice.cs:904-905`).
- MAME intercepts REQUEST SENSE *before* tape-change logic (`tape.cpp:119`) so that a
  REQUEST SENSE issued right after a media change still returns sense rather than being
  consumed by the change handler.
- What differs: in RetroCore, a REQUEST SENSE arriving when `m_sequence_counter` changed
  will hit the tape-change branch (`SCSITape.cs:215-228`) and may `report_no_medium()`
  instead of returning sense. Whether this is reachable depends on timing.
- Classification: **(c) unclear — needs human.** Potential ordering bug; verify whether
  any host issues REQUEST SENSE across a media-change boundary on the tape.

### X-5 (BENIGN) — sense `valid` bit polarity matches MAME
- RetroCore: `(data.invalid ? 0 : 0x80)` (`SCSIFullDevice.cs:676`); MAME identical. Byte 7
  additional sense length = 10 in both. Response code 0x70/0x71 deferred handling matches.
- Classification: matches — no action.

---

## Prioritised "fix before porting to NuGet" list

1. **T-1 — MODE SENSE(6) mis-routed to REQUEST SENSE.** One-line dispatch fix
   (`SCSITape.cs:208` should call `handle_mode_sense_6`, and REQUEST SENSE should be the
   one intercepted early). High impact, trivial fix.
2. **C-1 — CD-ROM REQUEST SENSE returns zeros.** Replace the all-zero override with a
   transfer of `SBUF.SBUF_SENSE` (drop the override; reuse base). Breaks all CD-ROM error
   reporting until fixed.
3. **C-3 — CD-ROM TEST UNIT READY: set NOT READY/MEDIUM NOT PRESENT sense** before
   CHECK CONDITION (mirror base/MAME `return_no_cd`).
4. **T-2 — Tape WRITE(6)/WRITE FILEMARKS/ERASE stubs hang the bus.** At minimum call
   `report_read_only()` (images are read-only); ideally port the real handlers
   (`tape.cpp:442-464,800-907`).
5. **X-1 — sense INFO truncated to 16 bits.** Drop the `(ushort)` cast in
   `SCSIFullDevice.cs:687`; pass full `int` to `put_s32be`.
6. **T-7 — `set_sense_data` clears only byte 0.** Fix the loop to clear all 18 bytes
   (`SCSIFullDevice.cs:667-670`).
7. **C-2 / C-7 — CD-ROM read-failure sense code (use MEDIUM ERROR / LBA OUT OF RANGE,
   not INVALID FIELD IN CDB) and READ CAPACITY off-by-one.**
8. **C-11 — CD-ROM media-change/UNIT ATTENTION per-command check** (port `cd.cpp:320-330`)
   if removable CD swapping is required.
9. **C-6 — READ SUB-CHANNEL honour allocation length** even for the stub response.
10. **Decide & document the intentional Sun-PROM divergences (T-3, T-4, T-6, T-10, T-11)**
    — these are deliberate and commented; carry the comments verbatim into the NuGet port
    so a future agent does not "fix" them back to MAME behaviour and re-break Sun boot.

### Items needing a human before action
- T-12, T-13 (tape image-layer block/filemark accounting vs MAME `simh_tape_image`).
- C-5 (READ TOC MSF-bit ignore — only matters if a target issues MSF TOC).
- C-9 (INQUIRY additional-length 52 vs 32 — confirm intended).
- X-4 (REQUEST SENSE ordering across tape media change).
