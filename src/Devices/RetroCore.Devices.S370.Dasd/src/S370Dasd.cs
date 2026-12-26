//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Buses.S370Channel;
using RetroCore.CPU.S370;
using RetroIO.Storage.Ckd;

namespace RetroCore.Devices.S370.Dasd
{
    /// <summary>
    /// Gives the machine time in nanoseconds, the same clock the channel subsystem's scheduler ticks carry.
    /// </summary>
    /// <returns>Machine time in nanoseconds.</returns>
    public delegate long S370DasdClock();

    /// <summary>
    /// One IBM count-key-data disk drive on its storage control, as one device on an S/370 channel.
    /// </summary>
    /// <remarks>
    /// <para><b>Sources.</b> Commands, status, file mask, multitrack, end of file, rotational
    /// position sensing and sense: IBM 3830/3330 Reference Manual GA26-1592-5 ("Channel
    /// Commands" pages 19-60, "Standard Features" pages 66-71, "Sense Data" pages 86-91), and
    /// IBM 3880 Storage Control Description GA26-1661-9 (chapter 4, chapter 5 page 5-9,
    /// chapters 9 and 12 for 3350 and 3380 sense). Times: see <see cref="S370DasdProfile"/>.</para>
    /// <para><b>Rotation.</b> The disk turns all the time: angle 0 (index) is at every whole
    /// multiple of <see cref="S370DasdProfile.RevolutionNanoseconds"/> of machine time. Every
    /// record has an angular start from the manual's layout formula. A command waits until the
    /// area it needs passes the head, and its ending status comes that much later. The device
    /// keeps its orientation (which area it read last), so a Read Data chained to a Search ID
    /// reads that record's data, and a Search with TIC *-8 steps record by record, as the
    /// manuals describe. When the channel chains a command later than the gap after the last
    /// area, the area is taken one revolution later (the storage control's command retry,
    /// GA26-1592-5 page 72 item 5), with the same result.</para>
    /// <para><b>Timing modes.</b> <see cref="InstantTiming"/> false (real): every command, seek,
    /// erase and arm motion takes the drive's real time in machine time, as above. True (instant):
    /// the same model runs unchanged, the disk's angle, orientation, index points and arm included,
    /// but the disk keeps its own time, which runs ahead of machine time by what the commands took
    /// (<see cref="Now"/>). Every command then ends after zero machine time, a seek's device end and
    /// the end of an erase come at the next scheduler tick, and the status bytes and their order are
    /// those of real mode. A busy that real mode presents because a seek or erase has not ended yet
    /// does not happen: it has ended. Between commands the disk turns with machine time in both modes.</para>
    /// <para><b>Chain boundaries.</b> The file mask, "one Set File Mask per chain", the write
    /// prerequisites and the no-record-found index count all belong to one channel program. The
    /// channel interface (<see cref="IS370Device"/>) does not tell a device when a chain ends,
    /// so the channel must call <see cref="ChainEnded"/>; until the channel subsystem does,
    /// that state carries over from one chain to the next. This is an open defect of the
    /// channel interface, not modeled here by guessing.</para>
    /// <para><b>Status on its own.</b> The drive is an <see cref="IS370SignalingDevice"/> and an
    /// <see cref="ISchedulableDevice"/>: the machine must clock it on its scheduler. A 3830 Seek
    /// and every Recalibrate end with channel end at once and device end when the arm arrives
    /// (GA26-1592-5 pages 14, 23, 24; GA26-1661-9 page 4-4). A 3880 Seek ends with channel end
    /// and device end and moves the arm with the next command that needs the track or after
    /// the chain (GA26-1661-9 page 4-6). Mounting raises the not-ready-to-ready status. A new
    /// chain during the erase after a format write gets control unit busy, then control unit
    /// end (GA26-1592-5 page 19).</para>
    /// <para><b>Not modeled yet</b> (throws <see cref="NotSupportedException"/>): one thing, writing
    /// a count whose own cylinder number is 32768 or more on a drive with record overflow.
    /// Record overflow (3330, 3340, 3350, 2311, 2314) is built: the image format keeps the segment
    /// flag as the top bit of the count's cylinder (<see cref="S370DasdTrack.IsOverflowSegment"/>),
    /// so such a count cannot be told from a segment. The 3990 Sense,
    /// Sense ID and Read Device Characteristics follow the StorageTek 9500 SVA Reference
    /// MP4005C, a 3990-3 compatible control unit's manual (IBM's GA32-0099 was not found). Device Reserve
    /// and Release give command reject on a 3830, as for a storage control without the two-channel switch
    /// (GA26-1592-5 pages 51-52).</para>
    /// </remarks>
    public sealed partial class S370Dasd : IS370Device, IS370ChainAwareDevice, IS370SignalingDevice, IS370ResettableDevice, IWakeableDevice
    {
        // The scheduler's wake and this device's scheduler clock (null and 0 until registered).
        private DeviceWake? _wake;
        private double _clockHz;

        private readonly S370DasdProfile _profile;
        private readonly S370DasdClock _clock;
        // 32 bytes: the 3990 transfers 32, the 3830 and 3880 the first 24 (see S370DasdProfile.SenseLength).
        private readonly byte[] _sense = new byte[32];
        private CkdImage? _image;
        private S370DasdTrack? _track;
        private int _cylinder;
        private int _head;
        private bool _lastSeekReverse;

        // Orientation: which area of which record passed the head last.
        private Orientation _orient;
        private int _orientRecord;
        private long _headTime;

        // Instant timing: true = commands cost no machine time (see InstantTiming). _diskAhead is
        // how far the disk's own time (Now) runs ahead of machine time: the sum of what the
        // commands, seeks and erases took since instant timing began. Always 0 in real timing
        // until it is switched on; switching back keeps it, so the disk's angle does not jump.
        private bool _instantTiming;
        private long _diskAhead;

        // Chain state (see ChainEnded).
        private byte _fileMask;
        private bool _fileMaskSet;
        private int _indexCount;
        private bool _anchorIdEqual;
        private bool _anchorKeyEqual;
        private bool _anchorHaEqual;
        private bool _anchorFormat;

        // GA26-1661-9 page 4-81: Write Special CKD "may not be chained from a search command that
        // operated on an overflow record segment" (3880).
        private bool _anchorOnOverflowSegment;
        private bool _formatWritten;

        // Rotational position sensing.
        private int _setSector = -1;
        private int _lastRecordCell = -1;

        // Status the drive raises on its own (device end after a seek, on becoming ready,
        // control unit end after a short busy), and where it reports it.
        private IS370DeviceSignals? _signals;
        private S370UnitStatus _pending;

        // 3830 seeks and every Recalibrate: channel end came, device end is due at this machine
        // time (long.MaxValue = none). The drive is busy until then.
        private long _deviceEndAt = long.MaxValue;

        // 3880 Seek / Seek Cylinder: the address is saved and the motion starts later
        // (GA26-1661-9 page 4-6). -1 = no saved seek.
        private int _deferredCylinder = -1;
        private int _deferredHead;

        // 3880: the motion started after the chain ended; busy to a command until then, and
        // device end afterwards only when busy was presented (GA26-1661-9 pages 4-6, 2-9).
        private long _armFreeAt = long.MaxValue;
        private bool _busyPresented;

        // The erase of the rest of the track after a format write that ended a chain
        // (GA26-1592-5 page 19): until index comes round a new chain gets control unit busy,
        // and control unit end follows at the end of the track.
        private long _eraseEndsAt = long.MaxValue;
        private bool _controlUnitBusyPresented;
        private bool _chainOpen;

        // Space Count (GA26-1592-5 page 27): key and data length given by the program for
        // the next Read Key and Data / Read Data (-1 = none).
        private int _spaceKeyLength = -1;
        private int _spaceDataLength;

        // Usage statistics for Read and Reset Buffered Log (GA26-1592-5 page 73, Figure 32).
        private uint _bytesReadOrSearched;
        private ushort _seekCount;

        private const S370UnitStatus CeDe = S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;

        // Sense byte 0 (GA26-1592-5 Figure 22/23; GA26-1661-9 chapter 12 the same bits).
        private const byte SenseCommandReject = 0x80;
        private const byte SenseIntervention = 0x40;
        private const byte SenseEquipmentCheck = 0x10;
        private const byte SenseDataCheck = 0x08;

        // Sense byte 1.
        private const byte SenseInvalidTrackFormat = 0x40;
        private const byte SenseEndOfCylinder = 0x20;
        private const byte SenseNoRecordFound = 0x08;
        private const byte SenseFileProtected = 0x04;
        private const byte SenseWriteInhibited = 0x02;
        private const byte SenseOperationIncomplete = 0x01;

        // Sense byte 3, restart command, when byte 1 bit 7 is on (GA26-1592-5 Figure 25,
        // GA26-1661-9 page 9-5): 06 a read, 05 a write was in progress.
        private const byte RestartRead = 0x06;
        private const byte RestartWrite = 0x05;

        // 3990 sense byte 27 (SVA reference page 161): bit 0 the first 24 bytes are in the
        // 24-byte compatibility layout, bit 1 byte 4 holds a valid device, bit 2 bytes 29-31
        // hold a valid track address.
        private const byte Sense27Compatibility = 0x80;
        private const byte Sense27DeviceValid = 0x40;
        private const byte Sense27TrackValid = 0x20;

        // Sense byte 7, format 0 messages (GA26-1592-5 Figure 26; GA26-1661-9 page 12-11).
        private const int MessageInvalidCommand = 0x01;
        private const int MessageInvalidSequence = 0x02;
        private const int MessageCountShort = 0x03;
        private const int MessageInvalidArgument = 0x04;

        // GA26-1592-5 Figure 25, sense byte 4 bits 2-7 for drives A-H (bits 0-1, the storage
        // control's physical identification, are 0).
        private static readonly byte[] DriveCodes3330 = { 0x38, 0x31, 0x2A, 0x23, 0x1C, 0x15, 0x0E, 0x07 };

        /// <summary>
        /// Creates a drive with no volume mounted.
        /// </summary>
        /// <param name="profile">The drive model and its control unit.</param>
        /// <param name="clock">The machine clock.</param>
        public S370Dasd(S370DasdProfile profile, S370DasdClock clock)
        {
            ArgumentNullException.ThrowIfNull(profile);
            ArgumentNullException.ThrowIfNull(clock);
            _profile = profile;
            _clock = clock;
        }

        /// <inheritdoc/>
        public ushort DeviceType => _profile.DeviceType;

        /// <summary>
        /// Gets the drive model.
        /// </summary>
        public S370DasdProfile Profile => _profile;

        /// <summary>
        /// Gets the mounted volume, or null.
        /// </summary>
        public CkdImage? Image => _image;

        /// <summary>
        /// Gets the cylinder the access mechanism is on.
        /// </summary>
        public int Cylinder => _cylinder;

        /// <summary>
        /// Gets the selected head.
        /// </summary>
        public int Head => _head;

        /// <summary>
        /// Gets the current file mask byte (0 when no Set File Mask in this chain).
        /// </summary>
        public byte FileMask => _fileMask;

        /// <inheritdoc/>
        /// <remarks>
        /// Device end after a seek, device end (with attention and unit exception on a 3380)
        /// on becoming ready, control unit end after a short control unit busy.
        /// </remarks>
        public S370UnitStatus PendingStatus => _pending;

        /// <inheritdoc/>
        /// <remarks>
        /// True while the access mechanism moves after a channel end without device end (a
        /// 3830 seek, any Recalibrate): GA26-1661-9 page 2-8, "The device is busy to the
        /// interface if channel end occurred without device end for the device, and device end
        /// has not been generated".
        /// </remarks>
        public bool Busy => _deviceEndAt != long.MaxValue;

        /// <summary>
        /// Gets or sets the timing mode: false (the default of the device) = the drive's real seek,
        /// rotation and transfer times pass in machine time; true = every command, seek and erase
        /// ends after zero machine time, with the same status bytes in the same order.
        /// </summary>
        /// <remarks>
        /// In instant timing the rotation model still runs on the disk's own time (<see cref="Now"/>),
        /// which runs ahead of machine time by what each operation took, so which record comes
        /// under the head next, the index count and every other result are worked out by the same
        /// code as in real timing. The machine's <c>disk-speed</c> setting sets it.
        /// </remarks>
        public bool InstantTiming
        {
            get => _instantTiming;
            set => _instantTiming = value;
        }

        /// <summary>
        /// Gets the disk's own time in nanoseconds: machine time in real timing, and machine time
        /// plus what the operations took in instant timing (see <see cref="InstantTiming"/>).
        /// </summary>
        public long Now => _clock() + _diskAhead;

