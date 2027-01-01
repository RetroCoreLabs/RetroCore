//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using RetroCore.Common;



namespace RetroCore.Chips.WesternDigital.Floppy.FD179X
{

    /// <summary>
    /// Internal implementation of the FD179X floppy emulator.
    /// Copyright Ronny Hansen (c) 2021
    /// </summary>
    internal class FloppyDriver
    {
        #region FDC public registers
        public byte TrackRegister { get; internal set; }
        public byte SectorRegister { get; internal set; }
        public byte DataRegister { get; internal set; }
        public byte StatusRegister { get; internal set; }

        // If the status returned back is TYPE-1 set this flag
        public bool StatusType1 { get; internal set; }

        public byte CommandRegister { get; internal set; }

        /// <summary>
        /// SSO. The logic level of this output field is directly controlled by the 'S' flag in type II or III commands
        /// It is forced to a logic 0 upon a master reset
        /// </summary>
        public byte SideSelectOutput { get; private set; }
        /// <summary>
        /// INTRQ - This field is set on the completion of a command and is reset when the status register is read
        /// </summary>
        internal bool InterruptRequest { get; private set; }

        /// <summary>
        /// Whether a physical drive is currently selected/connected on the bus.
        /// </summary>
        /// <remarks>
        /// Defaults to <see langword="true"/> so single-drive machines that never
        /// touch drive-select (e.g. the Dragon) are unaffected. Multi-drive boards
        /// (the Atari ST, which selects drives 0/1 via YM2149 PSG port A) set this
        /// from the decoded drive-select line: when the selected drive is NOT
        /// connected, a Type I command behaves as "no drive" — RESTORE issues its
        /// step-out pulses, never sees TR00, and returns SEEK_ERROR with TRACK_00
        /// CLEAR (exactly as on real hardware). This is what lets EmuTOS's
        /// <c>flop_detect_drive()</c> correctly report only the drives that exist
        /// (otherwise a phantom drive B: appears because the single FDC model would
        /// answer for the unconnected drive using drive 0's media).
        /// </remarks>
        internal bool DrivePresent { get; set; } = true;

        /// <summary>
        /// When <see langword="true"/>, a drive that is connected (<see cref="DrivePresent"/>)
        /// but currently holds NO disk still completes Type I commands (RESTORE / SEEK /
        /// STEP) successfully — the drive's stepper motor and TRACK-00 sensor work
        /// without media, exactly as on real hardware. Only Type II/III data commands
        /// (READ / WRITE) fail (NOT_READY) when there is no disk.
        /// </summary>
        /// <remarks>
        /// Defaults to <see langword="false"/> so existing single-drive machines
        /// (Dragon, CoCo, BBC Micro) keep their long-standing "empty drive →
        /// SEEK_ERROR on Type I" behaviour and are completely unaffected. The Atari ST
        /// opts in (<c>AllowEmptyDrivePresent = true</c>): the ST hardware has the
        /// floppy drive(s) permanently wired, so EmuTOS must DETECT a drive — and show
        /// its desktop icon — even when no disk is inserted, then surface a read error
        /// (not a missing drive) when the empty drive is accessed. This is what lets a
        /// disk be inserted after boot without rebooting the machine.
        /// </remarks>
        internal bool AllowEmptyDrivePresent { get; set; } = false;

        /// <summary>
        /// Set the externally-driven head side for 28-pin parts (WD1770 / WD1772)
        /// that have no side-select pin. On the Atari ST this is wired from YM2149
        /// PSG port A bit 0. A no-op effect on 40-pin parts, which take the side from
        /// their command's side-select bit instead.
        /// </summary>
        /// <param name="side">Head side: 0 or 1.</param>
        internal void SetExternalSide(byte side)
        {
            externalSide = (byte)(side & 1);
        }

        /// <summary>
        /// Take the head side from the board (<see cref="SetExternalSide"/>) for a 40-pin
        /// part whose own side line is not used. The FD1791 / FD1793 have no side-select
        /// output at all: the S bit of their Type II commands is only the side COMPARE
        /// value, so a board that drives the drive cable's side line itself (the Tandy
        /// CoCo Disk BASIC controller, from DSKREG bit 6) selects the side outside the
        /// chip, exactly as on the 28-pin parts.
        /// </summary>
        internal void UseBoardSideSelect()
        {
            hasExternalSideOnly = true;
        }

        /// <summary>Diagnostic: human-readable geometry of the inserted floppy, or "none".</summary>
        internal string DebugGeometry => insertedFloppy == null
            ? "none"
            : $"trk={insertedFloppy.actualTracks} sides={insertedFloppy.actualSides} sec={insertedFloppy.actualSectors} secsize={insertedFloppy.actualSectorSize} first={insertedFloppy.firstSectorId} hdr={insertedFloppy.headerSize} fsize={insertedFloppy.fileSize} ext='{insertedFloppy.extensionName}' ready={insertedFloppy.floppyReady}";

        /// <summary>
        /// NMIRequest - This field is set on the
        /// </summary>
        internal bool DriveRequestInterrupt { get; private set; }


        // Type IV Interrupt Condition Flags Bits 3-0
        internal bool IrqNotReadyToReady { get; private set; }
        internal bool IrqReadyToNotReady { get; private set; }
        internal bool IrqIndexPulse { get; private set; }
        internal bool IrqImmediateInterrupt { get; private set; }

        // IRQ Event Handlers
        public delegate void IrqtRequest(InterruptType it, bool value);
        public event IrqtRequest? OnIrqtRequest;

        // Is the device ready
        bool ReadyState = false;

        #region HW Interface
        internal void SetReadyState(bool state)
        {
            if (ReadyState == state) return; // if no change, return

            ReadyState = state;

            if (state && IrqNotReadyToReady)
                SetIntrq();

            if (!state && IrqReadyToNotReady)
                SetIntrq();
        }
        #endregion HW Interface

        #endregion FDC public registers

        #region Handle IRQ and DRQ

        /// <summary>
        /// Legacy parameterless tick. Advances no emulated time; only services any
        /// already-due pending edge using the last timestamp seen. Kept so the
        /// historical <c>ChipBase.Tick()</c> path still compiles and behaves.
        /// </summary>
        internal void Clock() => ServicePending(_nowNs);

        /// <summary>Diagnostic snapshot of the deferred-timing state (for boot debugging).</summary>
        internal string DebugTimingState =>
            $"mode={TimingMode} status=${StatusRegister:X2} cmd={currentFloppyCommand} curTrk={currentTrack} " +
            $"intrqPending={_intrqPending} dueNs={_intrqDueNs} nowNs={_nowNs} drqPending={_drqPending}";

        /// <summary>
        /// Scheduler tick carrying emulated time. In <see cref="FdcTimingMode.Accurate"/>
        /// this is what makes a deferred /INTRQ actually fire: once
        /// <paramref name="nowNs"/> reaches the scheduled due time the line asserts
        /// and BUSY clears. In <see cref="FdcTimingMode.Instant"/> nothing is ever
        /// pending, so this is a cheap no-op.
        /// </summary>
        /// <param name="nowNs">Current emulated time in nanoseconds (monotonic).</param>
        internal void Clock(long nowNs)
        {
            // A command that waits for the motor begins at the sixth index pulse, also when one call covers more time.
            if (_isWaitingForSpinUp)
            {
                long spinUpEndNs = _lastIndexAdvanceNs + (_spinUpPulsesLeft * s_turnNs) - _indexPhaseNs;
                if (nowNs > spinUpEndNs) AdvanceTo(spinUpEndNs);
            }

            AdvanceTo(nowNs);
        }

        private void AdvanceTo(long nowNs)
        {
            // Advance the disk-rotation phase by the elapsed emulated time so the index
            // pulse tracks real time on a scheduler-ticked machine (e.g. the ST FDC at
            // 250 kHz), independent of Instant/Accurate timing mode.
            long delta = nowNs - _lastIndexAdvanceNs;
            _lastIndexAdvanceNs = nowNs;
            _nowNs = nowNs;
            if (delta > 0) TurnDisk(delta);      // guard a non-monotonic / reset clock
            ServicePending(nowNs);
        }

        /// <summary>
        /// Whether the clock has nothing to do but turn the disk: no command is running or waits for the motor, no /DRQ or
        /// /INTRQ edge is on its way and none is asked for at the index pulse. The turning is elapsed
        /// time, so one later call makes up for it.
        /// </summary>
        internal bool IsIdle => !_isWaitingForSpinUp && !_drqPending && !_intrqPending && !IrqIndexPulse && currentFloppyCommand == ExecutingCommand.NoActiveCommand;

        /// <summary>Fire any pending Type I completion whose scheduled due time has arrived.</summary>
        /// <param name="nowNs">Current emulated time in nanoseconds.</param>
        private void ServicePending(long nowNs)
        {
            if (LosesBytesNotTaken && !_drqPending
                && (currentFloppyCommand == ExecutingCommand.ReadSector || currentFloppyCommand == ExecutingCommand.ReadAddress)
                && nowNs >= _drqDueNs + FloppyTiming.ByteTransferNs(doubleDensityActivated))
            {
                LoseReadByte();
            }

            if (currentFloppyCommand == ExecutingCommand.WriteSector && _isNextSectorByteAwaited && nowNs >= _nextSectorByteLimitNs)
            {
                LoseNextSectorWrite();
            }

            // Per-byte /DRQ cadence (Accurate Type II read): assert the next byte's
            // /DRQ once its scheduled time arrives. This is the fresh edge that
            // wakes a guest blocked on the WD2797 data-request line (DragonDOS's
            // SYNC-per-byte boot transfer); the CPU then reads the data register,
            // which clears /DRQ, and we schedule the following byte.
            if (_drqPending && nowNs >= _drqDueNs)
            {
                _drqPending = false;

                // First byte of a Read Sector: the head is reading the data field now,
                // so take the sector from the image now, from the side selected now
                // (see ExecuteReadSector).
                if (_sectorLoadPending)
                {
                    _sectorLoadPending = false;
                    if (hasExternalSideOnly) currentFloppySide = externalSide;
                    if (insertedFloppy is null || !ValidatePosition())
                    {
                        StatusRegister = (byte)StatusForType23Commands.RECORD_NOT_FOUND;
                        currentFloppyCommand = ExecutingCommand.NoActiveCommand;
                        SetIntrq();
                        return;
                    }
                    if (!LoadSectorForRead()) return;
                }

                SetDRQ();
            }

            // Deferred command-completion /INTRQ — used both by Type I seeks and by
            // the Type II read end-of-sector (which publishes status 0x00 here).
            if (_intrqPending && nowNs >= _intrqDueNs)
            {
                _intrqPending = false;
                StatusRegister = _pendingFinalStatus;   // BUSY already cleared in the stored value
                currentFloppyCommand = ExecutingCommand.NoActiveCommand;
                SetIntrq();
            }
        }

