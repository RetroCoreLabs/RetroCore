//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers;
using System.Numerics;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Buses.S370Channel;

namespace RetroCore.Devices.S370.Tape
{
    /// <summary>
    /// Gives the machine time in nanoseconds, the same clock the channel subsystem's scheduler ticks carry.
    /// </summary>
    /// <returns>Machine time in nanoseconds.</returns>
    public delegate long S370TapeClock();

    /// <summary>
    /// One IBM 3420 magnetic tape unit with its 3803 Model 2 tape control, as one device on an
    /// S/370 channel, holding a tape image (<see cref="AwsTapeImage"/>).
    /// </summary>
    /// <remarks>
    /// <para><b>Source.</b> IBM GA32-0021-1, 3803 Model 2 / 3420 Models 4, 6 and 8 Magnetic Tape
    /// Subsystems Description (March 1974): commands pages 21-28 (Figure 6), status pages 37-38,
    /// sense pages 38-46, timing Figure 1 page 12. The same tables are in S229-6019-2.</para>
    /// <para><b>Burst commands</b> (Read, Read Backward, Write, Sense) move data in
    /// <see cref="Execute"/> and end with channel end and device end after the block's time.
    /// <b>Motion commands</b> (Rewind, Rewind Unload, Erase Gap, Write Tape Mark, the space
    /// commands) give channel end in initial status from <see cref="Select"/> (page 24, "Channel
    /// End is signaled when the command is accepted"); the unit stays busy and gives device end
    /// later through <see cref="IS370DeviceSignals.StatusPending"/>, from <see cref="Clock"/>.
    /// The machine must therefore put the drive on its scheduler.</para>
    /// <para><b>Position.</b> The tape position is a block number in the image. For timing and
    /// the end-of-tape marker it is turned into inches from load point: every block is its
    /// bytes at the current density plus one interblock gap. CHOSEN: the image keeps no density
    /// and no erased gaps, so the whole tape is measured at the current Mode Set 2 density and
    /// Erase Gap does not move the position.</para>
    /// <para><b>Timing.</b> CHOSEN model built from the Figure 1 figures: the tape stops between
    /// commands; a block (or tape mark) takes the nominal access time for its direction and
    /// density plus its length and one gap at tape speed; Read Backward and the backspace
    /// commands use the forward figures (Figure 1 gives none for backward); Rewind takes the
    /// full-reel rewind time in proportion to the distance from load point.</para>
    /// <para><b>Also built:</b> Data Security Erase (page 26), Loop Write-To-Read and Diagnostic
    /// Mode Set (pages 25, 27), Request Track-In-Error after a nine-track NRZI read (page 24),
    /// device end when the unit becomes ready (page 25 note, page 40 footnote).</para>
    /// <para><b>One tape unit per tape control.</b> The 3803 can serve up to eight units and
    /// answers "tape control busy" to all of them during some commands (page 26); that sharing is
    /// not modeled: each drive object is a unit with its own control.</para>
    /// </remarks>
    public sealed partial class S370TapeDrive : IS370Device, IS370SignalingDevice, IS370ResettableDevice, IS370ChainAwareDevice, IS370SelectionRefusedDevice,
        IS370MultiPathDevice, IWakeableDevice
    {
        private readonly S370TapeProfile _profile;
        private readonly S370TapeClock _clock;
        private readonly S370TapeControl _control;
        // Per channel interface (0 = A, 1 = B; the channel paths of IS370MultiPathDevice): the
        // signals the channel gave, the status stacked for that interface, and whether a chain is
        // open there.
        private readonly IS370DeviceSignals?[] _signals = new IS370DeviceSignals?[2];
        private readonly S370UnitStatus[] _pending = new S370UnitStatus[2];
        private readonly bool[] _chainOpen = new bool[2];

        // The interface the current or last accepted command came on (device end goes back to it,
        // MLM 58-012 "Device End"; mode settings are taken from it on a 2804).
        private int _opIface;

        // The interface that is owed the device end when the unit next becomes ready.
        // INTERPRETATION: the one that got the not-ready unit check (or started the Rewind Unload).
        private int _deviceEndOnReadyIface;

        // Per interface: a selection there was refused with busy while the unit was busy (moving
        // tape); device end is owed when the unit becomes not busy (GA32-0021-1 page 38, Device
        // End item 6; page 40 footnote **).
        private readonly bool[] _deviceEndWhenFree = new bool[2];

        // The scheduler's wake and this device's scheduler clock (null and 0 until registered).
        private DeviceWake? _wake;
        private double _clockHz;
        private AwsTapeImage? _image;

        // Tape unit state.
        private bool _ready;
        private int _position;
        private bool _tapeIndicate;
        private bool _backward;
        private bool _writeStatus;
        private bool _lastWasEraseGap;

        // Chain state, cleared when the channel program ends (ChainEnded).
        // True when the command before this one in the same chain was Erase Gap (page 26, DSE).
        private bool _eraseGapInChain;

        // True after a Diagnostic Mode Set in this chain (page 27: it "affects only operations
        // for the command chain in which it is issued").
        private bool _diagnosticChain;

        // The last command was a Loop Write-To-Read (sense byte 4 bit 5, page 43).
        private bool _lastWasLoopWriteToRead;

        // The last tape operation was a read or read backward at 800 BPI nine-track NRZI
        // (page 24, Request Track-In-Error then conditions a corrective read).
        private bool _lastWasNrziRead;

        // The track-in-error byte the program sent with the last Request Track-In-Error.
        private byte _requestedTrackInError;

        // The Request Track-In-Error accepted at selection follows a read it can condition.
        private bool _tieConditionsRead;

        // Device end is owed when the unit next becomes ready: a selection got unit check for
        // not ready, or a Rewind/Unload unloaded the tape (page 25 note, page 40 footnote **).
        private bool _deviceEndOnReady;
        private S370TapeDensity _density = S370TapeDensity.PhaseEncoded1600;

        // Sense byte 0, kept until the next command other than Sense, Test I/O or No-Op (page 39).
        private byte _sense0;

        // Sense byte 3, kept like byte 0: bit 0 R/W VRC (page 42).
        private byte _sense3;

        // Sense byte 7, kept like byte 0: the tape-bottomed bits of blank tape (page 44).
        private byte _sense7;

        // The last tape operation was a seven-track read or read backward (page 24: a Request
        // TIE after it "controls the read clipping level").
        private bool _lastWasSevenTrackRead;

        // A motion command in progress: the status it raises at _motionEnd.
        private bool _moving;
        private long _motionEnd;
        private S370UnitStatus _motionStatus;
        private bool _unloadAtEnd;

        // A 2401 on a 2803 (A22-6866-4) rather than a 3420 on a 3803 (GA32-0021-1).
        private readonly bool _is2401;

        // The control is held by this unit's motion command until _controlReleaseAt, when that
        // comes before the device end (a 2401 Rewind: rewind disconnect time, Figure 39).
        private bool _controlHeldApart;
        private long _controlReleaseAt;

        // A 2401 Rewind Unload: after its ending status the unit goes on rewinding and unloading
        // until _unloadEnd (Figure 39 rewind-unload time); it is busy until then, then not ready.
        private bool _unloading;
        private long _unloadEnd;

        // The direction status the 2401 holds for the Figure 39 motion change times: the last
        // operation was backward / was a write-type one.
        private bool _lastWasWriteType;

        // A Rewind is moving tape back to load point (until its device end).
        private bool _rewinding;

        // A 2401 Model 1-3 is past the end-of-tape marker with TI turned off by a backward
        // operation (A22-6866-4 Figure 15, page 14): moving forward does not sense the marker again.
        private bool _tiOffPastMarker;

        private const S370UnitStatus CeDe = S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;

        // A22-6866-4 Figure 39 (page 50), with PE and NRZI tape controls alike: rewind order
        // disconnect time 30 ms, rewind-unload order disconnect time 45 ms.
        private const long Rewind2401DisconnectNanoseconds = 30_000_000;
        private const long RewindUnload2401DisconnectNanoseconds = 45_000_000;

        // A22-6866-4 page 13: Erase Gap erases "for a distance of approximately 3-1/2 inches".
        private const double EraseGap2401Inches = 3.5;

        // Sense byte 0 (page 39).
        private const byte SenseCommandReject = 0x80;
        private const byte SenseInterventionRequired = 0x40;
        private const byte SenseWordCountZero = 0x02;
        private const byte SenseEquipmentCheck = 0x10;
        private const byte SenseDataCheck = 0x08;
        private const byte SenseDataConverterCheck = 0x01;
        private const byte Sense3Vrc = 0x80;
        private const byte Sense3MultipleTrack = 0x40;
        private const byte Sense3Envelope = 0x08;

        // Sense byte 7 bits 1 and 2: tape bottomed in the left and in the right column (page 44).
        private const byte Sense7TapeBottomed = 0x60;

        /// <summary>Number of sense bytes (page 23: "There are 24 bytes of sense data").</summary>
        public const int SenseLength = 24;

        /// <summary>Number of 2401 sense bytes (A22-6866-4 page 22: "a maximum of six can be transferred").</summary>
        public const int SenseLength2401 = 6;

        /// <summary>
        /// Creates a tape unit with no tape loaded (not ready).
        /// </summary>
        /// <param name="profile">The 3420 model.</param>
        /// <param name="clock">The machine clock.</param>
        public S370TapeDrive(S370TapeProfile profile, S370TapeClock clock)
            : this(profile, clock, DefaultControl(profile))
        {
        }

        /// <summary>Creates a tape unit attached to a given tape control.</summary>
        /// <param name="profile">The 3420 model.</param>
        /// <param name="clock">Reads emulated time in nanoseconds.</param>
        /// <param name="control">The 3803 the unit hangs on; its Mode Set 1 setting is shared by every unit on it.</param>
        public S370TapeDrive(S370TapeProfile profile, S370TapeClock clock, S370TapeControl control)
        {
            ArgumentNullException.ThrowIfNull(profile);
            ArgumentNullException.ThrowIfNull(clock);
            ArgumentNullException.ThrowIfNull(control);
            if (profile.SevenTrack && !control.SevenTrackFeature)
            {
                throw new ArgumentException("A seven-track unit needs the seven-track feature on its tape control too (GA32-0021-1 page 16, A22-6866-4 page 21).", nameof(control));
            }

            bool is2401 = profile.Family == S370TapeFamily.Ibm2401;
            if (is2401 != control.Is2803)
            {
                throw new ArgumentException("A 3420 goes on a 3803 and a 2401 on a 2803 (GA32-0021-1 page 9, A22-6866-4 page 10).", nameof(control));
            }

            if (is2401 && profile.Model >= 4 && control.Model == S370TapeControlModel.Ibm2803Model1)
            {
                throw new ArgumentException("The 2803 Model 1 controls 2401 Models 1, 2 and 3 only (A22-6866-4 page 10).", nameof(control));
            }

            if (is2401 && profile.Model >= 4 && control.Model == S370TapeControlModel.Ibm2804Model1)
            {
                throw new ArgumentException("The 2804 Model 1 controls 2401 Models 1, 2 and 3 only (A22-6866-4 page 10).", nameof(control));
            }

            _is2401 = is2401;

            // A22-6866-4 page 9: Models 1-3 record 800 BPI NRZI; Models 4-6 1600 BPI (the reset
            // nine-track mode, page 15).
            if (is2401 && profile.Model < 4) _density = S370TapeDensity.Nrzi800;

            control.Attach(this);
            _profile = profile;
            _clock = clock;
            _control = control;
        }

        /// <summary>The tape control the unit is attached to.</summary>
        public S370TapeControl Control => _control;

        /// <inheritdoc/>
        public ushort DeviceType => _profile.DeviceType;

        /// <summary>Gets the tape unit model.</summary>
        public S370TapeProfile Profile => _profile;

        /// <summary>Gets the loaded tape image, or null.</summary>
        public AwsTapeImage? Image => _image;

        /// <summary>Gets a value indicating whether the unit is ready (tape loaded, not unloaded).</summary>
        public bool Ready => _ready;

        /// <summary>Gets the block number the tape stands before (0 = load point).</summary>
        public int Position => _position;

        /// <summary>Gets a value indicating whether the tape is at load point.</summary>
        public bool AtLoadPoint => _ready && _position == 0;

        /// <summary>Gets a value indicating whether the end-of-tape marker has been passed forward (Tape Indicate).</summary>
        public bool TapeIndicate => _tapeIndicate;

        /// <summary>Gets a value indicating whether the reel is file protected (no write enable ring: a read-only image).</summary>
        public bool FileProtected => _image != null && !_image.IsWritable;

        /// <summary>Gets the density set by the last Mode Set 2. CHOSEN start value: 1600 BPI, which every model has.</summary>
        public S370TapeDensity Density => _density;

        /// <summary>Gets the track-in-error byte the program sent with the last Request Track-In-Error (page 24).</summary>
        public byte RequestedTrackInError => _requestedTrackInError;

        /// <inheritdoc/>
        public S370UnitStatus PendingStatus => _pending[0];

        /// <inheritdoc/>
        public bool Busy => BusyOn(0);

        /// <summary>
        /// Gets the number of channel paths: 2 with the 3803 two-channel switch or on a 2804
        /// (interface B), else 1. The machine attaches path 1 at the address the unit has on the
        /// second channel with <see cref="S370ChannelSubsystem.Attach(ushort, IS370MultiPathDevice, int)"/>.
        /// </summary>
        public int PathCount => _control.InterfaceCount;

        /// <summary>
        /// Load a tape (the operator mounts the reel and presses LOAD/REWIND and START): the
        /// unit becomes ready at load point. The drive does not dispose the image.
        /// </summary>
        /// <param name="image">The tape image.</param>
        /// <remarks>
        /// Device end on becoming ready: page 40 footnote ** ("Following a Unit Check (due to
        /// Non-existent or Not ready) or Busy indication, Device End is signaled when the tape
        /// unit becomes ready and not rewinding") and the page 25 note on Rewind/Unload ("Device
        /// End is signaled again when the operator reloads tape, presses START, and the tape
        /// unit goes from 'not ready' to 'ready'"). When either has happened since the unit was
        /// last ready, loading raises device end through <see cref="IS370DeviceSignals.StatusPending"/>.
        /// Device End item 7 on page 38 ("On the first initial selection after the tape unit
        /// becomes ready if the tape control has not been armed") does not say what status that
        /// selection gives, so nothing is done for it.
        /// </remarks>
        public void Load(AwsTapeImage image)
        {
            ArgumentNullException.ThrowIfNull(image);
            if (_moving || _unloading) throw new InvalidOperationException("The tape unit is moving tape.");
            _image = image;
            _ready = true;
            _position = 0;
            _tapeIndicate = false;
            _backward = false;
            _writeStatus = false;
            _lastWasEraseGap = false;
            _lastWasNrziRead = false;
            if (_deviceEndOnReady)
            {
                _deviceEndOnReady = false;
                Raise(_deviceEndOnReadyIface, S370UnitStatus.DeviceEnd);
            }

            PresentDeviceEndsWhenFree();
        }

        /// <summary>Take the tape away (the operator removes the reel): the unit becomes not ready.</summary>
        public void Remove()
        {
            _image = null;
            _ready = false;
            _position = 0;
            _tapeIndicate = false;
        }

        /// <inheritdoc/>
        public void Connect(IS370DeviceSignals signals) => ConnectOn(0, signals);

        /// <inheritdoc/>
        public void ClearPendingStatus() => ClearPendingOn(0);

        /// <summary>
        /// The channel program ended: the chain-only state (Erase Gap before Data Security Erase,
        /// Diagnostic Mode Set) goes (pages 26 and 27).
        /// </summary>
        public void ChainEnded() => ChainEndedOn(0);

        /// <summary>
        /// The channel signals system reset (I/O system reset, GA22-7000-4 page 195): the
        /// status the tape unit holds is dropped ("Status information in the device and control
        /// unit is reset").
        /// </summary>
        /// <remarks>
        /// A motion command still moving tape (Rewind, Rewind Unload, a space or erase gap
        /// after its channel end) is mechanical motion, which "proceeds to the normal stopping
        /// point" with the unit busy until then (page 195, which names "rewinding magnetic tape").
        /// Its device end, with the status the motion found, still comes at the end: page 195
        /// allows "an interruption condition ... upon completing any mechanical operation", and
        /// the 3803/3420 manual read (GA32-0021-1) says nothing more about system reset than that
        /// it ends a Sense Reserve (page 23), which is not modeled. No data transfer runs between
        /// scheduler ticks here, so none is cut short. The sense bytes are kept: neither manual
        /// counts them as status.
        /// </remarks>
        public void SystemReset() => SystemResetOn(0);

        /// <summary>
        /// Gets the 24 sense bytes as a Sense command would give them now.
        /// </summary>
        /// <returns>The sense bytes.</returns>
        public byte[] SenseBytes()
        {
            byte[] s = new byte[SenseLength];
            BuildSense(s);
            if (!_is2401) return s;
            byte[] six = new byte[SenseLength2401];
            Array.Copy(s, six, SenseLength2401);
            return six;
        }

        /// <inheritdoc/>
        public S370UnitStatus Select(byte command) => SelectOn(0, command);

        /// <inheritdoc/>
        public S370UnitStatus Execute(byte command, IS370DataPath data, out long nanoseconds) => ExecuteOn(0, command, data, out nanoseconds);

        /// <inheritdoc/>
        public void SelectionRefused(S370UnitStatus answer) => SelectionRefusedOn(0, answer);

        /// <inheritdoc/>
        S370UnitStatus IS370MultiPathDevice.PendingStatusOn(int path) => PendingOn(path);

        /// <inheritdoc/>
        bool IS370MultiPathDevice.BusyOn(int path) => BusyOn(path);

        /// <inheritdoc/>
        /// <remarks>Always true: no manual read says a 3803 or 2804 interface can be switched off.</remarks>
        bool IS370MultiPathDevice.OperationalOn(int path) => true;

        /// <inheritdoc/>
        void IS370MultiPathDevice.ClearPendingStatusOn(int path) => ClearPendingOn(path);

        /// <inheritdoc/>
        S370UnitStatus IS370MultiPathDevice.SelectOn(int path, byte command) => SelectOn(path, command);

        /// <inheritdoc/>
        S370UnitStatus IS370MultiPathDevice.ExecuteOn(int path, byte command, IS370DataPath data, out long nanoseconds) => ExecuteOn(path, command, data, out nanoseconds);

        /// <inheritdoc/>
        void IS370MultiPathDevice.ConnectOn(int path, IS370DeviceSignals signals) => ConnectOn(path, signals);

        /// <inheritdoc/>
        void IS370MultiPathDevice.ChainEndedOn(int path) => ChainEndedOn(path);

        /// <inheritdoc/>
        void IS370MultiPathDevice.SystemResetOn(int path) => SystemResetOn(path);

        /// <inheritdoc/>
        /// <remarks>
        /// False: GA32-0021-1 page 37 (Busy item 2) gives busy for any command, other than Test
        /// I/O, while status is stacked, which is the channel's own answer.
        /// </remarks>
        bool IS370MultiPathDevice.SelectsWithPendingStatusOn(int path, byte command) => false;

        /// <inheritdoc/>
        void IS370MultiPathDevice.SelectionRefusedOn(int path, S370UnitStatus answer) => SelectionRefusedOn(path, answer);

        /// <summary>Stacked status for one interface.</summary>
        /// <param name="iface">The interface.</param>
        /// <returns>The status.</returns>
        internal S370UnitStatus PendingOn(int iface) => _pending[iface];

        /// <summary>
        /// Busy as the channel on <paramref name="iface"/> sees it before selection: the unit is
        /// moving tape for a command that interface started. A unit moving for the other
        /// interface answers at selection instead, with the switch's short busy or the 2804's
        /// control unit busy (MLM 58-011; A22-6866-4 page 28, address interference).
        /// </summary>
        /// <param name="iface">The interface.</param>
        /// <returns>True when busy.</returns>
        internal bool BusyOn(int iface) => (_moving || _unloading) && (_control.InterfaceCount == 1 || _opIface == iface);

        /// <summary>True when the unit is moving tape for a command started on <paramref name="iface"/>.</summary>
        /// <param name="iface">The interface.</param>
        /// <returns>True when operating there.</returns>
        internal bool OperatingOn(int iface) => (_moving || _unloading) && _opIface == iface;

        /// <summary>
        /// The channel on <paramref name="iface"/> refused a selection with busy without asking
        /// the unit (START I/O or TEST I/O while the unit moves tape for that interface). On a
        /// 3803 device end is then owed when the unit becomes not busy (GA32-0021-1 page 38,
        /// Device End item 6: "When a tape unit becomes not busy after selection was attempted
        /// while it was busy"). A refusal for stacked status alone (page 37, Busy item 2) owes
        /// nothing: the unit was not busy.
        /// </summary>
        /// <param name="iface">The interface.</param>
        /// <param name="answer">The status the program was given.</param>
        internal void SelectionRefusedOn(int iface, S370UnitStatus answer)
        {
            if ((answer & S370UnitStatus.Busy) != 0 && (_moving || _unloading)) OweDeviceEndWhenFree(iface);
        }

        /// <summary>Keeps the channel's signals for one interface.</summary>
        /// <param name="iface">The interface.</param>
        /// <param name="signals">The signals.</param>
        internal void ConnectOn(int iface, IS370DeviceSignals signals)
        {
            ArgumentNullException.ThrowIfNull(signals);
            _signals[iface] = signals;
        }

        /// <summary>
        /// The control presents a Control Unit End on its own at this unit's address on
        /// <paramref name="iface"/> (a 2401 Rewind freed the 2803 before its device end,
        /// A22-6866-4 page 29; the two-channel switch became available, MLM 58-011; the 2804
        /// alternate interface went idle, A22-6866-4 page 28).
        /// </summary>
        /// <param name="iface">The interface.</param>
        internal void PresentControlUnitEnd(int iface) => Raise(iface, S370UnitStatus.ControlUnitEnd);

        /// <summary>The channel on one interface took or cleared this unit's stacked status.</summary>
        /// <param name="iface">The interface.</param>
        internal void ClearPendingOn(int iface)
        {
            S370UnitStatus taken = _pending[iface];
            _pending[iface] = S370UnitStatus.None;
            _control.StatusTaken(this, iface, taken);
        }

        /// <summary>The channel program on one interface ended.</summary>
        /// <param name="iface">The interface.</param>
        internal void ChainEndedOn(int iface)
        {
            _eraseGapInChain = false;
            _diagnosticChain = false;
            if (!_chainOpen[iface]) return;
            _chainOpen[iface] = false;
            _control.ChainEnded(iface);
        }

        /// <summary>
        /// System reset from one interface: drops the status stacked for it, and the reserve,
        /// contingent connection and owed Control Unit End that interface holds (MLM 58-011: a
        /// reset "can be accepted only from the operating channel", so the other interface's
        /// state stays).
        /// </summary>
        /// <param name="iface">The interface.</param>
        internal void SystemResetOn(int iface)
        {
            _pending[iface] = S370UnitStatus.None;
            _chainOpen[iface] = false;
            _deviceEndWhenFree[iface] = false;
            _control.InterfaceReset(iface);
        }

        /// <summary>Initial selection on one interface.</summary>
        /// <param name="iface">The interface.</param>
        /// <param name="command">The command.</param>
        /// <returns>The initial status.</returns>
        internal S370UnitStatus SelectOn(int iface, byte command)
        {
            S370UnitStatus status = SelectCore(iface, command);
            if (RetroCore.CPU.S370.S370Log.IsOn(RetroCore.CPU.S370.S370LogCategory.Tape)) LogCommand(command, status, false);
            if ((status & S370UnitStatus.Busy) == 0)
            {
                // The command was taken (or ended at once): the chain runs on this interface.
                _control.CommandAccepted(this, iface, command, !_chainOpen[iface]);
                _chainOpen[iface] = true;
            }

            if ((status & S370UnitStatus.UnitCheck) != 0) _control.StatusTaken(this, iface, status);
            return status;
        }

        /// <summary>Executes an accepted command for one interface.</summary>
        /// <param name="iface">The interface.</param>
        /// <param name="command">The command.</param>
        /// <param name="data">The data path.</param>
        /// <param name="nanoseconds">The time the transfer took.</param>
        /// <returns>The ending status.</returns>
        internal S370UnitStatus ExecuteOn(int iface, byte command, IS370DataPath data, out long nanoseconds)
        {
            S370UnitStatus status = ExecuteCore(command, data, out nanoseconds);
            if (RetroCore.CPU.S370.S370Log.IsOn(RetroCore.CPU.S370.S370LogCategory.Tape)) LogCommand(command, status, true);
            if ((status & S370UnitStatus.UnitCheck) != 0) _control.StatusTaken(this, iface, status);
            return status;
        }

        private S370UnitStatus SelectCore(int iface, byte command)
        {
            // Busy (page 37, bit 3): a command while the unit is moving tape, or while status is
            // stacked. START I/O checks both before it gets here; a chained command does not.
            if (_pending[iface] != S370UnitStatus.None)
            {
                S370UnitStatus stacked = S370UnitStatus.Busy | _pending[iface];
                ClearPendingOn(iface);
                return stacked;
            }

            if (BusyOn(iface))
            {
                OweDeviceEndWhenFree(iface);
                return S370UnitStatus.Busy;
            }

            // Page 37, bits 1 and 3: control unit busy while another unit's operation holds the
            // tape control (page 24), or while it holds a Control Unit End not yet taken; the
            // two-channel switch's short busy (MLM 58-011); 2804 interference (A22-6866-4 page 28).
            S370UnitStatus refused = _control.RefuseSelection(this, iface, command);
            if (refused != S370UnitStatus.None) return refused;

            // GA32-0021-1 page 37, Busy item 1: the selected tape unit is rewinding (here: still
            // moving tape for a command the other interface started). Page 40 footnote **:
            // "Following a ... Busy indication, Device End is signaled when the tape unit becomes
            // ready and not rewinding or switched."
            if (_moving || _unloading)
            {
                OweDeviceEndWhenFree(iface);
                return S370UnitStatus.Busy;
            }
            _opIface = iface;

            if (command == S370TapeCommand.SenseReserve || command == S370TapeCommand.SenseRelease)
            {
                // GA32-0021-1 page 24: without the two-channel switch feature, Command Reject
                // results; with it, "they must be the first command in a chain or Command Reject
                // will result" (page 39, Command Reject item 4).
                if (!_control.TwoChannelSwitch || _chainOpen[iface]) return Reject();

                // Pages 23-24: reserve to, or release from, the issuing channel; then the sense
                // bytes go as for a Sense (MLM 40-005 lists both with Sense).
                if (command == S370TapeCommand.SenseReserve) _control.Reserve(iface);
                else _control.ReleaseReserve(iface);
                return S370UnitStatus.None;
            }

            // Page 23: "A sense command addressed to a not ready tape unit will be executed."
            if (command == S370TapeCommand.Sense)
            {
                // A22-6866-4 page 15: on a 2401 "device end is signaled with channel end. A second
                // device end is signaled when the tape unit becomes ready".
                if (_is2401 && !_ready)
                {
                    _deviceEndOnReady = true;
                    _deviceEndOnReadyIface = iface;
                }

                return S370UnitStatus.None;
            }

            // Page 27: NOP performs no function and "does not reset tape control sense data".
            // A22-6866-4 Figure 14: on a 2803 the mode modifiers 000 are NOP whatever the
            // density bits (INTERPRETATION: X'43' and X'83' too, the row sets nothing).
            if (command == S370TapeCommand.NoOperation || (_is2401 && (command & 0x3F) == 0x03 && (command >> 6) != 3)) return CeDe;

            // Page 39: sense is reset upon acceptance of any command other than Sense, Test I/O or No-Op.
            _sense0 = 0;
            _sense3 = 0;
            _sense7 = 0;
            _lastWasLoopWriteToRead = false;
            bool sevenTrackReadBefore = _lastWasSevenTrackRead;
            if (command != S370TapeCommand.RequestTrackInError) _lastWasSevenTrackRead = false;
            bool eraseGapBefore = _lastWasEraseGap;
            _lastWasEraseGap = false;
            bool eraseGapInChain = _eraseGapInChain;
            _eraseGapInChain = false;
            bool nrziReadBefore = _lastWasNrziRead;
            if (command != S370TapeCommand.RequestTrackInError) _lastWasNrziRead = false;

            if (_is2401) return Select2401(command, nrziReadBefore);

            if (_diagnosticChain && _density == S370TapeDensity.GroupCoded6250 && !_profile.SevenTrack && IsDiagnosticAt6250(command))
            {
                // Page 27: at 6250 BPI after a Diagnostic Mode Set the program supplies the error
                // correcting code as part of the write data, and a read sends the check characters
                // with the data. How they are laid out in the data is not in GA32-0021-1,
                // S229-6019-2 or the 3803-2/3420 MLM volumes 1-4 (40-006 and 40-009 repeat page
                // 27). Command reject: reference behaviour (it has no diagnostic mode), no IBM
                // source found. The other densities are built, see DiagnosticLoss.
                return Reject();
            }

            switch (command)
            {
                case S370TapeCommand.Read:
                case S370TapeCommand.ReadBackward:
                    return _ready ? S370UnitStatus.None : NotReady();

                case S370TapeCommand.Write:
                    if (!_ready) return NotReady();

                    // Page 39, Command Reject 1: a Write issued to a file-protected tape unit.
                    return FileProtected ? Reject() : S370UnitStatus.None;

                case S370TapeCommand.ModeSet1600:
                    return ModeSet(S370TapeDensity.PhaseEncoded1600);
                case S370TapeCommand.ModeSet6250:
                    return ModeSet(S370TapeDensity.GroupCoded6250);
                case S370TapeCommand.ModeSet800:
                    return ModeSet(S370TapeDensity.Nrzi800);

                case S370TapeCommand.RequestTrackInError:
                    // Page 24: after a 6250 or PE operation it is treated as No-op Reset Sense.
                    if (!_profile.SevenTrack && _density != S370TapeDensity.Nrzi800) return CeDe;

                    // Page 24: it "returns to the tape control a data byte" that went to the
                    // channel in sense byte 2 "following a Read, Read Backward, Write, or
                    // Loop-Write-To-Read command"; a burst command (page 23), so the byte goes
                    // whatever the operation before was. Only after a nine-track NRZI read does it
                    // condition a corrective read, and only after a seven-track read does it
                    // control the clipping level.
                    _tieConditionsRead = sevenTrackReadBefore || nrziReadBefore;
                    return S370UnitStatus.None;

                case S370TapeCommand.DiagnosticModeSet:
                    // Page 27: a non-motion control command, channel end and device end in
                    // initial status; it affects only the chain it is issued in.
                    _diagnosticChain = true;
                    return CeDe;

                case S370TapeCommand.SetDiagnose:
                    // Page 25: four bytes "to modify the operation of succeeding commands in the
                    // chain". MLM volume 4 section 40-006 lists the options; they call
                    // microdiagnostic routines (tachometer measurements, preamble and bus-out
                    // masks) whose results are not published in it or in S229-6019-2. Command
                    // reject: reference behaviour, no IBM source found.
                    return Reject();

                case S370TapeCommand.LoopWriteToRead:
                    // Page 25: "the tape unit must be 'ready'"; page 39 Command Reject item 1: a
                    // Loop Write to Read issued to a file-protected unit.
                    if (!_ready) return NotReady();
                    return FileProtected ? Reject() : S370UnitStatus.None;

                case S370TapeCommand.DataSecurityErase:
                    return StartDataSecurityErase(eraseGapInChain);

                case S370TapeCommand.Rewind:
                case S370TapeCommand.RewindUnload:
                case S370TapeCommand.EraseGap:
                case S370TapeCommand.WriteTapeMark:
                case S370TapeCommand.BackspaceBlock:
                case S370TapeCommand.BackspaceFile:
                case S370TapeCommand.ForwardSpaceBlock:
                case S370TapeCommand.ForwardSpaceFile:
                    return StartMotion(command, eraseGapBefore);
            }

            if (IsSevenTrackModeSet(command))
            {
                // Figure 6 note: seven-track Mode Set 1 commands are treated as 'no-op reset
                // sense' on a tape control without the seven-track NRZI feature. With it, page 27:
                // the setting is held by the control for all its seven-track units; a non-motion
                // control command, so channel end and device end in initial status.
                if (_control.SevenTrackFeature) _control.ApplyModeSet1(command, _opIface);
                return CeDe;
            }

            if ((command & 0x07) == 0x03)
            {
                // Page 10 item 2: "All commands not listed in Figure 6 except Mode Set type set
                // COMMAND REJECT", so a mode set type does not. What else it does is not said;
                // CHOSEN: no-op reset sense, as Figure 6 gives Mode Set 1 without the feature.
                return CeDe;
            }

            // Page 39, Command Reject 2: an unidentified command code.
            return Reject();
        }

        private S370UnitStatus ExecuteCore(byte command, IS370DataPath data, out long nanoseconds)
        {
            ArgumentNullException.ThrowIfNull(data);
            switch (command)
            {
                case S370TapeCommand.Sense:
                case S370TapeCommand.SenseReserve:
                case S370TapeCommand.SenseRelease:
                    return DoSense(data, out nanoseconds);
                case S370TapeCommand.Read:
                    return DoRead(data, out nanoseconds);
                case S370TapeCommand.ReadBackward:
                    return DoReadBackward(data, out nanoseconds);
                case S370TapeCommand.Write:
                    return DoWrite(data, out nanoseconds);
                case S370TapeCommand.LoopWriteToRead:
                    return DoLoopWriteToRead(data, out nanoseconds);
                case S370TapeCommand.RequestTrackInError:
                    return DoRequestTrackInError(data, out nanoseconds);
            }

            throw new InvalidOperationException("Tape command X'" + command.ToString("X2") + "' was not accepted by Select and cannot be executed.");
        }

        /// <summary>
        /// Scheduler tick on the machine thread: when a motion command's time is up, its device
        /// end (with any other status it carries) becomes pending and the channel is told.
        /// </summary>
        /// <param name="tick">The tick, carrying the machine time.</param>
        public void Clock(in SchedulerTick tick)
        {
            long now = tick.EmulatedNanoseconds;
            if (_controlHeldApart && now >= _controlReleaseAt)
            {
                // A 2401 Rewind: the 2803 is free after the rewind disconnect time (A22-6866-4 page 11).
                _controlHeldApart = false;
                _control.ReleaseBeforeDeviceEnd(this);
            }

            if (_unloading && now >= _unloadEnd)
            {
                // A 2401 Rewind Unload has finished rewinding and unloading: not ready (page 22).
                _unloading = false;
            }

            if (!_moving || now < _motionEnd)
            {
                PresentDeviceEndsWhenFree();
                return;
            }

            _moving = false;
            _rewinding = false;
            if (_unloadAtEnd)
            {
                // Page 24: after Rewind/Unload the unit is unloaded; "Intervention Required is set
                // whenever the addressed tape unit is 'not ready'" (page 39).
                _unloadAtEnd = false;
                _ready = false;
                _position = 0;
                _sense0 |= SenseInterventionRequired;
                if (_is2401 && _unloadEnd > now) _unloading = true;

                // Page 25 note: device end again when the operator reloads tape.
                _deviceEndOnReady = true;
                _deviceEndOnReadyIface = _opIface;
            }

            if (_control.Release(this)) _motionStatus |= S370UnitStatus.ControlUnitEnd;

            // MLM 58-012: device end goes to the interface that started the operation. A device
            // end owed to that interface for a busy refusal (page 38 item 6) is this one.
            if ((_motionStatus & S370UnitStatus.DeviceEnd) != 0) _deviceEndWhenFree[_opIface] = false;
            Raise(_opIface, _motionStatus);
            _control.PresentCrossEnds();
            PresentDeviceEndsWhenFree();
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
            _clockHz = clockHz;
        }

        /// <summary>
        /// Ticks with nothing to do: until a motion, a rewind-unload or the control's part of one
        /// ends, and none while an owed device end can be given.
        /// </summary>
        /// <returns>The clocks to skip.</returns>
        public long ClocksUntilWork()
        {
            if (!_moving && !_unloading && _ready && (_deviceEndWhenFree[0] || _deviceEndWhenFree[1])) return 0;
            long due = long.MaxValue;
            if (_moving) due = _motionEnd;
            if (_controlHeldApart && _controlReleaseAt < due) due = _controlReleaseAt;
            if (_unloading && _unloadEnd < due) due = _unloadEnd;
            return WakeClocks.Until(_clock(), due, _clockHz);
        }

        /// <summary>
        /// Remember that <paramref name="iface"/> got busy while the unit moved tape (GA32-0021-1
        /// page 38, Device End item 6). Only for the 3803: A22-6866-4 is not read for this rule,
        /// so a 2401 keeps what it did before.
        /// </summary>
        /// <param name="iface">The interface.</param>
        private void OweDeviceEndWhenFree(int iface)
        {
            if (_is2401) return;
            _wake?.Invoke();
            _deviceEndWhenFree[iface] = true;
        }

        /// <summary>
        /// The unit may have become not busy: give each owed device end (page 38 item 6), once
        /// the unit is "ready and not rewinding or switched" (page 40 footnote **). One for the
        /// interface whose operation just ended has gone with that operation's device end.
        /// </summary>
        private void PresentDeviceEndsWhenFree()
        {
            if (_moving || _unloading || !_ready) return;
            for (int iface = 0; iface < 2; iface++)
            {
                if (!_deviceEndWhenFree[iface]) continue;
                _deviceEndWhenFree[iface] = false;
                Raise(iface, S370UnitStatus.DeviceEnd);
            }
        }

        /// <summary>Stack status for one interface and tell that interface's channel.</summary>
        /// <param name="iface">The interface.</param>
        /// <param name="status">The status.</param>
        private void Raise(int iface, S370UnitStatus status)
        {
            _pending[iface] |= status;
            _signals[iface]?.StatusPending();
        }

        // ---------------------------------------------------------------- burst commands

        private S370UnitStatus DoSense(IS370DataPath data, out long nanoseconds)
        {
            Span<byte> s = stackalloc byte[SenseLength];
            BuildSense(s);
            int length = _is2401 ? SenseLength2401 : SenseLength;
            for (int i = 0; i < length; i++)
            {
                if (!data.TryPutByte(s[i])) break;
            }

            // CHOSEN: the 24-byte transfer is not timed (no figure in the manual); ending status
            // comes at the next scheduler tick.
            nanoseconds = 0;
            return CeDe;
        }

        private S370UnitStatus DoRead(IS370DataPath data, out long nanoseconds)
        {
            AwsTapeImage image = _image!;
            long prefix2401 = _is2401 ? Prefix2401(backward: false, writeType: false) : 0;
            _backward = false;
            _writeStatus = false;
            if (_position >= image.BlockCount)
            {
                // Real tape past the last block written is blank or holds old data; the image
                // has nothing there to model it with.
                _lastWasWriteType = false;
                nanoseconds = _is2401 ? prefix2401 + _profile.GapNanoseconds2401() : _profile.ReadAccessNanoseconds(_density);
                return CeDe | BlankTape();
            }

            double before = Inches(_position);
            long time2401 = _is2401 ? prefix2401 + Block2401(_position, _position + 1) : 0;
            S370UnitStatus status = CeDe;
            if (image.IsTapeMark(_position))
            {
                // Page 23: "Sensing a tape mark sets Unit Exception with Channel End and Device End".
                status |= S370UnitStatus.UnitException;
            }
            else if (_profile.SevenTrack)
            {
                status |= SendSevenTrack(image.ReadBlock(_position), data, backward: false);
            }
            else
            {
                byte[] block = image.ReadBlock(_position);
                for (int i = 0; i < block.Length; i++)
                {
                    // When the channel takes no more, the tape still moves over the whole block;
                    // the channel indicates incorrect length (GA22-7000 "long block on input").
                    if (!data.TryPutByte(block[i])) break;
                }
            }

            _position++;
            ForwardMoved();
            _lastWasNrziRead = !_profile.SevenTrack && _density == S370TapeDensity.Nrzi800;
            _lastWasSevenTrackRead = _profile.SevenTrack;
            _lastWasWriteType = false;
            nanoseconds = _is2401 ? time2401 : _profile.ReadAccessNanoseconds(_density) + _profile.MoveNanoseconds(Inches(_position) - before);
            return status;
        }

        private S370UnitStatus DoReadBackward(IS370DataPath data, out long nanoseconds)
        {
            AwsTapeImage image = _image!;
            long time2401 = _is2401 && _position > 0 ? Prefix2401(backward: true, writeType: false) + Block2401(_position - 1, _position) : 0;
            _backward = true;
            _writeStatus = false;
            _lastWasWriteType = false;
            if (_position == 0)
            {
                // Page 23: "A read backward given at load point or into load point sets Unit
                // Check." INTERPRETATION: "into load point" is taken as the same case; reading
                // the first block backward ends normally. Sense byte 1 shows Load Point.
                nanoseconds = 0;
                return CeDe | S370UnitStatus.UnitCheck;
            }

            double before = Inches(_position);
            _position--;
            S370UnitStatus status = CeDe;
            if (image.IsTapeMark(_position))
            {
                status |= S370UnitStatus.UnitException;
            }
            else if (_profile.SevenTrack)
            {
                status |= SendSevenTrack(image.ReadBlock(_position), data, backward: true);
            }
            else
            {
                // The bytes come off the tape last first; the channel stores them downwards.
                byte[] block = image.ReadBlock(_position);
                for (int i = block.Length - 1; i >= 0; i--)
                {
                    if (!data.TryPutByte(block[i])) break;
                }
            }

            BackwardMoved();
            _lastWasNrziRead = !_profile.SevenTrack && _density == S370TapeDensity.Nrzi800;
            _lastWasSevenTrackRead = _profile.SevenTrack;
            nanoseconds = _is2401 ? time2401 : _profile.ReadAccessNanoseconds(_density) + _profile.MoveNanoseconds(before - Inches(_position));
            return status;
        }

        private S370UnitStatus DoLoopWriteToRead(IS370DataPath data, out long nanoseconds)
        {
            // Page 25: a write command that checks the data paths "but does not move tape";
            // "Execution of an LWR does not change the status of the tape unit"; it "uses the same
            // data path as a Write command". The bytes go through the paths and are checked; no
            // check can fail here, so a good machine's result is given: channel end and device end.
            // After a Diagnostic Mode Set the writing loses tracks (page 27): page 24, "In 6250 or
            // 1600 BPI mode, LWR writes and error checks the record. In NRZI mode, LWR writes the
            // record but error checks only Write Trigger VRC and the Channel Buffer Check", and "a
            // LWR command issued at BOT is executed in 1600 BPI mode".
            int n = 0;
            int before = 0;
            int tracks = 0;
            while (data.TryTakeByte(out byte b))
            {
                n++;
                int nine = NineTracks(b);
                tracks |= nine & before;
                before = nine;
            }

            _lastWasLoopWriteToRead = true;
            nanoseconds = 0; // CHOSEN: no figure in the manual; no tape moves.
            if (n == 0)
            {
                // Page 40, Word Count Zero item 1 names a Write operation; INTERPRETATION: the
                // LWR takes the Write data path (page 25), so the same check applies.
                _sense0 |= SenseWordCountZero;
                return CeDe | S370UnitStatus.UnitCheck;
            }

            if (!_diagnosticChain || _profile.SevenTrack) return CeDe;
            if (AtLoadPoint || _density == S370TapeDensity.PhaseEncoded1600) return CeDe | PhaseEncodedLoss(tracks);

            // Page 42, 6250: a dead track (P) sets byte 3 bit 4, which "does not set Data Check".
            if (_density == S370TapeDensity.GroupCoded6250) _sense3 |= Sense3Envelope;
            return CeDe;
        }

        /// <summary>The nine tracks of a byte: the eight data bits, and P (0x100) for odd parity.</summary>
        private static int NineTracks(byte b) => b | ((BitOperations.PopCount(b) & 1) == 0 ? 0x100 : 0);

        /// <summary>1600 BPI with writing inhibited in <paramref name="tracks"/> (page 42): envelope and data check, and multiple track error for more than one.</summary>
        private S370UnitStatus PhaseEncodedLoss(int tracks)
        {
            if (tracks == 0) return S370UnitStatus.None;
            if (BitOperations.PopCount((uint)tracks) > 1) _sense3 |= Sense3MultipleTrack;
            _sense3 |= Sense3Envelope;
            _sense0 |= SenseDataCheck;
            return S370UnitStatus.UnitCheck;
        }

        private S370UnitStatus DoRequestTrackInError(IS370DataPath data, out long nanoseconds)
        {
            // Page 24: the program returns one data byte, the track-in-error byte it got in sense
            // byte 2, which conditions the tape control for a corrective read. The image holds
            // the data as written, so the next read gives it unchanged, which is what a
            // corrective read of a block with no track in error gives.
            if (data.TryTakeByte(out byte tie) && _tieConditionsRead) _requestedTrackInError = tie;
            _lastWasNrziRead = false;
            nanoseconds = 0; // CHOSEN: no figure in the manual; no tape moves.
            return CeDe;
        }

        private S370UnitStatus DoWrite(IS370DataPath data, out long nanoseconds)
        {
            AwsTapeImage image = _image!;
            byte[] buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
            int n = 0;
            try
            {
                // The tape control asks for bytes until the channel stops it (count exhausted).
                while (data.TryTakeByte(out byte b))
                {
                    if (n == buffer.Length)
                    {
                        byte[] bigger = ArrayPool<byte>.Shared.Rent(buffer.Length * 2);
                        Array.Copy(buffer, bigger, n);
                        ArrayPool<byte>.Shared.Return(buffer);
                        buffer = bigger;
                    }

                    buffer[n++] = b;
                }

                if (n == 0)
                {
                    // Page 40, Word Count Zero: the channel stopped the first byte; no tape moved.
                    _sense0 |= SenseWordCountZero;
                    nanoseconds = 0;
                    return CeDe | S370UnitStatus.UnitCheck;
                }

                double before = Inches(_position);
                long prefix2401 = _is2401 ? Prefix2401(backward: false, writeType: true) : 0;
                SetDensityForWriteAtLoadPoint();
                image.Truncate(_position);
                S370UnitStatus loss;
                if (_profile.SevenTrack)
                {
                    byte[] chars = SevenTrackCharacters(buffer, n);
                    loss = DiagnosticLoss(chars);
                    image.AppendBlock(chars);
                }
                else
                {
                    loss = DiagnosticLoss(buffer.AsSpan(0, n));
                    image.AppendBlock(buffer.AsSpan(0, n));
                }

                _position++;
                _backward = false;
                _writeStatus = true;
                ForwardMoved();
                _lastWasWriteType = true;
                nanoseconds = _is2401
                    ? prefix2401 + Block2401(_position - 1, _position)
                    : _profile.WriteAccessNanoseconds(_density) + _profile.MoveNanoseconds(Inches(_position) - before);

                // Page 38, Unit Exception 1: Tape Indicate on during a Write.
                return (_tapeIndicate ? CeDe | S370UnitStatus.UnitException : CeDe) | loss;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        // ---------------------------------------------------------------- motion commands

        /// <summary>
        /// Start a motion command: check it, change the tape position now, and return channel
        /// end; device end and the rest come from <see cref="Clock"/> at the end time.
        /// </summary>
        private S370UnitStatus StartMotion(byte command, bool eraseGapBefore)
        {
            if (!_ready) return NotReady();
            bool writeType = command == S370TapeCommand.EraseGap || command == S370TapeCommand.WriteTapeMark;

            // Page 39, Command Reject 1: Write Tape Mark or Erase to a file-protected unit.
            if (writeType && FileProtected) return Reject();

            AwsTapeImage image = _image!;
            double before = Inches(_position);
            int startBlock = _position;
            bool backwardCommand = command == S370TapeCommand.BackspaceBlock || command == S370TapeCommand.BackspaceFile;
            bool rewinding = command == S370TapeCommand.Rewind || command == S370TapeCommand.RewindUnload;

            // A22-6866-4 Figure 39: the direction change and load point times come first (none
            // for a backspace at load point, which does not move tape).
            long prefix2401 = _is2401 && !rewinding && !(backwardCommand && _position == 0) ? Prefix2401(backwardCommand, writeType) : 0;

            // A 2401 holds the 2803 for every motion command (page 11: "execution of all other
            // control commands involves both the control and the tape unit"); Rewind and Rewind
            // Unload free it after their disconnect time (Figure 39). -1: until device end.
            long controlTime = -1;
            long time;
            S370UnitStatus end = S370UnitStatus.DeviceEnd;
            if (_is2401 && writeType && _position == 0) SetDensityForWriteAtLoadPoint();
            switch (command)
            {
                case S370TapeCommand.Rewind:
                    // Page 25: rewinds tape to load point. Device end when load point is reached (page 37).
                    _position = 0;
                    _tapeIndicate = false;
                    _backward = false;
                    _writeStatus = false;
                    _rewinding = true;
                    _tiOffPastMarker = false;
                    time = RewindNanoseconds(before);

                    // A22-6866-4 page 11 and Figure 39: "The control is freed and is available to
                    // the program after rewind disconnect time" (30 ms; "With tape at load point
                    // rewind disconnect time is immediate").
                    if (_is2401) controlTime = startBlock == 0 ? 0 : Rewind2401DisconnectNanoseconds;
                    break;

                case S370TapeCommand.RewindUnload:
                    // Page 25 note: Device End, Control Unit End and Unit Check "after the command
                    // becomes effective at the tape unit"; the unit then rewinds and unloads on its
                    // own and is not ready. CHOSEN: "becomes effective" at once (next tick).
                    _position = 0;
                    _tapeIndicate = false;
                    _backward = false;
                    _writeStatus = false;
                    _unloadAtEnd = true;
                    end |= S370UnitStatus.ControlUnitEnd | S370UnitStatus.UnitCheck;
                    time = 0;
                    if (_is2401)
                    {
                        // A22-6866-4 page 11: ending status "is signaled when the tape control
                        // portion of the command is completed, i.e., at the end of rewind-unload
                        // disconnect time" (Figure 39: 45 ms). The unit then goes on rewinding and
                        // unloading; INTERPRETATION: for the Figure 39 full-reel rewind-unload time
                        // in proportion to the distance from load point, and not less than 45 ms.
                        time = RewindUnload2401DisconnectNanoseconds;
                        _unloadEnd = _clock() + Math.Max(time, (long)Math.Round(_profile.FullRewindUnloadNanoseconds2401() * (before / S370TapeProfile.FullReelInches)));
                    }

                    break;

                case S370TapeCommand.EraseGap:
                    // Page 26: moves tape forward and erases. What lay beyond is gone, so the image
                    // ends here (INTERPRETATION). The image keeps no gap, so the position stays.
                    image.Truncate(_position);
                    _backward = false;
                    _writeStatus = true;
                    _lastWasEraseGap = true;
                    _eraseGapInChain = true;
                    time = _is2401
                        ? prefix2401 + _profile.GapNanoseconds2401() + _profile.MoveNanoseconds(EraseGap2401Inches)
                        : _profile.WriteAccessNanoseconds(_density) + _profile.MoveNanoseconds(EraseGapLength(eraseGapBefore));
                    _lastWasWriteType = true;
                    if (_tapeIndicate) end |= S370UnitStatus.UnitException;
                    break;

                case S370TapeCommand.WriteTapeMark:
                    // Page 25: at 6250 and 1600 BPI the tape mark is preceded by an Erase Gap.
                    image.Truncate(_position);
                    image.AppendTapeMark();
                    _position++;
                    _backward = false;
                    _writeStatus = true;
                    ForwardMoved();
                    time = _profile.WriteAccessNanoseconds(_density) + _profile.MoveNanoseconds(Inches(_position) - before);
                    // INTERPRETATION: seven-track is NRZI, so its tape mark has no erase portion,
                    // as for 800 BPI nine-track NRZI.
                    if (!_profile.SevenTrack && _density != S370TapeDensity.Nrzi800)
                    {
                        time += _profile.MoveNanoseconds(S370TapeProfile.EraseGapInches(_density, eraseGapBefore));
                    }

                    // A22-6866-4 Figure 39: "Write tape mark order time from initiation to disconnect".
                    if (_is2401) time = prefix2401 + _profile.WriteTapeMarkNanoseconds2401(_control.PhaseEncodedControl, _density);
                    _lastWasWriteType = true;

                    if (_tapeIndicate) end |= S370UnitStatus.UnitException;
                    break;

                case S370TapeCommand.ForwardSpaceBlock:
                    // Page 26: to the next gap; a tape mark sets Unit Exception with Device End.
                    _backward = false;
                    _writeStatus = false;
                    if (_position >= image.BlockCount)
                    {
                        end |= BlankTape();
                        time = _is2401 ? prefix2401 + _profile.GapNanoseconds2401() : _profile.ReadAccessNanoseconds(_density);
                        _lastWasWriteType = false;
                        break;
                    }

                    if (image.IsTapeMark(_position)) end |= S370UnitStatus.UnitException;
                    _position++;
                    ForwardMoved();
                    time = _is2401 ? prefix2401 + Block2401(startBlock, _position) : _profile.ReadAccessNanoseconds(_density) + _profile.MoveNanoseconds(Inches(_position) - before);
                    _lastWasWriteType = false;
                    break;

                case S370TapeCommand.ForwardSpaceFile:
                    // Page 26: to the gap beyond the next tape mark; no Unit Exception.
                    _backward = false;
                    _writeStatus = false;
                    while (true)
                    {
                        if (_position >= image.BlockCount)
                        {
                            end |= BlankTape();
                            break;
                        }

                        bool mark = image.IsTapeMark(_position);
                        _position++;
                        if (mark) break;
                    }

                    ForwardMoved();
                    time = _is2401 ? prefix2401 + Block2401(startBlock, _position) : _profile.ReadAccessNanoseconds(_density) + _profile.MoveNanoseconds(Inches(_position) - before);
                    _lastWasWriteType = false;
                    break;

                case S370TapeCommand.BackspaceBlock:
                    // Page 25: back to the next gap or load point; a tape mark sets Unit Exception;
                    // "Backspacing into or at load point sets Unit Check with Device End".
                    // INTERPRETATION: as for Read Backward, only "at load point" gives Unit Check.
                    _backward = true;
                    _writeStatus = false;
                    if (_position == 0)
                    {
                        end |= S370UnitStatus.UnitCheck;
                        time = 0;
                        break;
                    }

                    _position--;
                    if (image.IsTapeMark(_position)) end |= S370UnitStatus.UnitException;
                    BackwardMoved();
                    time = _is2401 ? prefix2401 + Block2401(_position, startBlock) : _profile.ReadAccessNanoseconds(_density) + _profile.MoveNanoseconds(before - Inches(_position));
                    _lastWasWriteType = false;
                    break;

                case S370TapeCommand.BackspaceFile:
                    // Page 26: back to the gap on the load point side of a tape mark, or to load
                    // point; no Unit Exception. Reaching load point is "into load point" here (no
                    // tape mark found): Unit Check, page 38 Unit Check item 2.
                    _backward = true;
                    _writeStatus = false;
                    if (_position == 0)
                    {
                        end |= S370UnitStatus.UnitCheck;
                        time = 0;
                        break;
                    }

                    while (true)
                    {
                        _position--;
                        if (image.IsTapeMark(_position)) break;
                        if (_position == 0)
                        {
                            end |= S370UnitStatus.UnitCheck;
                            break;
                        }
                    }

                    BackwardMoved();
                    time = _is2401 ? prefix2401 + Block2401(_position, startBlock) : _profile.ReadAccessNanoseconds(_density) + _profile.MoveNanoseconds(before - Inches(_position));
                    _lastWasWriteType = false;
                    break;

                default:
                    throw new InvalidOperationException("Not a motion command: X'" + command.ToString("X2") + "'.");
            }

            // Page 37, bit 2 item 2: Control Unit End at the end of a control operation with
            // channel end in initial status during which unit check or unit exception arose.
            if ((end & (S370UnitStatus.UnitCheck | S370UnitStatus.UnitException)) != 0) end |= S370UnitStatus.ControlUnitEnd;

            // Page 24: the tape control is busy during these, until device end. A 2401 holds the
            // 2803 for Rewind and Rewind Unload too, until their disconnect time.
            if (_is2401 || !rewinding) _control.Occupy(this, _opIface, command);
            _wake?.Invoke();
            _controlHeldApart = false;
            if (controlTime >= 0 && controlTime < time)
            {
                _controlHeldApart = true;
                _controlReleaseAt = _clock() + controlTime;
            }

            _moving = true;
            _motionEnd = _clock() + time;
            _motionStatus = end;
            return S370UnitStatus.ChannelEnd;
        }

        /// <summary>
        /// Data Security Erase (page 26): erase from here to the end-of-tape marker.
        /// </summary>
        private S370UnitStatus StartDataSecurityErase(bool eraseGapInChain)
        {
            // Page 26 / page 39 Command Reject item 3: accepted only when chained immediately
            // after an Erase Gap.
            if (!eraseGapInChain) return Reject();
            if (!_ready) return NotReady();

            // Page 26: "An attempt to erase a file-protected tape sets Command Reject."
            if (FileProtected) return Reject();

            AwsTapeImage image = _image!;
            double here = Inches(_position);

            // Everything from here on is erased: the image ends here.
            image.Truncate(_position);
            _backward = false;
            _writeStatus = true;

            // Page 26: "Data Security Erase at TI causes an immediate ending sequence";
            // "Device End is signaled at the detection of TI"; "Unit exception never occurs".
            long time = 0;
            if (!_tapeIndicate)
            {
                time = _profile.MoveNanoseconds(S370TapeProfile.LoadPointToEndOfTapeInches - here);
                _tapeIndicate = true;
            }

            // Page 26: "The control unit does not remain busy after initial selection. An attempt
            // to select the tape unit during DSE execution will result in Busy Status."
            _wake?.Invoke();
            _moving = true;
            _motionEnd = _clock() + time;
            _motionStatus = S370UnitStatus.DeviceEnd;
            return S370UnitStatus.ChannelEnd;
        }

        // ---------------------------------------------------------------- 2401 on a 2803

        /// <summary>
        /// Initial selection of a 2401 command after the common checks (A22-6866-4 Figure 14,
        /// page 12, and the command descriptions on pages 11-15).
        /// </summary>
        private S370UnitStatus Select2401(byte command, bool nrziReadBefore)
        {
            switch (command)
            {
                case S370TapeCommand.Read:
                case S370TapeCommand.ReadBackward:
                    return _ready ? S370UnitStatus.None : NotReady();

                case S370TapeCommand.Write:
                    if (!_ready) return NotReady();

                    // Page 23, sense byte 0 bit 0: a write to a file-protected unit.
                    return FileProtected ? Reject() : S370UnitStatus.None;

                case S370TapeCommand.Rewind:
                case S370TapeCommand.RewindUnload:
                case S370TapeCommand.EraseGap:
                case S370TapeCommand.WriteTapeMark:
                case S370TapeCommand.BackspaceBlock:
                case S370TapeCommand.BackspaceFile:
                case S370TapeCommand.ForwardSpaceBlock:
                case S370TapeCommand.ForwardSpaceFile:
                    return StartMotion(command, false);
            }

            if ((command & 0x07) != 0x03)
            {
                // Figure 14 lists no other code and A22-6866-4 does not say what a 2803 does
                // with one (sense byte 0 bit 0 names only the file-protect and data-converter
                // cases). Command reject: reference behaviour, no IBM source found.
                return Reject();
            }

            int modifiers = (command >> 3) & 0x07;
            if ((command >> 6) == 3)
            {
                // Figure 14, "Nine-track mode setting operation - Models 4-6. NOP for Models 1-3":
                // NNN 000 1600 bpi PE, 001 800 bpi NRZI; "Other bit patterns in this group
                // reserved". Y22-2853-1 page 112: "Any command byte with bus out 5, 6, 7 equal to
                // 011, with the exception of request TIE, will set the no-op command latch", which
                // forces channel end and device end in initial status; no density is set.
                if (modifiers > 1) return CeDe;
                if (_profile.Model < 4) return CeDe;
                _control.SetNineTrackMode(modifiers == 0 ? S370TapeDensity.PhaseEncoded1600 : S370TapeDensity.Nrzi800, _opIface);
                return CeDe;
            }

            switch (modifiers)
            {
                case 1:
                    // Figure 14: "Reserved for Diagnostic use ONLY". Y22-2853-1 pages 112-113: the
                    // diagnostic command "sets the diagnostic trigger if the CE panel plug is in
                    // place"; channel end and device end in initial status. CHOSEN: the plug is
                    // not in the CE panel, so nothing is set.
                    return CeDe;

                case 3:
                    // Request TIE (Figure 14 "Nine-track NRZI only"; note 5: "Request TIE issued to
                    // a Model 4, 5, 6 PE ... results in NOP").
                    if (!_profile.SevenTrack && _density == S370TapeDensity.PhaseEncoded1600) return CeDe;

                    // Page 11: request TIE (2401-2404 NRZI) is not an immediate operation; it takes
                    // the track-in-error byte for a corrective read (page 51, Action V step 3).
                    // Y22-2853-1 page 112: it "must transmit a byte from channel to the tape
                    // control after initial selection", without a condition on the operation
                    // before or the unit. A seven-track unit has no error correction (A22-6866-4
                    // page 25), so there the byte has no effect.
                    _tieConditionsRead = nrziReadBefore;
                    return S370UnitStatus.None;
            }

            // Seven-track mode setting (Figure 14 rows 010, 100-111). Page 14: "Once the seven-track
            // mode is set it applies to all seven-track drives on the control unit".
            if (!_control.SevenTrackFeature)
            {
                // Y22-2853-1 page 112: every code ending 011 but Request TIE is a no-op at initial
                // selection; without the feature there is no mode register to set.
                return CeDe;
            }

            if (modifiers == 2 && !_control.DataConverterFeature)
            {
                // Page 23, sense byte 0 bit 0 and Figure 14 note 1: rejected, "In this case, mode
                // set is executed for parity, density, and translator."
                _control.ApplyModeSet1WithoutConverter(command, _opIface);
                return Reject();
            }

            _control.ApplyModeSet1(command, _opIface);
            return CeDe;
        }

        // ---------------------------------------------------------------- helpers

        private static S370TapeControl DefaultControl(S370TapeProfile profile)
        {
            ArgumentNullException.ThrowIfNull(profile);

            // CHOSEN: a 2401 gets a 2803 Model 2 (it takes every 2401 model, Models 1-3 with the
            // mode compatibility feature, A22-6866-4 Figure 24) with the seven-track feature and
            // data converter when the unit is seven-track; a 3420 a 3803 Model 2.
            if (profile.Family == S370TapeFamily.Ibm2401)
            {
                return new S370TapeControl(S370TapeControlModel.Ibm2803Model2, profile.SevenTrack, profile.SevenTrack);
            }

            return new S370TapeControl(profile.SevenTrack);
        }

        private static bool IsDiagnosticAt6250(byte command)
        {
            switch (command)
            {
                case S370TapeCommand.Read:
                case S370TapeCommand.ReadBackward:
                case S370TapeCommand.Write:
                    return true;
            }

            return false;
        }

        /// <summary>
        /// The tape runs on with no block: equipment check with the tape-bottomed bits of sense
        /// byte 7 (a 3420 whose tape has run off the reel loses the vacuum in both columns), unit
        /// check, the tape where it was. Reference behaviour, no IBM source found: GA32-0021-1
        /// (page 40 Noise and page 39 Data Check cover a block with no data bytes, not erased
        /// tape), S229-6019-2, the 3803-2/3420 MLM volumes 1-4 (the "tape runaway" procedures
        /// treat it as a fault), the 3803-2 microcode supplement, A22-6866-4 and Y22-2853-1 do not
        /// give the status. CHOSEN: the ending comes after one access time (the run to the end of
        /// the reel is not timed). A 2401 has no byte 7.
        /// </summary>
        /// <returns>Unit check.</returns>
        private S370UnitStatus BlankTape()
        {
            _sense0 |= SenseEquipmentCheck;
            if (!_is2401) _sense7 = Sense7TapeBottomed;
            return S370UnitStatus.UnitCheck;
        }

        /// <summary>
        /// The artificial signal loss of a Diagnostic Mode Set on a write (GA32-0021-1 page 27)
        /// and what the read-after-write check makes of it (sense byte 3, page 42; a data check is
        /// sense byte 0 bit 4, page 39).
        /// </summary>
        /// <remarks>
        /// <para>1600 BPI: "whenever write data contains successive one bits in any track, writing
        /// in that track is inhibited until the last one bit is reached". Such a track falls below
        /// the threshold: Envelope, which "sets Data Check on write only"; more than one such
        /// track is Multiple Track Error.</para>
        /// <para>800 BPI: no bits in track P, so every byte with an even number of ones has wrong
        /// parity: byte 3 bit 4, "when a byte with incorrect parity is detected during a write".
        /// Seven-track: no bits in track C; the same for a character that needs its C bit, and
        /// the image holds the character as recorded, without it.</para>
        /// <para>A nine-track image holds no parity track, so the block reads back good.</para>
        /// </remarks>
        /// <param name="written">The bytes as recorded: data bytes, or seven-track characters with their C bit (which is removed here).</param>
        /// <returns>Unit check when the loss is detected.</returns>
        private S370UnitStatus DiagnosticLoss(Span<byte> written)
        {
            if (!_diagnosticChain) return S370UnitStatus.None;
            if (_profile.SevenTrack)
            {
                bool lost = false;
                for (int i = 0; i < written.Length; i++)
                {
                    if ((written[i] & S370SevenTrackCode.CBit) == 0) continue;
                    written[i] = (byte)(written[i] & ~S370SevenTrackCode.CBit);
                    lost = true;
                }

                if (!lost) return S370UnitStatus.None;
            }
            else if (_density == S370TapeDensity.Nrzi800)
            {
                bool lost = false;
                for (int i = 0; i < written.Length && !lost; i++) lost = (BitOperations.PopCount(written[i]) & 1) == 0;
                if (!lost) return S370UnitStatus.None;
            }
            else
            {
                int tracks = 0;
                int before = 0;
                for (int i = 0; i < written.Length; i++)
                {
                    int nine = NineTracks(written[i]);
                    tracks |= nine & before;
                    before = nine;
                }

                return PhaseEncodedLoss(tracks);
            }

            _sense3 |= Sense3Envelope;
            _sense0 |= SenseDataCheck;
            return S370UnitStatus.UnitCheck;
        }

        private S370UnitStatus ModeSet(S370TapeDensity density)
        {
            if (!_profile.Supports(density))
            {
                // MLM volume 4: Mode Set 2 "sent to a 3803 without the dual density feature" is
                // "treated as no-op commands, except that sense data bytes are reset". CHOSEN: the
                // same when it is the unit that lacks the density, and the reference behaviour
                // agrees.
                return CeDe;
            }

            // Page 27: sets the mode for succeeding write-type operations; non-motion, so
            // channel end and device end in initial status.
            _density = density;
            return CeDe;
        }

        private S370UnitStatus Reject()
        {
            _sense0 |= SenseCommandReject;
            return S370UnitStatus.UnitCheck;
        }

        private S370UnitStatus NotReady()
        {
            // Page 39: Intervention Required whenever the unit is not ready; unit check in initial status.
            // Page 40 footnote **: device end follows when the unit becomes ready.
            _sense0 |= SenseInterventionRequired;
            _deviceEndOnReady = true;
            return S370UnitStatus.UnitCheck;
        }

        private static bool IsSevenTrackModeSet(byte command)
        {
            switch (command)
            {
                case 0x13:
                case 0x23:
                case 0x2B:
                case 0x33:
                case 0x3B:
                case 0x53:
                case 0x63:
                case 0x6B:
                case 0x73:
                case 0x7B:
                case 0x93:
                case 0xA3:
                case 0xAB:
                case 0xB3:
                case 0xBB:
                    return true;
            }

            return false;
        }

        /// <summary>Inches from load point to the gap before block <paramref name="block"/>.</summary>
        private double Inches(int block)
        {
            AwsTapeImage image = _image!;
            if (_profile.SevenTrack)
            {
                // Page 11: seven-track gap 0.75 inch nominal; one image byte is one tape
                // character, recorded at the Mode Set 1 density. CHOSEN: the whole tape is taken
                // as recorded at the density set now (the image keeps no density per block).
                return ((double)image.BytesBefore(block) / _control.SevenTrackDensityOn(_opIface)) + (block * 0.75);
            }

            return ((double)image.BytesBefore(block) / (int)_density) + (block * S370TapeProfile.GapInches(_density));
        }

        /// <summary>Page 38 note a: Tape Indicate is set on passing the end-of-tape marker forward.</summary>
        private double EraseGapLength(bool successive)
        {
            // Page 25: seven-track 4.5 inches single, 3.75 inches successive (read from the page image).
            if (_profile.SevenTrack) return successive ? 3.75 : 4.5;
            return S370TapeProfile.EraseGapInches(_density, successive);
        }

        private bool SevenTrackEvenParity => _control.EvenParityOn(_opIface) && !_control.ConverterOnFor(_opIface);

        private byte[] SevenTrackCharacters(byte[] buffer, int n)
        {
            // A22-6866-4 page 20: converter on forces odd parity and translator off.
            bool even = SevenTrackEvenParity;
            byte[] chars;
            if (_control.ConverterOnFor(_opIface))
            {
                chars = S370SevenTrackCode.ConvertForWrite(buffer, n);
            }
            else
            {
                chars = new byte[n];
                for (int i = 0; i < n; i++)
                {
                    if (_control.TranslatorOnFor(_opIface))
                    {
                        // A22-6866-4 Figure 18 note 2: the pattern written for any byte not on the
                        // chart "is not specified". CHOSEN: its six low-order bits, as with the
                        // translator off.
                        chars[i] = S370SevenTrackCode.IsTranslatable(buffer[i])
                            ? S370SevenTrackCode.ToBcd(buffer[i])
                            : (byte)(buffer[i] & 0x3F);
                    }
                    else
                    {
                        // Page 18 / Figure 21: the six low-order bits; bits 0-1 ignored.
                        chars[i] = (byte)(buffer[i] & 0x3F);
                    }
                }
            }

            for (int i = 0; i < chars.Length; i++)
            {
                // Page 18 note and Figure 18 note 6: in even parity an all-zero character is
                // written as the substitute blank C-A.
                byte c = chars[i];
                if (even && c == 0) c = S370SevenTrackCode.SubstituteBlank;
                chars[i] = S370SevenTrackCode.WithParity(c, even);
            }

            return chars;
        }

        private S370UnitStatus SendSevenTrack(byte[] chars, IS370DataPath data, bool backward)
        {
            // A22-6866-4 page 18: "A read backward command overrides data converter on".
            bool converter = _control.ConverterOnFor(_opIface) && !backward;
            bool translator = _control.TranslatorOnFor(_opIface) && !_control.ConverterOnFor(_opIface);
            bool even = SevenTrackEvenParity;
            S370UnitStatus extra = S370UnitStatus.None;

            for (int i = 0; i < chars.Length; i++)
            {
                if (!S370SevenTrackCode.ParityGood(chars[i], even))
                {
                    // GA32-0021-1 page 42: R/W VRC "when a VRC occurred during a read or read
                    // backward operation"; page 39 Data Check item 2. INTERPRETATION: the block
                    // is still sent, and the check is reported in ending status.
                    _sense3 |= Sense3Vrc;
                    _sense0 |= SenseDataCheck;
                    extra = S370UnitStatus.UnitCheck;
                }
            }

            byte[] bytes;
            if (converter)
            {
                bytes = S370SevenTrackCode.ConvertForRead(chars, out bool dcc);
                if (dcc)
                {
                    // GA32-0021-1 page 40, sense byte 0 bit 7; A22-6866-4 page 20: unit check.
                    _sense0 |= SenseDataConverterCheck;
                    extra = S370UnitStatus.UnitCheck;
                }
            }
            else
            {
                bytes = new byte[chars.Length];
                for (int i = 0; i < chars.Length; i++)
                {
                    // Page 18: translator off puts zeros in the two high-order bits.
                    bytes[i] = translator
                        ? S370SevenTrackCode.FromBcd(chars[i], even)
                        : (byte)(chars[i] & 0x3F);
                }
            }

            if (backward)
            {
                for (int i = bytes.Length - 1; i >= 0; i--)
                {
                    if (!data.TryPutByte(bytes[i])) break;
                }
            }
            else
            {
                for (int i = 0; i < bytes.Length; i++)
                {
                    if (!data.TryPutByte(bytes[i])) break;
                }
            }

            return extra;
        }

        private void ForwardMoved()
        {
            bool past = Inches(_position) >= S370TapeProfile.LoadPointToEndOfTapeInches;
            if (_tiOffPastMarker)
            {
                // A 2401 Model 1-3 turned TI off past the marker on a backward operation: it comes
                // on again only when the marker is sensed again (A22-6866-4 page 14).
                if (!past) _tiOffPastMarker = false;
                return;
            }

            if (past) _tapeIndicate = true;
        }

        /// <summary>Page 38 note c: moving back over the end-of-tape marker resets Tape Indicate.</summary>
        private void BackwardMoved()
        {
            // A22-6866-4 Figure 15 (page 14): read backward, backspace block and backspace file
            // turn TI off "anywhere in EOT area for 2401-2404 Models 1, 2, and 3".
            if (_is2401 && _profile.Model < 4)
            {
                _tapeIndicate = false;
                _tiOffPastMarker = Inches(_position) >= S370TapeProfile.LoadPointToEndOfTapeInches;
                return;
            }

            if (Inches(_position) < S370TapeProfile.LoadPointToEndOfTapeInches) _tapeIndicate = false;
        }

        /// <summary>
        /// The A22-6866-4 Figure 39 times that go before a 2401 tape movement: "Forward/backward
        /// status change time must be added for every forward following a backward operation,
        /// every backward following a forward operation, and for every forward operation
        /// initiated at load point", and "When writing or reading from load point, add" the load
        /// point time. INTERPRETATION: the load point time is added for every forward operation
        /// that starts at load point (the space commands are read-type, page 13).
        /// </summary>
        private long Prefix2401(bool backward, bool writeType)
        {
            bool pe = _control.PhaseEncodedControl;
            if (!backward && _position == 0)
            {
                return _profile.LoadPointNanoseconds2401(pe) + _profile.MotionChangeNanoseconds2401(pe, toBackward: false, write: writeType);
            }

            if (backward == _backward) return 0;
            return backward
                ? _profile.MotionChangeNanoseconds2401(pe, toBackward: true, write: _lastWasWriteType)
                : _profile.MotionChangeNanoseconds2401(pe, toBackward: false, write: writeType);
        }

        /// <summary>
        /// Time for a 2401 to pass blocks <paramref name="from"/> up to (not including)
        /// <paramref name="to"/>: the Figure 39 nominal interblock gap time once (the start and
        /// stop), the Figure 39 time per byte for every byte, and the further gaps at tape speed
        /// (Figure 12: 0.6 inch nine-track, 0.75 inch seven-track). CHOSEN: a tape mark counts
        /// as a block of no bytes.
        /// </summary>
        private long Block2401(int from, int to)
        {
            AwsTapeImage image = _image!;
            long bytes = image.BytesBefore(to) - image.BytesBefore(from);
            double perByte = _profile.NanosecondsPerByte2401(_density, _control.SevenTrackDensityOn(_opIface));
            double gapInches = _profile.SevenTrack ? 0.75 : 0.6;
            int blocks = to - from;
            return _profile.GapNanoseconds2401() + (long)Math.Round(bytes * perByte) + (blocks > 1 ? _profile.MoveNanoseconds(gapInches * (blocks - 1)) : 0);
        }

        /// <summary>
        /// A 2401 Model 4-6 with the dual density feature takes the 2803's nine-track mode when a
        /// write-type operation starts at load point (A22-6866-4 page 15); without the feature it
        /// records 1600 BPI whatever the mode (page 15: "the density setting in the control has no
        /// effect on the write operation").
        /// </summary>
        private void SetDensityForWriteAtLoadPoint()
        {
            if (_is2401 && _position == 0 && _profile.DualDensity) _density = _control.NineTrackModeOn(_opIface);
        }

        private long RewindNanoseconds(double inches) =>
            (long)Math.Round(_profile.FullRewindNanoseconds * (inches / S370TapeProfile.FullReelInches));

        private void BuildSense(Span<byte> s)
        {
            s.Clear();
            s[0] = _sense0;
            s[3] = _sense3;
            s[7] = _sense7;
            if (_is2401)
            {
                BuildSense2401(s);
                return;
            }

            // Page 39: Intervention Required "whenever the addressed tape unit is 'not ready'".
            if (!_ready) s[0] |= SenseInterventionRequired;

            // Byte 1 (page 40): bit 1 TU Status A (ready, not busy), bit 2 TU Status B (not
            // ready), bit 4 Load Point, bit 5 Write Status, bit 6 File Protect.
            if (_ready && !_moving) s[1] |= 0x40;
            if (!_ready) s[1] |= 0x20;
            if (AtLoadPoint) s[1] |= 0x08;
            if (_ready && _writeStatus) s[1] |= 0x04;
            if (_ready && FileProtected) s[1] |= 0x02;

            // Byte 1 bit 3 (page 40): the selected unit has the seven-track feature.
            if (_profile.SevenTrack) s[1] |= 0x10;

            // Byte 2 track in error: page 41 gives bits 6 and 7 for nine-track NRZI only. For
            // seven-track it holds the sensing level, 00 normal (page 42).
            if (!_profile.SevenTrack && _density == S370TapeDensity.Nrzi800) s[2] = 0x03;

            // Byte 3 (page 42): bit 5 1600 BPI set in TU, bit 6 Backward.
            if (!_profile.SevenTrack && _density == S370TapeDensity.PhaseEncoded1600) s[3] |= 0x04;
            if (_backward) s[3] |= 0x02;

            // Byte 4 (page 43): bit 2 Tape Indicate, bit 5 Loop-Write-To-Read (the last command).
            if (_tapeIndicate) s[4] |= 0x20;
            if (_lastWasLoopWriteToRead) s[4] |= 0x04;

            // Byte 5 (page 43): bit 1 "New Subsystem, always present on 3803-2/3420".
            s[5] = 0x40;

            // Byte 6 (page 44): bit 2 Dual Density (every model here has two densities), bit 3
            // not set to 1600 BPI, bits 4-7 model identification.
            s[6] = (byte)(0x20 | (_density != S370TapeDensity.PhaseEncoded1600 ? 0x10 : 0) | _profile.ModelIdentification);
            if (_profile.SevenTrack)
            {
                // Page 44: bit 1 seven-track tape unit; bit 2 dual density is for 1600/800 units
                // only; "Bit 3 is always on for 7 track tape units".
                s[6] = (byte)(0x40 | 0x10 | _profile.ModelIdentification);
            }

            // Byte 9 (page 45): bit 4 6250 BPI tape control. CHOSEN: present with a 6250 model.
            if (_profile.Has6250) s[9] |= 0x08;

            // GA32-0021-1 page 45, sense byte 9 bit 7: "Present when the tape control is in
            // reserved status"; page 48, sense byte 17 bit 0: the two-channel switch feature.
            if (_control.ReservedTo >= 0) s[9] |= 0x01;
            if (_control.TwoChannelSwitch) s[17] |= 0x80;

            // Byte 13 bits 0-1 (page 47): tape control features, 01 = 7-Track NRZI.
            if (_control.SevenTrackFeature) s[13] |= 0x40;

            // Bytes 14-23 and the rest of 13 (serial numbers, EC levels): CHOSEN zero.
        }

        /// <summary>The six 2401 sense bytes, A22-6866-4 pages 23-26.</summary>
        private void BuildSense2401(Span<byte> s)
        {
            // Byte 0 bit 1 (page 23): intervention required "whenever tape unit status A is
            // inactive, i.e., tape unit is not ready or nonexistent".
            if (!_ready) s[0] |= SenseInterventionRequired;

            // Byte 1 (page 24): bit 1 TU status A "Selected and ready", bit 2 TU status B "Not
            // ready, or rewinding" (A and B both: ready and rewinding), bit 3 seven-track, bit 4
            // load point, bit 5 write status, bit 6 file protect; bit 7 not capable never arises
            // (the image keeps no density to disagree with).
            if (_ready) s[1] |= 0x40;
            if (!_ready || _rewinding || _unloading) s[1] |= 0x20;
            if (_profile.SevenTrack) s[1] |= 0x10;
            if (AtLoadPoint) s[1] |= 0x08;
            if (_ready && _writeStatus) s[1] |= 0x04;
            if (_ready && FileProtected) s[1] |= 0x02;

            // Byte 2 (page 25): NRZI and seven-track, "At the end of a properly executed read or
            // read backward with no data check, sense byte 2 contains at least bits 6 and 7 set
            // to ones" (seven-track: "bits 6 and 7 are set to ones"). PE: "Contains maintenance
            // aid bits", which are not described; CHOSEN zero.
            if (_profile.SevenTrack || _density == S370TapeDensity.Nrzi800) s[2] = 0x03;

            // Byte 3 (page 25): bit 5 "Selected tape unit is set to PE recording mode", bit 6
            // backward status. Bit 0 (VRC) is kept in _sense3.
            if (!_profile.SevenTrack && _density == S370TapeDensity.PhaseEncoded1600) s[3] |= 0x04;
            if (_backward) s[3] |= 0x02;

            // Bytes 4 and 5 (page 26) hold only machine and maintenance checks, which cannot
            // arise here: zero.
        }
    }
}
