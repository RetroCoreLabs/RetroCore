//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Buses.S370Channel;

namespace RetroCore.Devices.S370.Tape
{
    /// <summary>Which tape control a <see cref="S370TapeControl"/> is.</summary>
    public enum S370TapeControlModel
    {
        /// <summary>3803 Model 2, for 3420 tape units (GA32-0021-1).</summary>
        Ibm3803Model2,

        /// <summary>2803 Model 1, NRZI control for up to eight 2401 Models 1, 2, 3 (A22-6866-4 page 10).</summary>
        Ibm2803Model1,

        /// <summary>2803 Model 2, PE control for up to eight 2401 Models 4, 5, 6 (and Models 1-3 with the mode compatibility feature, A22-6866-4 page 21).</summary>
        Ibm2803Model2,

        /// <summary>2804 Model 1, simultaneous read-while-write control for 2401 Models 1, 2, 3 on two channels (A22-6866-4 pages 10 and 28).</summary>
        Ibm2804Model1,

        /// <summary>2804 Model 2, simultaneous read-while-write control for 2401 Models 4, 5, 6 on two channels (A22-6866-4 pages 10 and 28).</summary>
        Ibm2804Model2,
    }

    /// <summary>
    /// The tape control (3803 Model 2, or 2803/2804 Model 1 or 2): the state that belongs to the control
    /// rather than to one tape unit, shared by every <see cref="S370TapeDrive"/> attached to it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Mode Set 1 (GA32-0021-1 page 27): "A Mode Set 1 command affects operation of all
    /// seven-track tape units attached to the tape control. Unless reset, the tape control
    /// retains its mode setting until it receives another Mode Set 1 command."
    /// </para>
    /// <para>
    /// Control unit busy (page 24): "The tape control responds with a Tape Control Busy
    /// sequence while performing an ERG, WTM, BSB, BSF, FSB, or FSF operation." A command for
    /// another unit then gets Busy with Status Modifier (page 37, bit 1), and Control Unit End
    /// is set "upon completion (at tape control level) of every operation during which a
    /// Control Unit Busy was signaled" (page 37, bit 2). INTERPRETATION: that Control Unit End
    /// goes with the device end of the unit whose operation held the control - the MLM volume 4
    /// section 58-012 says a Control Unit End carries a random unit address unless presented
    /// with device end, so presenting it with device end is the case that is fully defined.
    /// While it waits to be taken, a command for another unit gets Busy (page 37, Busy item 3);
    /// INTERPRETATION: with Status Modifier, since it is the control that cannot take it.
    /// </para>
    /// <para>
    /// <b>Two channel interfaces.</b> A 3803 with the two-channel switch feature (GA32-0021-1
    /// page 16; 3803-2/3420 MLM volume 4 sections 58-010 to 58-012) and a 2804 simultaneous
    /// control (A22-6866-4 pages 28-31) each have two channel interfaces, 0 (A) and 1 (B). A
    /// unit is a device with two channel paths (<see cref="IS370MultiPathDevice"/>): the machine
    /// attaches path 1 at the second channel's address (another channel of the same machine, or a
    /// channel of a second machine) with
    /// <see cref="S370ChannelSubsystem.Attach(ushort, IS370MultiPathDevice, int)"/>.
    /// </para>
    /// <para>
    /// <b>3803 two-channel switch</b> (MLM 58-011, 58-012). The switch is neutral until an
    /// interface selects the control; it stays with that interface while a chain runs there
    /// ("The switch reverts to neutral on completion (at the tape control level) of the last
    /// command in a chain"), while status for it is stacked, while a contingent connection holds
    /// (unit check presented: "maintained until a command other than Test I/O or NOP is received
    /// from the channel to which status was presented ... if the tape unit is READY"), while the
    /// control is busy with a command the interface started, and while the interface holds the
    /// reserve (Sense Reserve X'F4' until Sense Release X'D4' or a reset from that interface).
    /// The other interface gets a 'short busy' (busy and status modifier) and "will receive a CU
    /// END when the tape control is available"; that Control Unit End goes alone (58-012: "a
    /// random tape unit address unless presented along with Device End"; here the address of the
    /// unit that was refused). Device end goes to the interface that started the operation
    /// (58-012, "Device End"). Sense Reserve and Sense Release must be the first command of a
    /// chain or they get command reject (GA32-0021-1 page 39, Command Reject item 4); after
    /// initial selection they are a Sense.
    /// </para>
    /// <para>
    /// <b>2804</b> (A22-6866-4 page 28): a read section (read, read backward, rewind,
    /// rewind-unload and the space commands) and a write section (write, write tape mark, erase
    /// gap); NOP, sense and the mode sets use neither. Control unit busy "whenever one I/O
    /// interface section attempts to use a tape adapter section that is presently operating with
    /// the alternate I/O interface section (command interference); or whenever an operating tape
    /// unit is addressed by the alternate I/O interface (address interference)". Control unit
    /// end "when the alternate I/O interface section becomes idle and not command chaining",
    /// alone, at any address (page 29). The mode settings are held per interface ("Neither mode
    /// set affects the other", page 28).
    /// </para>
    /// <para>
    /// Reset setting: GA32-0021-1 does not give it. INTERPRETATION: A22-6866-4 Figure 14
    /// note 1 (page 12, the 2803 whose seven-track operation GA32-0021-1 page 16 calls
    /// "similar") gives the reset condition with the data converter installed as 800 BPI, odd
    /// parity, converter on, translator off - command X'93'. The 3803-2 seven-track feature
    /// always holds the converter (page 16).
    /// </para>
    /// </remarks>
    public sealed class S370TapeControl
    {
        /// <summary>Tape units one 3803 can address (GA32-0021-1 page 9: up to eight).</summary>
        public const int MaxUnits = 8;