        /// <summary>
        /// Complete a Type I command (Restore / Seek / Step / StepIn / StepOut).
        /// In <see cref="FdcTimingMode.Instant"/> the final status is published and
        /// /INTRQ asserts immediately (legacy behaviour). In
        /// <see cref="FdcTimingMode.Accurate"/> the status is published with BUSY
        /// held set and /INTRQ is scheduled <paramref name="steps"/> stepping pulses
        /// (+ optional verify settle) into the future, then serviced by
        /// <see cref="Clock(long)"/>.
        /// </summary>
        /// <param name="finalStatus">Status-register value for the completed command (BUSY clear).</param>
        /// <param name="steps">Number of stepping pulses the command issued (drives the delay).</param>
        /// <param name="verify">True when the Type I V (verify) flag is set (adds head settle).</param>
        private void CompleteType1Command(byte finalStatus, int steps, bool verify)
        {
            if (TimingMode == FdcTimingMode.Instant)
            {
                StatusRegister = finalStatus;
                currentFloppyCommand = ExecutingCommand.NoActiveCommand;
                SetIntrq();
                return;
            }

            // Accurate: hold BUSY visible to a poller until the scheduled completion. The datasheet
            // step*rate (+ optional verify settle) drives the delay; a polling guest (the 1571 ROM)
            // additionally needs BUSY to survive its post-command poll even when that delay is 0 ns
            // (a 0-step, no-verify Seek), so the completion is floored at MinType1CompletionNs — which
            // defaults to 0 and therefore does not change any existing (interrupt-driven) machine.
            long completionNs = FloppyTiming.Type1CommandNs(chipType, t1_stepping_motor_rate, steps, verify);
            if (completionNs < MinType1CompletionNs) { completionNs = MinType1CompletionNs; }
            _pendingFinalStatus = finalStatus;
            _intrqDueNs = _nowNs + completionNs;
            _intrqPending = true;
            StatusRegister = (byte)(finalStatus | (byte)StatusForType1Commands.BUSY);
            currentFloppyCommand = ExecutingCommand.NoActiveCommand;
        }

        /// <summary>
        /// Complete a command that aborts with NO data phase (no media in the
        /// selected drive, or the drive not ready), DEFERRING /INTRQ through the same
        /// scheduler path a normal completion uses (<see cref="ServicePending"/>).
        /// </summary>
        /// <remarks>
        /// Why this must defer instead of calling <see cref="SetIntrq"/> directly: the
        /// real FD179X raises /INTRQ only AFTER it has spun the disk hunting for an
        /// address mark (or stepped the head) — long after the CPU wrote the command
        /// byte and returned to its wait loop. Firing /INTRQ synchronously on the
        /// command-write bus cycle delivers the host's completion interrupt while its
        /// command-setup code is still running. A host whose interrupt handler assumes
        /// a fixed stack shape then corrupts its own stack — NitrOS-9's DragonDOS
        /// driver does <c>leas R$Size,s</c> in its NMI service, calibrated for the NMI
        /// arriving inside the read wait-loop; an early NMI drops the wrong frame, the
        /// 6809 derails into RAM and the screen fills with garbage (the `dir /d1`
        /// on an unmounted drive symptom). In <see cref="FdcTimingMode.Instant"/> there
        /// is no scheduler tick to service a deferred edge, so it fires immediately
        /// (poll-based guests are unaffected).
        /// </remarks>
        /// <param name="finalStatus">Status to publish when /INTRQ fires (BUSY clear).</param>
        /// <param name="delayNs">Emulated nanoseconds from now until /INTRQ asserts.</param>
        private void ScheduleCompletion(byte finalStatus, long delayNs)
        {
            if (TimingMode == FdcTimingMode.Instant)
            {
                StatusRegister = finalStatus;
                currentFloppyCommand = ExecutingCommand.NoActiveCommand;
                SetIntrq();
                return;
            }

            _pendingFinalStatus = finalStatus;
            _intrqDueNs = _nowNs + (delayNs < 0 ? 0 : delayNs);
            _intrqPending = true;
            // Hold BUSY (S0) visible to a poller until the scheduled completion.
            StatusRegister = (byte)(finalStatus | (byte)StatusForType23Commands.BUSY);
            currentFloppyCommand = ExecutingCommand.NoActiveCommand;
        }


        internal void SetDRQ()
        {
            DebugCommand("0", "Set DRQ");
            StatusRegister |= (byte)StatusForType23Commands.DATA_REQUEST;
            DriveRequestInterrupt = true;

            if (OnIrqtRequest != null)
            {
                OnIrqtRequest(InterruptType.DataRequest, true);
            }
        }

        internal void ResetDRQ()
        {
            DebugCommand("0", "Reset DRQ");
            StatusRegister = (byte)(StatusRegister & 0xFD); // Clear bit 1 => &= ~(byte)StatusForType23Commands.DATA_REQUEST;
            DriveRequestInterrupt = false;

            if (OnIrqtRequest != null)
            {
                OnIrqtRequest(InterruptType.DataRequest, false);
            }

        }

        internal void SetIntrq()
        {
            DebugCommand("0", "Set IRQ");
            InterruptRequest = true;

            if (OnIrqtRequest != null)
            {
                OnIrqtRequest(InterruptType.Interrupt, true);
            }

        }
        internal void ResetIntrq()
        {
            DebugCommand("0", "Reset IRQ");
            InterruptRequest = false;
            if (OnIrqtRequest != null)
            {
                OnIrqtRequest(InterruptType.Interrupt, false);
            }

        }

        #endregion Handle IRQ and DRQ

        #region Constants        
        const int StepDirectionIn = 1;
        const int StepDirectionOut = -1;
        #endregion Constants

        #region internal variables
        ChipType chipType = ChipType.FD1797;
        ExecutingCommand currentFloppyCommand = ExecutingCommand.NoActiveCommand;


        /// <summary>
        /// Buffer to hold enough data for ONE sector. Used bye read/write sector logic
        /// Automatically Allocated when disk is inserted
        /// </summary>
        byte[] sectorData = Array.Empty<byte>();

        /// <summary>The 6-byte ID field a Read Address command streams (track, side, sector, size, CRC-hi, CRC-lo).</summary>
        private readonly byte[] _idField = new byte[6];

        /// <summary>Round-robin cursor so successive Read Address commands return each sector ID on the track.</summary>
        private int _readAddrCursor;

        /// <summary>Synthesised raw MFM track for Read Track (gaps + per-sector IDAM/DAM + CRCs).</summary>
        private byte[] _rawTrack = Array.Empty<byte>();

        /// <summary>Number of valid bytes in <see cref="_rawTrack"/>.</summary>
        private int _rawTrackLen;

        /// <summary>
        /// Pointer to data inside the sectorData byte array
        /// </summary>
        int dataPointer = 0;

        // Byte offset on the mounted unit where the pending sector/track write is
        // flushed. Computed when the write command starts (was the stream Seek
        // position); used when the data-register transfer completes.
        long _writeOffset = 0;

        /// <summary>
        /// Floppy disk configuration and access to the data on the floppy
        /// </summary>
        FloppyDisk insertedFloppy = null!;

        /* variables used during execution of the floppy emulation */
        int currentStepDirection = StepDirectionIn;

        internal bool doubleDensitySupported = true;
        internal bool doubleSideSupported = true;
        internal bool lengthFlagSupported = false;
        internal bool invertedData = false;

        private bool writeProtectActivated = false;
        private bool doubleDensityActivated = true;


        /// <summary>
        /// Where is the floppy head at the moment
        /// </summary>
        internal int currentTrack;


        /// <summary>
        /// Which side of the floppy is the head active on (0 or 1)
        /// </summary>
        private byte currentFloppySide = 0;

        /// <summary>
        /// Externally-driven head side (0 or 1) for 28-pin parts (WD1770 / WD1772)
        /// that have NO side-select pin of their own — the board selects the side.
        /// On the Atari ST this is YM2149 PSG port A bit 0 (active low: bit0=1 → side
        /// 0, bit0=0 → side 1; Atari ST Engineering Hardware Specification, page 29,
        /// "Floppy Side0/_Side1 Select"). Ignored by 40-pin parts, which
        /// take the side from their command's side-select bit instead.
        /// </summary>
        private byte externalSide = 0;

        /// <summary>
        /// True for 28-pin parts (WD1770 / WD1772) whose head side is set entirely by
        /// the board via <see cref="externalSide"/>, NOT by a command side bit. Set in
        /// <see cref="UpdateChipProperties"/>.
        /// </summary>
        private bool hasExternalSideOnly = false;


        // ----- timing model (see FloppyTiming.cs) --------------------------

        /// <summary>
        /// Active timing fidelity. <see cref="FdcTimingMode.Instant"/> = legacy
        /// zero-latency completion; <see cref="FdcTimingMode.Accurate"/> = /INTRQ
        /// scheduled at the datasheet-derived emulated time. Default Instant so no
        /// existing machine changes behaviour.
        /// </summary>
        internal FdcTimingMode TimingMode = FdcTimingMode.Instant;

        /// <summary>
        /// Minimum emulated time (ns) that a Type I command (Restore/Seek/Step) holds BUSY in
        /// <see cref="FdcTimingMode.Accurate"/>, even when the computed step + verify delay is shorter
        /// (0 for a zero-distance, no-verify seek). Default 0 preserves the datasheet-derived timing
        /// EXACTLY for every existing user (the pinned <c>FloppyTiming</c> constant tests and the
        /// Atari ST / BBC / CoCo / Dragon Accurate paths are untouched). It exists for a controller
        /// whose guest firmware POLLS the BUSY bit right after writing the command and needs BUSY to
        /// still be observable: the real WD177x holds BUSY for its command-startup / head-load-settle
        /// even on an in-place Type I command, but the pure step*rate model returns 0 ns for a 0-step
        /// no-verify seek, so BUSY would clear before the poll. The Commodore 1571 drive ROM's WD1770
        /// SEEK ($18, head-load bit set) at CP/M boot is exactly this case; it sets a small non-zero
        /// floor so its wait-for-BUSY-set loop (drive ROM $8859) observes BUSY before it clears.
        /// </summary>
        internal long MinType1CompletionNs;

        /// <summary>Last emulated time (ns) seen via <see cref="Clock(long)"/>; base for scheduling deferred edges.</summary>
        private long _nowNs;

        // ── Disk rotation / index pulse (Type I status bit S1 = 0x02) ────────
        // The index hole passes the sensor once per revolution; the WD177x reflects it in
        // the Type I status. A copy-protection loader that polls the status register waiting
        // for the index pulse must eventually see it. We advance a rotation phase from the
        // scheduler clock (real emulated time, even mid-poll on a scheduler-ticked machine)
        // AND, as a fallback for stalled emulated time, by a fixed step on each Type I status
        // read so the poll is guaranteed to terminate within one revolution of reads.
        // The pulse is the first 3.25 ms of a turn; the disk begins just behind it. Where a disk stands when a drive is
        // switched on is chance.
        private long _indexPhaseNs = FloppyTiming.IndexPulseWidthNs; // position within the current revolution (0..RevolutionNs)
        private long _lastIndexAdvanceNs;    // _nowNs when the phase was last advanced from Clock()
        private long _lastStatusReadNowNs;   // _nowNs at the previous Type I status read

        /// <summary>True while a Type I command's /INTRQ is scheduled for a future emulated time.</summary>
        private bool _intrqPending;

        /// <summary>Emulated time (ns) at which the pending /INTRQ must assert.</summary>
        private long _intrqDueNs;

        /// <summary>Status-register value to publish when the pending /INTRQ fires (BUSY already cleared).</summary>
        private byte _pendingFinalStatus;

        /// <summary>
        /// True while the next data byte's /DRQ is scheduled for a future emulated
        /// time (Accurate-mode Type II read cadence). Each /DRQ pulse re-arms the
        /// guest's per-byte transfer — e.g. DragonDOS's SYNC loop, which blocks on
        /// SYNC until the WD2797 raises /DRQ (→ FIRQ → PIA1 CB1) for the next byte.
        /// </summary>
        private bool _drqPending;

        /// <summary>
        /// Accurate-mode Read Sector whose data has not been taken from the image yet:
        /// the sector is copied when its first byte is due, with the head side selected
        /// at that moment (see <see cref="ExecuteReadSector"/>).
        /// </summary>
        private bool _sectorLoadPending;

        /// <summary>Emulated time (ns) at which the next byte's /DRQ must assert.</summary>
        private long _drqDueNs;


        #endregion