        /// <summary>
        /// Mount a volume. The image's device type must be the drive's.
        /// </summary>
        /// <param name="image">The open image; the drive does not dispose it.</param>
        /// <exception cref="ArgumentException">The image is for another device type.</exception>
        public void Mount(CkdImage image)
        {
            ArgumentNullException.ThrowIfNull(image);
            if (image.DeviceType != _profile.DeviceType)
            {
                throw new ArgumentException("The image is a " + image.DeviceType.ToString("X4") + " volume; this drive is a " + _profile.DeviceType.ToString("X4") + ".", nameof(image));
            }

            _image = image;
            _track = null;
            _orient = Orientation.Lost;
            RaiseReady();
        }

        /// <summary>
        /// Remove the volume; the drive becomes not ready (intervention required).
        /// </summary>
        public void Unmount()
        {
            _image = null;
            _track = null;
            _orient = Orientation.Lost;
        }

        /// <summary>
        /// Gets a copy of the sense bytes as they stand.
        /// </summary>
        /// <returns>The sense bytes.</returns>
        public byte[] SenseBytes() => (byte[])_sense.Clone();

        /// <summary>
        /// The channel program has ended: the file mask goes back to zero, and the chain rules
        /// (one Set File Mask, write prerequisites, the index count) start again.
        /// </summary>
        /// <remarks>
        /// GA26-1592-5 page 28: "FILE MASK RESET to zeros at end of CCW chain". The channel
        /// subsystem calls this through IS370ChainAwareDevice when a chain ends.
        /// </remarks>
        public void ChainEnded()
        {
            _fileMask = 0;
            _fileMaskSet = false;
            _indexCount = 0;
            _anchorIdEqual = false;
            _anchorKeyEqual = false;
            _anchorHaEqual = false;
            _anchorFormat = false;
            _orient = Orientation.Lost;
            _spaceKeyLength = -1;
            _chainOpen = false;
            ResetExtendedChain();
            long now = Now;
            if (_formatWritten && _image != null)
            {
                // GA26-1592-5 page 19: after the last format write of a chain the storage control
                // erases the rest of the track, that is until index comes round.
                _formatWritten = false;
                _wake?.Invoke();
                _eraseEndsAt = CellTime(Math.Max(now, _headTime), 0);
            }

            if (_deferredCylinder >= 0)
            {
                // GA26-1661-9 page 4-6: "If the CCW chain ends normally and the last Seek command
                // has not been initiated, the storage director initiates the seek after
                // disconnecting from the channel."
                long t = now;
                MoveTo(_deferredCylinder, ref t);
                SelectTrack(_deferredCylinder, _deferredHead);
                _deferredCylinder = -1;
                _wake?.Invoke();
                _armFreeAt = t;
                _busyPresented = false;
            }

            // Instant timing: the erase and the arm motion end at once (status at the next tick).
            CatchUpInstant();
        }

        /// <summary>
        /// The channel signals system reset (I/O system reset, GA22-7000-4 page 195).
        /// </summary>
        /// <remarks>
        /// <para><b>Status.</b> The status the drive holds is dropped, the not-ready-to-ready
        /// device end of a mount included. 3830: "It resets all reservations and status
        /// conditions stored in the storage control for the channel ... and resets all device
        /// interrupts not involving the other channels" (GA26-1592-5 page 74, "Resets"); page 74
        /// also speaks of "devices which have a pack change device end outstanding" at a system
        /// reset, the same mount status. 3880: "the interrupt for the channel is reset, as well
        /// as each device connected to the channel" (GA26-1661-9 page 2-2). The 3990 manual
        /// (GA32-0099) has not been found; the general rule of GA22-7000-4 page 195 ("Status
        /// information in the device and control unit is reset") is used for it. Busy presented
        /// for a 3880 arm still moving, and control unit busy during an erase, are such status:
        /// their later device end or control unit end is not owed any more.</para>
        /// <para><b>Operations.</b> No data transfer runs between scheduler ticks here, so there
        /// is none to stop. The erase of the rest of a track after a format write uses the
        /// storage control and ends at once (page 195: "any operation using the facilities of the
        /// control unit are immediately concluded"). A seek (a 3830 seek or a Recalibrate, or a
        /// 3880 arm moving after a chain) is mechanical motion that goes on to its stopping point
        /// (page 195); a 3830 seek or Recalibrate still gives its device end when the arm
        /// arrives, the interruption condition page 195 allows "upon completing any mechanical
        /// operation".</para>
        /// <para><b>The chain state</b> (file mask, Set File Mask, write order, index count,
        /// orientation, Space Count) starts again, as the chain was ended by the reset. The
        /// sector value is reset (GA26-1661-9 page 4-57: "A system reset or power-on sequence
        /// causes the sector value to be reset").</para>
        /// <para><b>A saved Seek</b> (3880, 3990) that has not started is dropped: GA26-1661-9 page
        /// 4-6 starts it only "If the CCW chain ends normally", and a reset is not that.</para>
        /// </remarks>
        public void SystemReset()
        {
            _deferredCylinder = -1;

            // Memorex 3890-2 page 3-81: Inhibit Write lasts until Enable Write or a system reset.
            _inhibitWrite = false;
            _pending = S370UnitStatus.None;
            _busyPresented = false;
            _controlUnitBusyPresented = false;
            _eraseEndsAt = long.MaxValue;
            _formatWritten = false;
            _fileMask = 0;
            _fileMaskSet = false;
            _indexCount = 0;
            _anchorIdEqual = false;
            _anchorKeyEqual = false;
            _anchorHaEqual = false;
            _anchorFormat = false;
            _orient = Orientation.Lost;
            _spaceKeyLength = -1;
            _chainOpen = false;
            _setSector = -1;
            _lastRecordCell = -1;
            ResetExtendedChain();

            // GA26-1661-9 page 4-22: "A system reset causes the path group ID for the channel to
            // be reset"; page 4-65: it removes the reservation to the resetting channel (the only
            // channel here). SVA reference page 67 the same for the 3990.
            ResetPaths();
        }

        /// <inheritdoc/>
        public void ClearPendingStatus()
        {
            _pending = S370UnitStatus.None;
        }

        /// <inheritdoc/>
        public void Connect(IS370DeviceSignals signals)
        {
            ArgumentNullException.ThrowIfNull(signals);
            _signals = signals;
        }

        /// <summary>
        /// The machine clock has moved on: raise the device end of a finished seek, and control
        /// unit end at the end of an erase that a new chain found busy.
        /// </summary>
        /// <param name="tick">The scheduler tick.</param>
        public void Clock(in SchedulerTick tick)
        {
            // The disk's own time (see Now): the tick's machine time plus what instant timing saved.
            long now = tick.EmulatedNanoseconds + _diskAhead;
            if (_deviceEndAt <= now)
            {
                // GA26-1592-5 page 24 / GA26-1661-9 page 4-4: device end when the access
                // mechanism is positioned.
                _deviceEndAt = long.MaxValue;
                Raise(S370UnitStatus.DeviceEnd);
            }

            if (_armFreeAt <= now)
            {
                // GA26-1661-9 page 2-9: status is pending for a device when "Busy status was
                // presented and the device is no longer busy".
                _armFreeAt = long.MaxValue;
                if (_busyPresented)
                {
                    _busyPresented = false;
                    Raise(S370UnitStatus.DeviceEnd);
                }
            }

            if (_eraseEndsAt <= now)
            {
                // GA26-1592-5 page 19: "a control unit end signal is generated at the end of the
                // track" after the short control unit busy; GA26-1661-9 page 2-9: "Control unit
                // busy status was presented to the channel. (Control unit end is pending.)"
                _eraseEndsAt = long.MaxValue;
                if (_controlUnitBusyPresented)
                {
                    _controlUnitBusyPresented = false;
                    Raise(S370UnitStatus.ControlUnitEnd);
                }
            }
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
            _clockHz = clockHz;
        }

        /// <summary>
        /// Ticks with nothing to do: until the arm arrives or the erase after a format write ends.
        /// </summary>
        /// <returns>The clocks to skip.</returns>
        public long ClocksUntilWork()
        {
            long due = Math.Min(_deviceEndAt, Math.Min(_armFreeAt, _eraseEndsAt));
            return WakeClocks.Until(Now, due, _clockHz);
        }

        /// <summary>The command at initial selection; <see cref="Select"/> logs around it.</summary>
        /// <param name="command">The command code.</param>
        /// <returns>The initial status.</returns>
        private S370UnitStatus SelectCore(byte command)
        {
            byte code = command;
            long now = Now;
            if (!_chainOpen && _eraseEndsAt != long.MaxValue && now < _eraseEndsAt)
            {
                // The 3990 too. IBM's GA32-0099 was not found; GC26-4497-0 page 15 gives the rule for
                // the storage cluster of the 3380 Model CJ2 (storage director plus storage path):
                // "When the storage path is busy, a control-unit-busy status for the storage director
                // address is reported to the channel", and MP4005C Appendix G page 235 says the IBM
                // 3990 presents Control Unit Busy. That the erase of the rest of a track keeps the
                // storage path busy on a 3990 as on a 3880 is taken from the 3880, not from a 3990
                // manual.
                // GA26-1592-5 page 19: "If a new command chain is attempted before the end of the
                // track is reached, a short control unit busy sequence (busy and status modifier
                // bits) is presented"; GA26-1661-9 page 2-7: control unit busy when "A write
                // operation is still in progress after chaining has been terminated".
                _controlUnitBusyPresented = true;
                return S370UnitStatus.Busy | S370UnitStatus.StatusModifier;
            }

            if (_armFreeAt != long.MaxValue && now < _armFreeAt)
            {
                // GA26-1661-9 page 4-6: "If the device is addressed by another command before the
                // seek is completed, device end is not generated, but busy status is presented."
                // Page 2-8: the busy bit alone.
                _busyPresented = true;
                return S370UnitStatus.Busy;
            }

            _chainOpen = true;
            bool firstInChain = _chainCommands == 0;
            _chainCommands++;
            if (command != S370DasdCommand.Sense)
            {
                // ASSUMPTION: the sense bytes describe the last unit check and are kept until the
                // next command other than Sense; the manuals read only say Sense resets them.
                Array.Clear(_sense);
                _senseIsStatistics = false;
            }

            if (firstInChain && StatisticsUnitCheck(code, out S370UnitStatus full)) return full;

            if (TrySelectExtended(code, firstInChain, out S370UnitStatus extended))
            {
                return extended;
            }

            if (!IsInTable(code))
            {
                // Figure 12: "Use of command codes other than shown presents unit check in
                // initial status. A subsequent Sense operation indicates command reject."
                return Reject(InvalidCommandMessage);
            }

            if (code == S370DasdCommand.Sense)
            {
                return S370UnitStatus.None;
            }

            if (code == S370DasdCommand.SenseId && _profile.ControlUnit == S370DasdControlUnit.Ibm3990)
            {
                // SVA reference page 45: Sense ID is answered with or without a volume; "if the
                // device is absent, Bytes 4 through 6 (device type and model number bytes)
                // contain zeros" (the Memorex 3890-2 reference page 3-35 says the same for a
                // drive that is not ready).
                return S370UnitStatus.None;
            }

            if (code == S370DasdCommand.DiagnosticControl || code == S370DasdCommand.DiagnosticSenseRead || code == S370DasdCommand.ReadConfigurationData)
            {
                if (_image != null) return SelectSubsystem(code);
            }

            if (code == S370DasdCommand.SenseId && _profile.SenseIdBytes == null)
            {
                return Reject(InvalidCommandMessage);
            }

            if (_image == null)
            {
                // Sense byte 0 bit 1: "Drive addressed not ready".
                _sense[0] = SenseIntervention;
                FillDeviceBytes();
                return S370UnitStatus.UnitCheck;
            }

            switch (code)
            {
                case S370DasdCommand.NoOperation:
                    // Page 22: immediate; resets orientation.
                    _orient = Orientation.Lost;
                    ClearAnchors();
                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;

                case S370DasdCommand.SetFileMask:
                    // Page 28: more than one Set File Mask in a chain gives unit check in initial status.
                    // Memorex 3890-2 page 3-28 (3990): nor after Define Extent.
                    return _fileMaskSet ? Reject(MessageInvalidSequence) : S370UnitStatus.None;

                case S370DasdCommand.ReadIpl:
                    // Page 47 and GA26-1661-9 page 4-56: not preceded by Set File Mask in the chain.
                    return _fileMaskSet ? Reject(MessageInvalidSequence) : S370UnitStatus.None;

                case S370DasdCommand.DeviceReserve:
                case S370DasdCommand.DeviceRelease:
                    // 3830 only (the 3880 and 3990 forms are in TrySelectExtended). Pages 51-52: "Valid only for multichannel interfaces"; command reject when
                    // the multichannel interface is not installed. The manual gives no message.
                    return Reject(0);

                case S370DasdCommand.Seek:
                case S370DasdCommand.Recalibrate:
                case S370DasdCommand.SeekCylinder:
                case S370DasdCommand.SeekHead:
                    return SeekAllowed(code) ? S370UnitStatus.None : FileProtected();

                case S370DasdCommand.WriteData:
                    return CheckWrite(code, false, _anchorIdEqual || _anchorKeyEqual || DomainAllows(code));
                case S370DasdCommand.WriteKeyAndData:
                    return CheckWrite(code, false, _anchorIdEqual || DomainAllows(code));
                case S370DasdCommand.WriteCkd:
                case S370DasdCommand.Erase:
                    return CheckWrite(code, true, _anchorFormat || DomainAllows(code));
                case S370DasdCommand.WriteSpecialCkd:
                    // GA26-1592-5 page 58: chained from Write R0, Write CKD, Search ID Equal or
                    // Search Key Equal; GA26-1661-9 page 4-81 adds: not from a search "that
                    // operated on an overflow record segment".
                    return CheckWrite(code, true, _anchorFormat && !(_anchorOnOverflowSegment && (_profile.ControlUnit == S370DasdControlUnit.Ibm3880 || _profile.ControlUnit == S370DasdControlUnit.Ibm3990)));
                case S370DasdCommand.WriteRecord0:
                    return CheckWrite(code, true, _anchorHaEqual || DomainAllows(code));
                case S370DasdCommand.WriteHomeAddress:
                    return SelectWriteHomeAddress();
                case S370DasdCommand.ReadSpecialHomeAddress:
                case S370DasdCommand.WriteSpecialHomeAddress:
                    return SelectSpecialHomeAddress(code);
                case S370DasdCommand.WriteUpdateData:
                case S370DasdCommand.WriteUpdateKeyAndData:
                    return CheckWrite(code, false, DomainAllows(code));
                case S370DasdCommand.WriteCkdNextTrack:
                    return CheckWrite(code, true, DomainAllows(code));
            }

            return S370UnitStatus.None;
        }