        // Sections that an operation occupies: the whole control (3803, 2803), or on a 2804 the
        // read section and the write section (A22-6866-4 page 28).
        private const int ReadSection = 0;
        private const int WriteSection = 1;

        // The units attached, in attach order.
        private readonly S370TapeDrive?[] _units = new S370TapeDrive?[MaxUnits];
        private int _unitCount;

        // Per section: the unit whose operation holds it, and the interface that started it.
        private readonly S370TapeDrive?[] _busyFor = new S370TapeDrive?[2];
        private readonly int[] _busyInterface = new int[2];

        // Per section: a Control Unit Busy was signalled on the same interface during the
        // operation that holds it (it goes with that operation's device end).
        private readonly bool[] _controlUnitEndOwed = new bool[2];

        // Per interface: a short busy (or 2804 control unit busy) was given to it because of the
        // other interface; the unit it addressed gets the Control Unit End when it is free.
        private readonly bool[] _crossEndOwed = new bool[2];
        private readonly S370TapeDrive?[] _crossEndUnit = new S370TapeDrive?[2];

        // Per interface: how many units run a chain started on it.
        private readonly int[] _chains = new int[2];

        // Mode settings, per interface on a 2804 and shared otherwise (index 0).
        private readonly int[] _sevenDensity = new int[2];
        private readonly bool[] _even = new bool[2];
        private readonly bool[] _converter = new bool[2];
        private readonly bool[] _translator = new bool[2];
        private readonly S370TapeDensity[] _nineTrack = new S370TapeDensity[2];

        // The unit whose pending status carries a Control Unit End, until the channel takes it.
        private S370TapeDrive? _controlUnitEndAt;

        // The last unit refused with control unit busy: a Control Unit End that cannot go with a
        // device end is presented at its address.
        private S370TapeDrive? _lastRefused;
        private int _lastRefusedInterface;

        // The interface holding a contingent connection (unit check presented), and its unit; -1 none.
        private int _contingentInterface = -1;
        private S370TapeDrive? _contingentUnit;