        #region Command type 1 registers
        /// <summary>
        /// h = Head Load flag (Bit 3)
        /// 
        /// 1 = Load head at beginning
        /// 0 = Unload head at beginning
        /// </summary>
        bool t1_head_load_flag = false;

        /// <summary>
        ///  V = Verify flag (bit 2)
        ///  
        ///  1 = Verify on destination track
        ///  0 = No Verify
        /// </summary>
        bool t1_verify_flag = false;

        /// <summary>
        /// r1r0 = Stepping motor rates (Bits 1-0)
        /// 
        /// Stepping rates at CPU 1 MHZ  (for 2 Mhz divide by 2)
        /// 0 = 6 ms
        /// 1 = 12 ms
        /// 2 = 20 ms
        /// 3 = 30 ms
        /// </summary>
        byte t1_stepping_motor_rate = 0;

        /// <summary>
        /// u = Update flag (Bit 4)
        /// </summary>
        bool t1_update_flag = false;
        #endregion


        #region Command type 2 registers

        /// <summary>
        /// m = Data Address Mark (bit 0)
        /// 0 = 0xFB (Data Mark)
        /// 1 = 0xF8 (Deleted Data Mark)
        /// </summary>
        byte t2_data_address_mark = 0xFB;


        /// <summary>
        /// (f1) S = Side Select Flag (bit 1 for 1795/1797)
        ///  0 = Update SSO to 0 => side 0
        ///  1 = Update SSO to 1 => side 1
        /// </summary>
        byte t2_side_select = 0x00;

        /// <summary>
        /// (f1) C = Side Compare flag (bit 1 for 1791/1793 only)
        /// 0 = disable side select compare
        /// 1 = enable side select compare
        /// </summary>
        bool t2_side_compare_flag = false;

        /// <summary>
        /// E = 15ms Delay (freq 2Mhz)
        /// 1 = 15ms delay
        /// 0 = 0 delay
        /// </summary>
        bool t2_flag_15ms_delay = false;

        /// <summary>
        /// b = Sector Length flag (bit 3, 1795/1797 only)
        /// b = 0 => 256, 512, 1024, 128
        /// b = 1 => 128, 256, 512, 1024
        /// </summary>
        bool t2_sector_length_flag = false;

        /// <summary>
        /// m = Multiple Record Flag (bit 4)
        /// 0 = Single Record
        /// 1 = Multiple Record
        /// </summary>
        bool multiple_record_flag = false;
        #endregion Command type 2 registers


        #region Constructor and Input/Output pins from the FDC chip
        /// <summary>
        /// Constructor. Default assume the FD1797 chip
        /// </summary>
        /// <param name="chip"></param>
        public FloppyDriver(ChipType chip = ChipType.FD1797)
        {
            chipType = chip;
            UpdateChipProperties();
        }


        /// <summary>
        /// Intern helper function to update properties in the Chip based on the selectec ChipType in the contstructor
        /// </summary>
        void UpdateChipProperties()
        {
            doubleDensitySupported = true;
            doubleSideSupported = false;
            lengthFlagSupported = false;
            invertedData = false;

            if (HasSideSelectOutput)
                doubleSideSupported = true;

            if ((chipType == ChipType.FD1792) || (chipType == ChipType.FD1794))
                doubleDensitySupported = false;

            if ((chipType == ChipType.WD2795) || (chipType == ChipType.WD2797))
                lengthFlagSupported = true;

            // Table "Features" of both data sheets (FD179X-02 page 1, WD279X page 114): these have an inverted data bus.
            if ((chipType == ChipType.FD1791) || (chipType == ChipType.FD1795) ||
                (chipType == ChipType.WD2791) || (chipType == ChipType.WD2795))
                invertedData = true;

            // Only the 1795 and 1797 parts have a side select output. With all others the board picks the side.
            hasExternalSideOnly = !HasSideSelectOutput;
        }

        /// <summary>
        /// The master reset pin.
        /// </summary>
        /// <remarks>
        /// <para>
        /// On the FD179X and WD279X a reset puts 01h in the sector register and 03h in the command register, and the
        /// Restore that this is runs when the pin goes high again, ready or not (FD179X-02 data sheet, page 2, and WD279X, page 112, pin 19;
        /// page 10 of the first, RESTORE). The side select output goes to 0 (WD279X, page 113, pin 25). The WD1770
        /// and WD1772 sheet has no Restore here: a reset "initializes the status register" (page 44, pin 13), and
        /// nothing is said of the other registers, which keep their values.
        /// </para>
        /// <para>
        /// CHOICE: the Restore has ended when this returns, and it raises no /INTRQ. The machines call this while
        /// they are put together, before any clock runs. The READY pin is an input and keeps its level.
        /// </para>
        /// </remarks>
        internal void Reset()
        {
            StopCommand();
            if (DriveRequestInterrupt) ResetDRQ();
            if (InterruptRequest) ResetIntrq();
            SetInterruptConditions(0);

            SideSelectOutput = 0;
            currentFloppySide = 0;
            _motorOn = false;
            _spinUpPulsesLeft = 0;
            _headLoaded = false;
            _idleIndexPulses = 0;
            StatusType1 = true;

            byte errors = 0;
            if (HasReadyInput)
            {
                SectorRegister = 1;
                CommandRegister = 0x03;
                DecodeCommandType1Bits();
                MoveHeadToTrack0(out bool isFound);
                if (!isFound) errors = (byte)StatusForType1Commands.SEEK_ERROR;
            }
            StatusRegister = WithDriveBits(errors);
        }

        /// <summary>
        /// Sets the write protect input, which the drive drives.
        /// </summary>
        /// <param name="isWriteProtected"><see langword="true"/> when the disk in the drive may not be written.</param>
        internal void SetWriteProtect(bool isWriteProtected)
        {
            writeProtectActivated = isWriteProtected;
        }

        /// <summary>
        /// Sets the density input (/DDEN).
        /// </summary>
        /// <param name="isDoubleDensity"><see langword="true"/> for double density (MFM), pin low.</param>
        internal void SetDoubleDensity(bool isDoubleDensity)
        {
            doubleDensityActivated = isDoubleDensity;
        }

        /// <summary>
        /// Puts a disk in the drive. The head stays where it is.
        /// </summary>
        /// <param name="floppy">The disk, with its geometry set.</param>
        /// <returns><see langword="true"/> when the disk has a geometry the controller can read.</returns>
        public bool InsertFloppy(FloppyDisk floppy)
        {
            if (floppy is null || !floppy.IsValid()) return false;

            EndCommandOfRemovedDisk();
            insertedFloppy = floppy;
            sectorData = new byte[floppy.actualSectorSize];
            writeProtectActivated = floppy.floppyWriteProtected;
            return true;
        }

        /// <summary>
        /// Sets whether the disk in the drive is ready. The READY input is high only with a ready disk.
        /// </summary>
        /// <param name="rdy"><see langword="true"/> when the disk can be read.</param>
        public void SetFloppyReady(bool rdy)
        {
            if (insertedFloppy is not null) insertedFloppy.floppyReady = rdy;
        }

        /// <summary>
        /// Takes the disk out of the drive.
        /// </summary>
        public void RemoveFloppy()
        {
            EndCommandOfRemovedDisk();
            insertedFloppy = null!;
            writeProtectActivated = false;
        }

        // A read or write whose disk is taken away finds no more address marks. CHOICE: it ends as a sector that is
        // not found; no document tells what a disk pulled out in the middle of a sector gives.
        private void EndCommandOfRemovedDisk()
        {
            if (currentFloppyCommand == ExecutingCommand.NoActiveCommand) return;
            StopCommand();
            EndWithoutSector();
        }

        // True when the selected drive gives its signals: track 0, write protect and index.
        private bool DriveAnswers => DrivePresent && (insertedFloppy is not null || AllowEmptyDrivePresent);

        // The FD179X and WD279X have a READY input and a head load output. The WD1770 and WD1772 have a motor output
        // in their place.
        private bool HasReadyInput => chipType != ChipType.WD1770 && chipType != ChipType.WD1772;

        // The level of the READY pin.
        private bool IsReady => ReadyState && (insertedFloppy is null || insertedFloppy.floppyReady);

        // ── The turning disk ─────────────────

        // How far the disk turns with a read of the status when the clock has not moved since the last one: less than
        // the index pulse is long, so that a loop of reads sees the pulse. It is no part of the chip. A machine that
        // gives the chip no clock would wait for the pulse for ever without it.
        private const long TurnPerStatusReadNs = FloppyTiming.IndexPulseWidthNs - FloppyTiming.IndexPulseWidthNs / 26;

        private static readonly long s_turnNs = FloppyTiming.RevolutionNs(300);

        // The time in which an address mark has to be found: five index pulses (FD179X-02 data sheet, flow charts on
        // pages 10 and 11; WD279X, pages 120 and 121; WD1770/1772, page 50).
        private static readonly long s_searchNs = FloppyTiming.AddressMarkSearchGiveupIndexPulses * s_turnNs;

        // Head load output (HLD) of the FD179X and WD279X. The head load timing input (HLT) is taken as always high.
        private bool _headLoaded;

        // Motor output (MO) of the WD1770 and WD1772.
        private bool _motorOn;

        // Index pulses still to come until the motor that was switched on is at its speed.
        private int _spinUpPulsesLeft;

        // The command in the command register is to begin when they have come.
        private bool _isWaitingForSpinUp;

        private int _idleIndexPulses;

        // Turns the disk on, and lets the chip see the index pulses that go by. The pulse begins where the turn does.
        private void TurnDisk(long elapsedNs)
        {
            long position = _indexPhaseNs + elapsedNs;
            if (position < s_turnNs)
            {
                _indexPhaseNs = position;
                return;
            }

            _indexPhaseNs = position % s_turnNs;
            if (DriveAnswers) SeeIndexPulses(position / s_turnNs);
        }

        private void SeeIndexPulses(long count)
        {
            if ((StatusRegister & (byte)StatusForType1Commands.BUSY) != 0)
            {
                _idleIndexPulses = 0;
            }
            else
            {
                _idleIndexPulses = (int)Math.Min(_idleIndexPulses + count, FloppyTiming.HeadUnloadIdleIndexPulses);
                if (_idleIndexPulses >= FloppyTiming.HeadUnloadIdleIndexPulses) _headLoaded = false;
                if (_idleIndexPulses >= FloppyTiming.MotorSpindownIdleRevs) _motorOn = false;
            }

            if (IrqIndexPulse) SetIntrq();

            if (_spinUpPulsesLeft == 0) return;
            _spinUpPulsesLeft = (int)Math.Max(_spinUpPulsesLeft - count, 0);
            if (_spinUpPulsesLeft == 0 && _isWaitingForSpinUp) ExecuteCommand();
        }