        /// <inheritdoc/>
        public S370UnitStatus Execute(byte command, IS370DataPath data, out long nanoseconds)
        {
            ArgumentNullException.ThrowIfNull(data);
            long now = Now;
            long t = Math.Max(now, _headTime);
            if (_orient != Orientation.Lost && now > _headTime && now - _headTime < _profile.RevolutionNanoseconds)
            {
                // A command chained to an oriented one starts where the head is. The channel
                // subsystem chains inside one scheduler tick, so the delay since the last ending
                // is the tick size, not machine behaviour; the real channel chains in the gap
                // (GA26-1592-5 page 17: "The command chaining functions are executed during the
                // time the gaps between record areas are passing the read/write heads").
                // ChainEnded makes the orientation lost, so a new chain starts from the clock.
                t = _headTime;
            }
            byte code = command;
            bool multitrack = (command & S370DasdCommand.Multitrack) != 0 && HasMultitrackForm((byte)(command & 0x7F));
            byte baseCode = multitrack ? (byte)(command & 0x7F) : command;

            if (_formatWritten && !IsFormatWrite(baseCode) && _image != null)
            {
                // Page 20: a command chained from a format write "is executed after the track has
                // been erased", that is when index comes round.
                t = CellTime(t, 0);
                _orient = Orientation.Index;
            }

            if (!IsFormatWrite(baseCode)) _formatWritten = false;

            bool keepFormatAnchor = baseCode == S370DasdCommand.ReadData || baseCode == S370DasdCommand.ReadKeyAndData;
            bool formatAnchor = _anchorFormat;
            bool overflowAnchor = _anchorOnOverflowSegment;
            ClearAnchors();
            S370UnitStatus status = Run(baseCode, multitrack, data, ref t);
            if (S370Log.IsOn(S370LogCategory.Dasd)) LogExecuted(command, baseCode, status, t - now);
            if (baseCode != S370DasdCommand.SpaceCount)
            {
                // Page 27: the lengths given by Space Count serve the command chained after it.
                _spaceKeyLength = -1;
            }
            if (keepFormatAnchor && (status & S370UnitStatus.UnitCheck) == 0)
            {
                // Pages 56-57: Read Data or Read Key and Data may stand between the search and
                // a Write CKD or Erase.
                _anchorFormat |= formatAnchor;
                _anchorOnOverflowSegment |= overflowAnchor && _anchorFormat;
            }

            if (baseCode != S370DasdCommand.SpaceCount)
            {
                _spacePastEnd = false;
            }

            // Chain history for the extra commands' chaining rules.
            if (baseCode == S370DasdCommand.SpaceCount) _seenSpaceCount = true;
            if (baseCode == S370DasdCommand.ReadIpl) _seenReadIpl = true;
            switch (baseCode)
            {
                case S370DasdCommand.Seek:
                case S370DasdCommand.SeekCylinder:
                case S370DasdCommand.Recalibrate:
                case S370DasdCommand.ReadIpl:
                case S370DasdCommand.LocateRecord:
                case S370DasdCommand.LocateRecordExtended:
                    _seenSeek = true;
                    break;
            }

            _previousCode = baseCode;

            _headTime = t;
            nanoseconds = t - now;
            if (_endAtBuffer)
            {
                // GA26-1661-9 pages 4-85 to 4-87: an update or next-track write that is not the
                // last in the Locate Record domain ends "when the data has been loaded into the
                // buffer"; the disk writes it afterwards, so the next command waits for the head.
                _endAtBuffer = false;
                nanoseconds = 0;
            }

            if (_instantTiming)
            {
                // Instant timing: the disk's time moves on by what the command took (and to the
                // arrival of an arm it started), the machine's does not.
                nanoseconds = 0;
                CatchUpInstant();
            }

            return status;
        }

        /// <summary>
        /// Instant timing only: move the disk's own time on to the end of the last command (the
        /// head time) and to every seek, arm motion and erase end that is due later, so they all
        /// have ended; their status is raised by <see cref="Clock"/> at the next tick, as in real
        /// timing. Real timing: nothing.
        /// </summary>
        private void CatchUpInstant()
        {
            if (!_instantTiming) return;
            CatchUp(_headTime);
            CatchUp(_deviceEndAt);
            CatchUp(_armFreeAt);
            CatchUp(_eraseEndsAt);
            if (_deviceEndAt != long.MaxValue || _armFreeAt != long.MaxValue || _eraseEndsAt != long.MaxValue) _wake?.Invoke();
        }

        /// <summary>Moves the disk's own time on to <paramref name="due"/> when that is later (long.MaxValue = none).</summary>
        /// <param name="due">A time in the disk's own time.</param>
        private void CatchUp(long due)
        {
            if (due == long.MaxValue) return;
            long gap = due - Now;
            if (gap > 0) _diskAhead += gap;
        }

        private S370UnitStatus Run(byte code, bool multitrack, IS370DataPath data, ref long t)
        {
            if (NeedsTrack(code))
            {
                ApplyDeferredSeek(ref t);
            }

            if (_lrSearchPending && UsesLocateSearch(code))
            {
                // GA26-1661-9 page 4-28: the Locate Record search "is normally performed during
                // execution of the CCW chained from the Locate Record command".
                if (!DoLocateSearch(ref t, out S370UnitStatus searchError)) return searchError;
            }
            else if (_lrSearchPending)
            {
                // Page 4-28 note: a control command (except Space Count), a sense command, Read
                // Sector or Read IPL after Locate Record: "the search function is not performed".
                _lrSearchPending = false;
            }

            switch (code)
            {
                case S370DasdCommand.Sense: return DoSense(data);
                case S370DasdCommand.SenseId: return DoSenseId(data);
                case S370DasdCommand.ReadDeviceCharacteristics: return DoReadDeviceCharacteristics(data);
                case S370DasdCommand.Seek:
                case S370DasdCommand.SeekCylinder:
                case S370DasdCommand.SeekHead:
                    return DoSeek(code, data, ref t);
                case S370DasdCommand.Recalibrate: return DoRecalibrate(ref t);
                case S370DasdCommand.SetFileMask: return DoSetFileMask(data);
                case S370DasdCommand.SetSector: return DoSetSector(data, ref t);
                case S370DasdCommand.ReadSector: return DoReadSector(data);
                case S370DasdCommand.Restore:
                    // Page 30 / GA26-1661-9 page 4-18: no action; resets orientation.
                    _orient = Orientation.Lost;
                    _indexCount = 0;
                    return CeDe;
                case S370DasdCommand.SearchHomeAddressEqual: return DoSearchHomeAddress(multitrack, data, ref t);
                case S370DasdCommand.SearchIdEqual:
                case S370DasdCommand.SearchIdHigh:
                case S370DasdCommand.SearchIdEqualOrHigh:
                    return DoSearchId(code, multitrack, data, ref t);
                case S370DasdCommand.SearchKeyEqual:
                case S370DasdCommand.SearchKeyHigh:
                case S370DasdCommand.SearchKeyEqualOrHigh:
                    return DoSearchKey(code, multitrack, data, ref t);
                case S370DasdCommand.ReadHomeAddress: return DoReadHomeAddress(multitrack, data, ref t);
                case S370DasdCommand.ReadRecord0: return DoReadRecord0(multitrack, data, ref t);
                case S370DasdCommand.ReadCount: return DoReadCount(multitrack, data, ref t);
                case S370DasdCommand.ReadData: return DoReadData(multitrack, data, ref t);
                case S370DasdCommand.ReadKeyAndData: return DoReadKeyAndData(multitrack, data, ref t);
                case S370DasdCommand.ReadCkd: return DoReadCkd(multitrack, data, ref t);
                case S370DasdCommand.ReadIpl: return DoReadIpl(data, ref t);
                case S370DasdCommand.ReadMultipleCkd: return DoReadMultipleCkd(data, ref t);
                case S370DasdCommand.WriteData: return DoWriteData(false, data, ref t);
                case S370DasdCommand.WriteKeyAndData: return DoWriteData(true, data, ref t);
                case S370DasdCommand.WriteCkd: return DoWriteCkd(_orient == Orientation.HomeAddress ? -1 : _orientRecord, false, data, ref t);
                case S370DasdCommand.WriteRecord0: return DoWriteCkd(-1, false, data, ref t);
                case S370DasdCommand.WriteSpecialCkd: return DoWriteCkd(_orient == Orientation.HomeAddress ? -1 : _orientRecord, false, data, ref t, true);
                case S370DasdCommand.Erase: return DoWriteCkd(_orientRecord, true, data, ref t);
                case S370DasdCommand.SpaceCount: return DoSpaceCount(data, ref t);
                case S370DasdCommand.ReadAndResetBufferedLog: return DoReadBufferedLog(data);
                case S370DasdCommand.DefineExtent:
                case S370DasdCommand.LocateRecord:
                case S370DasdCommand.LocateRecordExtended:
                case S370DasdCommand.ReadTrack:
                case S370DasdCommand.WriteHomeAddress:
                case S370DasdCommand.ReadSpecialHomeAddress:
                case S370DasdCommand.WriteSpecialHomeAddress:
                case S370DasdCommand.ResetAllegiance:
                case S370DasdCommand.SenseSubsystemStatus:
                case S370DasdCommand.SetSubsystemMode:
                case S370DasdCommand.ReadConfigurationData:
                case S370DasdCommand.DiagnosticControl:
                case S370DasdCommand.DiagnosticSenseRead:
                case S370DasdCommand.WriteUpdateData:
                case S370DasdCommand.WriteUpdateKeyAndData:
                case S370DasdCommand.WriteCkdNextTrack:
                case S370DasdCommand.SetPathGroupId:
                case S370DasdCommand.SensePathGroupId:
                case S370DasdCommand.SuspendMultipathReconnection:
                case S370DasdCommand.DeviceReserve:
                case S370DasdCommand.DeviceRelease:
                case S370DasdCommand.UnconditionalReserve:
                    return RunExtended(code, data, ref t);
                default:
                    throw new InvalidOperationException("Execute for command " + code.ToString("X2") + " that Select did not accept.");
            }
        }