        /// <summary>Creates a 3803 Model 2 tape control.</summary>
        /// <param name="sevenTrackFeature">True when the seven-track feature is installed (GA32-0021-1 page 16).</param>
        /// <param name="twoChannelSwitch">True when the two-channel switch feature is installed (GA32-0021-1 page 16).</param>
        public S370TapeControl(bool sevenTrackFeature = false, bool twoChannelSwitch = false)
            : this(S370TapeControlModel.Ibm3803Model2, sevenTrackFeature, sevenTrackFeature, twoChannelSwitch)
        {
        }

        /// <summary>Creates a tape control of a given model.</summary>
        /// <param name="model">The control model.</param>
        /// <param name="sevenTrackFeature">True when the seven-track compatibility feature is installed.</param>
        /// <param name="dataConverterFeature">
        /// True when the data conversion feature is installed with it (A22-6866-4 page 18; the
        /// 3803-2 seven-track feature always has the converter, GA32-0021-1 page 16).
        /// </param>
        /// <param name="twoChannelSwitch">True for a 3803 with the two-channel switch feature (GA32-0021-1 page 16).</param>
        public S370TapeControl(S370TapeControlModel model, bool sevenTrackFeature, bool dataConverterFeature, bool twoChannelSwitch = false)
        {
            if (dataConverterFeature && !sevenTrackFeature)
            {
                throw new ArgumentException("The data conversion feature is an option of the seven-track feature (A22-6866-4 page 10).", nameof(dataConverterFeature));
            }

            if (model == S370TapeControlModel.Ibm3803Model2 && sevenTrackFeature != dataConverterFeature)
            {
                throw new ArgumentException("The 3803-2 seven-track feature always holds the data converter (GA32-0021-1 page 16).", nameof(dataConverterFeature));
            }

            if (twoChannelSwitch && model != S370TapeControlModel.Ibm3803Model2)
            {
                // A22-6866-4 describes no two-channel switch for the 2803; the 2804 has two
                // interfaces of its own (page 28).
                throw new ArgumentException("The two-channel switch feature is a 3803 feature (GA32-0021-1 page 16); a 2804 has two interfaces already.", nameof(twoChannelSwitch));
            }

            Model = model;
            SevenTrackFeature = sevenTrackFeature;
            DataConverterFeature = dataConverterFeature;
            TwoChannelSwitch = twoChannelSwitch;
            ReservedTo = -1;
            ResetModeSet1(0);
            ResetModeSet1(1);
        }

        /// <summary>Gets the control model.</summary>
        public S370TapeControlModel Model { get; }

        /// <summary>Gets a value indicating whether this is a 2803 or 2804 (for 2401 units).</summary>
        public bool Is2803 => Model != S370TapeControlModel.Ibm3803Model2;

        /// <summary>Gets a value indicating whether this is a 2804 simultaneous read-while-write control (A22-6866-4 page 28).</summary>
        public bool Simultaneous => Model == S370TapeControlModel.Ibm2804Model1 || Model == S370TapeControlModel.Ibm2804Model2;

        /// <summary>Gets a value indicating whether a 3803 has the two-channel switch feature.</summary>
        public bool TwoChannelSwitch { get; }

        /// <summary>Gets the number of channel interfaces: 2 with the two-channel switch or on a 2804, else 1.</summary>
        public int InterfaceCount => TwoChannelSwitch || Simultaneous ? 2 : 1;

        /// <summary>
        /// Gets the interface the 3803 is reserved to by Sense Reserve (0 or 1), or -1 (GA32-0021-1
        /// page 23; MLM 58-011).
        /// </summary>
        public int ReservedTo { get; private set; }

        /// <summary>
        /// Gets the interface the two-channel switch is switched to now (0 or 1), or -1 when it
        /// is neutral (MLM 58-011, "Interface Switch Control"). Always -1 without the switch.
        /// </summary>
        public int SwitchedTo => !TwoChannelSwitch ? -1 : Holds(0) ? 0 : Holds(1) ? 1 : -1;