        internal void SetDataRegister(byte value)
        {
            DataRegister = value;
            Logger.LogC("W", Logger.LogLevel.Device);

            switch (currentFloppyCommand)
            {
                case ExecutingCommand.WriteSector:

                    _isNextSectorByteAwaited = false;
                    sectorData[dataPointer++] = DataRegister;
                    if (dataPointer >= insertedFloppy.actualSectorSize)
                    {
                        // Flush the full sector to the offset the write command
                        // computed, via the block-write callback (was a Seek+Write).
                        insertedFloppy.WriteAt(_writeOffset, sectorData);
                        if (multiple_record_flag)
                        {
                            WriteNextSector();
                            break;
                        }

                        currentFloppyCommand = ExecutingCommand.NoActiveCommand;

                        if (TimingMode == FdcTimingMode.Accurate)
                        {
                            // Symmetric with the read path: defer the command-complete
                            // /INTRQ one byte-time out so a SYNC-driven writer (the
                            // DragonDOS/OS-9 write loop) is broken by the NMI after the
                            // last byte rather than racing it on the same cycle.
                            _drqPending = false;
                            _pendingFinalStatus = 0x00;
                            _intrqDueNs = _nowNs + FloppyTiming.ByteTransferNs(doubleDensityActivated);
                            _intrqPending = true;
                        }
                        else
                        {
                            StatusRegister = 0x00;
                            SetIntrq();
                        }
                    }
                    else if (TimingMode == FdcTimingMode.Accurate)
                    {
                        // More bytes expected: the CPU's data-register write already
                        // cleared /DRQ (WD17XXFDC.Write calls ResetDRQ first); schedule
                        // the NEXT byte's /DRQ a byte-time out so the writer's SYNC
                        // blocks then wakes on a fresh CB1 edge to supply the next byte.
                        _drqPending = true;
                        _drqDueNs = _nowNs + FloppyTiming.ByteTransferNs(doubleDensityActivated);
                    }
                    else
                    {
                        // Instant: ready for the next byte at once. A host that looks for the request before
                        // each byte (the Tiki-100's system) would wait for ever without this.
                        SetDRQ();
                    }
                    break;

                case ExecutingCommand.WriteTrack:
                    TakeFormatStreamByte(DataRegister);
                    break;

                default:
                    // Do nothing ?
                    Logger.Log($"DataRegister Write ({value:X2}) in unexpected state, currentFloppyCommand={currentFloppyCommand}", Logger.LogLevel.Device);
                    break;
            }

        }

        internal byte ReadDataRegister()
        {
            //ResetDRQ();
            Logger.LogC("R", Logger.LogLevel.Device);
            switch (currentFloppyCommand)
            {
                case ExecutingCommand.ReadAddress:
                    // Stream the 6-byte ID field (track, side, sector, size, CRC-hi, CRC-lo)
                    // built by ExecuteReadAddress, then complete with /INTRQ.
                    DataRegister = _idField[dataPointer++];
                    if (PacesReadAddress)
                    {
                        if (dataPointer < _idField.Length)
                        {
                            RequestNextReadByte();
                        }
                        else
                        {
                            ResetDRQ();
                            EndTimedRead();
                        }
                    }
                    else if (dataPointer >= _idField.Length)
                    {
                        currentFloppyCommand = ExecutingCommand.NoActiveCommand;
                        StatusRegister = 0x00;
                        ResetDRQ();
                        SetIntrq();
                    }
                    break;

                case ExecutingCommand.ReadSector:
                    DataRegister = sectorData[dataPointer++];
                    if (dataPointer >= insertedFloppy.actualSectorSize)
                    {
                        // Last byte of the sector consumed: the command completes.
                        // Reading the data register clears /DRQ; then /INTRQ asserts
                        // — the real "command complete" interrupt the WD179x raises
                        // at end-of-transfer (FD179X data sheet, page 3). On the Dragon
                        // this is the /NMI that breaks DragonDOS's SYNC read loop.
                        Logger.Log("!", Logger.LogLevel.Device);
                        ResetDRQ();

                        // "Read Sector, multiple" (command bit 4): the WD179x
                        // auto-increments the sector register and keeps streaming
                        // the next sector instead of completing. The host stops it by
                        // issuing Force Interrupt (the Atari ST does this when the DMA
                        // sector-count reaches 0) or it runs off the end of the track
                        // (RECORD_NOT_FOUND). GEMDOS reads the FAT + root directory as
                        // multi-sector runs, so without this the OS times out waiting
                        // for data it never gets — "drive A: not responding".
                        if (multiple_record_flag && LoadNextSector())
                        {
                            break;
                        }

                        if (TimingMode == FdcTimingMode.Accurate)
                        {
                            EndTimedRead();
                        }
                        else
                        {
                            currentFloppyCommand = ExecutingCommand.NoActiveCommand;
                            StatusRegister = 0x00;
                            SetIntrq();
                        }
                    }
                    else if (TimingMode == FdcTimingMode.Accurate)
                    {
                        // More bytes to come: reading the data register cleared /DRQ
                        // (drop the line now); schedule the NEXT byte's /DRQ a
                        // byte-time out so the guest's SYNC blocks then wakes on a
                        // fresh CB1 edge. (Instant mode leaves /DRQ asserted so a
                        // tight poller can read back-to-back with no latency.)
                        RequestNextReadByte();
                    }
                    break;

                case ExecutingCommand.ReadTrack:
                    // Stream the synthesised raw MFM track, then complete with /INTRQ.
                    DataRegister = _rawTrack[dataPointer++];
                    if (dataPointer >= _rawTrackLen)
                    {
                        currentFloppyCommand = ExecutingCommand.NoActiveCommand;
                        StatusRegister = 0x00;
                        ResetDRQ();
                        SetIntrq();
                    }
                    break;

                default:
                    Logger.Log("@!", Logger.LogLevel.Device);
                    ResetDRQ();
                    break;

            }

            return DataRegister;
        }

        internal void SetCommandRegister(byte value)
        {
            CommandRegister = value;

            ExecuteCommand();
        }
        #endregion

        #region Main command decoder logic
        public void ExecuteCommand()
        {
            DebugCommand("0", "ExecuteCommand");

            byte actualCommand = (byte)((CommandRegister & 0xF0) >> 4);

            // Force Interrupt leaves the kind of status as it is when a command is running.
            if (actualCommand != 0b1101)
            {
                StatusType1 = false;
                if (!HasReadyInput && !StartMotor()) return;
            }

            switch (actualCommand)
            {
                #region Command Type I
                case 0b0000:
                    StatusType1 = true;
                    ExecuteRestore();
                    break;
                case 0b0001:
                    StatusType1 = true;
                    ExecuteSeek();
                    break;
                case 0b0010:
                case 0b0011:
                    StatusType1 = true;
                    ExecuteStep();
                    break;
                case 0b0100:
                case 0b0101:
                    StatusType1 = true;
                    ExecuteStepIn();
                    break;
                case 0b0110:
                case 0b0111:
                    StatusType1 = true;
                    ExecuteStepOut();
                    break;
                #endregion Command Type I
                #region Command Type II
                case 0b1000:
                case 0b1001:
                    ExecuteReadSector();
                    break;
                case 0b1010:
                case 0b1011:
                    ExecuteWriteSector();
                    break;
                #endregion Command Type II

                #region Command Type III
                case 0b1100:
                    ExecuteReadAddress();
                    break;
                case 0b1110:
                    ExecuteReadTrack();
                    break;

                case 0b1111:
                    ExecuteWriteTrack();
                    break;
                #endregion Command Type III

                #region Command Type IV
                case 0b1101:
                    ExecuteForceInterrupt();
                    break;
                    #endregion Command Type IV
            }

        }
        #endregion Main command decoder logic


        private void DebugCommand(string level, string command)
        {
            if (level == "0") return;
            Logger.Log($"{level}-{command} C:{CommandRegister:X2} S:{StatusRegister:X2} TR:{TrackRegister:X2} SC:{SectorRegister:X2}", Logger.LogLevel.Device);
        }

        #region Execute Type I commands

        // The five commands follow the flow chart "Type I command flow" (FD179X-02 data sheet, pages 9 and 10; WD279X,
        // pages 119 and 120; WD1770/1772, pages 49 and 50), box by box. The head and the track register are at their
        // end at once; the time the pulses take is added up and /INTRQ comes after it (CompleteType1Command).

        // The pulses of the longest move: FFh to 0 in the track register, which the chip counts down during Restore.
        // It is also how far in the head can go here. CHOICE: a drive has a stop some tracks behind its last one, but
        // no data sheet of the controller knows where.
        private const int LastHeadPosition = 255;

        /// <summary>
        /// Takes the flags of a Type I command apart (FD179X-02 data sheet, page 8, tables 1 and 2).
        /// </summary>
        private void DecodeCommandType1Bits()
        {
            t1_stepping_motor_rate = (byte)(CommandRegister & 0b0000_0011);
            t1_verify_flag = (CommandRegister & 0b0000_0100) != 0;
            t1_head_load_flag = (CommandRegister & 0b0000_1000) != 0;
            t1_update_flag = (CommandRegister & 0b0001_0000) != 0; // Step, Step-In and Step-Out only
        }

        /// <summary>
        /// Restore (0000hVrr): steps out until the drive says that the head is over track 0.
        /// </summary>
        /// <remarks>
        /// When track 0 does not come after 255 pulses the FD179X (page 10) and the WD279X (page 119) end with SEEK
        /// ERROR, whatever the command says. The WD1770 and WD1772 do so "providing the V flag is set" (page 50).
        /// </remarks>
        private void ExecuteRestore()
        {
            DebugCommand("I", "ExecuteRestore");
            BeginType1Command();
            int pulses = MoveHeadToTrack0(out bool isFound);
            EndType1Command(pulses, !isFound && HasReadyInput);
        }

        /// <summary>
        /// Seek (0001hVrr): steps until the track register holds what the data register holds.
        /// </summary>
        private void ExecuteSeek()
        {
            DebugCommand("I", "ExecuteSeek");
            BeginType1Command();
            EndType1Command(StepToDataRegister(), false);
        }

        /// <summary>
        /// Step (001Uhvrr): one pulse, in the direction of the last one.
        /// </summary>
        private void ExecuteStep()
        {
            DebugCommand("I", "ExecuteStep");
            StepOnce(currentStepDirection);
        }

        /// <summary>
        /// Step-In (010UhVrr): one pulse away from track 0.
        /// </summary>
        private void ExecuteStepIn()
        {
            DebugCommand("I", "ExecuteStepIn");
            StepOnce(StepDirectionIn);
        }

        /// <summary>
        /// Step-Out (011UhVrr): one pulse towards track 0.
        /// </summary>
        private void ExecuteStepOut()
        {
            DebugCommand("I", "ExecuteStepOut");
            StepOnce(StepDirectionOut);
        }

        private void StepOnce(int direction)
        {
            BeginType1Command();
            currentStepDirection = direction;
            if (t1_update_flag) CountTrack();
            EndType1Command(StepUnlessAtTrack0() ? 1 : 0, false);
        }

        // The first boxes of the chart: flags, no error, no data request, and the head load output. The motor is running
        // by now (StartMotor).
        private void BeginType1Command()
        {
            DecodeCommandType1Bits();
            BeginCommand();

            // h = 1 loads the head now and V = 1 before the verify; with neither it is unloaded (FD179X-02, page 7).
            if (HasReadyInput) _headLoaded = t1_head_load_flag || t1_verify_flag;
        }

        // What all commands but Force Interrupt begin with.
        private void BeginCommand()
        {
            StopCommand();
            StatusRegister = 0;
            _idleIndexPulses = 0;
            if (DriveRequestInterrupt) ResetDRQ();
        }