        // ---------------------------------------------------------------- control commands

        private S370UnitStatus DoSeek(byte code, IS370DataPath data, ref long t)
        {
            Span<byte> arg = stackalloc byte[6];
            int n = Take(data, arg);
            _orient = Orientation.Lost;
            _indexCount = 0;
            if (n < 6)
            {
                // Page 24: "CCW COUNT less than SIX: Seek is not executed"; format 0 message 3,
                // "CCW Count Short" (Figure 26).
                return Check(SenseCommandReject, 0, MessageCountShort);
            }

            int cylinder = (arg[2] << 8) | arg[3];
            int head = (arg[4] << 8) | arg[5];

            // Page 24: bytes 0, 1 and 4 must be zero; cylinder and head within the drive.
            // The cylinder limit is the image's (it holds the alternate cylinders it was made with).
            if (arg[0] != 0 || arg[1] != 0 || arg[4] != 0 || cylinder >= _image!.Cylinders || head >= _image.Heads)
            {
                return Check(SenseCommandReject, 0, MessageInvalidArgument);
            }

            if (!InExtent(cylinder, code == S370DasdCommand.SeekHead ? _head : head) || (code == S370DasdCommand.SeekHead && !InExtent(_cylinder, head)))
            {
                // GA26-1661-9 page 12-4, sense byte 1 bit 5: "An attempt was made to access or
                // operate on a track outside the boundaries established by a Define Extent command."
                return Check(0, SenseFileProtected, 0);
            }

            // Figure 32 bytes 16-17: "the number of Seek commands processed". Chosen: Seek,
            // Seek Cylinder and Seek Head count; Recalibrate does not.
            CountSeekCommand();

            if (code == S370DasdCommand.SeekHead)
            {
                if (_deferredCylinder >= 0)
                {
                    // 3880 with a saved Seek whose access motion has not started. GA26-1661-9 page
                    // 4-9: Seek Head "selects the drive and the proper head ... no access motion is
                    // initiated"; page 4-6: the saved motion starts only with "a Set Sector, read,
                    // search, write ... or Space Count command" or at the end of the chain, and Seek
                    // Head is not in that list. So the saved cylinder stays pending and the head
                    // Seek Head names is the one used when the arm gets there. Reading of the two
                    // pages together: neither page names this sequence in one sentence.
                    _deferredHead = head;
                    return CeDe;
                }

                // Page 26: only the head address is used.
                t += _head == head ? 0 : _profile.HeadSwitchNanoseconds;
                SelectTrack(_cylinder, head);
                return CeDe;
            }

            if (cylinder == _cylinder)
            {
                // Page 24 / GA26-1661-9 page 4-5: no access motion, the head is selected and
                // channel end and device end come together.
                _deferredCylinder = -1;
                SelectTrack(cylinder, head);
                return CeDe;
            }

            switch (_profile.ControlUnit)
            {
                case S370DasdControlUnit.Ibm2314:
                case S370DasdControlUnit.Ibm2841:
                    // A26-3599-4 page 48 and GA26-5988-7 (CSW status): device end "indicates
                    // seek complete following a seek", presented when the motion ends; the
                    // command itself ends at the address transfer.
                    return StartMotion(cylinder, head, t);

                case S370DasdControlUnit.Ibm3830Model2:
                    // GA26-1617-5 page 22: "ACCESS MOTION, if any, initiated after seek address
                    // transfer"; device end when the drive is positioned (page 9).
                    return StartMotion(cylinder, head, t);

                case S370DasdControlUnit.Ibm3830Model1:
                    // Page 24: "CHANNEL END presented after seek address transfer. DEVICE END ...
                    // with movement, presented after access mechanism is positioned." Page 14:
                    // the channel is free during the motion.
                    return StartMotion(cylinder, head, t);

                default:
                    // 3880 and 3990 (Memorex 3890-2 page 3-23: "access motion is not initiated
                    // until a Set Sector, Read, Search, Write ... or Space Count command is
                    // received in the chain or, if the CCW chain ends").
                    // GA26-1661-9 pages 4-5 and 4-6: channel end and device end after the address
                    // transfer; the motion starts with the next Set Sector, read, search, write
                    // or Space Count in the chain, or when the chain ends. The last Seek wins.
                    _deferredCylinder = cylinder;
                    _deferredHead = head;
                    return CeDe;

            }
        }

        /// <summary>
        /// Start the access motion and end with channel end alone; device end comes at
        /// <see cref="Clock"/> when the mechanism arrives.
        /// </summary>
        private S370UnitStatus StartMotion(int cylinder, int head, long t, bool count = true)
        {
            long arrive = t;
            MoveTo(cylinder, ref arrive, count);
            SelectTrack(cylinder, head);
            _wake?.Invoke();
            _deviceEndAt = arrive;
            return S370UnitStatus.ChannelEnd;
        }

        /// <summary>Start the motion of a saved 3880 seek before a command that needs the track (GA26-1661-9 page 4-6).</summary>
        private void ApplyDeferredSeek(ref long t)
        {
            if (_deferredCylinder < 0) return;
            MoveTo(_deferredCylinder, ref t);
            SelectTrack(_deferredCylinder, _deferredHead);
            _deferredCylinder = -1;
        }

        private S370UnitStatus DoRecalibrate(ref long t)
        {
            // Page 23: seek to cylinder zero, head zero.
            _orient = Orientation.Lost;
            _indexCount = 0;
            _deferredCylinder = -1;
            if (!InExtent(0, 0))
            {
                // GA26-1661-9 page 4-4: "A Recalibrate command following a Define Extent command
                // will be executed only if cylinder zero is included in the defined extent";
                // outside it, file protected (page 12-4).
                return Check(0, SenseFileProtected, 0);
            }

            if (Is3990 && AccessAuthorization == 2)
            {
                // SVA reference page 151: file protected for "A Recalibrate command ... received
                // with diagnostic authorization specified in the file mask".
                return Check(0, SenseFileProtected, 0);
            }

            // Page 23: "CHANNEL END presented in ending status. DEVICE END presented when
            // drive positions the access mechanism to cylinder zero, head zero."
            // GA26-1661-9 page 4-4 the same, Memorex 3890-2 page 3-27 (3990) too. The 3380 log does
            // not count it as an access move (GA26-1661-9 page 12-30), the 3990 one does (SVA
            // reference page 187).
            return StartMotion(0, 0, t, Is3990);
        }

        private S370UnitStatus DoSetFileMask(IS370DataPath data)
        {
            Span<byte> mask = stackalloc byte[1];
            if (Take(data, mask) < 1) return Check(SenseCommandReject, 0, MessageCountShort);

            // Page 28: bits 2 and 6 must be zero. The manual gives the unit check in initial
            // status; the mask byte is only seen here, so it comes with the ending status.
            // Memorex 3890-2 page 3-28 (3990): bit 2 only; bits 5-6 are the access authorization.
            if ((mask[0] & (Is3990 ? 0x20 : 0x22)) != 0) return Check(SenseCommandReject, 0, MessageInvalidArgument);
            _fileMask = mask[0];
            _fileMaskSet = true;
            _indexCount = 0;
            return CeDe;
        }

        private S370UnitStatus DoSetSector(IS370DataPath data, ref long t)
        {
            Span<byte> arg = stackalloc byte[1];
            if (Take(data, arg) < 1) return Check(SenseCommandReject, 0, MessageCountShort);
            _orient = Orientation.Lost;
            _indexCount = 0;
            int sector = arg[0];
            if (sector == 255)
            {
                // GA26-1592-5 page 29: treated as a No-op, orientation destroyed;
                // GA26-1661-9 page 4-16: no positioning is performed.
                return CeDe;
            }

            if (sector >= _profile.Sectors) return Check(SenseCommandReject, 0, MessageInvalidArgument);

            // Device end when the angular position is reached. The control unit adjusts the
            // value for channel reselection delay by an amount the manuals do not give; the
            // formula already connects ahead of the record (GA26-1661-9 page 5-9), so the sector
            // start is used as it is.
            t = CellTime(t, _profile.SectorCell(sector));
            _setSector = sector;
            _lastRecordCell = -1;
            return CeDe;
        }

        private S370UnitStatus DoReadSector(IS370DataPath data)
        {
            int value;
            if (_lastRecordCell >= 0)
            {
                value = _profile.SectorOf(_lastRecordCell);
            }
            else if (_setSector >= 0)
            {
                // GA26-1592-5 page 48: "the value in Set Sector minus 3"; GA26-1661-9 page 4-57:
                // minus four for 3330/3350, unpredictable for 3380.
                // Unpredictable: zero, reference behaviour, no IBM source found. A value that goes
                // below sector 0 counts back from the last sector of the turn (the drive is there).
                if (_profile.ReadSectorAfterSetSector < 0) value = 0;
                else value = (_setSector - _profile.ReadSectorAfterSetSector + _profile.Sectors) % _profile.Sectors;
            }
            else
            {
                // GA26-1661-9 page 4-57: a system reset or power-on resets the sector value.
                value = 0;
            }

            data.TryPutByte((byte)value);
            _orient = Orientation.Lost;
            return CeDe;
        }

        // ---------------------------------------------------------------- search commands

        private S370UnitStatus DoSearchHomeAddress(bool multitrack, IS370DataPath data, ref long t)
        {
            Span<byte> arg = stackalloc byte[4];
            int n = Take(data, arg);

            // Page 34: "causes storage control to search for index", then compares CC HH.
            if (!ToIndex(multitrack, ref t, out S370UnitStatus error)) return error;
            S370DasdTrack track = Track();
            Span<byte> ha = stackalloc byte[4];
            track.Image.AsSpan(1, 4).CopyTo(ha);
            int cmp = Compare(ha, arg.Slice(0, n));
            t = CellTime(t, track.AppendCell(-1));
            _orient = Orientation.HomeAddress;
            if (cmp != 0) return CeDe;
            _anchorHaEqual = n == 4;
            return CeDe | S370UnitStatus.StatusModifier;
        }

        private S370UnitStatus DoSearchId(byte code, bool multitrack, IS370DataPath data, ref long t)
        {
            Span<byte> arg = stackalloc byte[5];
            int n = Take(data, arg);

            // Page 35: "ID to be compared is next ID on track (including R0)".
            if (!NextRecord(true, multitrack, ref t, out int k, out S370UnitStatus error)) return error;
            S370DasdTrack track = Track();

            // The record ID as the drive holds it, without the image's overflow flag bit.
            Span<byte> id = stackalloc byte[5];
            track.CopyCount(k, id);
            int cmp = Compare(id, arg.Slice(0, n));
            t = CellTime(t, track.CountEndCell(k));
            SetOrient(Orientation.Count, k);

            // Pages 35-37: equal / drive ID higher / higher or equal give status modifier; a
            // short argument compares only the bytes given ("satisfied on the short count").
            bool hit = code == S370DasdCommand.SearchIdEqual ? cmp == 0 : code == S370DasdCommand.SearchIdHigh ? cmp > 0 : cmp >= 0;
            if (!hit) return CeDe;
            _anchorIdEqual = code == S370DasdCommand.SearchIdEqual && n == 5;
            _anchorFormat = _anchorIdEqual;
            _anchorOnOverflowSegment = _anchorIdEqual && track.IsOverflowSegment(k);
            return CeDe | S370UnitStatus.StatusModifier;
        }

        private S370UnitStatus DoSearchKey(byte code, bool multitrack, IS370DataPath data, ref long t)
        {
            // Page 38: chained from Search ID or Read Count, the key is in the same record (R0
            // only when the Search ID searched R0); otherwise the next key, excluding R0.
            int k;
            if (_orient == Orientation.Count)
            {
                k = _orientRecord;
            }
            else if (!NextRecord(false, multitrack, ref t, out k, out S370UnitStatus error))
            {
                return error;
            }

            S370DasdTrack track = Track();
            CkdRecord r = track.Record(k);
            t = CellTime(t, track.KeyEndCell(k));
            SetOrient(Orientation.Key, k);
            if (r.Count.KeyLength == 0)
            {
                // Page 38: "COMMAND EXECUTION on record with zero KL does not set status modifier."
                return CeDe;
            }

            Span<byte> arg = stackalloc byte[r.Count.KeyLength];
            int n = Take(data, arg);
            CountBytes(r.Count.KeyLength);
            int cmp = Compare(track.Image.AsSpan(r.KeyOffset, n), arg.Slice(0, n));
            bool hit = code == S370DasdCommand.SearchKeyEqual ? cmp == 0 : code == S370DasdCommand.SearchKeyHigh ? cmp > 0 : cmp >= 0;
            if (!hit) return CeDe;
            _anchorKeyEqual = code == S370DasdCommand.SearchKeyEqual && n == r.Count.KeyLength;
            _anchorFormat = _anchorKeyEqual;
            _anchorOnOverflowSegment = _anchorKeyEqual && track.IsOverflowSegment(k);
            return CeDe | S370UnitStatus.StatusModifier;
        }