        /// <summary>
        /// Gets a value indicating whether the control is a phase-encoded (Model 2) one: the 3803
        /// Model 2 or a 2803/2804 Model 2. Picks the "PE tape controls" column of A22-6866-4 Figure 39.
        /// </summary>
        public bool PhaseEncodedControl => Model != S370TapeControlModel.Ibm2803Model1 && Model != S370TapeControlModel.Ibm2804Model1;

        /// <summary>Gets a value indicating whether the data conversion feature is installed.</summary>
        public bool DataConverterFeature { get; }

        /// <summary>
        /// Gets the nine-track mode a 2803 Model 2 holds for Models 4-6 (A22-6866-4 page 15: "The
        /// mode setting is retained by the control unit and is set in any Model 4-6 tape unit when
        /// a write type operation is performed at load point"; system reset sets it to 1600 BPI).
        /// On a 2804 this is interface A's setting.
        /// </summary>
        public S370TapeDensity NineTrackMode => _nineTrack[0];

        /// <summary>How many tape units are attached.</summary>
        public int UnitCount => _unitCount;

        /// <summary>True while a tape-control-level operation holds the control (page 24; on a 2804, either section).</summary>
        public bool ControlBusy => _busyFor[0] != null || _busyFor[1] != null;

        /// <summary>True when the control has the seven-track feature (translator and converter).</summary>
        public bool SevenTrackFeature { get; }

        /// <summary>Seven-track density set by Mode Set 1: 200, 556 or 800 BPI (on a 2804, interface A's).</summary>
        public int SevenTrackDensity => _sevenDensity[0];

        /// <summary>True for even parity (Mode Set 1; on a 2804, interface A's).</summary>
        public bool EvenParity => _even[0];

        /// <summary>True when the data converter is on (Mode Set 1; on a 2804, interface A's).</summary>
        public bool ConverterOn => _converter[0];

        /// <summary>True when the translator is on (Mode Set 1; on a 2804, interface A's).</summary>
        public bool TranslatorOn => _translator[0];

        /// <summary>
        /// Takes a seven-track Mode Set 1 command (GA32-0021-1 Figure 6, page 22), for interface A.
        /// </summary>
        /// <param name="command">One of the fifteen Mode Set 1 codes.</param>
        /// <returns>False when the code is not a Mode Set 1 code.</returns>
        public bool ApplyModeSet1(byte command) => ApplyModeSet1(command, 0);

        /// <summary>
        /// Puts Mode Set 1 back to its reset setting (see the class remarks). On a 2803 without the
        /// data converter the reset setting is X'33' (A22-6866-4 Figure 14 note 2: 800 BPI, odd,
        /// converter off, translator off); system reset also sets the nine-track mode to 1600 BPI
        /// (page 15).
        /// </summary>
        public void ResetModeSet1()
        {
            ResetModeSet1(0);
            ResetModeSet1(1);
        }

        /// <summary>Seven-track density for the interface an operation runs on.</summary>
        /// <param name="iface">The interface.</param>
        /// <returns>200, 556 or 800.</returns>
        internal int SevenTrackDensityOn(int iface) => _sevenDensity[ModeIndex(iface)];

        /// <summary>Even parity for the interface an operation runs on.</summary>
        /// <param name="iface">The interface.</param>
        /// <returns>True for even parity.</returns>
        internal bool EvenParityOn(int iface) => _even[ModeIndex(iface)];

        /// <summary>Data converter setting for the interface an operation runs on.</summary>
        /// <param name="iface">The interface.</param>
        /// <returns>True when on.</returns>
        internal bool ConverterOnFor(int iface) => _converter[ModeIndex(iface)];

        /// <summary>Translator setting for the interface an operation runs on.</summary>
        /// <param name="iface">The interface.</param>
        /// <returns>True when on.</returns>
        internal bool TranslatorOnFor(int iface) => _translator[ModeIndex(iface)];