        /// <summary>
        /// The first thing a WD1770 or WD1772 does with a command, Force Interrupt excepted: the spin-up of the motor.
        /// </summary>
        /// <remarks>
        /// <para>
        /// "If the h Flag is not set and the MO signal is low when a command is received", the chip "forces MO to a logic 1
        /// and waits 6 revolutions before executing the command". With the motor running the command begins at once
        /// (WD177X-00 data sheet, 1986, pages 1-7 and 1-8; WD1772-02, pages 1-32 and 1-33; the charts for Type I and Type
        /// II, 1986, pages 1-7 and 1-9, with "wait 6 index pulses" before the steps, the E delay and the write protect
        /// check). BUSY is set during the wait. The sheet of 1984 has the two answers of h the wrong way round (pages 48,
        /// 49 and 51).
        /// </para>
        /// <para>
        /// The pulses are counted, so the wait has no end while none come: with no disk in the drive, unless
        /// <see cref="AllowEmptyDrivePresent"/> is set, or with a chip that is given no clock. Force Interrupt ends it. With
        /// <see cref="FdcTimingMode.Instant"/> the motor is at its speed at once.
        /// </para>
        /// <para>
        /// CHOICE: the count goes on when Force Interrupt ends the wait, and the spin-up bit comes on at its end. No
        /// document tells.
        /// </para>
        /// </remarks>
        /// <returns><see langword="true"/> when the command can begin.</returns>
        private bool StartMotor()
        {
            bool isSpinUpDisabled = (CommandRegister & 0b0000_1000) != 0;
            if (isSpinUpDisabled || _motorOn) return true;

            _motorOn = true;
            if (TimingMode == FdcTimingMode.Instant)
            {
                _spinUpPulsesLeft = 0;
                return true;
            }

            BeginCommand();
            _spinUpPulsesLeft = FloppyTiming.MotorSpinupIndexPulses;
            _isWaitingForSpinUp = true;
            StatusType1 = (CommandRegister & 0b1000_0000) == 0;
            StatusRegister = (byte)StatusForType1Commands.BUSY;
            if (StatusType1) StatusRegister = WithDriveBits(StatusRegister);
            return false;
        }

        // Restore is a Seek from track FFh to track 0 that ends at the track 0 signal.
        private int MoveHeadToTrack0(out bool isFound)
        {
            int pulses = 0;
            if (DriveAnswers && currentTrack == 0)
            {
                TrackRegister = 0;
                DataRegister = 0;
            }
            else
            {
                TrackRegister = 0xFF;
                DataRegister = 0;
                pulses = StepToDataRegister();
            }

            isFound = DriveAnswers && currentTrack == 0;
            return pulses;
        }

        private int StepToDataRegister()
        {
            int pulses = 0;
            while (TrackRegister != DataRegister)
            {
                currentStepDirection = DataRegister > TrackRegister ? StepDirectionIn : StepDirectionOut;
                CountTrack();
                if (!StepUnlessAtTrack0()) break;
                pulses++;
            }

            return pulses;
        }

        // "+1 to TR" and "-1 to TR".
        private void CountTrack()
        {
            TrackRegister = unchecked((byte)(TrackRegister + currentStepDirection));
        }

        // "Is head at track 0 and direction = 0?": then 0 goes to the track register and no pulse is given. A drive that
        // does not answer gets the pulse, but its head does not move.
        private bool StepUnlessAtTrack0()
        {
            if (DriveAnswers)
            {
                if (currentTrack == 0 && currentStepDirection == StepDirectionOut)
                {
                    TrackRegister = 0;
                    return false;
                }

                currentTrack = Math.Min(currentTrack + currentStepDirection, LastHeadPosition);
            }

            return true;
        }

        // The verify, and the end. V = 1 compares the track number of the ID fields that come by with the track
        // register; without a match in five turns the command ends with SEEK ERROR. The side is not looked at (WD279X data
        // sheet, page 120, "Exceptions").
        private void EndType1Command(int pulses, bool hasSeekError)
        {
            bool isSearchInVain = t1_verify_flag
                && !(IsTrackOnDisk(currentTrack, HeadSide) && TrackRegister == currentTrack);
            byte errors = hasSeekError || isSearchInVain ? (byte)StatusForType1Commands.SEEK_ERROR : (byte)0;

            CompleteType1Command(WithDriveBits(errors), pulses, t1_verify_flag);
            if (isSearchInVain && TimingMode == FdcTimingMode.Accurate) _intrqDueNs += s_searchNs;
        }

        #endregion Execute Type I commands

        #region Execute Type II commands

        /// <summary>
        /// Takes the flags of a Read Sector or Write Sector command apart (FD179X-02 data sheet, page 8, tables 1 and 2;
        /// WD279X, page 117; WD1770/1772, page 48).
        /// </summary>
        /// <remarks>
        /// Bits 3 and 1 depend on the chip:
        ///  - 1795 and 1797: L, which table gives the sector length, and U, the level of the side select output. L is
        ///    only kept: a sector here is as long as the sectors of the image.
        ///  - 1791 and 1793: S, the side to compare the ID field with, and C, whether to compare at all.
        ///  - WD1770 and WD1772: h, which leaves the motor as it is, and P, no write precompensation.
        /// </remarks>
        private void DecodeCommandType2Bits()
        {
            bool bit1 = (CommandRegister & 0b0000_0010) != 0;
            bool bit3 = (CommandRegister & 0b0000_1000) != 0;

            multiple_record_flag = (CommandRegister & 0b0001_0000) != 0;
            t2_flag_15ms_delay = (CommandRegister & 0b0000_0100) != 0;
            t2_data_address_mark = (CommandRegister & 0b0000_0001) != 0 ? FormatDeletedDataMark : FormatDataMark;
            t2_side_compare_flag = false;
            t2_sector_length_flag = false;

            if (HasSideSelectOutput)
            {
                t2_side_select = (byte)(bit1 ? 1 : 0);
                t2_sector_length_flag = bit3;
                SideSelectOutput = t2_side_select;
            }
            else if (HasSideCompare)
            {
                t2_side_select = (byte)(bit3 ? 1 : 0);
                t2_side_compare_flag = bit1;
            }
        }

        // The side the head reads: the one the board picks, or the one on the side select output.
        private byte HeadSide => hasExternalSideOnly ? externalSide : SideSelectOutput;

        // True when the disk has sectors on this track and side, so that ID fields come by.
        private bool IsTrackOnDisk(int track, int side) =>
            DrivePresent && insertedFloppy is not null && insertedFloppy.floppyReady
            && track < insertedFloppy.actualTracks && side <= insertedFloppy.actualSides;

        /// <summary>
        /// Whether the ID field the command looks for comes by under the head.
        /// </summary>
        /// <param name="usesSectorRegister">
        /// <see langword="true"/> for Read Sector and Write Sector, which look for an ID field with the track number of
        /// the track register, the number of the sector register and, when they compare it, the side (FD179X-02 data
        /// sheet, pages 10-12). The commands for a whole track and Read Address take what comes.
        /// </param>
        /// <returns><see langword="true"/> when it does.</returns>
        private bool ValidatePosition(bool usesSectorRegister = true)
        {
            if (!IsTrackOnDisk(currentTrack, currentFloppySide)) return false;
            if (!usesSectorRegister) return true;

            int index = SectorRegister - insertedFloppy.firstSectorId;
            return TrackRegister == currentTrack
                && index >= 0 && index < insertedFloppy.actualSectors
                && !(t2_side_compare_flag && t2_side_select != currentFloppySide)
                && calculateSectorStartOffset() + insertedFloppy.actualSectorSize <= insertedFloppy.fileSize;
        }

        /// <summary>
        /// The place of a sector in the image file: after the header come track 0 side 0, track 0 side 1, track 1 side 0
        /// and so on, each with its sectors in the order of their numbers.
        /// </summary>
        /// <param name="useActualSector">
        /// <see langword="true"/> for the sector in the sector register, <see langword="false"/> for the first one of
        /// the track.
        /// </param>
        /// <returns>The offset of its first byte.</returns>
        private int calculateSectorStartOffset(bool useActualSector = true)
        {
            int sector = useActualSector ? SectorRegister - insertedFloppy.firstSectorId : 0;
            int trackSide = currentTrack * (insertedFloppy.actualSides + 1) + currentFloppySide;
            return insertedFloppy.headerSize
                + (trackSide * insertedFloppy.actualSectors + sector) * insertedFloppy.actualSectorSize;
        }

        /// <summary>
        /// Begins a Type II or Type III command: flags, side, head, and the checks it can fail at.
        /// </summary>
        /// <remarks>
        /// A chip with a READY input does nothing when it is low but set NOT READY and /INTRQ (FD179X-02 data sheet,
        /// page 8 and the chart on page 11). A track or sector that does not come by in five turns gives RECORD NOT
        /// FOUND and /INTRQ (the same chart).
        /// </remarks>
        /// <param name="cmdType">2 or 3.</param>
        /// <param name="cmd">The command.</param>
        /// <returns><see langword="true"/> when the command runs, <see langword="false"/> when it has ended.</returns>
        private bool initCommand(byte cmdType, ExecutingCommand cmd)
        {
            BeginCommand();
            if (cmdType == 2) DecodeCommandType2Bits();
            else DecodeCommandType3Bits();

            currentFloppySide = HeadSide;
            if (HasReadyInput)
            {
                if (!IsReady)
                {
                    ScheduleCompletion((byte)StatusForType23Commands.NOT_READY,
                        FloppyTiming.ByteTransferNs(doubleDensityActivated));
                    return false;
                }
                _headLoaded = true;
            }

            if (!ValidatePosition(cmdType == 2))
            {
                EndWithoutSector();
                return false;
            }

            currentFloppyCommand = cmd;
            return true;
        }

        private void EndWithoutSector()
        {
            ScheduleCompletion((byte)StatusForType23Commands.RECORD_NOT_FOUND, s_searchNs);
        }

        /// <summary>
        /// Goes on with the next sector of a Read Sector with the m flag set.
        /// </summary>
        /// <remarks>
        /// The sector register counts up. When it goes past the last sector of the track the command ends with RECORD NOT
        /// FOUND (FD179X-02 data sheet, pages 11 and 12), after the search that every missing sector takes.
        /// </remarks>
        /// <returns>
        /// <see langword="true"/> when the chip has taken care of what comes next, a sector or the end.
        /// </returns>
        private bool LoadNextSector()
        {
            SectorRegister++;
            if (!ValidatePosition() || !LoadSectorForRead())
            {
                EndWithoutSector();
            }
            else if (TimingMode == FdcTimingMode.Accurate)
            {
                _drqPending = true;
                _drqDueNs = _nowNs + FirstReadByteNs;
            }
            else
            {
                SetDRQ();
            }

            return true;
        }

        /// <summary>
        /// Read Sector - Type II command
        /// </summary>
        private void ExecuteReadSector()
        {
            DebugCommand("II", "ExecuteReadSector");
            if (!initCommand(2, ExecutingCommand.ReadSector)) return;
            _lostData = false;

            // Instant: load the sector data from the mounted unit now. Accurate: the chip
            // reads the data field from the disk only after it has found the sector's ID
            // field, so the sector is taken from the image when its first byte is due
            // (ServicePending, LoadSectorForRead), with the head side selected at THAT
            // moment. A board may set its side line just after writing the command: the
            // NitrOS-9 CoCo boot module (boot_1773) writes READ SECTOR first and only then
            // sets the side bit in DSKREG. Copying the sector at the command write read
            // side 0 in place of side 1.
            if (TimingMode == FdcTimingMode.Accurate)
                _sectorLoadPending = true;
            else if (!LoadSectorForRead())
                return;

            // Read Sector starts streaming: hold BUSY while the data field is
            // transferred and raise /DRQ for the first byte. Status MUST NOT carry
            // stale Type I bits — bit 5 is HEAD_LOADED in Type I but RECORD_TYPE
            // (deleted data mark) in Type II, and a stray HEAD_LOADED makes the
            // BIOS think it hit a deleted sector and abort.
            //
            // CRITICAL: /INTRQ is NOT asserted here. On the real WD179x /INTRQ
            // fires ONLY at the END of the command — after the last data byte —
            // not at the start (FD179X data sheet, page 3: INTRQ is set at the
            // completion of any command). BUSY goes away at the same time. Asserting
            // it at the start fired a premature /NMI on the Dragon (DragonDOS wires
            // /INTRQ → NMI) and aborted the boot-sector read with ?BT ERROR.
            StatusRegister = (byte)StatusForType23Commands.BUSY;

            if (TimingMode == FdcTimingMode.Accurate)
            {
                // Pulse /DRQ once per byte at the data-transfer rate. The first byte's
                // /DRQ is scheduled one byte-time out; the guest detects it (DragonDOS
                // polls the PIA CB1 latch) then transfers each byte via the SYNC/DRQ
                // handshake (FD179X data sheet, pages 11-12: one DRQ per byte). Holding
                // /DRQ level-high instead would give only ONE CB1 edge and hang the
                // guest's SYNC loop after the first byte.
                _drqPending = true;
                _drqDueNs = _nowNs + FirstReadByteNs;
            }
            else
            {
                // Instant: the byte is ready immediately; a poller reads it at once
                // and continues draining the sector with no per-byte latency.
                SetDRQ(); // sets the DRQ status bit + drives the /DRQ line (→ FIRQ on Dragon)
            }
        }