        // ---------------------------------------------------------------- read commands

        private S370UnitStatus DoReadHomeAddress(bool multitrack, IS370DataPath data, ref long t)
        {
            // Page 41: F CC HH. The image format stores CC HH only; a track in an image is a
            // normal primary track, so F is 0 (bits 6-7 = 00, page 6).
            if (!ToIndex(multitrack, ref t, out S370UnitStatus error)) return error;
            S370DasdTrack track = Track();
            data.TryPutByte(0);
            Put(data, track.Image.AsSpan(1, 4));
            t = CellTime(t, track.AppendCell(-1));
            _orient = Orientation.HomeAddress;
            _indexCount = 0;
            DomainCommandDone();
            return CeDe;
        }

        private S370UnitStatus DoReadRecord0(bool multitrack, IS370DataPath data, ref long t)
        {
            // Page 43: at once when chained from Search HA or Read HA; otherwise search for index.
            if (_orient != Orientation.HomeAddress && !ToIndex(multitrack, ref t, out S370UnitStatus error)) return error;
            S370DasdTrack track = Track();
            if (track.Count == 0) return InvalidTrackFormat();
            return Transfer(data, 0, true, true, ref t);
        }

        private S370UnitStatus DoReadCount(bool multitrack, IS370DataPath data, ref long t)
        {
            // Page 42: the next count area, excluding R0.
            if (!NextRecord(false, multitrack, ref t, out int k, out S370UnitStatus error)) return error;
            S370DasdTrack track = Track();
            Span<byte> count = stackalloc byte[8];
            track.CopyCount(k, count);
            Put(data, count);
            t = CellTime(t, track.CountEndCell(k));
            SetOrient(Orientation.Count, k);
            DomainCommandDone();
            return CeDe;
        }

        private S370UnitStatus DoReadData(bool multitrack, IS370DataPath data, ref long t)
        {
            if (_spacePastEnd)
            {
                // SVA reference page 236: after a Space Count with no record left on the track,
                // "the 3990 would accept the Space Count command and present invalid track format
                // on the Read Data command".
                return InvalidTrackFormat();
            }

            // Page 44: the record found by Search ID / Search Key / Read Count, else the next
            // record excluding R0.
            int k;
            if (_orient == Orientation.Count || _orient == Orientation.Key)
            {
                k = _orientRecord;
            }
            else if (!NextRecord(false, multitrack, ref t, out k, out S370UnitStatus error))
            {
                return error;
            }

            return Transfer(data, k, false, false, ref t);
        }

        private S370UnitStatus DoReadKeyAndData(bool multitrack, IS370DataPath data, ref long t)
        {
            if (_spacePastEnd)
            {
                // CHOSEN: Read Key and Data after a 3990 Space Count with no record left is taken
                // as the Read Data case of SVA reference page 236 (the page names Read Data only).
                return InvalidTrackFormat();
            }

            // Page 45: the record found by Search ID or Read Count, else the next excluding R0.
            int k;
            if (_orient == Orientation.Count)
            {
                k = _orientRecord;
            }
            else if (!NextRecord(false, multitrack, ref t, out k, out S370UnitStatus error))
            {
                return error;
            }

            return Transfer(data, k, false, true, ref t);
        }

        private S370UnitStatus DoReadCkd(bool multitrack, IS370DataPath data, ref long t)
        {
            // Page 46: the next record on the track, excluding R0.
            if (!NextRecord(false, multitrack, ref t, out int k, out S370UnitStatus error)) return error;
            return Transfer(data, k, true, true, ref t);
        }

        private S370UnitStatus DoReadIpl(IS370DataPath data, ref long t)
        {
            // Page 47 / GA26-1661-9 page 4-56: seek to cylinder 0 head 0, search for index,
            // clock over R0 and read the data area of record 1.
            _deferredCylinder = -1;
            MoveTo(0, ref t);
            SelectTrack(0, 0);
            _orient = Orientation.Lost;
            if (!ToIndex(false, ref t, out S370UnitStatus error)) return error;
            if (!NextRecord(false, false, ref t, out int k, out error)) return error;
            return Transfer(data, k, false, false, ref t);
        }

        private S370UnitStatus DoReadMultipleCkd(IS370DataPath data, ref long t)
        {
            // GA26-1661-9 page 4-54: the next record (excluding R0) and every later record on the
            // track; nothing when the last count has passed. A short count stops at the end of
            // the record being transferred.
            S370DasdTrack track = Track();
            int k = FirstRecordAhead(track, t, false);
            if (k < 0) return CeDe;
            bool more = true;
            Span<byte> count = stackalloc byte[8];
            while (k < track.Count && more)
            {
                t = CellTime(t, track.StartCell(k));
                CkdRecord r = track.Record(k);
                track.CopyCount(k, count);
                more = Put(data, count) && Put(data, track.Image.AsSpan(r.KeyOffset, r.Count.KeyLength + r.Count.DataLength));
                CountBytes(r.Count.KeyLength + r.Count.DataLength);
                t = CellTime(t, track.DataEndCell(k));
                SetOrient(Orientation.Data, k);
                _lastRecordCell = track.StartCell(k);
                k++;
            }

            _indexCount = 0;
            return CeDe;
        }

        /// <summary>Move record k's areas to the channel and end at the end of its data area.</summary>
        private S370UnitStatus Transfer(IS370DataPath data, int k, bool count, bool key, ref long t)
        {
            S370DasdTrack track = Track();
            CkdRecord r = track.Record(k);
            if (!count && _spaceKeyLength >= 0 && (_spaceKeyLength != r.Count.KeyLength || _spaceDataLength != r.Count.DataLength))
            {
                return ReadWithWrongLengths(data, k, key, ref t);
            }

            int from = key ? r.KeyOffset : r.DataOffset;
            CountBytes((key ? r.Count.KeyLength : 0) + r.Count.DataLength);
            t = CellTime(t, count ? track.StartCell(k) : key ? track.CountEndCell(k) : track.KeyEndCell(k));
            bool more = true;
            if (count)
            {
                Span<byte> countArea = stackalloc byte[8];
                track.CopyCount(k, countArea);
                more = Put(data, countArea);
            }

            if (more) more = Put(data, track.Image.AsSpan(from, r.NextOffset - from));
            t = CellTime(t, track.DataEndCell(k));
            bool endOfFile = r.Count.DataLength == 0;

            // Record overflow (GA26-1592-5 page 68, GA26-1661-9 page 5-5): Read CKD, Read Key and
            // Data and Read Data do not stop at a segment flagged in bit 4; at index the head
            // address goes up by one and the read goes on in the data area of record 1 on the next
            // track, until a segment that is not flagged. "If the CCW count is less than the
            // number of bytes in the logical record, the operation continues to the end of the
            // logical record before presenting ending status."
            while (track.IsOverflowSegment(k))
            {
                if (!NextOverflowSegment(false, ref t, out S370UnitStatus error)) return error;
                track = Track();
                k = 1;
                r = track.Record(k);
                t = CellTime(t, track.KeyEndCell(k));
                CountBytes(r.Count.DataLength);
                if (more) more = Put(data, track.Image.AsSpan(r.DataOffset, r.Count.DataLength));
                t = CellTime(t, track.DataEndCell(k));
            }

            // GA26-1661-9 page 4-57: after an overflow record the angular position is that of
            // the last segment.
            SetOrient(Orientation.Data, k);
            _lastRecordCell = track.StartCell(k);
            _indexCount = 0;
            DomainRecordDone();

            // Page 69: a zero data length is end of file: unit exception, the key (if any) is
            // transferred, no data.
            return endOfFile ? CeDe | S370UnitStatus.UnitException : CeDe;
        }

        /// <summary>
        /// A read after Space Count whose lengths are not the record's: page 27, the storage
        /// control reads with the program's key and data length.
        /// </summary>
        /// <remarks>
        /// Memorex 3890-2 page 3-26: "Unpredictable results, loss of track orientation, or Data
        /// Checks may result from requesting an incorrect length". A data check is built, as the
        /// correction code is looked for where the area does not end: the bytes of the first
        /// wrong area up to the shorter of the two lengths are transferred, then unit check with
        /// data check (byte 0 bit 4), format 4, message 2 in the key and 3 in the data area
        /// (GA26-1592-5 Figure 26), orientation lost.
        /// </remarks>
        private S370UnitStatus ReadWithWrongLengths(IS370DataPath data, int k, bool key, ref long t)
        {
            S370DasdTrack track = Track();
            CkdRecord r = track.Record(k);
            bool inKey = key && _spaceKeyLength != r.Count.KeyLength;
            if (key) Put(data, track.Image.AsSpan(r.KeyOffset, Math.Min(_spaceKeyLength, r.Count.KeyLength)));
            if (!inKey) Put(data, track.Image.AsSpan(r.DataOffset, Math.Min(_spaceDataLength, r.Count.DataLength)));
            t = CellTime(t, inKey ? track.KeyEndCell(k) : track.DataEndCell(k));
            return Check(SenseDataCheck, 0, _profile.IsSixByteSense ? 0 : inKey ? 0x42 : 0x43);
        }

        // ---------------------------------------------------------------- write commands

        private S370UnitStatus DoWriteData(bool withKey, IS370DataPath data, ref long t)
        {
            // Pages 59-60: update the data (or key and data) of the record found by the search;
            // fewer bytes than the area: zeros for the rest; more: only the area is written.
            S370DasdTrack track = Track();
            int k = _orientRecord;
            CkdRecord r = track.Record(k);
            if (_lrOp != LocateNone && !CheckIntent(r, withKey, out S370UnitStatus intent)) return intent;
            bool key = withKey && r.Count.KeyLength != 0;
            bool endOfFile = r.Count.DataLength == 0;
            byte[] image = (byte[])track.Image.Clone();
            int from = key ? r.KeyOffset : r.DataOffset;
            Span<byte> area = image.AsSpan(from, r.NextOffset - from);
            area.Clear();
            if (r.Count.DataLength != 0 || key)
            {
                Take(data, area);
            }

            t = CellTime(t, key ? track.CountEndCell(k) : track.KeyEndCell(k));
            t = CellTime(t, track.DataEndCell(k));
            if (Is3990 && _lrOp == LocateWriteTrack)
            {
                // Memorex 3890-2 page 3-18: the rest of the track after record 0 is formatted by
                // the writes that follow, and erased when none does.
                image.AsSpan(r.NextOffset, CkdTrack.EndOfTrackSize).Fill(0xFF);
                image = image.AsSpan(0, r.NextOffset + CkdTrack.EndOfTrackSize).ToArray();
                _formatWritten = true;
            }

            StoreTrack(image);

            // Record overflow (GA26-1592-5 page 68, GA26-1661-9 page 5-5): Write Data and Write
            // Key and Data go on in the data area of record 1 on the next track while the segment
            // is flagged; the key of the first segment is the only one written. Fewer bytes than
            // the logical record: the write still runs to its end, with zeros (page 59).
            while (track.IsOverflowSegment(k))
            {
                if (!NextOverflowSegment(true, ref t, out S370UnitStatus error)) return error;
                track = Track();
                k = 1;
                r = track.Record(k);
                image = (byte[])track.Image.Clone();
                area = image.AsSpan(r.DataOffset, r.Count.DataLength);
                area.Clear();
                Take(data, area);
                t = CellTime(t, track.KeyEndCell(k));
                t = CellTime(t, track.DataEndCell(k));
                StoreTrack(image);
            }

            SetOrient(Orientation.Data, k);
            _lastRecordCell = track.StartCell(k);
            _indexCount = 0;
            DomainRecordDone();

            // Page 69: unit exception for Write KD and Write Data on a zero data length.
            return endOfFile ? CeDe | S370UnitStatus.UnitException : CeDe;
        }