        /// <summary>Nine-track mode for the interface an operation runs on.</summary>
        /// <param name="iface">The interface.</param>
        /// <returns>The density.</returns>
        internal S370TapeDensity NineTrackModeOn(int iface) => _nineTrack[ModeIndex(iface)];

        /// <summary>Takes a Mode Set 1 command on an interface.</summary>
        /// <param name="command">The command code.</param>
        /// <param name="iface">The interface.</param>
        /// <returns>False when the code is not a Mode Set 1 code.</returns>
        internal bool ApplyModeSet1(byte command, int iface)
        {
            // Figure 6: bits 0-1 density (00 200, 01 556, 10 800), bits 2-4 the modifiers.
            int density;
            switch (command >> 6)
            {
                case 0: density = 200; break;
                case 1: density = 556; break;
                case 2: density = 800; break;
                default: return false;
            }

            if ((command & 0x07) != 0x03) return false;
            int m = ModeIndex(iface);
            switch ((command >> 3) & 0x07)
            {
                case 2: Set(m, density, even: false, converter: true, translator: false); return true;   // 13 53 93
                case 4: Set(m, density, even: true, converter: false, translator: false); return true;   // 23 63 A3
                case 5: Set(m, density, even: true, converter: false, translator: true); return true;    // 2B 6B AB
                case 6: Set(m, density, even: false, converter: false, translator: false); return true;  // 33 73 B3
                case 7: Set(m, density, even: false, converter: false, translator: true); return true;   // 3B 7B BB
            }

            return false;
        }

        /// <summary>Takes a 2803 nine-track mode set, X'C3' 1600 or X'CB' 800 BPI (A22-6866-4 Figure 14).</summary>
        /// <param name="density">The density.</param>
        /// <param name="iface">The interface (a 2804 keeps one per interface, page 28).</param>
        internal void SetNineTrackMode(S370TapeDensity density, int iface) => _nineTrack[ModeIndex(iface)] = density;

        /// <summary>
        /// A 2803 Mode Set 1 that asks for the data converter on a control without it: A22-6866-4
        /// page 23, sense byte 0 bit 0: command reject, "In this case, mode set is executed for
        /// parity, density, and translator".
        /// </summary>
        /// <param name="command">An X'13', X'53' or X'93' code.</param>
        /// <param name="iface">The interface.</param>
        internal void ApplyModeSet1WithoutConverter(byte command, int iface)
        {
            int density = (command >> 6) switch { 0 => 200, 1 => 556, _ => 800 };

            // Code 010: odd parity, translator off (Figure 14 row "Reset Cond (Note 1)").
            Set(ModeIndex(iface), density, even: false, converter: false, translator: false);
        }

        /// <summary>Attaches a tape unit; called by the <see cref="S370TapeDrive"/> constructor.</summary>
        /// <param name="unit">The unit.</param>
        internal void Attach(S370TapeDrive unit)
        {
            if (_unitCount == MaxUnits)
            {
                throw new InvalidOperationException("A tape control addresses at most " + MaxUnits + " tape units.");
            }

            _units[_unitCount++] = unit;
        }