        /// <summary>
        /// Copy the addressed sector (current track, side and sector register) from the
        /// mounted image into the transfer buffer.
        /// </summary>
        /// <returns>
        /// <see langword="false"/> when the sector lies outside the image: the status is
        /// then RECORD_NOT_FOUND and the command has ended.
        /// </returns>
        private bool LoadSectorForRead()
        {
            // Load the sector data from the mounted unit via the block-read callback.
            long offset = calculateSectorStartOffset();

            if (offset + insertedFloppy.actualSectorSize > insertedFloppy.fileSize)
            {
                StatusRegister = (byte)StatusForType23Commands.RECORD_NOT_FOUND;
                currentFloppyCommand = ExecutingCommand.NoActiveCommand;
                return false;
            }

            byte[] sectorBytes = insertedFloppy.ReadAt(offset, insertedFloppy.actualSectorSize);
            System.Array.Copy(sectorBytes, 0, sectorData, 0, insertedFloppy.actualSectorSize);
            dataPointer = 0;
            return true;
        }


        /// <summary>
        /// Write Sector - Type II command
        /// 
        /// </summary>
        private void ExecuteWriteSector()
        {
            DebugCommand("II", "ExecuteWriteSector");
            if (writeProtectActivated)
            {
                RefuseWriteProtected();
                return;
            }

            if (!initCommand(2, ExecutingCommand.WriteSector)) return;

            _isNextSectorByteAwaited = false;
            RequestSectorForWrite();
        }

        // Asks the host for the first byte of the sector in the sector register, which ValidatePosition has found.
        private void RequestSectorForWrite()
        {
            _writeOffset = calculateSectorStartOffset();
            dataPointer = 0;

            if (TimingMode == FdcTimingMode.Accurate)
            {
                // Hold BUSY and request the first byte via a scheduled /DRQ (matches
                // the read path). The writer detects it (PIA CB1) then feeds one byte
                // per /DRQ over the SYNC handshake.
                StatusRegister = (byte)StatusForType23Commands.BUSY;
                _drqPending = true;
                _drqDueNs = _nowNs + FloppyTiming.ByteTransferNs(doubleDensityActivated);
            }
            else
            {
                // Instant: byte requested immediately, no per-byte latency.
                StatusRegister = (byte)StatusForType23Commands.BUSY;
                SetDRQ();
            }
        }

        // The first byte of the second or a later sector of a Write Sector with the m flag is asked for and not there yet.
        private bool _isNextSectorByteAwaited;

        // When the chip gives up waiting for it.
        private long _nextSectorByteLimitNs;

        // From the last data byte of a sector to the look at the data register for the next one, in double density: two
        // CRC bytes and FFh; 24 bytes of gap, 12 zeros, three A1h, the mark, four bytes and two of CRC; then 2 bytes, the
        // request, and 9 bytes (WD1770/1772 data sheet, page 54, chart, and page 60, recommended format).
        private const int BytesToNextSectorWrite = 3 + 24 + 12 + 3 + 1 + 4 + 2 + 2 + 9;

        /// <summary>
        /// Goes on with the next sector of a Write Sector with the m flag set.
        /// </summary>
        /// <remarks>
        /// "+1 to sector reg", and back to the write protect check and the search for the ID field (FD179X-02 data sheet,
        /// charts on pages 11 and 12; WD1770/1772, pages 51 to 54). Past the last sector of the track the command ends
        /// with RECORD NOT FOUND, after the search that every missing sector takes (FD179X-02, page 12; WD279X, pages 121
        /// and 122; WD1770/1772, page 51). CHOICE: the next sector comes under the head at once, as with Read Sector; the
        /// images do not say how long the gap between two sectors is.
        /// </remarks>
        private void WriteNextSector()
        {
            _drqPending = false;
            SectorRegister++;
            if (writeProtectActivated)
            {
                RefuseWriteProtected();
            }
            else if (!ValidatePosition())
            {
                EndWithoutSector();
            }
            else
            {
                _isNextSectorByteAwaited = true;
                _nextSectorByteLimitNs = _nowNs + BytesToNextSectorWrite * FloppyTiming.ByteTransferNs(doubleDensityActivated);
                RequestSectorForWrite();
            }
        }

        // "Has DR been loaded by computer? No: INTRQ, reset BUSY, set LOST DATA" (FD179X-02 data sheet, page 12;
        // WD1770/1772, page 54). It is how the command ends for a host that has no more sectors and does not stop it with
        // Force Interrupt. CHOICE: only between two sectors. For the first one the host has all the time it wants, because
        // the time the disk takes to bring that sector is not modelled. A chip without a clock waits for ever.
        private void LoseNextSectorWrite()
        {
            StopCommand();
            if (DriveRequestInterrupt) ResetDRQ();
            StatusRegister = (byte)StatusForType23Commands.LOST_DATA;
            SetIntrq();
        }

        #endregion Execute Type II commands

        #region Execute Type III commands

        private void DecodeCommandType3Bits()
        {
            t2_flag_15ms_delay = ((CommandRegister & 0b00100) != 0);     // Bit 2 (E)

            // Read Address, Read Track and Write Track carry the U flag in bit 1 on the parts with a side select output,
            // the same as the Type II commands, so the side they work on is the one this command selects.
            if (HasSideSelectOutput)
            {
                t2_side_select = (byte)((CommandRegister & 0b00010) != 0 ? 1 : 0);
                SideSelectOutput = t2_side_select; // Update SSO
            }
        }

        /// <summary>
        /// True for the parts with a side select output (SSO): the FD1795, FD1797, WD2795 and WD2797.
        /// </summary>
        /// <remarks>
        /// On these parts bit 1 of a Type II or Type III command is the U flag, which sets SSO before the command runs. The
        /// WD279X is the FD179X with an internal data separator, and the WD2795/WD2797 keep the FD1795/FD1797 command bits
        /// (WD279X data sheet, command summary).
        /// </remarks>
        private bool HasSideSelectOutput =>
            chipType == ChipType.FD1795 || chipType == ChipType.FD1797 ||
            chipType == ChipType.WD2795 || chipType == ChipType.WD2797;

        /// <summary>
        /// True for the parts that compare the side number instead of driving a side output: the FD1791, FD1793, WD2791 and
        /// WD2793. Bit 1 of a Type II command is the C flag (compare on or off) and bit 3 the S flag (the side to compare).
        /// </summary>
        private bool HasSideCompare =>
            chipType == ChipType.FD1791 || chipType == ChipType.FD1793 ||
            chipType == ChipType.WD2791 || chipType == ChipType.WD2793;

        /// <summary>
        /// Read Address - Type III command
        /// </summary>
        private void ExecuteReadAddress()
        {
            DebugCommand("III", "ExecuteReadAddress");

            if (!initCommand(3, ExecutingCommand.ReadAddress)) return;

            // Return the ID field of the next sector under the head. We don't model exact
            // rotation, so step through the track's sectors round-robin: a loader scanning
            // all IDs sees each one over successive Read Address commands.
            int sectorCount = insertedFloppy.actualSectors > 0 ? insertedFloppy.actualSectors : 1;
            int idSector = insertedFloppy.firstSectorId + (_readAddrCursor % sectorCount);
            _readAddrCursor++;

            byte track = (byte)currentTrack;
            byte side = currentFloppySide;
            byte sizeCode = MapSectorSizeToType(insertedFloppy.actualSectorSize);

            // The address-field CRC covers the 3xA1 sync + the IDAM (0xFE) + the 4 ID bytes.
            ushort crc = ComputeIdCrc(0xFE, track, side, (byte)idSector, sizeCode);

            _idField[0] = track;
            _idField[1] = side;
            _idField[2] = (byte)idSector;
            _idField[3] = sizeCode;
            _idField[4] = (byte)(crc >> 8);
            _idField[5] = (byte)(crc & 0xFF);

            // The real WD177x copies the ID's TRACK byte into the Sector Register during
            // Read Address (WD1770/1772 data sheet, page 55).
            SectorRegister = track;

            dataPointer = 0;
            StatusRegister = (byte)StatusForType23Commands.BUSY;
            if (PacesReadAddress)
            {
                // The wait for the next ID field to come under the head is not modelled.
                _lostData = false;
                _drqPending = true;
                _drqDueNs = _nowNs + FloppyTiming.ByteTransferNs(doubleDensityActivated);
                return;
            }
            SetDRQ();
        }

        /// <summary>
        /// Read Track - Type III command. Gives all bytes from one index pulse to the next: gaps,
        /// sync bytes, marks, address fields, data and checksums (see <see cref="BuildRawTrack"/>).
        /// </summary>
        private void ExecuteReadTrack()
        {
            DebugCommand("III", "ExecuteReadTrack");

            if (!initCommand(3, ExecutingCommand.ReadTrack)) return;

            BuildRawTrack();
            dataPointer = 0;
            StatusRegister = (byte)StatusForType23Commands.BUSY;
            SetDRQ();
        }

        // The bytes of a double-density track (WD177x data sheet, "Write Track" and "Control bytes for
        // initialization").
        private const byte TrackGapByte = 0x4E;
        private const byte TrackSyncZero = 0x00;
        private const byte TrackSyncMark = 0xA1;
        private const byte TrackIdMark = 0xFE;
        private const byte TrackDataMark = 0xFB;

        // Between the ID field and the data mark: the controller counts these bytes when it writes a sector, so
        // they are the same in every format (WD177x data sheet, "Write Sector").
        private const int TrackGapAfterId = 22;
        private const int TrackZerosBeforeData = 12;
        private const int TrackMarkSyncs = 3;

        // Everything of a sector but its data, the zeros before its ID field and the gap after its data: sync,
        // mark, four bytes and checksum; the gap above; sync, mark and checksum.
        private const int TrackSectorOverhead =
            TrackMarkSyncs + 1 + 4 + 2 + TrackGapAfterId + TrackZerosBeforeData + TrackMarkSyncs + 1 + 2;

        // The gaps that formats leave free: bytes at the start of the track, zeros before each ID field, bytes
        // after each data field. The first row is the format of the Atari ST ("Atari ST Internals", listing of the
        // format routine), 9 or 10 sectors of 512 bytes. The others are for tracks with more on them, all from
        // J.-L. Guérin, "Floppy disk software": 18 of 256 bytes, 29 of 128 and 11 of 512.
        private static readonly byte[] TrackGapSets =
        {
            60, 12, 40,
            42, 11, 26,
            40, 10, 25,
            10, 3, 1,
        };