        /// <summary>
        /// Write CKD / Write R0 (<paramref name="after"/> -1) / Erase / Write Special CKD
        /// (<paramref name="special"/>): write a new record after record <paramref name="after"/>;
        /// every record after it is gone (page 19: the storage control erases the rest of the track).
        /// </summary>
        private S370UnitStatus DoWriteCkd(int after, bool erase, IS370DataPath data, ref long t, bool special = false)
        {
            S370DasdTrack track = Track();
            Span<byte> countBytes = stackalloc byte[8];
            countBytes.Clear();
            Take(data, countBytes);
            CkdRecordCount count = CkdRecordCount.Read(countBytes);
            int kl = count.KeyLength;
            int dl = count.DataLength;
            int start = track.AppendCell(after);
            // A new record is always the last on the track (the rest is erased), so it is
            // checked with the last-record length (A26-3599-4 Figure 13, X20-1705-1).
            int trackEnd = _profile.TrackEndCell > 0 ? _profile.TrackEndCell : _profile.CellsPerRevolution;
            if (start + _profile.LastRecordCells(kl, dl) > trackEnd)
            {
                // Sense byte 1 bit 1: "An attempt was made to write data exceeding the track capacity."
                return InvalidTrackFormat();
            }

            int keep = after < 0 ? CkdDeviceGeometry.TrackHeaderSize : track.Record(after).NextOffset;
            int length = keep + (erase ? 0 : 8 + kl + dl) + CkdTrack.EndOfTrackSize;
            if (length > _image!.TrackSize) return InvalidTrackFormat();

            byte[] image = new byte[length];
            track.Image.AsSpan(0, keep).CopyTo(image);
            int pos = keep;
            if (!erase)
            {
                // Pages 55 and 57: the count from the first eight bytes, then key and data; a
                // short CCW count gives zeros for the rest of the record.
                if (_profile.RecordOverflow && (countBytes[0] & S370DasdTrack.OverflowBit) != 0)
                {
                    // The image format keeps the overflow flag in this bit (S370DasdTrack.IsOverflowSegment),
                    // so a count whose own cylinder number has it set cannot be stored apart from the flag.
                    throw NotModeled("a count area with cylinder 32768 or higher on a drive with record overflow (the image format keeps the overflow flag in that bit)");
                }

                countBytes.CopyTo(image.AsSpan(pos));
                if (special)
                {
                    // Page 58 / GA26-1661-9 page 4-81: the storage control writes a 1 in flag byte
                    // bit 4 ("another part of the record is located on the next track").
                    image[pos] |= S370DasdTrack.OverflowBit;
                }

                Take(data, image.AsSpan(pos + 8, kl + dl));
                pos += 8 + kl + dl;
            }
            else
            {
                // Page 56: Erase writes zeros over the record and the rest of the track; the
                // CCW names a count, key and data area, which is taken and not kept.
                Span<byte> skip = stackalloc byte[64];
                int left = kl + dl;
                while (left > 0)
                {
                    int got = Take(data, skip.Slice(0, Math.Min(64, left)));
                    if (got == 0) break;
                    left -= got;
                }
            }

            image.AsSpan(pos, CkdTrack.EndOfTrackSize).Fill(0xFF);
            t = CellTime(t, start);
            t += CellsToNanoseconds(_profile.RecordCells(kl, dl));
            StoreTrack(image);
            _formatWritten = true;
            _indexCount = 0;
            DomainRecordDone();
            if (erase)
            {
                _orient = Orientation.Lost;
                return CeDe;
            }

            SetOrient(Orientation.Data, after + 1);
            _lastRecordCell = start;

            // Write Special CKD is not among the commands Write CKD and Write Special CKD may be
            // chained from (pages 57-58; GA26-1661-9 pages 4-79, 4-81): an overflow segment other
            // than the last is the last record on its track (GA26-1661-9 page 5-3).
            _anchorFormat = !special;
            return CeDe;
        }

        private S370UnitStatus DoSpaceCount(IS370DataPath data, ref long t)
        {
            // GA26-1592-5 page 27 (GA26-1661-9 page 4-11): three bytes, key length then data
            // length; fewer bytes: the rest is taken as zero (no bytes: zero). 3990: SVA reference
            // page 235, "the 3990 would pad the missing parameter bytes".
            Span<byte> arg = stackalloc byte[3];
            arg.Clear();
            Take(data, arg);
            int k;
            if (_orient == Orientation.Count || _orient == Orientation.Key || _orient == Orientation.Data)
            {
                // Chained from a read, search, write or Space Count: "Orients at start of next
                // count area. Spaces over the count area."
                k = _orientRecord + 1;
            }
            else if (_orient == Orientation.HomeAddress)
            {
                k = 0;
            }
            else
            {
                // Otherwise: "Searches for index. Clocks through gap 1, home address and gap 2.
                // Spaces over R0 count area."
                if (!ToIndex(false, ref t, out S370UnitStatus error)) return error;
                k = 0;
            }

            S370DasdTrack track = Track();
            if (k >= track.Count && _profile.ControlUnit == S370DasdControlUnit.Ibm3990)
            {
                // SVA reference page 236: with no record left, "the 3990 would accept the Space
                // Count command and present invalid track format on the Read Data command".
                _spacePastEnd = true;
                _spaceKeyLength = arg[0];
                _spaceDataLength = (arg[1] << 8) | arg[2];
                return CeDe;
            }

            if (k >= track.Count)
            {
                // "INVALID TRACK FORMAT presented if index detected before command execution is complete."
                return InvalidTrackFormat();
            }

            t = CellTime(t, track.StartCell(k));
            t = CellTime(t, track.CountEndCell(k));
            SetOrient(Orientation.Count, k);
            _spaceKeyLength = arg[0];
            _spaceDataLength = (arg[1] << 8) | arg[2];
            return CeDe;
        }

        // ---------------------------------------------------------------- sense

        private S370UnitStatus DoSense(IS370DataPath data)
        {
            if (_profile.ControlUnit == S370DasdControlUnit.Ibm3990 && IsZero(_sense))
            {
                // SVA reference page 44: a Sense not preceded by unit check is "unsolicited":
                // format 0, message 0, bytes 0-3, 5-10, 22-25, 28 and 29 zero. Of the bytes it
                // leaves out, byte 4 (device) and byte 27 (bit 0: 24-byte compatibility layout,
                // bit 1: byte 4 valid) are filled; ASSUMPTION: 30-31 (track address) stay zero
                // with byte 27 bit 2 off, as no seek argument is tied to the condition.
                _sense[4] = (byte)_profile.PhysicalDrive;
                _sense[27] = Sense27Compatibility | Sense27DeviceValid;
            }

            // GA26-1592-5 page 49: 24 bytes; SVA reference page 44: 32 bytes on the 3990.
            // Then reset to zero.
            Put(data, _sense.AsSpan(0, _profile.SenseLength));

            // Page 73: the counters are reset when Sense has transferred them.
            if (_senseIsStatistics) ResetStatistics();
            Array.Clear(_sense);
            _indexCount = 0;
            return CeDe;
        }

        private S370UnitStatus DoSenseId(IS370DataPath data)
        {
            if (_profile.ControlUnit != S370DasdControlUnit.Ibm3990)
            {
                // GA26-1661-9 page 4-58: seven bytes; sense and orientation are reset.
                Put(data, _profile.SenseIdBytes!);
                _orient = Orientation.Lost;
                return CeDe;
            }

            // SVA reference page 45 and Table 2-15 page 46: on a parallel channel 12 bytes, FF,
            // storage control type 3990, its model, device type, device model, 00, then the
            // first command information word 40 FA 01 00 (Read Configuration Data, command FA,
            // 256 bytes). Without a volume bytes 4-6 are zero (page 45).
            Span<byte> id = stackalloc byte[12];
            id.Clear();
            id[0] = 0xFF;
            id[1] = 0x39;
            id[2] = 0x90;
            id[3] = _profile.ControlUnitModel;
            if (_image != null)
            {
                byte[] rdc = Characteristics();
                id[4] = rdc[3];
                id[5] = rdc[4];
                id[6] = rdc[5];
            }

            id[8] = 0x40;
            id[9] = 0xFA;
            id[10] = 0x01;
            id[11] = 0x00;
            Put(data, id);
            _orient = Orientation.Lost;
            return CeDe;
        }

        private S370UnitStatus DoReadDeviceCharacteristics(IS370DataPath data)
        {
            if (_profile.ControlUnit == S370DasdControlUnit.Ibm3880)
            {
                // GA26-1661-9 page 4-69: 64 bytes (Figure 4-4); "Execution of this command resets
                // orientation in the control unit."
                Put(data, Characteristics3380());
                _orient = Orientation.Lost;
                return CeDe;
            }

            // SVA reference page 35 and page 37: 64 bytes, then channel end and device end; "The
            // Read Device Characteristics command resets the orientation of the storage path."
            Put(data, Characteristics());
            _orient = Orientation.Lost;
            return CeDe;
        }

        /// <summary>The 64 Read Device Characteristics bytes of the mounted 3390.</summary>
        private byte[] Characteristics()
        {
            return _profile.Ibm3390Characteristics(_image!.Cylinders)!;
        }

        private static bool IsZero(ReadOnlySpan<byte> bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                if (bytes[i] != 0) return false;
            }

            return true;
        }

        // ---------------------------------------------------------------- rotation and orientation

        /// <summary>
        /// Find the next record the head reaches (or the oriented one's successor), crossing index
        /// as needed. On index: multitrack moves to the next head; otherwise the second index in
        /// the chain is "no record found" (sense byte 1 bit 4).
        /// </summary>
        private bool NextRecord(bool includeR0, bool multitrack, ref long t, out int index, out S370UnitStatus error)
        {
            S370DasdTrack track = Track();
            int cand;
            if (_orient == Orientation.HomeAddress || _orient == Orientation.Index)
            {
                cand = 0;
            }
            else if (_orient == Orientation.Lost)
            {
                cand = FirstRecordAhead(track, t, true);
                if (cand < 0) cand = track.Count;
            }
            else
            {
                cand = _orientRecord + 1;
            }

            while (true)
            {
                if (cand == 0 && !includeR0) cand = 1;
                if (cand < track.Count)
                {
                    t = CellTime(t, track.StartCell(cand));
                    index = cand;
                    error = S370UnitStatus.None;
                    return true;
                }

                bool domain = Is3990 && InDataDomain();
                if (!CrossIndex(multitrack, ref t, out error))
                {
                    index = -1;
                    return false;
                }

                track = Track();
                cand = 0;
                if (domain && track.Count < (includeR0 ? 1 : 2))
                {
                    // Memorex 3890-2 pages 3-18, 3-21: no user record there is No Record Found.
                    _lrOp = LocateNone;
                    error = Check(0, SenseNoRecordFound, 0);
                    index = -1;
                    return false;
                }
            }
        }

        /// <summary>Wait for the next index (and count it) for the commands that search for index.</summary>
        private bool ToIndex(bool multitrack, ref long t, out S370UnitStatus error)
        {
            if (_atLocateIndex)
            {
                // A Locate Record with index orientation has brought the head here.
                _atLocateIndex = false;
                _orient = Orientation.Index;
                error = S370UnitStatus.None;
                return true;
            }

            if (!CrossIndex(multitrack, ref t, out error)) return false;
            _orient = Orientation.Index;
            return true;
        }

        private bool CrossIndex(bool multitrack, ref long t, out S370UnitStatus error)
        {
            long at = CellTime(t, 0);
            if (at == t && _orient == Orientation.Index)
            {
                // Already standing at this index: the next one is a revolution away.
                at += _profile.RevolutionNanoseconds;
            }

            t = at;
            _orient = Orientation.Index;
            error = S370UnitStatus.None;
            if (InDataDomain() && !(Is3990 && _lrOp == LocateReadData && !multitrack))
            {
                // Memorex 3890-2 page 3-18: after the last record a Read Data operation goes on
                // "according to the state of bit 0 (multitrack) in the Read command code".
                // GA26-1661-9 pages 4-25, 4-85, 4-86: in the domain of a Locate Record command
                // head switching goes on at index, to head 0 of the next cylinder at the end of a
                // cylinder, as long as the next track is in the extent.
                return NextTrackInExtent(ref t, out error);
            }

            if (multitrack)
            {
                if (_extentDefined && _head + 1 < _image!.Heads && !InExtent(_cylinder, _head + 1))
                {
                    // GA26-1661-9 page 12-4: access outside the extent is file protected.
                    error = Check(0, SenseFileProtected, 0);
                    return false;
                }

                // Page 66: with the multitrack bit the next head is selected at index. File
                // mask "inhibit all seek commands and head switching" (bits 3-4 = 11) gives file
                // protected; past the last head, end of cylinder (sense byte 1 bit 2).
                if (((_fileMask >> 3) & 3) == 3)
                {
                    error = Check(0, SenseFileProtected, 0);
                    return false;
                }

                if (_head + 1 >= _image!.Heads)
                {
                    error = Check(0, SenseEndOfCylinder, 0);
                    return false;
                }

                SelectTrack(_cylinder, _head + 1);
                _indexCount = 0;
                return true;
            }

            _indexCount++;
            if (_indexCount >= 2)
            {
                // Sense byte 1 bit 4: "Two index points sensed in command chain with no
                // intervening read in home address or data area" (GA26-1592-5 Figure 24).
                error = Check(0, SenseNoRecordFound, 0);
                return false;
            }

            return true;
        }