        /// <summary>
        /// Called at initial selection of <paramref name="unit"/> on <paramref name="iface"/>,
        /// before the command is looked at further. Returns busy with status modifier (control
        /// unit busy, or the two-channel switch's 'short busy') when the control cannot take a
        /// command for the unit now, else none.
        /// </summary>
        /// <param name="unit">The unit being selected.</param>
        /// <param name="iface">The interface the selection comes on.</param>
        /// <param name="command">The command code.</param>
        /// <returns>The refusing status, or <see cref="S370UnitStatus.None"/>.</returns>
        internal S370UnitStatus RefuseSelection(S370TapeDrive unit, int iface, byte command)
        {
            const S370UnitStatus ShortBusy = S370UnitStatus.Busy | S370UnitStatus.StatusModifier;
            if (TwoChannelSwitch)
            {
                // MLM 58-011: "If the tape control is busy or reserved to interface A, interface B
                // ADDRESS OUT will be answered with a SHORT BUSY sequence, and vice versa. The
                // interface which received SHORT BUSY will receive a CU END when the tape control
                // is available."
                if (Holds(1 - iface))
                {
                    OweCrossEnd(iface, unit);
                    return ShortBusy;
                }

                if (_contingentInterface == iface && _contingentUnit != unit)
                {
                    // MLM 58-012: "If a Test I/O or NOP is issued by the addressed channel to a tape
                    // unit other than the one contingently connected, the tape control responds
                    // with SHORT BUSY and retains the connection."
                    // For any other command 58-012 gives nothing; MLM volume 2 MAP 13-240 has the
                    // microprogram wait with the connection set until "another successful start
                    // input/output ... is issued to the same device". CHOSEN: the same short busy,
                    // the connection kept, which is that wait as the channel can see it.
                    return ShortBusy;
                }
            }

            if (Simultaneous)
            {
                // A22-6866-4 page 28: address interference, and command interference with the
                // section the command needs.
                int other = 1 - iface;
                int section = SectionOf(command);
                bool addressInterference = unit.OperatingOn(other);
                bool commandInterference = section >= 0 && _busyFor[section] != null && _busyInterface[section] == other;
                if (addressInterference || commandInterference)
                {
                    OweCrossEnd(iface, unit);
                    return ShortBusy;
                }

                // Page 22, Busy with bit 1 item 3: "The interface section required by the command
                // is already in operation with a similar type command" (on this interface).
                if (section >= 0 && _busyFor[section] != null && _busyFor[section] != unit)
                {
                    _controlUnitEndOwed[section] = true;
                    _lastRefused = unit;
                    _lastRefusedInterface = iface;
                    return ShortBusy;
                }
            }
            else
            {
                S370TapeDrive? holder = _busyFor[0];
                if (holder != null && holder != unit && _busyInterface[0] == iface)
                {
                    // Page 37, bit 2 item 1: Control Unit End follows at the end of the operation.
                    _controlUnitEndOwed[0] = true;
                    _lastRefused = unit;
                    _lastRefusedInterface = iface;
                    return ShortBusy;
                }
            }

            if (_controlUnitEndAt != null && _controlUnitEndAt != unit) return ShortBusy;

            if (Is2803)
            {
                // A22-6866-4 page 22, Busy with bit 1 item 1: "the TCU has an interrupt pending".
                // INTERPRETATION: status another unit on this control holds for this interface and
                // the channel has not taken yet is such an interrupt.
                for (int i = 0; i < _unitCount; i++)
                {
                    S370TapeDrive other = _units[i]!;
                    if (other != unit && other.PendingOn(iface) != S370UnitStatus.None) return ShortBusy;
                }
            }

            return S370UnitStatus.None;
        }

        /// <summary>A command was accepted at initial selection: the chain on this interface runs, and a contingent connection may end.</summary>
        /// <param name="unit">The unit.</param>
        /// <param name="iface">The interface.</param>
        /// <param name="command">The command.</param>
        /// <param name="firstOfChain">True when no command of this chain was accepted before.</param>
        internal void CommandAccepted(S370TapeDrive unit, int iface, byte command, bool firstOfChain)
        {
            if (firstOfChain) _chains[iface]++;

            // MLM 58-012: the contingent connection "is maintained until a command other than
            // Test I/O or NOP is received from the channel to which status was presented. Any
            // command other than Test I/O or NOP to that tape unit clears the contingent
            // connection if the tape unit is READY."
            if (_contingentInterface == iface && _contingentUnit == unit && command != S370TapeCommand.NoOperation && unit.Ready)
            {
                _contingentInterface = -1;
                _contingentUnit = null;
            }
        }