        /// <summary>
        /// Makes the bytes that Read Track gives for the track under the head, from one index pulse to the next.
        /// </summary>
        /// <remarks>
        /// A sector image has the data only, so the rest is put together in the ordinary double-density layout:
        ///  - a gap of 4Eh at the start;
        ///  - for each sector zeros, three A1h, FEh, track, side, sector, size code and checksum, 22 bytes 4Eh,
        ///    12 zeros, three A1h, FBh, the data, their checksum and a gap of 4Eh;
        ///  - 4Eh up to the index pulse.
        /// There is no index mark: the controller does not need it, and the ST does not write it. The sectors
        /// stand in the order of their numbers. The gaps are the widest known ones that fit in one turn. A track
        /// that holds more than 6250 bytes was written at twice the speed (high density) or four times. A sector
        /// that lies past the end of the image is left out.
        /// The controller also takes a pattern inside the data for a sync mark and then shifts the bytes behind
        /// it; the bytes here are never shifted.
        /// </remarks>
        private void BuildRawTrack()
        {
            int sectors = insertedFloppy.actualSectors;
            int size = insertedFloppy.actualSectorSize;
            FindTrackLayout(sectors, size, out int length, out int gapSet);
            if (_rawTrack.Length < length) _rawTrack = new byte[length];
            _rawTrackLen = length;

            byte track = (byte)currentTrack;
            byte side = currentFloppySide;
            byte sizeCode = MapSectorSizeToType(size);
            long offset = calculateSectorStartOffset(false);
            int at = PutTrackBytes(0, TrackGapByte, TrackGapSets[gapSet]);
            for (int i = 0; i < sectors && offset + size <= insertedFloppy.fileSize; i++, offset += size)
            {
                byte id = (byte)(insertedFloppy.firstSectorId + i);
                at = PutTrackBytes(at, TrackSyncZero, TrackGapSets[gapSet + 1]);
                at = PutTrackBytes(at, TrackSyncMark, TrackMarkSyncs);
                _rawTrack[at++] = TrackIdMark;
                _rawTrack[at++] = track;
                _rawTrack[at++] = side;
                _rawTrack[at++] = id;
                _rawTrack[at++] = sizeCode;
                at = PutTrackChecksum(at, ComputeIdCrc(TrackIdMark, track, side, id, sizeCode));

                at = PutTrackBytes(at, TrackGapByte, TrackGapAfterId);
                at = PutTrackBytes(at, TrackSyncZero, TrackZerosBeforeData);
                at = PutTrackBytes(at, TrackSyncMark, TrackMarkSyncs);
                _rawTrack[at++] = TrackDataMark;
                byte[] data = insertedFloppy.ReadAt(offset, size);
                Array.Copy(data, 0, _rawTrack, at, size);
                at = PutTrackChecksum(at + size, ComputeDataCrc(data, size));
                at = PutTrackBytes(at, TrackGapByte, TrackGapSets[gapSet + 2]);
            }
            PutTrackBytes(at, TrackGapByte, length - at);
        }

        /// <summary>
        /// Finds the length of a track and the gaps with which its sectors fit in it.
        /// </summary>
        /// <param name="sectors">Sectors on the track.</param>
        /// <param name="size">Data bytes in a sector.</param>
        /// <param name="length">Bytes on one turn.</param>
        /// <param name="gapSet">Where the gaps start in <see cref="TrackGapSets"/>.</param>
        private static void FindTrackLayout(int sectors, int size, out int length, out int gapSet)
        {
            for (length = FloppyTiming.TrackBytesStandardDD; ; length *= 2)
            {
                for (gapSet = 0; gapSet < TrackGapSets.Length; gapSet += 3)
                {
                    int perSector = TrackGapSets[gapSet + 1] + TrackSectorOverhead + size + TrackGapSets[gapSet + 2];
                    if (TrackGapSets[gapSet] + (long)sectors * perSector <= length) return;
                }
            }
        }

        // Puts the same byte a number of times on the track and gives the place behind it.
        private int PutTrackBytes(int at, byte value, int count)
        {
            _rawTrack.AsSpan(at, count).Fill(value);
            return at + count;
        }

        // The checksum stands on the disk with its high byte first.
        private int PutTrackChecksum(int at, ushort crc)
        {
            _rawTrack[at] = (byte)(crc >> 8);
            _rawTrack[at + 1] = (byte)crc;
            return at + 2;
        }

        /// <summary>
        /// CRC-16-CCITT (poly 0x1021, seed 0xFFFF, MSB-first, no reflection / final XOR) of
        /// a floppy address field: the 3x0xA1 sync, the mark byte, then the four ID bytes.
        /// </summary>
        /// <param name="mark">The mark byte (0xFE for an IDAM address field).</param>
        /// <param name="track">ID track byte.</param>
        /// <param name="side">ID side byte.</param>
        /// <param name="sector">ID sector byte.</param>
        /// <param name="sizeCode">ID size-code byte.</param>
        /// <returns>The 16-bit CRC.</returns>
        private static ushort ComputeIdCrc(byte mark, byte track, byte side, byte sector, byte sizeCode)
        {
            ushort crc = 0xFFFF;
            crc = Crc16AddByte(crc, 0xA1);
            crc = Crc16AddByte(crc, 0xA1);
            crc = Crc16AddByte(crc, 0xA1);
            crc = Crc16AddByte(crc, mark);
            crc = Crc16AddByte(crc, track);
            crc = Crc16AddByte(crc, side);
            crc = Crc16AddByte(crc, sector);
            crc = Crc16AddByte(crc, sizeCode);
            return crc;
        }

        /// <summary>
        /// CRC-16-CCITT of a data field: the 3x0xA1 sync, the DAM (0xFB), then the sector
        /// data bytes.
        /// </summary>
        /// <param name="data">Sector data bytes.</param>
        /// <param name="length">Number of data bytes to include.</param>
        /// <returns>The 16-bit CRC.</returns>
        private static ushort ComputeDataCrc(byte[] data, int length)
        {
            ushort crc = 0xFFFF;
            crc = Crc16AddByte(crc, 0xA1);
            crc = Crc16AddByte(crc, 0xA1);
            crc = Crc16AddByte(crc, 0xA1);
            crc = Crc16AddByte(crc, 0xFB);
            for (int i = 0; i < length; i++) crc = Crc16AddByte(crc, data[i]);
            return crc;
        }

        /// <summary>Fold one byte into a CRC-16-CCITT (poly 0x1021), MSB-first.</summary>
        /// <param name="crc">Running CRC.</param>
        /// <param name="b">Byte to add.</param>
        /// <returns>The updated CRC.</returns>
        private static ushort Crc16AddByte(ushort crc, byte b)
        {
            crc ^= (ushort)(b << 8);
            for (int i = 0; i < 8; i++)
                crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ 0x1021) : (ushort)(crc << 1);
            return crc;
        }

        /// <summary>
        /// Write Track - Type III command
        /// </summary>
        private void ExecuteWriteTrack()
        {

            DebugCommand("III", "ExecuteWriteTrack");

            if (writeProtectActivated)
            {
                RefuseWriteProtected();
                return;
            }

            if (!initCommand(3, ExecutingCommand.WriteTrack)) return;

            StartFormatStream();
        }
        /// <summary>
        /// Ends a write command on a write protected disk: status WRITE PROTECT and /INTRQ, a
        /// byte time after the command (Accurate timing), with BUSY reading 1 until then.
        /// </summary>
        /// <remarks>
        /// The chip sets BUSY when it takes the command and only then samples the write
        /// protect input (WD177x data sheet, Type II flow: "is WPRT = 0 ... INTRQ, reset
        /// BUSY, set WRITE PROTECT"). A host that polls BUSY to see the command start (the
        /// Commodore 1581 ROM) would wait for ever on a status that never showed BUSY. How
        /// long the real chip takes for this is not in the data sheet; one byte time is our
        /// choice.
        /// </remarks>
        private void RefuseWriteProtected()
        {
            ScheduleCompletion((byte)StatusForType23Commands.WRITE_PROTECTED,
                FloppyTiming.ByteTransferNs(doubleDensityActivated));
        }

        // ── Write Track ──────────────

        /// <summary>
        /// Starts Write Track, which takes the byte stream of one turn of the disk and stores the sectors it
        /// describes in the image: BUSY, and a request for the first byte.
        /// </summary>
        /// <remarks>
        /// What is taken from the stream, byte values as the host writes them to the data
        /// register (WD177x data sheet, "Control bytes for initialization", MFM column):
        ///  - 0xF5 writes the A1 sync byte and presets the CRC; 0xF7 writes the two CRC
        ///    bytes; 0xFE is the ID address mark; 0xFB and 0xF8 are the data address marks.
        ///  - An ID field counts when it is: three or more 0xF5, 0xFE, four bytes (track,
        ///    side, sector, size code), 0xF7.
        ///  - A data field counts when it follows such an ID field and is: three or more
        ///    0xF5, 0xFB or 0xF8, then 128, 256, 512 or 1024 bytes as the size code says,
        ///    then 0xF7.
        /// In single density (FM) there are no sync bytes: 0xFE, 0xFB and 0xF8 are marks by themselves (FD179X
        /// data sheet, page 14, "Control bytes for initialization", FM column).
        /// A sector image has no room for ID fields, so a sector is stored only when the
        /// image's fixed layout has its place: the ID track is the track under the head, the
        /// sector number is one the image has, and the size is the image's sector size. The
        /// side byte of the ID field is not stored and not checked (the image side is the
        /// side the head is on). Every other sector is dropped and counted in
        /// <see cref="LastFormatSectorsDropped"/>; a sector of the image that the stream does
        /// not name keeps its old bytes, because the image cannot say "this sector is not
        /// there". Gaps, the index mark and the data mark type (0xF8 deleted) are not stored.
        ///
        /// The real chip waits for the index pulse before it writes and stops at the next
        /// one. The wait for the first index pulse (up to one turn) is not modelled: the
        /// stream starts at once and lasts one turn, <see cref="FormatTrackCells"/> byte cells.
        /// </remarks>
        private void StartFormatStream()
        {
            if (_formatStream.Length < FloppyTiming.TrackBytesStandardDD)
            {
                _formatStream = new byte[FloppyTiming.TrackBytesStandardDD];
            }
            _formatStreamLength = 0;
            _formatCells = 0;
            _formatDoubleDensity = doubleDensityActivated;
            LastFormatSectorsStored = 0;
            LastFormatSectorsDropped = 0;
            StatusRegister = (byte)StatusForType23Commands.BUSY;
            RequestFormatStreamByte(1);
        }

        /// <summary>Sectors the last Write Track stored in the image.</summary>
        internal int LastFormatSectorsStored { get; private set; }

        /// <summary>Sectors the last Write Track described but the image has no place for.</summary>
        internal int LastFormatSectorsDropped { get; private set; }

        /// <summary>See <see cref="WD17XXFDC.LosesBytesNotTaken"/>.</summary>
        internal bool LosesBytesNotTaken;

        // The Read Sector in progress has lost a byte.
        private bool _lostData;

        // From the Read Sector command to the first byte: at the least the ID field (three A1h, the mark, four
        // bytes, CRC) and the gap up to the data mark (22 and 12 bytes, three A1h, the mark) go by. The wait
        // for the sector to come round is not modelled. A chip that waits for its host needs only one byte.
        private long FirstReadByteNs =>
            (LosesBytesNotTaken ? 48 : 1) * FloppyTiming.ByteTransferNs(doubleDensityActivated);

        // The next byte of the data field is in the chip and the host has not taken the one before: "that
        // character is lost and the Lost Data Status bit is set" (FD179X data sheet, page 12).
        private void LoseReadByte()
        {
            _lostData = true;
            StatusRegister |= (byte)StatusForType23Commands.LOST_DATA;
            ReadDataRegister();
        }

        // Read Address gives its bytes at the speed of the disk on a chip that does not wait for its host;
        // on the others they are all there at once.
        private bool PacesReadAddress => LosesBytesNotTaken && TimingMode == FdcTimingMode.Accurate;

        // Drops /DRQ and has the next byte of a read ready a byte time later. A disk that does not wait for the
        // host has it ready a byte time after this one was, not after the host took it.
        private void RequestNextReadByte()
        {
            ResetDRQ();
            _drqPending = true;
            _drqDueNs = (LosesBytesNotTaken ? _drqDueNs : _nowNs) + FloppyTiming.ByteTransferNs(doubleDensityActivated);
        }

