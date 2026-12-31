//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Buses.NDBus.Telnet;
using RetroCore.Chips.Smc.COM.COM2601;
using RetroCore.Abstractions.Chips;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Synchronous modem buffer card ("1050 card"): one COM2601 USRT, an input half on levels 12
    /// and an output half on level 10, used by SINTRAN for bisync (2780/3780, HASP, 3270).
    /// </summary>
    /// <remarks>
    /// Built from the card's logic drawing, NORD-10 "SYNCHRONOUS MODEM BUFFER 1050", sheet 2A50
    /// (A/S Norsk Data-Elektronikk, 1973). The full reading, with what is proved and what is not,
    /// is in DOCS/ND_SyncModem_1050_Schematic_Reading_2026-11-22.md. Chip positions (13D, 3C, ...)
    /// below are the drawing's.
    ///
    /// ND-830005.3 "Test Program Description for ND-100/110", chapter 17, calls the ND-100 card the
    /// "1050 card" with the same switch positions (15E device number, 1E ident), and confirms:
    /// test mode loops the output back at 19200 bit/s, output status bit 5 = sync transmitted,
    /// input status bit 7 = overrun, bit 11 = carrier missing (status 004200 printed as
    /// "CARRIER MISSING" + "OVERRUN").
    ///
    /// Registers (offset from the device number; the 7442 at 13D gets address bit 2 without an
    /// inverter, so its outputs land on these offsets):
    /// - 0 IDR read: received character
    /// - 1 SCW write: sync characters (bit 8 = 0 loads the receive sync, bit 9 = 0 the transmit fill)
    /// - 2 ISR read: input status
    /// - 3 ICW write: input control (also the USRT control strobe)
    /// - 4 no decoder output - not modelled, throws
    /// - 5 ODW write: character to send
    /// - 6 OSR read: output status
    /// - 7 OCW write: output control
    ///
    /// Not modelled (each throws or is logged, and is listed in BUGS.md): register 4, sync search
    /// with parity.
    ///
    /// <para><b>Checked against the SINTRAN driver (NPL source, 2026-11-23)</b></para>
    /// The SINTRAN modem driver (NDInsight SINTRAN/NPL-SOURCE/NPL/MP-P2-HASP-ETC.NPL MODIN/MODUT,
    /// RP-P2-1.NPL MOSTI/MOSTO) sees the card as TWO devices: the input half HDEV = 100 and the
    /// output half HDEV = 104. The offsets it adds (SYMBOLS/M06/N500-SYMBOLS.SYMB.TXT: DDR = 0,
    /// DDW = 1, DST = 2, DCONT = 3) are SINTRAN's GENERIC data-field offsets used for every
    /// character device, not names for this card: they prove which IOX address the modem driver
    /// touches, not what the card does there. Addresses the modem driver really uses:
    ///  - HDEV+DDR on the input half = IOX 100 = IDR (read character).
    ///  - HDEV+DCONT on the input half = IOX 103 = ICW.
    ///  - HDEV+DDW on the output half = IOX 105 = ODW (character to send).
    ///  - HDEV+DCONT on the output half = IOX 107 = OCW.
    ///  - HDEV-3 on the output half = IOX 101 = SCW ("UPDATE HARDWARE SYNCREGISTERS").
    ///  - 102 / 106 as ISR / OSR is INFERRED (generic DST = 2); the modem driver never reads them,
    ///    so the status registers and their bits rest on the drawing and TPE only.
    /// Control values the driver writes. The NPL comments give the PURPOSE of each whole word, not
    /// single bits; the bit split below is our decode against the drawing. SINTRAN shows only that
    /// these values fit the bit layout without contradiction, not each bit's meaning alone:
    ///  - ICW 2204 "receiver reset, clear buffer" = bits 2, 7, 10 (active, timeout off, RR).
    ///  - ICW 2205 "initiate block receive" = 2204 + bit 0 (data-ready interrupt enable).
    ///  - ICW 205 "read next character" = bits 0, 2, 7, written again after every character
    ///    because IDENT clears the enable.
    ///  - OCW 5 "start sending" = bits 0, 2 (ready interrupt enable, program request to send); 0 stops.
    ///  - SINTRAN always sets ICW bit 7 and has no time-out code, which fits bit 7 = 1 = timeout off.
    ///  - SINTRAN never uses ICW bit 1 (error enable), bit 3 (test mode), bit 4 (card clear) or
    ///    bits 11-14 (character format); those rest on the drawing and TPE.
    /// SCW values (MOSTO) all fit bit 8 = do not load the receive sync, bit 9 = do not load the
    /// transmit sync (fit, not proof - the bit names come from the drawing): 777 = send 377 between data, 426 / 462 = send ASCII 026 / EBCDIC 062,
    /// 1026 / 1062 / 1226 = synchronise on 026 / 062 / 226, 626 = send 226 between data.
    ///
    /// <para><b>Interrupts: what the card can and cannot clear</b></para>
    /// The card only sets or clears its OWN InterruptBits (levels 10 and 12). Every CPU clock-out
    /// ND100Machine.ClockIODevices ORs all devices' InterruptBits from zero and passes them to
    /// CpuND100.ExternalInterruptUpdate, which does "PID |= bits" (its AND with 0x3C00 filters the
    /// incoming value to levels 10-13, it does not touch PID). So once a level is in PID it stays there when the card drops its
    /// bit; only WAIT (own level), MCL PID, TRR PID and master clear remove PID bits. IDENT does not.
    /// The nd100x C emulator does the same (cpu_device_interrupt: clear-then-set of the same bits).
    /// PID and PIE are ONE register each for the whole machine; bit n = level n.
    /// Same as every other ND bus controller here (terminal, RTC, SMD, Winchester, Hawk, floppy):
    /// a control word with the interrupt enable off clears the device's own bit, a device clear
    /// resets status and errors, and nothing ever touches PID. Real software clears PID itself:
    /// SINTRAN's MOSI1/MOSI7 does "A:=0 BONE 14; *MCL PID" (bit 12) after a receiver reset.
    ///
    /// <para><b>TPE SYNC-MODEM-B00 RUN and the IOX error at 074521 (OPEN)</b></para>
    /// The test's card-clear routine (071746) is written to clear PIE and PID bits 12 and 10:
    /// IOX 103 with 20, MCL PIE 010000, MCL PID, MCL PIE 002000, MCL PID. It reaches the card
    /// through a template word (066503) that is 0 in the file and filled only AFTER the first call,
    /// so the first call runs EXR with T = 000003 = STZ *3, which zeroes its own MCL PID for bit 12
    /// at 071756. Bit 12, set in PID by the test's ident check (IDENT PL12 from level 0), is then
    /// never cleared; MST PIE 072001 enters level 12 and IDENT PL12 finds no device: IOX error.
    /// The card is not the cause and cannot fix it (see above). Trace analysis:
    /// DOCS/TPE_SyncModem_B00_IdentPL12_Trace_2026-11-23.md.
    /// </remarks>
    [Chip(0,
        Name = "ND synchronous modem buffer",
        Description = "Synchronous modem interface, input on level 12 and output on level 10",
        Manufacturer = "Norsk Data",
        PartNumber = "1050")]
    [ChipRegisterMap(typeof(NDBusSyncModemRegister), RegisterWidthBytes = 2)]
    public class NDBusSyncModem : NDBusDeviceBase, IStreamDevice
    {
        #region Fields

        private readonly COM2601 _usrt = new();
        private ISyncModemLine? _line;

        // Input control latches (ICW: 7474 3C, 1D, 15C; 74174 11B). Only the latched bits are
        // kept (InputControlBits.Latched); CL (bit 4) and RR (bit 10) are actions, not latches.
        private InputControlBits _inputControl;

        // Output control latches (OCW: 7474 3C, 1D, 15C).
        private OutputControlBits _outputControl;

        // Bit clock: the device clock (one tick per CPU clock-out) is turned into bit times with
        // an accumulator in "ticks x bit rate" units, so any bit rate stays exact over time.
        private long _bitClockAccumulator;

        // Status registers, kept up to date at every event the way NDBusTerminal keeps
        // receiverStatus / transmitterStatus: a control word write, a bit time of the chip, a data
        // read, IDENT, card clear. A status read returns them as they are.
        private InputStatusBits _inputStatus;     // ISR bits 0-9
        private OutputStatusBits _outputStatus;   // OSR bits 0-5
        private ModemStatusBits _modemStatus;     // bits 10-15 of both status words (8098 7A)

        // Levels whose request is on its way to the CPU (see UpdateInterrupts).
        private QueuedRequests _queuedRequests;

        // CDSTL (7474 15C): data terminal ready. The same input control bit as IACTIVE, but a latch of
        // its own: a timeout clears it and leaves IACTIVE on.
        private bool _dataSetConnected;

        // The timeout: one-shot 17D (74221) and counter 19C (7497), see RunTimeoutCounter.
        private long _timeoutPulseTicksLeft;      // 0 = no pulse, OSC is high
        private int _timeoutCount;                // 0-63

        // Line made from a TCP modem by the ConnectionManager (IStreamDevice.AttachModem).
        private SyncModemStreamLine? _streamLine;
        private StreamDataTransmittedHandler? _streamDataTransmitted;
        private int _lineBitRate = DefaultLineBitRate;

        #endregion Fields

        #region Constants

        /// <summary>
        /// Card ticks in one pulse of the timeout one-shot 17D: 0.693 x 47 kOhm x 10 microfarad =
        /// 326 ms (drawing 2A50; pulse width formula of the 74221 in TI's TTL Data Book).
        /// </summary>
        private const long TimeoutPulseTicks = BitClockTicksPerSecond * 326 / 1000;

        /// <summary>
        /// Counter state in which the 7497 (19C) gives its pulse. Only rate input A is high on the
        /// drawing, which is the gate for "the five low bits on, the high bit off".
        /// </summary>
        private const int TimeoutCounterState = 31;

        /// <summary>
        /// CPU ticks (one per instruction) for one step of the card's bit clocks.
        /// </summary>
        /// <remarks>
        /// 1: one bit per machine tick at the scale NDBusRTC sets (10150 ticks per 20 ms), the same
        /// time base as every other ND device. 19200 bit/s is then 211 ticks per character, and the
        /// console (NDBusTerminal at 9600 bit/s) 528 ticks per character: 2.5 modem characters per
        /// console character, as on the real machine.
        /// Tried and rejected, 2026-11-23 (TPE SYNC-MODEM B00, maintenance mode):
        ///  - 5 and 2 slow the modem against the console; with 2 level 0 starts its delay before the
        ///    input status character arrives, both call TPE's one delay routine at once and TPE
        ///    hangs (DOCS/TPE_SyncModem_B00_Delay_Race_2026-11-23.md).
        ///  - with 1 TPE runs through all four tests, but the underrun test still reports
        ///    "output sync register char received" and "underrun not detected" (open, BUGS.md).
        /// </remarks>
        public const int CpuTicksPerBitClockTick = 1;

        /// <summary>
        /// Bit-clock scale: a line or test clock of this many bit/s gives one bit per device
        /// tick. NDBusRTC's 10150 ticks per 20 ms times <see cref="CpuTicksPerBitClockTick"/>.
        /// </summary>
        public const long BitClockTicksPerSecond = NDBusRTC.TicksPer20Ms * 50L * CpuTicksPerBitClockTick;

        /// <summary>
        /// Device ticks from the moment a request condition shows in the status register until the
        /// card's interrupt bit is set for the CPU.
        /// </summary>
        /// <remarks>
        /// On the card the request is gates on the status signals, and the status changes at any
        /// moment inside a CPU instruction. So on the real machine the instruction that is running
        /// when "ready" comes on can still read the status with bit 3 set before the CPU changes
        /// level. Here the status changes only between instructions; with no delay the level change
        /// would come before any instruction could read it. TPE SYNC-MODEM B00 needs to read it:
        /// its main loop on level 0 polls output status bit 3 while level 10 is serving the same
        /// bit, and prints "Output part ... never ready for transfer" when it never sees it.
        /// 2 = the base class counts one at the end of the instruction that queued the request and
        /// fires at the end of the next, so exactly one instruction runs in between. Same mechanism
        /// as NDBusTerminal (QueueIODelay with WriteEnd) and the disc controllers.
        /// </remarks>
        private const ushort InterruptRequestDelayTicks = 2;

        /// <summary>
        /// Test-mode bit rate. In test mode 15B swaps the modem clocks for an internal clock; the
        /// drawing does not give its rate, ND-830005.3 chapter 17 does: "loop-transmitted back on
        /// interface at a rate of 19200 bit/s".
        /// </summary>
        private const int TestModeBitRate = 19200;

        /// <summary>
        /// Bit rate given to a TCP line when none is set (<c>--bitrate=</c>). Not a hardware fact:
        /// a synchronous modem supplies the clock, so the rate is the user's choice of modem.
        /// 9600 is the top speed ND-10016 (IBM 3270 emulator) names for its synchronous modem.
        /// </summary>
        public const int DefaultLineBitRate = 9600;

        /// <summary>
        /// Interrupt level of the input half (receiver).
        /// </summary>
        private const byte InputLevel = 12;

        /// <summary>
        /// Interrupt level of the output half (transmitter).
        /// </summary>
        private const byte OutputLevel = 10;

        /// <summary>
        /// Device numbers (octal) of modems 1-16. The comparator 13E (DM8160) matches address bits
        /// 3, 4, 5 and 9 against switches 15E with bit 6 = 1 and bits 7-8 = 0, which gives exactly
        /// 100-170 and 1100-1170.
        /// </summary>
        private static readonly string[] DeviceNumbers =
        {
            "100", "110", "120", "130", "140", "150", "160", "170",
            "1100", "1110", "1120", "1130", "1140", "1150", "1160", "1170",
        };

        /// <summary>
        /// Ident codes (octal) of modems 1-16, from the device table in the NDInsight document
        /// HOW-SINTRAN-TALKED-TO-IBM.md section 2.1b. Modems 1-8 are confirmed by ND-06.015.02;
        /// 9-16 by the device tables of ND-30.053.1 (page 38) and of the service handbook ND-NDSH02-03.
        /// Those tables also give modem 16 the code 75, which cannot be set on this card (switches
        /// 1E reach bits 2-5 only, bits 0-1 are strapped to 0), so that modem is refused.
        /// </summary>
        private static readonly string[] IdentCodes =
        {
            "4", "14", "20", "24", "30", "34", "40", "10",
            "70", "44", "50", "54", "60", "64", "74", "75",
        };

        #endregion Constants

        #region Constructors

        /// <summary>
        /// Create modem card number <paramref name="thumbwheel"/> + 1.
        /// </summary>
        /// <param name="thumbwheel">
        /// 0-15 for modems 1-16.
        /// </param>
        /// <param name="maxunits">
        /// Units on the card (one line).
        /// </param>
        public NDBusSyncModem(byte thumbwheel, byte maxunits = 1) : base("Sync modem", maxunits)
        {
            if (thumbwheel >= DeviceNumbers.Length)
                throw new ArgumentOutOfRangeException(nameof(thumbwheel), thumbwheel, "Synchronous modem number must be 0-15 (modems 1-16).");

            // The tables are octal. A bare string is read by the debugger's current number setting
            // (that gave hex addresses in tests), so the "o" prefix tells Numeric to read octal.
            Numeric.TryParseUInt32("o" + IdentCodes[thumbwheel], out uint identValue);
            Numeric.TryParseUInt32("o" + DeviceNumbers[thumbwheel], out uint deviceNumber);
            ushort ident = (ushort)identValue;
            if ((ident & 3) != 0)
            {
                throw new NotSupportedException(
                    $"Synchronous modem {thumbwheel + 1}: ident code {IdentCodes[thumbwheel]} (octal) cannot be set on the 1050 card - " +
                    "its ident switches only reach bits 2-5. The device table entry is wrong or describes another card " +
                    "(BUGS.md \"Sync modem 16 ident code\").");
            }

            NDBusAddressBase = (int)deviceNumber;
            NDBusAddressLength = 8;
            InterruptLevel = InputLevel;
            IdentCode = ident;
            SetMemoryName($"Sync modem {thumbwheel + 1}");

            _usrt.OnTransmitterCharacterLoaded += UsrtTransmitterCharacterLoaded;
            Reset();
        }

        #endregion Constructors

        #region Properties

        /// <summary>
        /// The card's USRT, for tests and the debugger.
        /// </summary>
        public COM2601 Usrt => _usrt;

        /// <summary>
        /// The attached modem line, or null when nothing is plugged in.
        /// </summary>
        public ISyncModemLine? Line => _line;

        /// <summary>
        /// Bit rate used for a line made from a TCP modem (<c>device add SYNCMODEM n --bitrate=</c>).
        /// Set it before the ConnectionManager attaches the modem.
        /// </summary>
        public int LineBitRate
        {
            get => _lineBitRate;
            set
            {
                if (value <= 0)
                    throw new ArgumentOutOfRangeException(nameof(value), value, "Synchronous line bit rate must be above 0.");
                _lineBitRate = value;
            }
        }

        /// <summary>
        /// The input status word as the CPU would read it (no side effects).
        /// </summary>
        public ushort InputStatus => (ushort)((ushort)_inputStatus | (ushort)_modemStatus);

        /// <summary>
        /// The output status word as the CPU would read it (no side effects).
        /// </summary>
        public ushort OutputStatus => (ushort)((ushort)_outputStatus | (ushort)_modemStatus);

        /// <summary>
        /// Level-12 gate (7451 3B): (IRFTIE AND IRFT) OR (IERRIE AND IERR).
        /// </summary>
        private bool InputRequested =>
            (_inputStatus & InputStatusBits.ReadyRequest) == InputStatusBits.ReadyRequest
            || (_inputStatus & InputStatusBits.ErrorRequest) == InputStatusBits.ErrorRequest;

        /// <summary>
        /// Level-10 gate: (ORFTIE AND ORFT) OR (OERRIE AND OERR).
        /// </summary>
        private bool OutputRequested =>
            (_outputStatus & OutputStatusBits.ReadyRequest) == OutputStatusBits.ReadyRequest
            || (_outputStatus & OutputStatusBits.ErrorRequest) == OutputStatusBits.ErrorRequest;

        // Signals from the modem plug (75154 receivers). Nothing plugged in = all off.
        private bool Carrier => _line != null && _line.Carrier;
        private bool DataSetReady => _line != null && _line.DataSetReady;
        private bool ReadyForSending => _line != null && _line.ReadyForSending;

        /// <summary>
        /// RQTS: in normal mode PRQTS, blocked in half duplex while carrier is present (13B, 15B);
        /// in test mode 15B selects a fixed high level, so request to send is off.
        /// </summary>
        private bool TestMode => (_inputControl & InputControlBits.TestMode) != 0;
        private bool HalfDuplex => (_inputControl & InputControlBits.HalfDuplex) != 0;
        private bool ConnectDataSetToLine => _dataSetConnected;
        private bool TimeoutEnabled => (_inputControl & InputControlBits.TimeoutDisable) == 0; // TIMEOUTEN_0 is active low
        private bool RequestToSend => !TestMode && (_outputControl & OutputControlBits.ProgramRequestToSend) != 0 && !(Carrier && HalfDuplex);


        #endregion Properties

        #region Public methods

        /// <summary>
        /// Plug a modem line into the card, or unplug it with null.
        /// </summary>
        /// <param name="line">
        /// The line, or null.
        /// </param>
        public void AttachLine(ISyncModemLine? line)
        {
            _line = line;
            _bitClockAccumulator = 0;
            DriveModemOutputs();
            UpdateStatus();
            UpdateInterrupts();
        }

        /// <summary>
        /// Master clear (MC): the same path as ICW bit 4 (17B ORs them into CL).
        /// </summary>
        public override void Reset()
        {
            ClearCard();
            UpdateInterrupts();
        }

        /// <inheritdoc/>
        public override ushort Read(int address) => ReadRegister(address, peek: false);

        /// <inheritdoc/>
        public override ushort Peek(int address) => ReadRegister(address, peek: true);

        /// <summary>
        /// The one place where a register number is turned into a word, for a read and for a look.
        /// </summary>
        /// <param name="address">
        /// The register number.
        /// </param>
        /// <param name="peek">
        /// True for a look: nothing in the card changes and nothing is logged.
        /// </param>
        /// <returns>
        /// The word.
        /// </returns>
        private ushort ReadRegister(int address, bool peek)
        {
            ushort value;
            switch (address)
            {
                case 0: // IDR: RD1-RD8 (RDE tied high), and RDAR resets RDA (11D, chip pin 24)
                    value = _usrt.ReceivedData;
                    if (peek) break;
                    _usrt.ReceiverDataAvailableReset();
                    UpdateStatus();
                    UpdateInterrupts();
                    break;

                case 2: // ISR: the modem lines are wires into the 74153s, sampled by the read
                    if (!peek) UpdateStatus();
                    value = InputStatus;
                    break;

                case 6: // OSR: the modem lines are wires into the 74153s, sampled by the read
                    if (!peek) UpdateStatus();
                    value = OutputStatus;
                    break;

                default:
                    throw new NotSupportedException(
                        $"{MemoryName}: IOX read of register {address} - not a read register on the 1050 card drawing, " +
                        "behaviour unknown (BUGS.md \"Sync modem register 4\").");
            }
#if DEBUG_DETAIL
            if (!peek) Log($"IOX Read from {Numeric.Num2Str(address)} value {Numeric.Num2Str(value)}");
#endif
            return value;
        }

        /// <inheritdoc/>
        public override void Write(int address, ushort value)
        {
#if DEBUG_DETAIL
            Log($"IOX Write to {Numeric.Num2Str(address)} value {Numeric.Num2Str(value)}");
#endif
            switch (address)
            {
                case 1: // SCW
                    WriteSyncCharacters(value);
                    break;

                case 3: // ICW
                    if (WriteInputControl(value))
                    {
                        // CL (bit 4): the card was cleared and both requests ended there.
                        DriveModemOutputs();
                        return;
                    }
                    break;

                case 5: // ODW: TDS (chip pin 20), DB1-DB8 = bus bits 0-7
                    _usrt.TransmitterDataStrobe((byte)(value & 0xFF));
                    break;

                case 7: // OCW
                    WriteOutputControl(value);
                    break;

                default:
                    throw new NotSupportedException(
                        $"{MemoryName}: IOX write of register {address} - not a write register on the 1050 card drawing, " +
                        "behaviour unknown (BUGS.md \"Sync modem register 4\").");
            }

            DriveModemOutputs();
            UpdateStatus();
            UpdateInterrupts();
        }

        /// <summary>
        /// One device tick: run the bit clocks (internal in test mode, the modem's otherwise).
        /// </summary>
        public override void Clock()
        {
            int bitRate = TestMode ? TestModeBitRate : (_line != null ? _line.BitRate : 0);
            if (bitRate > 0)
            {
                _bitClockAccumulator += bitRate;
                bool anyBit = false;
                while (_bitClockAccumulator >= BitClockTicksPerSecond)
                {
                    _bitClockAccumulator -= BitClockTicksPerSecond;
                    RunOneBitTime();
                    anyBit = true;
                }
                if (anyBit)
                {
                    // Like NDBusTerminal on a received character: update the status, then the
                    // request - only when the status changed.
                    InputStatusBits input = _inputStatus;
                    OutputStatusBits output = _outputStatus;
                    UpdateStatus();
                    if (input != _inputStatus || output != _outputStatus)
                        UpdateInterrupts();
                }
            }

            RunTimeoutCounter();

            base.Clock();
        }

        #endregion Public methods

        #region Internal methods

        /// <summary>
        /// IDENT answered by this card: the ident cycle (1A CLINT through 1C) clears the
        /// interrupt enable whose condition is present - CLDI/CLEI on the input level, CLDO/CLEO
        /// on the output level. This is why SINTRAN rewrites 205 (input) or 5 (output) after
        /// every character.
        /// </summary>
        internal override ushort IDENT(ushort level)
        {
            // Same pattern as the other ND bus controllers (NDBusTerminal, NDBusHDLC, NDBusFloppyDMA):
            // the IDENT clears the interrupt enables of the side that belongs to the level, then the
            // base clears that level's request bit. Nothing raises the request again inside IDENT;
            // the program enables the side again with its next control word write (SINTRAN writes
            // ICW 205 / OCW 5 after every character for exactly this reason).
            //
            // The base clears only THIS CARD's bit. The CPU's PID keeps the level (PID is only ORed
            // from the devices each tick), so an IDENT done from another level - TPE's ident check
            // runs IDENT PL10 / PL12 from level 0 - leaves PID bits 10 / 12 set until the program
            // clears them with MCL PID. See the class remarks.
            //
            // Drawing (2A50, read by the schematics session 2026-11-23): 1B/1C clear each enable
            // whose condition is present at the ident - data ready clears IRFTIE (CLDI), an error
            // clears IERRIE (CLEI), both when both are present; the output side the same with
            // ORFTIE/OERRIE. There is no "else": an enable whose condition is absent is kept.
            UpdateStatus();
            if (level == InputLevel)
            {
                if ((_inputStatus & InputStatusBits.ReadyForTransfer) != 0)      // CLDI
                    _inputControl &= ~InputControlBits.ReadyInterruptEnable;
                if ((_inputStatus & InputStatusBits.Error) != 0)                 // CLEI
                    _inputControl &= ~InputControlBits.ErrorInterruptEnable;
            }
            else if (level == OutputLevel)
            {
                if ((_outputStatus & OutputStatusBits.ReadyForTransfer) != 0)    // CLDO
                    _outputControl &= ~OutputControlBits.ReadyInterruptEnable;
                if ((_outputStatus & OutputStatusBits.Error) != 0)               // CLEO
                    _outputControl &= ~OutputControlBits.ErrorInterruptEnable;
            }
            UpdateStatus(); // the status words mirror the enables

            Log($"SYNCMODEM IDENT level {level}");
            return base.IDENT(level);
        }

        #endregion Internal methods

        #region IStreamDevice implementation

        int IStreamDevice.DeviceId => IdentCode;

        string IStreamDevice.DeviceName => MemoryName;

        event StreamDataTransmittedHandler IStreamDevice.OnStreamDataTransmitted
        {
            add => _streamDataTransmitted += value;
            remove => _streamDataTransmitted -= value;
        }

        /// <summary>
        /// The ConnectionManager hands over a started TCP modem (<c>--listen=</c> / <c>--connect=</c>);
        /// it becomes the card's modem line at <see cref="LineBitRate"/>.
        /// </summary>
        void IStreamDevice.AttachModem(IModem modem)
        {
            _streamLine?.Detach();
            _streamLine = new SyncModemStreamLine(modem, _lineBitRate);
            AttachLine(_streamLine);
        }

        IModem IStreamDevice.DetachModem()
        {
            if (_streamLine == null)
                return null!;
            IModem modem = _streamLine.Modem;
            _streamLine.Detach();
            _streamLine = null;
            AttachLine(null);
            return modem;
        }

        #endregion IStreamDevice implementation

        #region Private methods

        /// <summary>
        /// The timeout, one tick: no carrier for about ten seconds after "connect data set to line"
        /// takes data terminal ready away.
        /// </summary>
        /// <remarks>
        /// Drawing 2A50 (netlist of the ND-Schematics repository, read 2026-12-30):
        ///  - 17D second half (74221) makes the clock OSC. Its inverted output goes back to its own B
        ///    input through 220 ohm and 10 microfarad, so the next pulse starts by itself. Its A input
        ///    is the modem's transmitter timing: with no modem clock it does not start (INFERRED for a
        ///    clock line that stands still, as for the chip itself, see ClearCard). The few milliseconds
        ///    between two pulses (recharging the 10 microfarad, waiting for the modem clock) are not
        ///    counted; the parts' tolerance is larger.
        ///  - 19C (7497) counts the rising edges of OSC. CLEAR = NOT (CDSTL AND no carrier), 17C pin 11;
        ///    ENABLE INPUT = program request to send, active low, so it stands still while sending.
        ///  - STROBE = ICW bit 7: 1 keeps the output quiet, but the counter goes on (TI's TTL Data
        ///    Book, page 7-103).
        ///  - Its output TIMEOUT, low while OSC is low in state 31, clears CDSTL through 17C.
        /// It makes no interrupt; the program sees bit 12 of both status words.
        /// </remarks>
        private void RunTimeoutCounter()
        {
            bool heldAtZero = !_dataSetConnected || Carrier;
            if (_timeoutPulseTicksLeft > 0)
            {
                _timeoutPulseTicksLeft--;
                if (_timeoutPulseTicksLeft == 0 && (_outputControl & OutputControlBits.ProgramRequestToSend) == 0)
                    _timeoutCount = (_timeoutCount + 1) & 63; // OSC rises
            }
            else if (_line != null && _line.BitRate > 0)
                _timeoutPulseTicksLeft = TimeoutPulseTicks;   // OSC falls

            if (heldAtZero)
            {
                _timeoutCount = 0;
                return;
            }

            if (_timeoutCount == TimeoutCounterState && _timeoutPulseTicksLeft > 0 && TimeoutEnabled)
            {
                _dataSetConnected = false;
                _timeoutCount = 0;
                DriveModemOutputs();
                UpdateStatus();
                UpdateInterrupts();
            }
        }

        private void RunOneBitTime()
        {
            int transmitted = _usrt.TransmitClock();
            if (TestMode)
            {
                // 15B: in test mode received data is the card's own transmitted data.
                _usrt.ReceiveClock(transmitted);
                return;
            }

            _line!.TransmitBit(transmitted);
            _usrt.ReceiveClock(_line.ReceiveBit());
        }

        private void WriteSyncCharacters(ushort value)
        {
            byte character = (byte)(value & 0xFF);
            // 11D (7402): ISCW = SCW and bit 8 = 0 -> RSS (pin 21); OSCW = SCW and bit 9 = 0 -> TSS (pin 18).
            // The drawing's bit-8 label reads like "BD5" in the scan; bit 8 is the only reading under
            // which every SINTRAN value (777, 426, 462, 1026, 1062, 1226, 626) decodes.
            // SINTRAN MOSTO (RP-P2-1.NPL) comments, all matching this decode:
            //   777  bit 8 -> transmit sync 377  "SET 377 - BYTES TO SEND BETWEEN DATA"
            //   426  bit 8 -> transmit sync 026  "SET ASCII SYNC TO SEND"
            //   462  bit 8 -> transmit sync 062  "SET EBCDIC SYNC TO SEND"
            //   1026 bit 9 -> receive sync 026   "SYNCRONIZE ON 26 RECEIVED (ASCII)"
            //   1062 bit 9 -> receive sync 062   "SYNCRONIZE ON 62 RECEIVED (EBCDIC)"
            //   1226 bit 9 -> receive sync 226   "SYNCRONIZE ON 226 RECEIVED (ASCII)"
            //   626  bit 8 -> transmit sync 226  "SET ASCII SYNC (226 TO SEND BETWEEN DATA)"
            if (((SyncControlBits)value & SyncControlBits.NoReceiverSync) == 0)
                _usrt.ReceiverSyncStrobe(character);
            if (((SyncControlBits)value & SyncControlBits.NoTransmitterSync) == 0)
                _usrt.TransmitterSyncStrobe(character);
        }

        /// <summary>
        /// ICW write. Returns true when bit 4 (CL) cleared the card.
        /// </summary>
        private bool WriteInputControl(ushort value)
        {
            InputControlBits control = (InputControlBits)value;
            // Bit 2 is latched twice, as CDSTL (15C) and IACTIVE (11B). A timeout clears only CDSTL.
            // 11B 4Q latches BD7 as TIMEOUTEN_0, an active-low enable on the 7497 19C: ICW bit 7 = 1
            // DISABLES the timeout, bit 7 = 0 enables it (READ from the 2A50 netlist, reported by the
            // schematics session 2026-11-23).
            _inputControl = control & InputControlBits.Latched;
            _dataSetConnected = (control & InputControlBits.ConnectDataSetToLine) != 0;

            // CS (chip pin 39) is strobed by every ICW write. Bits 11, 12, 14 reach the chip as
            // the active-low bus lines without an inverter, bit 13 through one (9B), so:
            // bits 12-11 = 00 -> 8 data bits, 01 -> 7, 10 -> 6, 11 -> 5; bit 14 = 1 -> parity bit;
            // bit 13 = 1 -> even parity. INFERRED from the drawing; it is the same encoding as
            // the ND terminal card, and SINTRAN's 0 there gives 8 bits without parity.
            _usrt.ControlStrobe(
                ndb1: (control & InputControlBits.CharacterLength1) == 0,
                ndb2: (control & InputControlBits.CharacterLength2) == 0,
                npb: (control & InputControlBits.ParityEnable) == 0,
                poe: (control & InputControlBits.EvenParity) != 0);

            bool cleared = (control & InputControlBits.ClearCard) != 0;
            if (cleared)
            {
                // Drawing 2A50 (read 2026-11-23): CL clears all four interrupt enables (1C), so
                // both requests - plain gates on the enables - end with it. Which wins when the
                // same word also has bit 0 or 1 set is OPEN on the drawing; here the clear wins.
                // Like every other ND bus controller (terminal, RTC, SMD, Winchester, Hawk,
                // floppy), a device clear never touches the CPU's PID; the program must clear PID
                // itself (TPE: MCL PID; SINTRAN MOSI1: MCL PID bit 12).
                ClearCard();
                UpdateInterrupts();
            }
            else if ((control & InputControlBits.ReceiverReset) != 0)
                _usrt.ReceiverReset(); // 9E -> one-shot 17D -> RR (pin 15): search for sync

            return cleared;
        }

        private void WriteOutputControl(ushort value)
        {
            _outputControl = (OutputControlBits)value & OutputControlBits.Latched;
            HoldRequestToSendWithoutDtr();
        }

        /// <summary>
        /// CL: clears the four interrupt enables (1C strobe), the 74174 11B, CDSTL (17C) and with
        /// it PRQTS, and pulses the USRT receiver reset (17D input 2 is CL).
        /// </summary>
        /// <remarks>
        /// Read off drawing 2A50 by the schematics session, 2026-11-23:
        ///  - CL_1 (17B: ICW bit 4 AND the ICW strobe, OR master clear) goes to 1C pin 15: IRFTIE,
        ///    IERRIE, ORFTIE and OERRIE are cleared.
        ///  - CL1_0 clears 11B: TEST, TIMEOUTEN, SCEE, CARREN, IACTIVE and HALF go to 0.
        ///  - CL_0 clears CDSTL (DTR) at 15C.
        ///  - CL_0 also goes to the one-shot 17D pin 2; at the END of the clear it gives the RR
        ///    pulse (about 1.5 microseconds) on COM2601 pin 15. That is the chip's only
        ///    connection to card clear.
        /// The level-12 request is exactly (IRFTIE AND RDA) OR (IERRIE AND error), no flip-flop and
        /// no other term (7451 3B, 7438 5A), and every IDR read pulses COM2601 pin 24 (RDAR). With
        /// TEST off both chip clocks come from the modem's timing lines, so with no modem the chip
        /// stands still (the last point is inferred from the 75154 receivers, not read).
        /// </remarks>
        private void ClearCard()
        {
            // 11B cleared: TIMEOUTEN_0 low = timeout enabled (active low, see WriteInputControl).
            _inputControl = 0;
            _dataSetConnected = false;
            _outputControl = 0;
            _usrt.ReceiverReset();
            DriveModemOutputs();
            UpdateStatus();
        }

        /// <summary>
        /// 15C: PRQTS is held clear while CDSTL is off (its clear input is CDSTL).
        /// </summary>
        private void HoldRequestToSendWithoutDtr()
        {
            if (!ConnectDataSetToLine)
                _outputControl &= ~OutputControlBits.ProgramRequestToSend;
        }

        private void DriveModemOutputs()
        {
            HoldRequestToSendWithoutDtr();
            if (_line == null)
                return;
            _line.SetDataTerminalReady(ConnectDataSetToLine);
            _line.SetRequestToSend(RequestToSend);
        }

        /// <summary>
        /// Bring the three status registers up to date with the control latches, the chip's flag
        /// outputs and the modem signals.
        /// </summary>
        /// <remarks>
        /// ISR (74153s 3D, 3E, 5E, 5D select code 2, 5B, 7A):
        ///  - bits 0, 1, 2 and 9 are the ICW latches at the same bit positions (IRFTIE, IERRIE,
        ///    IACTIVE, CARREN), so they are copied as one mask.
        ///  - bit 3 RDA, bit 6 RPE, bit 7 ROR straight from the chip pins.
        ///  - bit 5 ISYNERR = SCR AND ICW bit 8; bit 8 CARRERR = no carrier AND ICW bit 9 (11A).
        ///  - bit 4 IERR = parity OR overrun OR sync error OR carrier error (9E, 11E).
        /// OSR (select code 1): bits 0-1 are the OCW latches at the same positions; bit 2 OACTIVE
        /// from RFS (17B); bit 3 TBMT; bits 4 and 5 SCT (OERR, and "synch transmitted" in
        /// ND-830005.3). Bits 6-7 are grounded, 8-9 not driven.
        /// Bits 10-15 (8098 7A): active-low lines through an inverting buffer, so 1 = line OFF; bit
        /// 15 = half duplex. Bit 11 "CARRIER MISSING" is confirmed by ND-830005.3, the others follow
        /// the same circuit (INFERRED).
        /// </remarks>
        private void UpdateStatus()
        {
            COM2601.OutputPins pins = _usrt.Outputs;

            InputStatusBits input = (InputStatusBits)((ushort)(_inputControl & InputControlBits.StatusMirror));
            if ((pins & COM2601.OutputPins.ReceiverDataAvailable) != 0)
                input |= InputStatusBits.ReadyForTransfer;
            if ((pins & COM2601.OutputPins.ReceiverParityError) != 0)
                input |= InputStatusBits.ParityError;
            if ((pins & COM2601.OutputPins.ReceiverOverrun) != 0)
                input |= InputStatusBits.Overrun;
            if ((pins & COM2601.OutputPins.SyncCharacterReceived) != 0 && (_inputControl & InputControlBits.SyncCharacterErrorEnable) != 0)
                input |= InputStatusBits.SyncError;
            if (!Carrier && (_inputControl & InputControlBits.CarrierErrorEnable) != 0)
                input |= InputStatusBits.CarrierError;
            if ((input & InputStatusBits.ErrorSources) != 0)
                input |= InputStatusBits.Error;
            _inputStatus = input;

            OutputStatusBits output = (OutputStatusBits)((ushort)(_outputControl & OutputControlBits.StatusMirror));
            if (ReadyForSending)
                output |= OutputStatusBits.Active;
            if ((pins & COM2601.OutputPins.TransmitterBufferEmpty) != 0)
                output |= OutputStatusBits.ReadyForTransfer;
            if ((pins & COM2601.OutputPins.SyncCharacterTransmitted) != 0)
                output |= OutputStatusBits.Error | OutputStatusBits.SyncTransmitted;
            _outputStatus = output;

            ModemStatusBits modem = 0;
            if (!RequestToSend)
                modem |= ModemStatusBits.RequestToSendOff;
            if (!Carrier)
                modem |= ModemStatusBits.CarrierMissing;
            if (!ConnectDataSetToLine)
                modem |= ModemStatusBits.DataTerminalReadyOff;
            if (!DataSetReady)
                modem |= ModemStatusBits.DataSetReadyOff;
            if (!ReadyForSending)
                modem |= ModemStatusBits.ReadyForSendingOff;
            if (HalfDuplex)
                modem |= ModemStatusBits.HalfDuplex;
            _modemStatus = modem;
        }

        /// <summary>
        /// Level 12 and level 10 requests (7451 3B, 5A), worked out from the status registers.
        /// </summary>
        /// <remarks>
        /// Same form as NDBusTerminal: the line is (enable AND ready) OR (error enable AND error),
        /// set or cleared with SetInterruptBit after every event that changed the status.
        /// On the drawing the request is plain gates (7451 3B, 5A): only the enables are stored
        /// (3C, 1D flip-flops), so the line drops as soon as ready / error goes away.
        /// This only sets this card's own bit. The machine ORs it into the CPU's PID on the next
        /// clock-out, and clearing it here does NOT remove it from PID again (class remarks).
        /// </remarks>
        private void UpdateInterrupts()
        {
            UpdateRequest(InputLevel, QueuedRequests.Input, InputRequested);
            UpdateRequest(OutputLevel, QueuedRequests.Output, OutputRequested);
        }

        /// <summary>
        /// Drop a request at once; queue a new one so it reaches the CPU
        /// <see cref="InterruptRequestDelayTicks"/> later.
        /// </summary>
        /// <param name="level">
        /// Interrupt level of the request.
        /// </param>
        /// <param name="queued">
        /// The flag that says a request for this level is already on its way.
        /// </param>
        /// <param name="requested">
        /// The gate output now: (enable AND ready) OR (error enable AND error).
        /// </param>
        private void UpdateRequest(byte level, QueuedRequests queued, bool requested)
        {
            if (!requested)
            {
                SetInterruptBit(level, false);
                return;
            }

            if ((InterruptBits & (1 << level)) != 0 || (_queuedRequests & queued) != 0)
                return; // already at the CPU, or on its way

            _queuedRequests |= queued;
            // Level 0 in the queue entry: the base class must not set the bit by itself, the
            // callback sets it only when the request is still there.
            QueueIODelay(InterruptRequestDelayTicks, RaiseQueuedRequest, level, 0);
        }

        /// <summary>
        /// Delayed call from the base class clock: set the interrupt bit when the request is still
        /// there (an IDENT, a card clear or a data read in between takes it away).
        /// </summary>
        /// <param name="level">
        /// Interrupt level that was queued.
        /// </param>
        /// <returns>
        /// Always false: the bit is set here, not by the base class.
        /// </returns>
        private bool RaiseQueuedRequest(int level)
        {
            if (level == InputLevel)
            {
                _queuedRequests &= ~QueuedRequests.Input;
                if (InputRequested)
                    SetInterruptBit(InputLevel, true);
            }
            else
            {
                _queuedRequests &= ~QueuedRequests.Output;
                if (OutputRequested)
                    SetInterruptBit(OutputLevel, true);
            }
            return false;
        }

        private void UsrtTransmitterCharacterLoaded(byte character, bool fromSyncRegister)
        {
            if (!TestMode && _line != null)
            {
                _line.TransmitCharacterStarted(character, fromSyncRegister);
                if (_line == _streamLine && _streamDataTransmitted != null && RequestToSend)
                    _streamDataTransmitted(IdentCode, new[] { character }, 1);
            }
        }

        #endregion Private methods

        #region Nested types

        /// <summary>
        /// Requests queued with QueueIODelay and not yet set as interrupt bits.
        /// </summary>
        [Flags]
        private enum QueuedRequests
        {
            /// <summary>
            /// Level 12 (input half).
            /// </summary>
            Input = 1 << 12,

            /// <summary>
            /// Level 10 (output half).
            /// </summary>
            Output = 1 << 10,
        }

        /// <summary>
        /// Input control word bits (register 3, ICW, write).
        /// </summary>
        [Flags]
        internal enum InputControlBits : ushort
        {
            /// <summary>
            /// Bit 0 IRFTIE: interrupt on level 12 when a received character is ready (7474 3C).
            /// </summary>
            ReadyInterruptEnable = 1 << 0,

            /// <summary>
            /// Bit 1 IERRIE: interrupt on level 12 on an input error (7474 3C).
            /// </summary>
            ErrorInterruptEnable = 1 << 1,

            /// <summary>
            /// Bit 2: CDSTL, data terminal ready to the modem (15C), and IACTIVE in the input status (11B).
            /// </summary>
            ConnectDataSetToLine = 1 << 2,

            /// <summary>
            /// Bit 3 TEST: the transmitted data is looped back to the receiver (15B).
            /// </summary>
            TestMode = 1 << 3,

            /// <summary>
            /// Bit 4 CL: clear the card. An action, not latched.
            /// </summary>
            ClearCard = 1 << 4,

            /// <summary>
            /// Bit 7: TIMEOUTEN_0 (11B 4Q). 1 DISABLES the timeout counter, 0 enables it.
            /// </summary>
            TimeoutDisable = 1 << 7,

            /// <summary>
            /// Bit 8 SCEE: a received sync character counts as an input error.
            /// </summary>
            SyncCharacterErrorEnable = 1 << 8,

            /// <summary>
            /// Bit 9 CARREN: a missing carrier counts as an input error.
            /// </summary>
            CarrierErrorEnable = 1 << 9,

            /// <summary>
            /// Bit 10 RR: receiver reset, the chip searches for sync again. An action, not latched.
            /// </summary>
            ReceiverReset = 1 << 10,

            /// <summary>
            /// Bit 11: character length, low bit (to the chip, active low).
            /// </summary>
            CharacterLength1 = 1 << 11,

            /// <summary>
            /// Bit 12: character length, high bit (to the chip, active low).
            /// </summary>
            CharacterLength2 = 1 << 12,

            /// <summary>
            /// Bit 13: even parity (through the inverter at 9B).
            /// </summary>
            EvenParity = 1 << 13,

            /// <summary>
            /// Bit 14: a parity bit is sent and checked.
            /// </summary>
            ParityEnable = 1 << 14,

            /// <summary>
            /// Bit 15 HALF: half duplex.
            /// </summary>
            HalfDuplex = 1 << 15,

            /// <summary>
            /// The bits the card keeps in its latches. The character format bits go to the chip and
            /// are kept there; CL and RR are actions.
            /// </summary>
            Latched = ReadyInterruptEnable | ErrorInterruptEnable | ConnectDataSetToLine | TestMode
                    | TimeoutDisable | SyncCharacterErrorEnable | CarrierErrorEnable | HalfDuplex,

            /// <summary>
            /// The latches that read back in ISR at the same bit positions (bits 0, 1, 2, 9).
            /// </summary>
            StatusMirror = ReadyInterruptEnable | ErrorInterruptEnable | ConnectDataSetToLine | CarrierErrorEnable,
        }

        /// <summary>
        /// Output control word bits (register 7, OCW, write).
        /// </summary>
        [Flags]
        internal enum OutputControlBits : ushort
        {
            /// <summary>
            /// Bit 0 ORFTIE: interrupt on level 10 when the transmitter can take a character.
            /// </summary>
            ReadyInterruptEnable = 1 << 0,

            /// <summary>
            /// Bit 1 OERRIE: interrupt on level 10 on an output error.
            /// </summary>
            ErrorInterruptEnable = 1 << 1,

            /// <summary>
            /// Bit 2 PRQTS: request to send (15C, held clear while data terminal ready is off).
            /// </summary>
            ProgramRequestToSend = 1 << 2,

            /// <summary>
            /// The bits the card keeps in its latches.
            /// </summary>
            Latched = ReadyInterruptEnable | ErrorInterruptEnable | ProgramRequestToSend,

            /// <summary>
            /// The latches that read back in OSR at the same bit positions (bits 0, 1).
            /// </summary>
            StatusMirror = ReadyInterruptEnable | ErrorInterruptEnable,
        }

        /// <summary>
        /// Sync character word bits (register 1, SCW, write). Bits 0-7 are the character.
        /// </summary>
        [Flags]
        internal enum SyncControlBits : ushort
        {
            /// <summary>
            /// Bit 8: 1 = do NOT load the receiver sync register (11D, ISCW).
            /// </summary>
            NoReceiverSync = 1 << 8,

            /// <summary>
            /// Bit 9: 1 = do NOT load the transmitter sync/fill register (11D, OSCW).
            /// </summary>
            NoTransmitterSync = 1 << 9,
        }

        /// <summary>
        /// Input status word bits 0-9 (register 2, ISR, read). Bits 10-15 are <see cref="ModemStatusBits"/>.
        /// </summary>
        [Flags]
        internal enum InputStatusBits : ushort
        {
            /// <summary>
            /// Bit 0: the ready interrupt is enabled.
            /// </summary>
            ReadyInterruptEnabled = 1 << 0,

            /// <summary>
            /// Bit 1: the error interrupt is enabled.
            /// </summary>
            ErrorInterruptEnabled = 1 << 1,

            /// <summary>
            /// Bit 2 IACTIVE.
            /// </summary>
            Active = 1 << 2,

            /// <summary>
            /// Bit 3 IRFT: a received character is ready.
            /// </summary>
            ReadyForTransfer = 1 << 3,

            /// <summary>
            /// Bit 4: any input error.
            /// </summary>
            Error = 1 << 4,

            /// <summary>
            /// Bit 5: sync character received while SCEE is on.
            /// </summary>
            SyncError = 1 << 5,

            /// <summary>
            /// Bit 6: parity error.
            /// </summary>
            ParityError = 1 << 6,

            /// <summary>
            /// Bit 7: overrun, a character was lost.
            /// </summary>
            Overrun = 1 << 7,

            /// <summary>
            /// Bit 8: carrier missing while CARREN is on.
            /// </summary>
            CarrierError = 1 << 8,

            /// <summary>
            /// Bit 9: CARREN is on.
            /// </summary>
            CarrierErrorEnabled = 1 << 9,

            /// <summary>
            /// The error bits that make up IERR (bit 4, 9E and 11E).
            /// </summary>
            ErrorSources = SyncError | ParityError | Overrun | CarrierError,

            /// <summary>
            /// Level 12 request from data ready: both bits set.
            /// </summary>
            ReadyRequest = ReadyInterruptEnabled | ReadyForTransfer,

            /// <summary>
            /// Level 12 request from an error: both bits set.
            /// </summary>
            ErrorRequest = ErrorInterruptEnabled | Error,
        }

        /// <summary>
        /// Output status word bits 0-5 (register 6, OSR, read). Bits 10-15 are <see cref="ModemStatusBits"/>.
        /// </summary>
        [Flags]
        internal enum OutputStatusBits : ushort
        {
            /// <summary>
            /// Bit 0: the ready interrupt is enabled.
            /// </summary>
            ReadyInterruptEnabled = 1 << 0,

            /// <summary>
            /// Bit 1: the error interrupt is enabled.
            /// </summary>
            ErrorInterruptEnabled = 1 << 1,

            /// <summary>
            /// Bit 2 OACTIVE (17B, from ready for sending).
            /// </summary>
            Active = 1 << 2,

            /// <summary>
            /// Bit 3: the transmitter can take a character.
            /// </summary>
            ReadyForTransfer = 1 << 3,

            /// <summary>
            /// Bit 4: output error.
            /// </summary>
            Error = 1 << 4,

            /// <summary>
            /// Bit 5: sync transmitted (ND-830005.3).
            /// </summary>
            SyncTransmitted = 1 << 5,

            /// <summary>
            /// Level 10 request from transmitter ready: both bits set.
            /// </summary>
            ReadyRequest = ReadyInterruptEnabled | ReadyForTransfer,

            /// <summary>
            /// Level 10 request from an error: both bits set.
            /// </summary>
            ErrorRequest = ErrorInterruptEnabled | Error,
        }

        /// <summary>
        /// Bits 10-15 of both status words (8098 at 7A). Bits 10-14 read 1 when the signal is OFF.
        /// </summary>
        [Flags]
        internal enum ModemStatusBits : ushort
        {
            /// <summary>
            /// Bit 10: request to send is off.
            /// </summary>
            RequestToSendOff = 1 << 10,

            /// <summary>
            /// Bit 11: carrier missing (ND-830005.3).
            /// </summary>
            CarrierMissing = 1 << 11,

            /// <summary>
            /// Bit 12: data terminal ready is off.
            /// </summary>
            DataTerminalReadyOff = 1 << 12,

            /// <summary>
            /// Bit 13: data set ready is off.
            /// </summary>
            DataSetReadyOff = 1 << 13,

            /// <summary>
            /// Bit 14: ready for sending is off.
            /// </summary>
            ReadyForSendingOff = 1 << 14,

            /// <summary>
            /// Bit 15: half duplex.
            /// </summary>
            HalfDuplex = 1 << 15,
        }

        #endregion Nested types

    }
}