        /// <summary>
        /// The head switch of record overflow: at index, the next head of the cylinder, where the
        /// operation goes on in record 1 (GA26-1592-5 page 68, GA26-1661-9 page 5-5).
        /// </summary>
        /// <param name="write">A write was in progress (sense byte 3 restart command).</param>
        /// <param name="t">Machine time; moved to the index.</param>
        /// <param name="error">The unit check ending when the switch is not allowed.</param>
        /// <returns>False with <paramref name="error"/> set when the head switch cannot happen.</returns>
        private bool NextOverflowSegment(bool write, ref long t, out S370UnitStatus error)
        {
            // GA26-1661-9 page 5-6: "Head switching does not occur: In violation of the file mask;
            // Past the end of the cylinder". Sense (GA26-1592-5 Figure 24; GA26-1661-9 pages 9-3,
            // 9-4): byte 1 bit 5 file protected or bit 2 end of cylinder, each with bit 7
            // operation incomplete, and byte 3 the restart command.
            if (((_fileMask >> 3) & 3) == 3 || (_extentDefined && _head + 1 < _image!.Heads && !InExtent(_cylinder, _head + 1)))
            {
                // File mask bits 3-4 = 11 inhibit "all seek commands and head switching" (page 28);
                // a next track outside the Define Extent extent is file protected (GA26-1661-9 page 12-4).
                error = OverflowIncomplete(SenseFileProtected, write);
                return false;
            }

            if (_head + 1 >= _image!.Heads)
            {
                error = OverflowIncomplete(SenseEndOfCylinder, write);
                return false;
            }

            t = CellTime(t, 0);
            SelectTrack(_cylinder, _head + 1);
            _indexCount = 0;
            if (Track().Count < 2)
            {
                // Neither manual says what the storage control does when the next track has no
                // record after record 0. No record found, reference behaviour, no IBM source found.
                error = OverflowIncomplete(SenseNoRecordFound, write);
                return false;
            }

            error = S370UnitStatus.None;
            return true;
        }

        /// <summary>
        /// Unit check for an overflow operation that cannot go on: byte 1 <paramref name="byte1"/> and
        /// bit 7 (operation incomplete), byte 3 the restart command.
        /// </summary>
        /// <remarks>
        /// Bytes 8-13 are given as "restart information" by both manuals without a layout for
        /// these two endings; the sense is format 0 (program or system check), whose bytes 8-17
        /// are "not used" and zero (GA26-1661-9 page 9-9), so they stay zero.
        /// </remarks>
        private S370UnitStatus OverflowIncomplete(byte byte1, bool write)
        {
            S370UnitStatus status = Check(0, (byte)(byte1 | SenseOperationIncomplete), 0);

            // The restart code is byte 3 on the 3830/3880 and byte 5 on the 2314 and 2841
            // (A26-3599-4 Figure 23, GA26-5988-7 Figure 16): 06 read, 05 write in both.
            _sense[_profile.IsSixByteSense ? 5 : 3] = write ? RestartWrite : RestartRead;
            return status;
        }

        private int FirstRecordAhead(S370DasdTrack track, long t, bool includeR0)
        {
            int angle = AngleCell(t);
            for (int i = includeR0 ? 0 : 1; i < track.Count; i++)
            {
                if (track.StartCell(i) >= angle) return i;
            }

            return -1;
        }

        private void SetOrient(Orientation area, int record)
        {
            _orient = area;
            _orientRecord = record;
        }

        private int AngleCell(long t) => (int)((t % _profile.RevolutionNanoseconds) * _profile.CellsPerRevolution / _profile.RevolutionNanoseconds);

        private long CellsToNanoseconds(int cells) => (long)cells * _profile.RevolutionNanoseconds / _profile.CellsPerRevolution;

        /// <summary>The first machine time at or after <paramref name="from"/> when <paramref name="cell"/> is under the head.</summary>
        private long CellTime(long from, int cell)
        {
            long rev = _profile.RevolutionNanoseconds;
            long t = from - (from % rev) + CellsToNanoseconds(cell);
            if (t < from) t += rev;
            return t;
        }

        private void MoveTo(int cylinder, ref long t, bool count = true)
        {
            t += _profile.SeekNanoseconds(_cylinder, cylinder, _image!.Cylinders);
            if (cylinder != _cylinder)
            {
                _lastSeekReverse = cylinder < _cylinder;
                if (count) CountAccessMove();
            }

            _cylinder = cylinder;
        }

        private void SelectTrack(int cylinder, int head)
        {
            _cylinder = cylinder;
            _head = head;
            _track = null;
        }

        private S370DasdTrack Track()
        {
            if (_track == null)
            {
                _track = new S370DasdTrack(_cylinder, _head, _image!.ReadTrack(_cylinder, _head), _profile);
            }

            return _track;
        }

        private void StoreTrack(byte[] image)
        {
            _image!.WriteTrack(_cylinder, _head, image);
            Track().Replace(image);
        }

        // ---------------------------------------------------------------- command table and checks

        private bool SeekAllowed(byte code)
        {
            // Page 28, file mask bits 3-4: 00 all seeks; 01 Seek Cylinder and Seek Head;
            // 10 Seek Head; 11 none. Recalibrate needs all seeks (page 23).
            int bits = (_fileMask >> 3) & 3;
            switch (code)
            {
                case S370DasdCommand.SeekHead: return bits != 3;
                case S370DasdCommand.SeekCylinder: return bits <= 1;
                default: return bits == 0;
            }
        }

        private S370UnitStatus CheckWrite(byte code, bool format, bool prerequisite)
        {
            if (!_image!.IsWritable && (_profile.DeviceType == 0x3330 || _profile.DeviceType == 0x3350))
            {
                // The 3330 and the 3350 have a write inhibit switch (GA26-1592-5 page 2, GA26-1661-9
                // 3350 sense byte 1 bit 6), so a read-only image is a pack with the switch on READ.
                // Sense byte 0 bit 0 with byte 1 bit 6: write with the Write Inhibit switch on READ.
                return Check(SenseCommandReject, SenseWriteInhibited, 0);
            }

            if (WritesInhibited(out S370UnitStatus inhibited)) return inhibited;

            // Page 28, file mask bits 0-1: 00 no Write HA / Write R0; 01 no writes; 10 no
            // format writes; 11 all writes. A violation is command reject in initial status;
            // the manual gives no message number for it.
            int bits = _fileMask >> 6;
            bool homeOrRecord0 = code == S370DasdCommand.WriteRecord0 || code == S370DasdCommand.WriteHomeAddress || code == S370DasdCommand.WriteSpecialHomeAddress;
            bool allowed = bits == 3 || (bits == 0 && !homeOrRecord0) || (bits == 2 && !format);

            // 3990: Memorex 3890-2 pages 3-62 to 3-67, unit check ending status, message 2.
            if (!allowed) return Is3990 ? Check(SenseCommandReject, 0, MessageInvalidSequence) : Reject(0);

            // Chaining requirements (pages 55-60): unit check in initial status when not met.
            if (prerequisite) return S370UnitStatus.None;
            return Is3990 ? Check(SenseCommandReject, 0, MessageInvalidSequence) : Reject(MessageInvalidSequence);
        }

        private bool IsInTable(byte code)
        {
            switch (code)
            {
                case S370DasdCommand.NoOperation:
                case S370DasdCommand.Recalibrate:
                case S370DasdCommand.Seek:
                case S370DasdCommand.SeekCylinder:
                case S370DasdCommand.SeekHead:
                case S370DasdCommand.SetFileMask:
                case S370DasdCommand.Restore:
                case S370DasdCommand.ReadIpl:
                case S370DasdCommand.Sense:
                case S370DasdCommand.DeviceReserve:
                case S370DasdCommand.DeviceRelease:
                case S370DasdCommand.WriteData:
                case S370DasdCommand.WriteKeyAndData:
                case S370DasdCommand.WriteCkd:
                case S370DasdCommand.WriteRecord0:
                case S370DasdCommand.WriteHomeAddress:
                case S370DasdCommand.Erase:
                    return true;
                case S370DasdCommand.ReadSpecialHomeAddress:
                case S370DasdCommand.WriteSpecialHomeAddress:
                    // GA26-1661-9 pages 4-48, 4-74: 3375 and 3380 only.
                    return HasSpecialHomeAddress;
                case S370DasdCommand.DiagnosticControl:
                    return HasDiagnosticControl;
                case S370DasdCommand.DiagnosticSenseRead:
                case S370DasdCommand.ReadConfigurationData:
                case S370DasdCommand.ReadTrack:
                case S370DasdCommand.LocateRecordExtended:
                    return Is3990;
                case S370DasdCommand.SetSector:
                case S370DasdCommand.ReadSector:
                    // Rotational position sensing: not in the 2314 (A26-3599-4 Figure 19) or
                    // 2841 (GA26-5988-7 Figure 10) command tables.
                    return !_profile.IsSixByteSense;
                case S370DasdCommand.SenseId:
                    // Not in the 3830-1, 2314 or 2841 command tables (GA26-1592-5 Figure 22,
                    // A26-3599-4 Figure 19, GA26-5988-7 Figure 10).
                    // The 3830-2 has it (Sense I/O Type) with the 3344/3350 microcode (GA26-1617-5 Figure 11).
                    return _profile.ControlUnit == S370DasdControlUnit.Ibm3880 || _profile.ControlUnit == S370DasdControlUnit.Ibm3990 || _profile.ControlUnit == S370DasdControlUnit.Ibm3830Model2;
                case S370DasdCommand.ReadDeviceCharacteristics:
                    // SVA reference Table 2-2 page 30 (3990); 3880 with a 3380: GA26-1661-9 page
                    // 4-69, only with the Extended Attachment or the speed matching buffer.
                    return _profile.ControlUnit == S370DasdControlUnit.Ibm3990 || Has3880Characteristics;
                case S370DasdCommand.SpaceCount:
                    // Not in the 2314 table (A26-3599-4 Figure 19); in the 2841 one (Figure 10).
                    return _profile.ControlUnit != S370DasdControlUnit.Ibm2314;
                case S370DasdCommand.WriteSpecialCkd:
                    // GA26-1661-9 page 4-81: "not valid for 3375s and 3380s"; standard on the
                    // drives with record overflow (page 1-6, GA26-1592-5 page 58).
                    return _profile.RecordOverflow;
                case S370DasdCommand.ReadAndResetBufferedLog:
                    // In the 3830-1 and 3830-2 tables (GA26-1592-5, GA26-1617-5 Figure 11), the 3880
                    // one (GA26-1661-9 page 4-64) and the 3990 one; not on the 2314 and 2841.
                    return HasStatistics;
                case S370DasdCommand.ReadMultipleCkd:
                    return _profile.HasReadMultipleCkd;
                case S370DasdCommand.DefineExtent:
                case S370DasdCommand.LocateRecord:
                case S370DasdCommand.WriteUpdateData:
                case S370DasdCommand.WriteUpdateKeyAndData:
                case S370DasdCommand.WriteCkdNextTrack:
                    // GA26-1661-9 pages 4-23 to 4-87: 3880 with the speed matching buffer.
                    return HasLocateCommands;
            }

            byte plain = (byte)(code & 0x7F);
            return HasMultitrackForm(plain) || HasMultitrackForm(code);
        }