        // Ends a read after its last byte. /INTRQ comes one byte time later, so that a guest that waits for the
        // next byte with SYNC blocks first and is then broken by the NMI (rather than a same-cycle race).
        private void EndTimedRead()
        {
            _drqPending = false;
            _pendingFinalStatus = _lostData ? (byte)StatusForType23Commands.LOST_DATA : (byte)0;
            _intrqDueNs = _nowNs + FloppyTiming.ByteTransferNs(doubleDensityActivated);
            _intrqPending = true;
            currentFloppyCommand = ExecutingCommand.NoActiveCommand;
        }

        // The bytes the host wrote to the data register during the Write Track in progress.
        private byte[] _formatStream = Array.Empty<byte>();
        private int _formatStreamLength;

        // Byte cells of the track used so far. 0xF7 fills two cells (two CRC bytes).
        private int _formatCells;

        // The /DDEN pin when the Write Track began.
        private bool _formatDoubleDensity;

        // One turn of the disk: in single density a byte takes twice the time, so half as many fit.
        private int FormatTrackCells =>
            _formatDoubleDensity ? FloppyTiming.TrackBytesStandardDD : FloppyTiming.TrackBytesStandardDD / 2;

        private const byte FormatSyncByte = 0xF5;
        private const byte FormatCrcByte = 0xF7;
        private const byte FormatIdMark = 0xFE;
        private const byte FormatDataMark = 0xFB;
        private const byte FormatDeletedDataMark = 0xF8;
        private const int FormatSyncBytesNeeded = 3;

        // Asks the host for the next byte of the track, the given number of byte cells from now.
        private void RequestFormatStreamByte(int cells)
        {
            if (TimingMode == FdcTimingMode.Accurate)
            {
                _drqPending = true;
                _drqDueNs = _nowNs + cells * FloppyTiming.ByteTransferNs(doubleDensityActivated);
            }
            else
            {
                SetDRQ();
            }
        }

        // One byte of the Write Track stream from the host. When the turn of the disk is
        // full, the stream is decoded and the command ends.
        private void TakeFormatStreamByte(byte value)
        {
            int cells = value == FormatCrcByte ? 2 : 1;
            if (_formatStreamLength < _formatStream.Length)
            {
                _formatStream[_formatStreamLength++] = value;
            }
            _formatCells += cells;

            if (_formatCells < FormatTrackCells)
            {
                RequestFormatStreamByte(cells);
                return;
            }

            StoreFormatStreamSectors();
            currentFloppyCommand = ExecutingCommand.NoActiveCommand;
            _drqPending = false;
            if (TimingMode == FdcTimingMode.Accurate)
            {
                // BUSY stays set for the last byte's cells, then /INTRQ (as Write Sector does).
                _pendingFinalStatus = 0x00;
                _intrqDueNs = _nowNs + cells * FloppyTiming.ByteTransferNs(doubleDensityActivated);
                _intrqPending = true;
            }
            else
            {
                StatusRegister = 0x00;
                SetIntrq();
            }
        }

        // Finds the sectors in the collected stream (see StartFormatStream for the
        // rules) and writes the ones the image has a place for.
        private void StoreFormatStreamSectors()
        {
            int syncRun = 0;
            bool haveId = false;
            byte idTrack = 0;
            byte idSector = 0;
            byte idSizeCode = 0;

            int i = 0;
            while (i < _formatStreamLength)
            {
                byte value = _formatStream[i];
                if (_formatDoubleDensity && value == FormatSyncByte)
                {
                    syncRun++;
                    i++;
                    continue;
                }

                bool markHere = !_formatDoubleDensity || syncRun >= FormatSyncBytesNeeded;
                syncRun = 0;

                if (markHere && value == FormatIdMark)
                {
                    // ID field: track, side, sector, size code, then the CRC byte.
                    haveId = false;
                    if (i + 5 < _formatStreamLength && _formatStream[i + 5] == FormatCrcByte)
                    {
                        idTrack = _formatStream[i + 1];
                        idSector = _formatStream[i + 3];
                        idSizeCode = _formatStream[i + 4];
                        haveId = true;
                        i += 6;
                        continue;
                    }
                    i++;
                    continue;
                }

                if (markHere && haveId && (value == FormatDataMark || value == FormatDeletedDataMark))
                {
                    haveId = false;
                    int size = 128 << (idSizeCode & 0x03);
                    int dataStart = i + 1;
                    if (dataStart + size < _formatStreamLength && _formatStream[dataStart + size] == FormatCrcByte)
                    {
                        StoreFormatSector(idTrack, idSector, size, dataStart);
                        i = dataStart + size + 1;
                        continue;
                    }
                    // A data field that is cut off or has no CRC cannot be read back.
                    LastFormatSectorsDropped++;
                }

                i++;
            }
        }

        // Writes one sector of the decoded stream to the image, or counts it as dropped when
        // the image's layout has no place for it.
        private void StoreFormatSector(byte idTrack, byte idSector, int size, int dataStart)
        {
            int sectorIndex = idSector - insertedFloppy.firstSectorId;
            if (idTrack != currentTrack
                || size != insertedFloppy.actualSectorSize
                || sectorIndex < 0
                || sectorIndex >= insertedFloppy.actualSectors)
            {
                LastFormatSectorsDropped++;
                return;
            }

            long offset = calculateSectorStartOffset(false) + (long)sectorIndex * size;
            if (offset + size > insertedFloppy.fileSize)
            {
                LastFormatSectorsDropped++;
                return;
            }

            byte[] sector = new byte[size];
            Array.Copy(_formatStream, dataStart, sector, 0, size);
            insertedFloppy.WriteAt(offset, sector);
            LastFormatSectorsStored++;
        }

        #endregion Execute Type III commands

        #region Execute Type IV commands

        /// <summary>
        /// FORCE INTERRUPT
        /// This command can be loaded into the command register at any time. If there is a current command under execution (Busy Status Bit set),
        /// the command will be terminated and an interrupt will be generated when the condition specified in the I0 through the I3 field is detected
        /// </summary>
        /// <remarks>
        /// <para>
        /// FD179X-02 data sheet, page 16; WD279X, pages 125 and 126; WD1770/1772, page 58:
        /// </para>
        /// <para>
        ///  - With a command running only BUSY goes away and the other status bits stay. With none the status becomes that
        ///    of a Type I command.
        ///  - I0 (bit 0) is the READY input going high, I1 (bit 1) going low, I2 (bit 2) every index pulse, I3 (bit 3) at
        ///    once. More than one may be set. The WD1770 and WD1772 do not look at I0 and I1.
        ///  - With I3 set /INTRQ stays up through status reads and commands. Only a Force Interrupt with no bit set (D0h)
        ///    lets the next status read or command clear it.
        /// </para>
        /// <para>
        /// No document tells how long a condition lasts. CHOICE: until the next Force Interrupt.
        /// </para>
        /// </remarks>
        private void ExecuteForceInterrupt()
        {
            DebugCommand("IV", "ExecuteForceInterrupt");

            bool isCommandRunning = (StatusRegister & (byte)StatusForType1Commands.BUSY) != 0;
            StopCommand();

            // Loading the command register clears /INTRQ, but not the one of I3.
            if (InterruptRequest && !IrqImmediateInterrupt) ResetIntrq();

            int conditions = CommandRegister & 0x0F;
            SetInterruptConditions(HasReadyInput ? conditions : conditions & ~0b0011, IrqImmediateInterrupt && conditions != 0);

            if (isCommandRunning)
            {
                StatusRegister = (byte)(StatusRegister & ~(int)StatusForType1Commands.BUSY);
            }
            else
            {
                StatusType1 = true;
                StatusRegister = WithDriveBits(0);
            }

            if ((conditions & 0b1000) != 0) SetIntrq();
        }

        private void SetInterruptConditions(int conditions, bool keepsImmediate = false)
        {
            IrqNotReadyToReady = (conditions & 0b0001) != 0;
            IrqReadyToNotReady = (conditions & 0b0010) != 0;
            IrqIndexPulse = (conditions & 0b0100) != 0;
            IrqImmediateInterrupt = (conditions & 0b1000) != 0 || keepsImmediate;
        }

        // Forgets the running command and all that it still had to do. The lines and the status stay.
        private void StopCommand()
        {
            currentFloppyCommand = ExecutingCommand.NoActiveCommand;
            _intrqPending = false;
            _drqPending = false;
            _sectorLoadPending = false;
            _isNextSectorByteAwaited = false;
            _isWaitingForSpinUp = false;
        }

        #endregion Execute Type IV commands

        #region Status

        /// <summary>
        /// Brings the status of a Type I command up to date for a read of the status register.
        /// </summary>
        internal void UpdateStatusRegister()
        {
            if (_nowNs == _lastStatusReadNowNs) TurnDisk(TurnPerStatusReadNs);
            _lastStatusReadNowNs = _nowNs;
            StatusRegister = WithDriveBits(StatusRegister);
        }

        /// <summary>
        /// Puts the levels of the pins as they are now in the status of a Type I command.
        /// </summary>
        /// <remarks>
        /// Bits 6, 2 and 1 are inverted copies of the write protect, track 0 and index inputs. On the FD179X and WD279X
        /// bit 7 is the inverted READY input and bit 5 the head, loaded and engaged (FD179X-02 data sheet, page 23;
        /// WD279X, page 131). On the WD1770 and WD1772 bit 7 is the motor output, and bit 5 says that the spin-up of six
        /// turns has ended (page 60). CHOICE: bit 5 goes away with the motor; no document tells. Bits 4, 3 and 0 are the
        /// command's own. CHOICE: with no disk in the drive write protect reads 0.
        /// </remarks>
        /// <param name="status">The status, of which bits 4, 3 and 0 are kept.</param>
        /// <returns>The status with the bits of the drive.</returns>
        internal byte WithDriveBits(byte status)
        {
            int bits = status & (int)(StatusForType1Commands.SEEK_ERROR | StatusForType1Commands.CRC_ERROR | StatusForType1Commands.BUSY);

            if (HasReadyInput)
            {
                if (!IsReady) bits |= (int)StatusForType1Commands.NOT_READY;
                if (_headLoaded) bits |= (int)StatusForType1Commands.HEAD_LOADED;
            }
            else
            {
                if (_motorOn) bits |= MotorOnBit;
                if (_motorOn && _spinUpPulsesLeft == 0) bits |= SpinUpDoneBit;
            }

            if (DriveAnswers)
            {
                if (writeProtectActivated) bits |= (int)StatusForType1Commands.PROTECTED;
                if (currentTrack == 0) bits |= (int)StatusForType1Commands.TRACK_00;
                if (_indexPhaseNs < FloppyTiming.IndexPulseWidthNs) bits |= (int)StatusForType1Commands.INDEX;
            }

            return (byte)bits;
        }

        // Bits 7 and 5 of the WD1770 and WD1772 (data sheet, page 60).
        private const int MotorOnBit = 0x80;
        private const int SpinUpDoneBit = 0x20;

        /// <summary>
        /// The sector length byte of an ID field: 0 for 128 bytes, 1 for 256, 2 for 512 and 3 for 1024 (FD179X-02 data
        /// sheet, page 11, "Sector Length Table").
        /// </summary>
        /// <param name="sectorSize">Bytes in a sector.</param>
        /// <returns>The code.</returns>
        internal byte MapSectorSizeToType(int sectorSize)
        {
            byte code = 0;
            while (code < 3 && (128 << code) < sectorSize) code++;
            return code;
        }

        #endregion Status
    }
}