        /// <summary>The chain a unit ran on an interface has ended.</summary>
        /// <param name="iface">The interface.</param>
        internal void ChainEnded(int iface)
        {
            if (_chains[iface] > 0) _chains[iface]--;
            PresentCrossEnds();
        }

        /// <summary>Sense Reserve (GA32-0021-1 page 23): reserve the control to the interface.</summary>
        /// <param name="iface">The interface.</param>
        internal void Reserve(int iface) => ReservedTo = iface;

        /// <summary>
        /// Sense Release (GA32-0021-1 page 24): "honored only when issued by the channel which had
        /// reserved that tape control".
        /// </summary>
        /// <param name="iface">The interface.</param>
        internal void ReleaseReserve(int iface)
        {
            if (ReservedTo == iface) ReservedTo = -1;
        }

        /// <summary>
        /// A system reset on one interface (MLM 58-011: "A Reset can be accepted only from the
        /// operating channel ... prevent a channel from destroying information needed by the
        /// other channel"; GA32-0021-1 page 23: the reserve lasts until "A system reset occurs").
        /// The reserve, contingent connection, chains and owed Control Unit End of that interface go.
        /// </summary>
        /// <param name="iface">The interface.</param>
        internal void InterfaceReset(int iface)
        {
            if (ReservedTo == iface) ReservedTo = -1;
            if (_contingentInterface == iface)
            {
                _contingentInterface = -1;
                _contingentUnit = null;
            }

            _chains[iface] = 0;
            _crossEndOwed[iface] = false;
            _crossEndUnit[iface] = null;
            PresentCrossEnds();
        }

        /// <summary>The unit starts an operation that holds the control (or its 2804 section) until its device end.</summary>
        /// <param name="unit">The unit.</param>
        /// <param name="iface">The interface that started it.</param>
        /// <param name="command">The command (picks the 2804 section).</param>
        internal void Occupy(S370TapeDrive unit, int iface, byte command)
        {
            int section = Simultaneous ? SectionOf(command) : 0;
            if (section < 0) return;
            _busyFor[section] = unit;
            _busyInterface[section] = iface;
        }

        /// <summary>The operation that held the control has ended at the tape control level.</summary>
        /// <param name="unit">The unit whose operation ended.</param>
        /// <returns>True when Control Unit End must go with its ending status.</returns>
        internal bool Release(S370TapeDrive unit)
        {
            bool owed = false;
            for (int section = 0; section < 2; section++)
            {
                if (_busyFor[section] != unit) continue;
                _busyFor[section] = null;
                if (_controlUnitEndOwed[section])
                {
                    _controlUnitEndOwed[section] = false;
                    owed = true;
                }
            }

            if (owed) _controlUnitEndAt = unit;
            return owed;
        }

        /// <summary>
        /// The control is freed before the unit's device end (a 2401 Rewind, after the rewind
        /// disconnect time, A22-6866-4 page 11 and Figure 39). A Control Unit End owed for a
        /// refused selection then goes alone, at the address of the unit that was refused.
        /// INTERPRETATION: A22-6866-4 page 29, "The device address associated with a CUE may be
        /// any of the addresses assigned to the control unit if CUE appears alone in the status".
        /// </summary>
        /// <param name="unit">The unit whose operation held the control.</param>
        internal void ReleaseBeforeDeviceEnd(S370TapeDrive unit)
        {
            bool owed = false;
            for (int section = 0; section < 2; section++)
            {
                if (_busyFor[section] != unit) continue;
                _busyFor[section] = null;
                owed |= _controlUnitEndOwed[section];
                _controlUnitEndOwed[section] = false;
            }

            if (owed && _lastRefused != null)
            {
                _controlUnitEndAt = _lastRefused;
                _lastRefused.PresentControlUnitEnd(_lastRefusedInterface);
            }

            PresentCrossEnds();
        }