        private static bool HasMultitrackForm(byte code)
        {
            switch (code)
            {
                case S370DasdCommand.SearchHomeAddressEqual:
                case S370DasdCommand.SearchIdEqual:
                case S370DasdCommand.SearchIdHigh:
                case S370DasdCommand.SearchIdEqualOrHigh:
                case S370DasdCommand.SearchKeyEqual:
                case S370DasdCommand.SearchKeyHigh:
                case S370DasdCommand.SearchKeyEqualOrHigh:
                case S370DasdCommand.ReadHomeAddress:
                case S370DasdCommand.ReadCount:
                case S370DasdCommand.ReadRecord0:
                case S370DasdCommand.ReadData:
                case S370DasdCommand.ReadKeyAndData:
                case S370DasdCommand.ReadCkd:
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsFormatWrite(byte code) => code == S370DasdCommand.WriteCkd || code == S370DasdCommand.WriteRecord0 || code == S370DasdCommand.Erase || code == S370DasdCommand.WriteSpecialCkd || code == S370DasdCommand.WriteHomeAddress || code == S370DasdCommand.WriteSpecialHomeAddress;

        private static bool NeedsTrack(byte code)
        {
            // GA26-1661-9 page 4-6: a saved seek starts with "a Set Sector, read, search, write
            // ... or Space Count command".
            switch (code)
            {
                case S370DasdCommand.SetSector:
                case S370DasdCommand.SpaceCount:
                case S370DasdCommand.ReadMultipleCkd:
                case S370DasdCommand.WriteData:
                case S370DasdCommand.WriteKeyAndData:
                case S370DasdCommand.WriteCkd:
                case S370DasdCommand.WriteSpecialCkd:
                case S370DasdCommand.WriteRecord0:
                case S370DasdCommand.Erase:
                case S370DasdCommand.ReadTrack:
                case S370DasdCommand.WriteHomeAddress:
                case S370DasdCommand.ReadSpecialHomeAddress:
                case S370DasdCommand.WriteSpecialHomeAddress:
                    return true;
                default:
                    return HasMultitrackForm(code);
            }
        }

        /// <summary>Hold status for the program and tell the channel.</summary>
        private void Raise(S370UnitStatus status)
        {
            _pending |= status;
            _signals?.StatusPending();
        }

        /// <summary>The drive went from not ready to ready (a volume was mounted).</summary>
        private void RaiseReady()
        {
            switch (_profile.ControlUnit)
            {
                case S370DasdControlUnit.Ibm3830Model1:
                    // GA26-1592-5 page 15: the drive has pending status when "The drive changes
                    // from not ready to ready"; attention is "Not used by the 3830".
                    Raise(S370UnitStatus.DeviceEnd);
                    break;
                case S370DasdControlUnit.Ibm3880:
                    if (_profile.DeviceType == 0x3380 || _profile.DeviceType == 0x3375)
                    {
                        // GA26-1661-9 pages 2-5 and 2-6: attention, device end and unit exception
                        // indicate a not ready to ready transition (3375 and 3380).
                        Raise(S370UnitStatus.Attention | S370UnitStatus.DeviceEnd | S370UnitStatus.UnitException);
                    }
                    else
                    {
                        // Page 2-9: "The device has gone from a not ready status to a ready
                        // status"; "Device end status is the only condition that can be pending in a device."
                        Raise(S370UnitStatus.DeviceEnd);
                    }

                    break;
                case S370DasdControlUnit.Ibm3830Model2:
                case S370DasdControlUnit.Ibm2314:
                case S370DasdControlUnit.Ibm2841:
                    // GA26-1617-5 page 9: device end when "The drive changes from not ready to
                    // ready"; "Attention: Not used by the 3830-2".
                    // A26-3599-4 page 48, GA26-5988-7 (two-channel switch): a module going from
                    // not ready to ready gives device end; attention is not used.
                    Raise(S370UnitStatus.DeviceEnd);
                    break;
                default:
                    // 3990: Memorex 3890-2 page 3-4, Table 3-2: attention, device end and unit
                    // exception on the not ready to ready transition.
                    Raise(S370UnitStatus.Attention | S370UnitStatus.DeviceEnd | S370UnitStatus.UnitException);
                    break;
            }
        }

        private static NotSupportedException NotModeled(string what) => new NotSupportedException("IBM DASD: " + what + " is not modeled yet.");

        private S370UnitStatus Reject(int message)
        {
            _sense[0] = SenseCommandReject;
            _sense[7] = (byte)message;
            FillDeviceBytes();
            return S370UnitStatus.UnitCheck;
        }

        private S370UnitStatus FileProtected()
        {
            // Page 28: a Seek against the file mask gives unit check in initial status, file
            // protected in the sense (end of cylinder not set).
            _sense[1] = SenseFileProtected;
            FillDeviceBytes();
            return S370UnitStatus.UnitCheck;
        }

        private S370UnitStatus InvalidTrackFormat() => Check(0, SenseInvalidTrackFormat, 0);

        private S370UnitStatus Check(byte byte0, byte byte1, int message)
        {
            _sense[0] = byte0;
            _sense[1] = byte1;
            _sense[7] = (byte)message;
            FillDeviceBytes();
            _orient = Orientation.Lost;
            return CeDe | S370UnitStatus.UnitCheck;
        }

        /// <summary>Sense bytes 4-6: drive and last seek address, in the layout of each control unit.</summary>
        private void FillDeviceBytes()
        {
            int drive = _profile.PhysicalDrive & 7;
            if (_profile.IsSixByteSense)
            {
                // Byte 5 is the overflow restart code (set by OverflowIncomplete) or zero; byte 2
                // holds equipment checks only; bytes 6 and up are not transferred. End of cylinder
                // in byte 3 goes with byte 1 bit 2.
                bool endOfCylinder = (_sense[1] & SenseEndOfCylinder) != 0;
                if (_profile.ControlUnit == S370DasdControlUnit.Ibm2314)
                {
                    // A26-3599-4 Figure 23 (page 24): byte 3 bit 1 on line, bit 5 end of
                    // cylinder; byte 4 bits 4-7 the module (A = 0000).
                    _sense[3] = (byte)(0x40 | (endOfCylinder ? 0x04 : 0));
                    _sense[4] = (byte)drive;
                }
                else
                {
                    // GA26-5988-7 Figure 16 (page 19), 2311 column: byte 3 bit 0 ready, bits 1
                    // and 4 on line, bit 5 end of cylinder; byte 4 not used.
                    _sense[3] = (byte)(0x80 | 0x40 | 0x08 | (endOfCylinder ? 0x04 : 0));
                    _sense[4] = 0;
                }

                _sense[5] = 0;
                return;
            }

            switch (_profile.Layout)
            {
                case S370DasdLayoutRule.Ibm3330:
                    // GA26-1592-5 Figure 25: byte 4 bits 2-7 the drive code A-H; byte 5 cylinder
                    // low; byte 6 bit 0 reverse seek, bit 1 cylinder 256, bits 3-7 head.
                    // On the 3880 (GA26-1661-9 pages 8-6, 8-7): byte 4 bits 0-1 the controller
                    // (0 here: one controller) and bits 2-7 the same codes; byte 6 bit 0 not used;
                    // Model 11: bit 1 cylinder 512, bit 2 cylinder 256.
                    _sense[4] = DriveCodes3330[drive];
                    _sense[5] = (byte)_cylinder;
                    if (_profile.ControlUnit == S370DasdControlUnit.Ibm3830Model1)
                    {
                        _sense[6] = (byte)((_lastSeekReverse ? 0x80 : 0) | ((_cylinder & 0x100) != 0 ? 0x40 : 0) | (_head & 0x1F));
                    }
                    else if (_profile.DeviceModel == 0x11)
                    {
                        _sense[6] = (byte)(((_cylinder & 0x200) != 0 ? 0x40 : 0) | ((_cylinder & 0x100) != 0 ? 0x20 : 0) | (_head & 0x1F));
                    }
                    else
                    {
                        _sense[6] = (byte)(((_cylinder & 0x100) != 0 ? 0x40 : 0) | (_head & 0x1F));
                    }

                    break;
                case S370DasdLayoutRule.Ibm3350:
                    // GA26-1661-9 chapter 9: byte 4 one bit per drive (bit 0 = drive 0); byte 6
                    // bit 1 cylinder 512, bit 2 cylinder 256, bits 3-7 head.
                    _sense[4] = (byte)(0x80 >> drive);
                    _sense[5] = (byte)_cylinder;
                    _sense[6] = (byte)(((_cylinder & 0x200) != 0 ? 0x40 : 0) | ((_cylinder & 0x100) != 0 ? 0x20 : 0) | (_head & 0x1F));
                    break;
                case S370DasdLayoutRule.Ibm3340:
                    // GA26-1661-9 pages 10-6 and 10-7: byte 4 one bit per drive (bit 0 = A);
                    // byte 6 bit 0 and bit 3 zero on a 3340, bit 1 cylinder 512, bit 2 cylinder
                    // 256, bits 4-7 the logical track (head).
                    _sense[4] = (byte)(0x80 >> drive);
                    _sense[5] = (byte)_cylinder;
                    _sense[6] = (byte)(((_cylinder & 0x200) != 0 ? 0x40 : 0) | ((_cylinder & 0x100) != 0 ? 0x20 : 0) | (_head & 0x0F));
                    break;
                case S370DasdLayoutRule.Ibm3375:
                    // GA26-1661-9 pages 11-6 and 11-7: byte 4 bit 0 Model D1 (not set), bits 3-4
                    // the controller (0: one controller), bits 5-7 the device address; byte 6
                    // bit 0 cylinder 512, bit 1 cylinder 256, bits 4-7 head.
                    _sense[4] = (byte)(drive & 0x07);
                    _sense[5] = (byte)_cylinder;
                    _sense[6] = (byte)(((_cylinder & 0x200) != 0 ? 0x80 : 0) | ((_cylinder & 0x100) != 0 ? 0x40 : 0) | (_head & 0x0F));
                    break;
                case S370DasdLayoutRule.Ibm3380:
                    // GA26-1661-9 chapter 12: byte 4 bits 4-6 spindle address, bit 7 actuator
                    // (taken from PhysicalDrive: spindle = drive / 2, actuator = drive AND 1 -
                    // a chosen mapping); byte 6 bit 1 cylinder 1024, 2 = 512, 3 = 256, bits 4-7 head.
                    _sense[4] = (byte)(((drive >> 1) << 1) | (drive & 1));
                    _sense[5] = (byte)_cylinder;
                    _sense[6] = (byte)(((_cylinder & 0x400) != 0 ? 0x40 : 0) | ((_cylinder & 0x200) != 0 ? 0x20 : 0) | ((_cylinder & 0x100) != 0 ? 0x10 : 0) | (_head & 0x0F));
                    break;
                case S370DasdLayoutRule.Ibm3390:
                    // 3990, 24-byte compatibility sense (SVA reference chapter 3, used for every
                    // format 0 program check, page 145): byte 4 the device address (page 152;
                    // the drive does not know its channel address, so PhysicalDrive is given);
                    // byte 5 cylinder low; byte 6 bits 0-3 cylinder 2048-256, bits 4-7 head
                    // (page 153); byte 27 bit 0 compatibility layout, bit 1 byte 4 valid, bit 2
                    // bytes 29-31 valid (page 161); bytes 29-31 cylinder high, cylinder low,
                    // head (page 162). The seek address is the last one the drive took.
                    _sense[4] = (byte)_profile.PhysicalDrive;
                    _sense[5] = (byte)_cylinder;
                    _sense[6] = (byte)(((_cylinder >> 4) & 0xF0) | (_head & 0x0F));
                    _sense[27] = Sense27Compatibility | Sense27DeviceValid | Sense27TrackValid;
                    _sense[29] = (byte)((_cylinder >> 8) & 0x0F);
                    _sense[30] = (byte)_cylinder;
                    _sense[31] = (byte)(_head & 0x0F);
                    break;
            }
        }

        private void ClearAnchors()
        {
            _anchorIdEqual = false;
            _anchorKeyEqual = false;
            _anchorHaEqual = false;
            _anchorFormat = false;
            _anchorOnOverflowSegment = false;
        }

        private static int Take(IS370DataPath data, Span<byte> into)
        {
            int n = 0;
            while (n < into.Length && data.TryTakeByte(out byte b)) into[n++] = b;
            return n;
        }

        /// <summary>Give bytes to the channel; the device goes on to the end of the area when it stops taking them.</summary>
        private static bool Put(IS370DataPath data, ReadOnlySpan<byte> bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                if (!data.TryPutByte(bytes[i])) return false;
            }

            return true;
        }

        /// <summary>Unsigned compare of the drive's bytes with the argument, over the argument's length.</summary>
        private static int Compare(ReadOnlySpan<byte> drive, ReadOnlySpan<byte> argument)
        {
            for (int i = 0; i < argument.Length; i++)
            {
                if (drive[i] != argument[i]) return drive[i] > argument[i] ? 1 : -1;
            }

            return 0;
        }

        private enum Orientation
        {
            Lost = 0,
            Index = 1,
            HomeAddress = 2,
            Count = 3,
            Key = 4,
            Data = 5,
        }
    }
}