        /// <summary>
        /// The channel took (or cleared) status of <paramref name="unit"/> on
        /// <paramref name="iface"/>. Unit check makes a contingent connection on a 3803 with the
        /// two-channel switch (MLM 58-012).
        /// </summary>
        /// <param name="unit">The unit.</param>
        /// <param name="iface">The interface.</param>
        /// <param name="status">The status taken.</param>
        internal void StatusTaken(S370TapeDrive unit, int iface, S370UnitStatus status)
        {
            if (_controlUnitEndAt == unit) _controlUnitEndAt = null;
            if (TwoChannelSwitch && (status & S370UnitStatus.UnitCheck) != 0)
            {
                _contingentInterface = iface;
                _contingentUnit = unit;
            }

            PresentCrossEnds();
        }

        /// <summary>Present each owed Control Unit End whose interface the other side no longer holds.</summary>
        internal void PresentCrossEnds()
        {
            for (int iface = 0; iface < 2; iface++)
            {
                if (!_crossEndOwed[iface]) continue;
                int other = 1 - iface;
                bool free = TwoChannelSwitch ? !Holds(other) : IdleForCrossEnd(other);
                if (!free) continue;
                _crossEndOwed[iface] = false;
                S370TapeDrive unit = _crossEndUnit[iface]!;
                _crossEndUnit[iface] = null;
                unit.PresentControlUnitEnd(iface);
            }
        }

        /// <summary>2804 section a command uses: read section, write section, or -1 for neither (A22-6866-4 page 28).</summary>
        private static int SectionOf(byte command)
        {
            switch (command)
            {
                case S370TapeCommand.Write:
                case S370TapeCommand.WriteTapeMark:
                case S370TapeCommand.EraseGap:
                    return WriteSection;
                case S370TapeCommand.Read:
                case S370TapeCommand.ReadBackward:
                case S370TapeCommand.Rewind:
                case S370TapeCommand.RewindUnload:
                case S370TapeCommand.ForwardSpaceBlock:
                case S370TapeCommand.ForwardSpaceFile:
                case S370TapeCommand.BackspaceBlock:
                case S370TapeCommand.BackspaceFile:
                    return ReadSection;
            }

            return -1;
        }

        /// <summary>Puts one interface's Mode Set 1 and nine-track mode back to the reset setting.</summary>
        /// <param name="iface">The interface.</param>
        private void ResetModeSet1(int iface)
        {
            int m = ModeIndex(iface);
            Set(m, 800, even: false, converter: DataConverterFeature || !Is2803, translator: false);
            _nineTrack[m] = S370TapeDensity.PhaseEncoded1600;
        }

        private int ModeIndex(int iface) => Simultaneous ? iface : 0;

        /// <summary>
        /// True when interface <paramref name="iface"/> holds the 3803 two-channel switch: a chain
        /// runs there, the control is busy with an operation it started, status is stacked for it,
        /// it has the contingent connection, or the reserve (MLM 58-011, 58-012).
        /// </summary>
        private bool Holds(int iface)
        {
            if (_chains[iface] > 0 || ReservedTo == iface || _contingentInterface == iface) return true;
            if (_busyFor[0] != null && _busyInterface[0] == iface) return true;
            for (int i = 0; i < _unitCount; i++)
            {
                if (_units[i]!.PendingOn(iface) != S370UnitStatus.None) return true;
            }

            return false;
        }

        /// <summary>2804 (A22-6866-4 page 28): the alternate interface is "idle and not command chaining".</summary>
        private bool IdleForCrossEnd(int iface)
        {
            if (_chains[iface] > 0) return false;
            for (int section = 0; section < 2; section++)
            {
                if (_busyFor[section] != null && _busyInterface[section] == iface) return false;
            }

            return true;
        }

        private void OweCrossEnd(int iface, S370TapeDrive unit)
        {
            _crossEndOwed[iface] = true;
            _crossEndUnit[iface] = unit;
        }

        private void Set(int m, int density, bool even, bool converter, bool translator)
        {
            _sevenDensity[m] = density;
            _even[m] = even;
            _converter[m] = converter;
            _translator[m] = translator;
        }
    }
}
