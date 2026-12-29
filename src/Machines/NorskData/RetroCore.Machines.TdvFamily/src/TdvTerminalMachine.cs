//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Printing;
using RetroCore.Adapters.Console.Zilog;
using RetroCore.Chips.Base;
using RetroCore.Chips.GeneralInstruments;
using RetroCore.Chips.Intel.PIT;
using RetroCore.Chips.Motorola.ACIA.MC6850;
using RetroCore.Chips.TexasInstruments;
using RetroCore.Chips.Zilog.SIO;
using RetroCore.Common;
using RetroCore.CPU.Base;
using RetroCore.CPU.Intel8080;
using RetroCore.Machines.Base;
using RetroCore.SystemBus;
using RetroCore.Transports.Tcp;

namespace RetroCore.Machines.TdvFamily
{
    /// <summary>
    /// The machine every TDV 2200 family terminal is: an Intel 8085 main board with the TMS9927
    /// video timer, the ER3400 set-up memory, the keyboard and printer MC6850s, the Z80 SIO host
    /// line and the 8253 baud timer, all at the same ports. A terminal model supplies its firmware,
    /// PROMs, character generator, chip-select table, keyboard and factory set-up contents.
    /// </summary>
    /// <remarks>
    /// <para><b>Hardware</b></para>
    ///  - Intel 8085 at the model's clock: 2.4576 MHz on the TDV 2215 (<see cref="CpuHz"/>), 3.6864 MHz
    ///    on the TDV 2200/9 S.
    ///  - TMS9927 video timer at I/O 0x30-0x3F, the character generator display it drives, VSYNC on RST 7.5.
    ///  - ER3400 EAROM (setup parameters and the power-on test table) behind the 0x6000 window when NVSEL is set.
    ///  - Two MC6850 ACIAs: keyboard at 0x10-0x11 (RST 5.5), printer at 0x18-0x19 (INTR, vector 0xF7),
    ///    whose line runs to the printer on connector E2 (<see cref="TdvPrinterLine"/>, printer port
    ///    <c>printer</c>).
    ///  - Z80 SIO/2 at 0x00-0x03: channel A is the host line (INTR, vector 0xEF), exposed as console
    ///    ports serial0 / serial1.
    ///  - 8253 at 0x20-0x23: OUT0 and OUT1 clock the SIO channels, OUT2 the printer ACIA.
    ///  - Control latches, status buffer and attribute register at 0x50 / 0x60 / 0x70.
    ///  - The 82S129 mapper PROM U27 decodes the memory map; the 82S131 attribute PROM U55 decodes
    ///    the attributes, the cursor and the underline (see <see cref="TdvDisplay"/>).
    /// The TDV 2215 and the TDV 2200/9 S share all of this: the two firmwares program the same
    /// ports in the same order at reset and have the same interrupt vector table (0x20-0x3F), read
    /// side by side in src/docs/tdv2200-9s-hardware-facts.md.
    /// <para><b>Legacy source</b></para>
    /// Built from the TDV 2215 port of <c>Emulated.Machines.ND.TDV2215</c>. The EAROM protocol, the
    /// power-on test table and the checksum rule are in DOCS/TDV2215_ER3400_EAROM_ANALYSIS_2026-09-02.md.
    /// </remarks>
    public abstract class TdvTerminalMachine : MachineBase, IGraphicsMachine, IInputMachine, IKeyCodeMachine, IVirtualKeyboardMachine, IAudioMachine, IConsoleHost, IConfigurableMachine,
        IPrinterMachine, IPrinterPortMachine, IScreenTextMachine, IHostLineTerminal
    {
        /// <summary>
        /// The TDV 2215's CPU clock: 2.4576 MHz.
        /// </summary>
        /// <remarks>
        /// The legacy machine ran 4.9152 MHz, which is the crystal: an 8085A halves its crystal, and
        /// two things in the firmware only add up at 2.4576 MHz. The EAROM delay loops meet the ER3400
        /// datasheet (erase 10-20 ms, write 1-2 ms) at that rate, and the 8253 baud divisors (see
        /// <see cref="PitClockHz"/>) put the timer at 1.2288 MHz, the CPU clock halved once more,
        /// which is the ratio at which the firmware keeps up with its own 19200 baud line. At the
        /// legacy 1:1 ratio it dropped two thirds of a 19200 stream into its full receive ring.
        /// The TDV 2200/9 S runs both clocks 1.5 times faster, read from its own firmware the same way
        /// (TDV2200Machine.Tdv2200CpuHz), and passes them to the constructor.
        /// The mainboard service notes beside the KiCad redraw of the schematic (the
        /// tandberg-tdv2200-series repository) say the same: "a crystal clock with a frequency of
        /// 4.9152 MHz" at the CPU, which an 8085 halves.
        /// </remarks>
        public const double CpuHz = 2_457_600;

        /// <summary>
        /// The clock into the 8253 baud-rate timer: 1.2288 MHz, read from the firmware's divisor
        /// table at 0x0A78 (1536 for 50 baud up to 4 for 19200, with the SIO in x16 mode:
        /// 4 x 16 x 19200 = 1228800).
        /// </summary>
        /// <remarks>
        /// This is the TDV 2215's value only. The TDV 2200/9 S firmware has its own divisor table
        /// (U93 0B2B), every entry 1.5 times this one, so its timer input is 1.8432 MHz and that
        /// machine passes its own clock to the constructor (TDV2200Machine.Tdv2200PitClockHz).
        /// </remarks>
        public const double PitClockHz = 1_228_800;

        /// <summary>
        /// Frame rate the TMS9927 registers imply at the 20.2608 MHz / 9 character clock.
        /// </summary>
        public const double FrameHz = 50.0;

        /// <summary>
        /// Default bit rate of the real serial port opened by the <c>com</c> option.
        /// </summary>
        public const int DefaultComBaud = 115200;

        /// <summary>
        /// The INTR vector the SIO interrupt logic puts on the bus: RST 5.
        /// </summary>
        private const byte SioInterruptOpcode = 0xEF;

        /// <summary>
        /// The INTR vector the printer ACIA interrupt logic puts on the bus: RST 6.
        /// </summary>
        private const byte PrinterInterruptOpcode = 0xF7;

        /// <summary>
        /// The cable model's delay, in instructions (about 80 ms at 2.4576 MHz), between CTS
        /// coming up and DCD following it. The firmware goes online at the DCD transition only
        /// when CTS is already active: its external/status interrupt handler at 0x03EB reads
        /// both out of RR0 at that moment.
        /// </summary>
        private const int HostLineStepInstructions = 200_000;

        /// <summary>
        /// How long the cable stays down before it raises carrier, in instructions (about 2.4 s
        /// at 2.4576 MHz), after a reset or after the line has dropped.
        /// </summary>
        /// <remarks>
        /// Carrier has to arrive after the firmware has programmed the SIO, or the transition
        /// lands on a chip not yet set up to interrupt on it and the terminal never notices. The
        /// power-on self test is what has to finish first; raising carrier during it left the
        /// terminal offline for ever. A real host or modem taking a moment to answer has the same
        /// shape, so the wait is honest rather than a workaround.
        /// </remarks>
        private const int HostLineSettleInstructions = 6_000_000;

        /// <summary>
        /// Size of the host line's buffer in bytes: what serial0 holds for the terminal while the
        /// emulated line carries it away at the speed the terminal's setup selects.
        /// </summary>
        /// <remarks>
        /// The terminal's line runs at 19200 at the fastest, about 1920 bytes a second, while a
        /// host port at 115200 delivers about 11520. The difference has to wait somewhere, and it
        /// waits here: about two seconds of the terminal's own line rate, which covers a screen
        /// redraw and more. It is not a cure for a host that never stops, and nothing can be:
        /// the terminal's DTR is what tells the host to pause, and this buffer is what gives the
        /// host time to notice.
        /// </remarks>
        private const int HostLineBufferBytes = 4000;

        /// <summary>
        /// Sample rate of the keyboard sounder, in Hz.
        /// </summary>
        private const int AudioSampleRateHz = 44_100;

        private readonly RetroCore.SystemBus.SystemBus _bus;
        private readonly Cpu8080 _cpu;
        private readonly SpeedLimiter _speedLimiter;
        private readonly TdvTerminalParts _parts;
        private readonly string _logName;
        private readonly Z80Sio2ChannelConsole _serial0;
        private readonly Z80Sio2ChannelConsole _serial1;
        private readonly IMachineConsole[] _consoles;

        // The serial ports' connection setting (--serial0=terminal|shared, --serial1=...). A shared
        // client on serial0 is followed by the host line's cable model like any other transport.
        private readonly RetroCore.Machines.Base.Console.TerminalPortConnections _portConnections;
        private readonly SoundMixer _soundMixer;
        // The printer on the printer ACIA's line (connector E2), and the same printer as the one-entry
        // lists IPrinterMachine and IPrinterPortMachine hand out.
        private readonly TdvPrinterLine _printerLine;
        private readonly PrinterPortList _printerList;
        private IConsoleTransport? _hostLine;
        // The 8253 input clock, kept so the scheduler can be built again when the CPU clock changes.
        private readonly double _pitClockHz;
        // The model's real 8085 clock.
        private readonly double _realCpuHz;
        // The 8085 clock the machine runs at: _realCpuHz times the CPU speed setting.
        private double _cpuClockHz;
        private int _cpuSpeedFactor = 1;

        /// <summary>
        /// Every transport attached to serial0, kept by the character device manager's events
        /// (host thread) and read once per batch by <see cref="Run"/> (machine thread) under
        /// <see cref="_hostLineTransportsLock"/>.
        /// </summary>
        private readonly List<IConsoleTransport> _hostLineTransports = new List<IConsoleTransport>();
        private readonly object _hostLineTransportsLock = new object();

        /// <summary>
        /// The cable model's state: 0 = line down, 1 = CTS up and DCD pending, 2 = line up,
        /// 3 = hanging up (DCD down, CTS still up until its step has passed).
        /// </summary>
        private int _hostLineStage;

        /// <summary>
        /// Instructions left before the cable model's next step.
        /// </summary>
        private int _hostLineCountdown;

        /// <summary>
        /// True once the terminal has raised DTR since the last reset. Only then does a released
        /// DTR mean "hang up" to the modem model (see <see cref="ServiceHostLine"/>).
        /// </summary>
        private bool _hostDtrRaised;

        private string _hostName = string.Empty;
        private int _hostPort = 9000;
        private string _comPort = string.Empty;
        private int _comBaud = DefaultComBaud;
        private string _comFormat = SerialLineFormat.Default;


        /// <summary>
        /// The keyboard ACIA's IRQ line as last reported: true while the chip holds it asserted.
        /// </summary>
        /// <remarks>
        /// RST 5.5 is a level input on the 8085: the CPU takes it again after the handler's EI as long
        /// as the line is still high. The CPU core clears its pending flag when it services the
        /// interrupt and the chip only raises its event on a change, so <see cref="Run"/> re-asserts the
        /// pending flag from this level every instruction. Without that, a second byte that lands while
        /// the first is still unread (any interrupts-off stretch, the EAROM delay loops, a screen
        /// redraw) leaves RDRF and the line high with no new edge: the handler never runs again and
        /// every later key is stranded in the chip.
        /// </remarks>
        private bool _keyboardIrqLevel;

        /// <summary>
        /// The printer ACIA's IRQ line (PRINT) as last reported: true while the chip holds it
        /// asserted.
        /// </summary>
        /// <remarks>
        /// PRINT and the SIO's SIOINT share the CPU's INTR through the interrupt logic: "Either one
        /// of the signals SIOINT or PRINT will generate an interrupt request (INTR) to the CPU which
        /// will respond with an INTA when ready to handle the interrupt. INTA will then allow the
        /// CPU to read the interrupt identification via the D-bus" (TDV 2200 mainboard description,
        /// Interrupt Logic). INTR is a level input on the 8085, and the ACIA keeps PRINT asserted
        /// until the firmware serves it, so <see cref="Run"/> presents the printer's RST 6 again
        /// whenever INTR is not already pending and PRINT is still high. Without that, an SIO
        /// request arriving while PRINT was pending replaced the printer's identification, PRINT
        /// stayed high with no new edge, and the printer stopped after its first byte whenever
        /// the host line was busy. Which source wins when both are pending is "under software
        /// control" on the real board; how is not known (BUGS.md), so here the SIO, which
        /// presents itself on its own edge, goes first and the printer follows.
        /// </remarks>
        private bool _printerIrqLevel;

        /// <summary>
        /// The SIO's interrupt line (SIOINT) as last reported: true while the chip asserts it.
        /// </summary>
        /// <remarks>
        /// The SIO is acknowledged when the CPU takes its RST 5 (INTA), not when it asks: the
        /// acknowledge marks the request "under service" in the chip, and it asks for nothing more
        /// until the firmware ends that service (WR0 Return From Interrupt). Acknowledged on the
        /// request, a printer request presented over the waiting RST 5 made the CPU run the printer
        /// handler instead; the SIO's request was lost while the chip held it under service, so the
        /// host line never interrupted again. Measured live 2026-12-10 during a NOTIS-BG chart: SIO
        /// channel A RR0 = 7E (transmit empty, interrupt pending), the firmware's transmit flag
        /// 5D51 = 01 waiting for the transmit interrupt for ever, no byte taken from the line.
        /// </remarks>
        private bool _sioIrqLevel;

        /// <summary>
        /// Which source's identification is on INTR now: <see cref="SioInterruptOpcode"/>,
        /// <see cref="PrinterInterruptOpcode"/>, or 0 for none.
        /// </summary>
        private byte _intrPresented;

        /// <inheritdoc/>
        /// <remarks>
        /// The terminal has exactly one printer line, always there, so the list never changes and
        /// the event is never raised.
        /// </remarks>
        public event PrinterListChangedHandler PrintersChanged
        {
            add => _printerList.PrintersChanged += value;
            remove => _printerList.PrintersChanged -= value;
        }

        /// <summary>
        /// Wires a terminal model's parts into the running machine and resets it.
        /// </summary>
        /// <remarks>
        /// The constructor ends with <see cref="Reset"/>, so a model's override of it runs before the
        /// model's own constructor body: it must cope with its own fields still being unset.
        /// </remarks>
        /// <param name="parts">
        /// The parts, built with <see cref="BuildParts"/>.
        /// </param>
        /// <param name="cpuHz">
        /// The model's real 8085 clock in Hz (<see cref="CpuHz"/> on the TDV 2215).
        /// </param>
        /// <param name="pitClockHz">
        /// The 8253 input clock in Hz (<see cref="PitClockHz"/> on the TDV 2215).
        /// </param>
        /// <param name="logName">
        /// The name log lines carry, such as TDV2215.
        /// </param>
        protected TdvTerminalMachine(TdvTerminalParts parts, double cpuHz, double pitClockHz, string logName)
            : base((parts ?? throw new ArgumentNullException(nameof(parts))).Bus, new Cpu8080(parts.Bus, Cpu8080.CpuType.CPU8085))
        {
            _parts = parts;
            _logName = logName ?? throw new ArgumentNullException(nameof(logName));
            _bus = parts.Bus;
            _cpu = (Cpu8080)Cpu;

            // The model looked its ROMs up while the parts were built. Record the result so the
            // host can tell the user about a missing or wrong ROM file.
            SetRomReport(parts.RomReport);

            // SID: /ACSUCS, the character RAM access collision flag. Not modelled: the firmware retries
            // a display write while the pin is high, so a low pin means every access succeeded.
            _cpu.OnSerialInput = ReadSerialInputPin;

            // Interrupts.
            parts.Vtc.OnVSync += OnVtcVSync;
            parts.KeyboardAcia.OnIRQ += OnKeyboardAciaIrq;
            parts.PrinterAcia.OnIRQ += OnPrinterAciaIrq;
            parts.Sio.OnInterrupt += OnSioInterrupt;

            // The keyboard's sounder: the bell for BEL and the click under each key. Both are
            // asked for over the keyboard line, so the keyboard model is what drives them.
            _soundMixer = new SoundMixer(sampleRate: AudioSampleRateHz, bufferSize: 512);
            _soundMixer.AddChip(parts.Beeper);
            parts.Beeper.SetSampleRate(AudioSampleRateHz);
            parts.Beeper.RegisterWithSoundMixer(_soundMixer);
            parts.Keyboard.OnBell += parts.Beeper.Bell;
            parts.Keyboard.OnClick += parts.Beeper.Click;
            parts.Keyboard.OnClickEnabled += OnKeyboardClickEnabled;

            // Serial plumbing.
            parts.Keyboard.OnTransmit += OnKeyboardTransmit;
            parts.KeyboardAcia.OnTransmitData += OnKeyboardAciaTransmit;
            parts.Sio.OnRTS += OnSioRts;
            parts.Sio.OnDTR += OnSioDtr;
            parts.Sio.OnTxd += OnSioTxd;
            parts.Pit.OnClockOut += OnPitClockOut;

            // The printer line: what the firmware writes to the printer ACIA goes to the printer.
            _printerLine = new TdvPrinterLine(parts.PrinterAcia, parts.Ports);
            _printerList = new PrinterPortList(_printerLine.Printer);

            // The two SIO channels as console ports: serial0 is the host line.
            _serial0 = new Z80Sio2ChannelConsole(parts.Sio, channelA: true, portName: "serial0", kind: ConsoleKind.Serial,
                bufferSize: HostLineBufferBytes);
            // The terminal's DTR says whether it can take more. It only means that while there is
            // a host on the line to be told: with nothing attached the terminal drives DTR for its
            // own reasons, and holding its bytes for that would leave it with nothing at all. So
            // the hold follows the cable, switched on in ServiceHostLine and off in DropHostLine.
            _serial1 = new Z80Sio2ChannelConsole(parts.Sio, channelA: false, portName: "serial1", kind: ConsoleKind.Serial);
            _consoles = new IMachineConsole[] { _serial0, _serial1 };
            _portConnections = new RetroCore.Machines.Base.Console.TerminalPortConnections(CharacterDevices, "serial0", "serial1");

            // /BAC disconnects the outside line while the power-on test loops the line interface
            // back on itself, so a host that is already talking cannot put a byte of its own where
            // the firmware expects to read back what it just sent.
            parts.Ports.OnLineLoopbackChanged += OnLineLoopbackChanged;

            // The host line's cable: nothing plugged in at power-on, so channel A's DCD and CTS
            // inputs are inactive; the character device manager tells us when a transport arrives.
            _serial0.SetSignal(ConsoleSignal.Cts, false);
            _serial0.SetSignal(ConsoleSignal.Dcd, false);
            CharacterDevices.OnTransportAttached += OnHostLineTransportAttached;
            CharacterDevices.OnTransportDetached += OnHostLineTransportDetached;

            _pitClockHz = pitClockHz;
            _realCpuHz = cpuHz;
            _cpuClockHz = cpuHz;
            RegisterScheduledDevices();

            // Setup memory: factory contents are programmed in BuildParts; a saved image replaces them.
            RegisterNonVolatileMemory(parts.Earom);
            SetupMemoryRestored = LoadNonVolatileMemory() > 0;

            // The autosave interval counts CPU cycles, and the base class default (25 million) assumes a
            // machine ten times this fast: on the 2215's 2.4576 MHz 8085 it is more than ten seconds of waiting
            // before a changed setup memory reaches the disk. One second of this machine's own clock, so
            // "Make Switches Permanent" is on disk a second later even if the process never shuts down
            // cleanly. Only dirty regions are written, so a quiet terminal does no file I/O at all.
            NvramAutoSaveTickInterval = (long)_cpuClockHz;

            _cpu.ClockSpeed = (float)_cpuClockHz;
            _speedLimiter = new SpeedLimiter(_cpu);

            Reset();
        }

        /// <summary>
        /// The CPU speed setting: how many times faster than the real terminal the processors run.
        /// </summary>
        /// <remarks>
        /// 1 is the model's real 8085 clock. A higher factor raises the clock the 8085 runs at, and with it
        /// every processor that takes its time from the 8085 (the TDV 2200's graphics board Z80), so the
        /// firmware gets through more work per second of machine time. Everything with a real-world
        /// rate stays at its real rate: the 8253 baud timer and so the host line and printer speeds,
        /// the 50 Hz frame, the keyboard line and the sounder. The real terminal never ran faster
        /// than factor 1: a higher factor is a setting of the emulator, not a model of any hardware.
        /// It changes what timed loops in the firmware measure (the set-up memory's write delays get
        /// shorter in real time, still well inside the ER3400's limits since longer is never needed).
        /// Changing it builds the scheduler again; set it before a reset, not while running.
        /// </remarks>
        /// <exception cref="ArgumentOutOfRangeException">
        /// The factor is not 1, 2, 4 or 8.
        /// </exception>
        public int CpuSpeedFactor
        {
            get => _cpuSpeedFactor;
            set
            {
                if (value != 1 && value != 2 && value != 4 && value != 8)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "The CPU speed factor must be 1, 2, 4 or 8.");
                }
                if (value == _cpuSpeedFactor)
                {
                    return;
                }
                _cpuSpeedFactor = value;
                _cpuClockHz = _realCpuHz * value;
                CpuClockHz = _cpuClockHz;
                RegisterScheduledDevices();
                NvramAutoSaveTickInterval = (long)_cpuClockHz;
                _cpu.ClockSpeed = (float)_cpuClockHz;
            }
        }

        /// <summary>
        /// The clock the 8085 runs at now: the model's real clock times <see cref="CpuSpeedFactor"/>.
        /// </summary>
        public double CurrentCpuHz => _cpuClockHz;

        /// <summary>
        /// The 8085.
        /// </summary>
        public Cpu8080 Intel8085 => _cpu;

        /// <summary>
        /// The video timer.
        /// </summary>
        public Tms9927 Vtc => _parts.Vtc;

        /// <summary>
        /// The character display.
        /// </summary>
        public TdvDisplay Display => _parts.Display;

        /// <summary>
        /// The setup memory.
        /// </summary>
        public Er3400 Earom => _parts.Earom;

        /// <summary>
        /// True when the set-up memory was restored from a saved file at start-up (the user's own
        /// set-up), false when the terminal started from the factory contents.
        /// </summary>
        public bool SetupMemoryRestored { get; private set; }

        // Set-up byte 3 bit 1 is the Online switch on both firmwares: set means the terminal starts in
        // local mode, clear that it starts on its line (23h and 21h, measured with the set-up menu in
        // Tdv2200BootTests; docs/tdv2200-9s-hardware-facts.md).
        private const int OnlineSwitchByte = 3;
        private const byte StartsLocalBit = 0x02;

        /// <inheritdoc/>
        public void SwitchOnline()
        {
            byte switches = _parts.Earom.ReadPackedByte(OnlineSwitchByte);
            _parts.Earom.ProgramPackedByte(OnlineSwitchByte, (byte)(switches & ~StartsLocalBit));
        }

        /// <summary>
        /// The factory parameter bytes from 0 that <see cref="ProgramFactorySetupMemory"/> programs:
        /// the model's built-in bytes unless the model offers a choice.
        /// </summary>
        protected virtual byte[] FactorySetupParameters => _parts.FactoryParameters;

        /// <summary>
        /// The control latches and status buffer.
        /// </summary>
        public TdvControlPorts Ports => _parts.Ports;

        /// <summary>
        /// The memory map.
        /// </summary>
        public TdvMemoryMap MemoryMap => _parts.MemoryMap;

        /// <summary>
        /// The keyboard.
        /// </summary>
        public TdvKeyboardBase Keyboard => _parts.Keyboard;

        /// <summary>
        /// The keyboard's sounder: the bell and the key click.
        /// </summary>
        public TdvBeeper Beeper => _parts.Beeper;

        /// <summary>
        /// The machine's audio mixer.
        /// </summary>
        public SoundMixer Mixer => _soundMixer;

        /// <inheritdoc/>
        ISoundMixer IAudioMachine.Mixer => _soundMixer;

        /// <summary>
        /// The keyboard ACIA (I/O 0x10-0x11).
        /// </summary>
        public MC6850ACIA KeyboardAcia => _parts.KeyboardAcia;

        /// <summary>
        /// The printer ACIA (I/O 0x18-0x19).
        /// </summary>
        public MC6850ACIA PrinterAcia => _parts.PrinterAcia;

        /// <summary>
        /// The printer line: the printer on the printer ACIA (connector E2).
        /// </summary>
        public TdvPrinterLine PrinterLine => _printerLine;

        /// <inheritdoc/>
        /// <remarks>
        /// One printer: the one on the printer line.
        /// </remarks>
        public IReadOnlyList<IPrinterDevice> Printers => _printerList.Printers;

        /// <inheritdoc/>
        /// <remarks>
        /// One port, id <c>printer</c>: the printer line, a serial (V.24 or current loop) cable.
        /// </remarks>
        public IReadOnlyList<PortPrinter> PrinterPorts => _printerList.PrinterPorts;

        /// <summary>
        /// The host line SIO.
        /// </summary>
        public Z80SIO2 Sio => _parts.Sio;

        /// <summary>
        /// The baud-rate timer.
        /// </summary>
        public I8253 Pit => _parts.Pit;

        /// <summary>
        /// The framebuffer the host shows: the character display.
        /// </summary>
        IDisplayChip IGraphicsMachine.Display => Screen;

        /// <summary>
        /// The host line, SIO channel A (serial0).
        /// </summary>
        IMachineConsole IConsoleHost.PrimaryConsole => _serial0;

        /// <summary>
        /// Both SIO channels: serial0 (channel A, the host line) and serial1 (channel B).
        /// </summary>
        IReadOnlyList<IMachineConsole> IConsoleHost.Consoles => _consoles;

        /// <summary>
        /// The transport the machine options put on the host line (serial0): a real serial port for
        /// <c>com</c>, a TCP client for <c>host</c>, or null when neither is set. Transports attached
        /// with <c>console.attach</c> are not tracked here.
        /// </summary>
        public IConsoleTransport? HostLine => _hostLine;

        /// <summary>
        /// What the host shows: the character display, unless a model adds a picture of its own.
        /// </summary>
        protected virtual IDisplayChip Screen => _parts.Display;

        /// <summary>
        /// Reads the text the terminal shows now, one string per data row, from the display RAM.
        /// </summary>
        /// <remarks>
        /// A debug read for scripts, tests and the MCP server (machine.screen.text): the machine does
        /// not notice it. Rows follow the TMS9927's data rows per frame (24 or 25 on a 2200); the row
        /// order is the one on screen, after the firmware's hardware scroll. Graphics from the
        /// graphics board are not text and are not included.
        /// </remarks>
        /// <returns>
        /// The rows as text, top row first; a character the font cannot show as ASCII reads as a dot.
        /// </returns>
        public string[] ReadScreenText()
        {
            int rows = _parts.Vtc.IsConfigurationValid ? _parts.Vtc.DataRowsPerFrame : 25;
            string[] text = new string[rows];
            for (int r = 0; r < rows; r++)
            {
                text[r] = _parts.Display.GetRowText(r);
            }

            return text;
        }

        /// <summary>
        /// Programs the factory setup memory (parameters and the power-on test table), discarding
        /// whatever was loaded or changed. Tests use it to boot from a known state.
        /// </summary>
        public void ProgramFactorySetupMemory()
        {
            ProgramFactoryContents(_parts.Earom, FactorySetupParameters, _parts.FactoryTestTable);
        }

        /// <summary>
        /// A host key went down; the keyboard sends its key code.
        /// </summary>
        /// <param name="key">
        /// The host key.
        /// </param>
        public void KeyDown(HostKey key) => _parts.Keyboard.KeyDown(key);

        /// <summary>
        /// A host key went up; only the modifier state changes.
        /// </summary>
        /// <param name="key">
        /// The host key.
        /// </param>
        public void KeyUp(HostKey key) => _parts.Keyboard.KeyUp(key);

        /// <summary>
        /// A layout-correct character from the host (live text input or a paste); the keyboard sends the matching key code.
        /// </summary>
        /// <param name="c">
        /// The character.
        /// </param>
        public void TextInput(char c) => _parts.Keyboard.TextInput(c);

        /// <summary>
        /// A key code from the on-screen keyboard, for the keys a PC keyboard has no name for (ROLL
        /// UP, DEL CHAR, ER LINE, ER PAGE and the rest); the keyboard sends it as it stands.
        /// </summary>
        /// <param name="code">
        /// The key code from the keyboard's layout table.
        /// </param>
        public void SendKeyCode(byte code) => _parts.Keyboard.SendKeyCode(code);

        /// <summary>
        /// The on-screen keyboard: the model's layout, every key with the codes it sends.
        /// </summary>
        /// <returns>
        /// The layout.
        /// </returns>
        public abstract KeyboardLayout GetKeyboardLayout();

        /// <summary>
        /// Applies <c>--com=</c>, <c>--baud=</c>, <c>--format=</c>, <c>--host=</c> and <c>--port=</c>:
        /// puts a real serial port or a TCP client on the host line, or drops the line when both names
        /// are empty. Also <c>--serial0=</c> and <c>--serial1=</c> (terminal or shared), what each
        /// port is connected to. Applies live, no reset needed.
        /// </summary>
        /// <param name="args">
        /// The machine arguments.
        /// </param>
        public void ConfigureFromArgs(string[] args)
        {
            if (args == null)
            {
                return;
            }

            for (int i = 0; i < args.Length; i++)
            {
                _portConnections.TryConfigure(args[i]);
                ConfigureModelArg(args[i]);
            }
            RebuildHostLine();
        }

        /// <summary>
        /// Dials the host line (SIO channel A) over TCP, or drops it when <paramref name="host"/> is
        /// empty. Clears any serial port set with <see cref="ConfigureSerialHostLine(string, int, string)"/>.
        /// </summary>
        /// <param name="host">
        /// Host name or address, empty for no line.
        /// </param>
        /// <param name="port">
        /// TCP port.
        /// </param>
        public void ConfigureHostLine(string host, int port)
        {
            _hostName = host ?? string.Empty;
            _hostPort = port;
            _comPort = string.Empty;
            RebuildHostLine();
        }

        /// <summary>
        /// Opens a real serial port of the host computer as the host line (SIO channel A), or drops
        /// the line when <paramref name="portName"/> is empty. Clears any TCP host set with
        /// <see cref="ConfigureHostLine"/>. A port that cannot be opened leaves the transport in the
        /// Failed state; the machine keeps running without a line.
        /// </summary>
        /// <param name="portName">
        /// COM11 on Windows, /dev/ttyUSB0 on Linux, empty for no line.
        /// </param>
        /// <param name="baud">
        /// Bit rate of the host port. The terminal's setup menu must be set to the same rate.
        /// </param>
        public void ConfigureSerialHostLine(string portName, int baud)
        {
            ConfigureSerialHostLine(portName, baud, SerialLineFormat.Default);
        }

        /// <summary>
        /// Opens a real serial port of the host computer as the host line with a given line format,
        /// or drops the line when <paramref name="portName"/> is empty. See
        /// <see cref="ConfigureSerialHostLine(string, int)"/>.
        /// </summary>
        /// <param name="portName">
        /// COM11 on Windows, /dev/ttyUSB0 on Linux, empty for no line.
        /// </param>
        /// <param name="baud">
        /// Bit rate of the host port.
        /// </param>
        /// <param name="format">
        /// Data bits, parity and stop bits, "7E1" style; an unknown format falls back to 8N1.
        /// </param>
        public void ConfigureSerialHostLine(string portName, int baud, string format)
        {
            _comPort = portName ?? string.Empty;
            _comBaud = baud;
            _comFormat = string.IsNullOrWhiteSpace(format) ? SerialLineFormat.Default : format;
            _hostName = string.Empty;
            RebuildHostLine();
        }

        /// <summary>
        /// Power-on reset: bus and chips, work and display RAM cleared, the 8085 at 0x0000 with its
        /// interrupts masked. The setup memory keeps its contents.
        /// </summary>
        public override void Reset()
        {
            _bus.Reset();
            _parts.MemoryMap.Reset();
            _parts.Ports.Reset();
            _parts.Keyboard.Reset();
            _parts.Vtc.Reset();
            _parts.Display.Reset();
            _parts.Pit.Reset();
            _parts.Sio.Reset();
            _parts.KeyboardAcia.Reset();
            _parts.PrinterAcia.Reset();
            _printerLine.Reset();
            _cpu.Reset();
            // The line interface comes back connected: the latch's own reset state says looped
            // back, but the firmware writes control port 2 before it uses the line either way, and
            // holding the host off until then would only delay bytes it has not asked for yet.
            _serial0.LineLoopback = false;
            // A power cycle drops the host line, so the cable model raises it again and the
            // firmware gets a fresh carrier transition to go online on.
            _hostDtrRaised = false;
            DropHostLine();
            _intrPresented = 0;

            // A real ER3400 keeps its contents across a power cycle, and so does ours — but the copy on
            // disk must keep up too. Write out a setup change that has not reached its autosave yet, so
            // a reset (or a host that resets before it quits) cannot lose it. No-op when nothing changed.
            SaveNonVolatileMemory();

            RunState = MachineRunState.Stopped;
        }

        /// <summary>
        /// Runs up to <paramref name="maxInstructions"/> instructions, advancing every scheduled chip
        /// by the cycles each instruction took and throttling to <see cref="CurrentCpuHz"/>. While the
        /// 8085 is halted after HLT each step is one cycle in which only the chips go on, until an
        /// interrupt starts it again.
        /// </summary>
        /// <param name="maxInstructions">
        /// Upper bound on retired instructions this call.
        /// </param>
        /// <returns>
        /// Instructions retired.
        /// </returns>
        public override long Run(int maxInstructions)
        {
            if (maxInstructions <= 0)
            {
                RunState = MachineRunState.Stopped;
                return 0;
            }

            // Bytes a transport thread queued for the host line reach the SIO here, on this thread.
            // Hosts drain too; the second drain is free.
            DrainConsoleInput();
            long executed = RunScheduled(new BoardStep(this), maxInstructions);
            ServiceHost();
            return executed;
        }

        private const int InstructionsPerHostService = 1024;
        private int _instructionsLeft = InstructionsPerHostService;    // until the next ServiceHost
        private long _servicedCycles;                                  // the CPU's cycles at the last one

        // What the host side needs now and then: the host line, the saved set-up and the speed limit.
        private void ServiceHost()
        {
            int instructions = InstructionsPerHostService - _instructionsLeft;
            _instructionsLeft = InstructionsPerHostService;
            long now = _cpu.TotalCycles;
            long cycles = now - _servicedCycles;
            if (cycles < 0) cycles = now;    // a reset starts the CPU's count again
            _servicedCycles = now;

            ServiceHostLine(instructions);
            ServiceNonVolatileMemory(cycles);
            _speedLimiter.Add((int)cycles);
        }

        // One instruction, and the time it took for every chip.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void Step()
        {
            // RST 5.5 is level-sensitive: keep it pending while the keyboard ACIA holds
            // its IRQ line high, so the handler runs again after its EI for the next byte.
            if (_keyboardIrqLevel)
            {
                _cpu.SetInterruptPending(Intel8080Registers.InterruptPin.RST5_5);
            }
            // INTR is level-sensitive and shared by SIOINT and PRINT: when no request is
            // on it, the next asserted source puts its identification there, the SIO
            // first (see _printerIrqLevel and _sioIrqLevel).
            if (!_cpu.Registers.IsInterruptPending(Intel8080Registers.InterruptPin.INTR))
            {
                if (_sioIrqLevel)
                {
                    _cpu.Set_INTR_Opcode(SioInterruptOpcode);
                    _intrPresented = SioInterruptOpcode;
                }
                else if (_printerIrqLevel)
                {
                    _cpu.Set_INTR_Opcode(PrinterInterruptOpcode);
                    _intrPresented = PrinterInterruptOpcode;
                }
            }
            int cycles = _cpu.ExecuteOne();
            if (_intrPresented != 0 && !_cpu.Registers.IsInterruptPending(Intel8080Registers.InterruptPin.INTR))
            {
                // The CPU took the request (INTA): only now is the SIO acknowledged.
                if (_intrPresented == SioInterruptOpcode)
                {
                    _parts.Sio.AcknowledgeInterrupt();
                }
                _intrPresented = 0;
            }
            if (cycles <= 0)
            {
                // At a breakpoint no instruction ran: the chips stand still with the CPU.
                if (_cpu.StopMode != StopMode.NONE) return;
                cycles = 4;
            }
            DeviceScheduler?.ProcessTicks(cycles);
            OnInstructionExecuted(cycles);
            if (--_instructionsLeft == 0)
            {
                ServiceHost();
                DrainConsoleInput();
            }
        }

        // One turn of the shared run loop (MachineBase.RunScheduled).
        private readonly struct BoardStep : IScheduledCpuStep
        {
            private readonly TdvTerminalMachine _machine;

            public BoardStep(TdvTerminalMachine machine) => _machine = machine;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Execute() => _machine.Step();
        }

        /// <summary>
        /// Runs the ROM lookup for a terminal model and gives the report to put in
        /// <see cref="TdvTerminalParts.RomReport"/>.
        /// </summary>
        /// <remarks>
        /// One thing is done on top of the plain lookup: a ROM picked by an override that
        /// is not one of the slot's sizes is reported as a size mismatch, because the lookup takes
        /// an override as it is and the chip cannot be fitted with it. A file found by name was
        /// already checked against the slot's sizes.
        /// </remarks>
        /// <param name="machineType">
        /// The model's machine class, which carries the <c>[MachineRom]</c> slots.
        /// </param>
        /// <returns>
        /// One result per declared slot, in the order the model declares them.
        /// </returns>
        public static RomSlotResult[] ResolveRomReport(Type machineType)
        {
            IReadOnlyList<RomSlotResult> resolved = RomManager.Resolve(machineType);
            RomSlotResult[] report = new RomSlotResult[resolved.Count];
            for (int i = 0; i < resolved.Count; i++)
            {
                RomSlotResult result = resolved[i];
                MachineRomAttribute? declared = MachineRomAttribute.Find(machineType, result.Slot);
                if (result.IsSatisfied && declared != null && declared.Sizes.Length > 0
                    && Array.IndexOf(declared.Sizes, result.Data.Length) < 0)
                {
                    result = new RomSlotResult(result.Slot, RomSlotState.SizeMismatch, result.Required, result.Description,
                        result.ResolvedPath, Array.Empty<byte>(), result.Md5,
                        System.IO.Path.GetFileName(result.ResolvedPath) + " is " + result.Data.Length
                            + " bytes; the chip is " + declared.Sizes[0] + " bytes");
                }
                report[i] = result;
            }
            return report;
        }

        /// <summary>
        /// Gives one chip's image from the ROM report: the slot's bytes when the slot has a good
        /// file of the chip's size, else a chip-sized array of zeros. There is deliberately NO
        /// built-in dump to fall back to: an empty chip and a slot reported missing are what the
        /// user gets, and the host says which file to put where.
        /// </summary>
        /// <param name="slots">
        /// The report from <see cref="ResolveRomReport"/>.
        /// </param>
        /// <param name="slot">
        /// The slot id, such as u27.
        /// </param>
        /// <param name="size">
        /// The chip's size in bytes.
        /// </param>
        /// <returns>
        /// The bytes to fit.
        /// </returns>
        public static byte[] RomOrEmpty(IReadOnlyList<RomSlotResult> slots, string slot, int size)
        {
            for (int i = 0; i < slots.Count; i++)
            {
                RomSlotResult result = slots[i];
                if (string.Equals(result.Slot, slot, StringComparison.OrdinalIgnoreCase)
                    && result.IsSatisfied && result.Data.Length == size)
                {
                    return result.Data;
                }
            }
            return new byte[size];
        }

        /// <summary>
        /// Builds the parts of a terminal from a model's data: the shared chips at their shared
        /// ports, the memory map over the model's chip-select table, and the factory set-up memory.
        /// </summary>
        /// <param name="mapperProm">
        /// U27, 256 bytes.
        /// </param>
        /// <param name="selects">
        /// The model's chip-select table, eight entries.
        /// </param>
        /// <param name="characterRom">
        /// The character generator image.
        /// </param>
        /// <param name="attributeProm">
        /// The attribute PROM U55, 512 bytes.
        /// </param>
        /// <param name="keyboard">
        /// The model's keyboard.
        /// </param>
        /// <param name="factoryParameters">
        /// Set-up memory bytes from 0 upwards.
        /// </param>
        /// <param name="factoryTestTable">
        /// Set-up memory bytes 0x50 to 0x5F, the power-on test table.
        /// </param>
        /// <param name="attributeBits">
        /// Width of the attribute register and attribute RAM: 4 on the TDV 2215, 8 on the 2200/9 S.
        /// </param>
        /// <returns>
        /// The parts.
        /// </returns>
        protected static TdvTerminalParts BuildParts(byte[] mapperProm, TdvChipSelectEntry[] selects, byte[] characterRom, byte[] attributeProm,
            TdvKeyboardBase keyboard, byte[] factoryParameters, byte[] factoryTestTable, int attributeBits)
        {
            if (factoryTestTable == null || factoryTestTable.Length != 16)
            {
                throw new ArgumentException("The power-on test table is set-up bytes 0x50 to 0x5F, 16 bytes.", nameof(factoryTestTable));
            }
            TdvControlPorts ports = new TdvControlPorts(attributeBits);
            Er3400 earom = new Er3400("ER3400 EAROM (setup memory)", "er3400");
            ProgramFactoryContents(earom, factoryParameters, factoryTestTable);
            Tms9927 vtc = new Tms9927(0x30, 20_260_800.0 / 9.0);
            TdvDisplay display = new TdvDisplay(vtc, characterRom, attributeProm, ports, attributeBits);
            TdvMemoryMap memoryMap = new TdvMemoryMap(mapperProm, selects, earom, display, ports);
            Z80SIO2 sio = new Z80SIO2(0x00, "Z80 SIO/2");
            MC6850ACIA keyboardAcia = new MC6850ACIA(0x10, 2, "Keyboard ACIA");
            MC6850ACIA printerAcia = new MC6850ACIA(0x18, 2, "Printer ACIA");
            // Counter 2 of the 8253 clocks the printer ACIA (OnPitClockOut), so its transmitter runs on
            // that clock: TDRE and the transmit interrupt come back one character time after a byte,
            // which is what the firmware's interrupt-driven printer output waits for.
            printerAcia.ClockedTransmit = true;
            I8253 pit = new I8253(0x20, 4, "8253 PIT");
            TdvBeeper beeper = new TdvBeeper();

            RetroCore.SystemBus.SystemBus bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.I8080)
                .Memory()
                    .Device(memoryMap, "TDV memory map")
                .IO()
                    .Device(sio, "Z80 SIO/2")
                    .Chip(keyboardAcia, "Keyboard ACIA").Register()
                    .Chip(printerAcia, "Printer ACIA").Register()
                    .Device(pit, "8253 PIT")
                    .Device(vtc, "TMS9927 VTC")
                    .Device(ports, "TDV control ports")
                .Build();

            // Discovery only: the display and the keyboard have no bus window.
            bus.RegisterDevice(display);
            bus.RegisterDevice(keyboard);
            bus.RegisterDevice(earom);

            return new TdvTerminalParts(bus, ports, earom, vtc, display, memoryMap, sio, keyboardAcia, printerAcia, pit,
                keyboard ?? throw new ArgumentNullException(nameof(keyboard)), beeper, factoryParameters, factoryTestTable);
        }

        /// <summary>
        /// Called by <see cref="ConfigureFromArgs"/> for each machine argument, so a model can take
        /// switches of its own. The base takes none.
        /// </summary>
        /// <param name="arg">
        /// One argument, for example <c>--graphics=none</c>.
        /// </param>
        protected virtual void ConfigureModelArg(string arg)
        {
        }

        /// <summary>
        /// Called after every 8085 instruction with the cycles it took, once the scheduled chips
        /// have had them. A model with a second processor steps it here; the base does nothing.
        /// </summary>
        /// <param name="cycles">
        /// The 8085 cycles of the instruction.
        /// </param>
        protected virtual void OnInstructionExecuted(int cycles)
        {
        }

        /// <summary>
        /// Drops the current option-driven host line and attaches the one the options describe: the
        /// real serial port when <c>com</c> is set, else the TCP client when <c>host</c> is set, else
        /// nothing. Baud values outside the option's range fall back to <see cref="DefaultComBaud"/>.
        /// </summary>
        private void RebuildHostLine()
        {
            if (_hostLine != null)
            {
                CharacterDevices.DetachTransport(_hostLine);
                _hostLine = null;
            }

            if (_comPort.Length > 0)
            {
                if (_comBaud <= 0)
                {
                    _comBaud = DefaultComBaud;
                }
                if (!SerialLineFormat.TryParse(_comFormat, out System.IO.Ports.Parity parity, out int dataBits, out System.IO.Ports.StopBits stopBits))
                {
                    Logger.Log($"[{_logName}] serial line format '{_comFormat}' is not <data bits><parity><stop bits>; using {SerialLineFormat.Default}", Logger.LogLevel.Warning);
                    _comFormat = SerialLineFormat.Default;
                    SerialLineFormat.TryParse(_comFormat, out parity, out dataBits, out stopBits);
                }
                _hostLine = new SerialPortTransport(_comPort, _comBaud, parity, dataBits, stopBits);
                AttachHostLine(_hostLine);
                return;
            }

            if (_hostName.Length > 0)
            {
                _hostLine = new TcpConnectTransport(_hostName, _hostPort);
                AttachHostLine(_hostLine);
            }
        }

        /// <summary>
        /// Attaches a transport to serial0 through the machine's character device manager, so the
        /// host's console.transports command lists it. The port queues what the transport's thread
        /// writes; the machine thread delivers it to the SIO in <see cref="Run"/>. A host registers
        /// the ports when it attaches the machine; without a host the port is registered here.
        /// </summary>
        /// <param name="transport">
        /// The COM port or TCP transport.
        /// </param>
        private void AttachHostLine(IConsoleTransport transport)
        {
            if (CharacterDevices.FindDevice(_serial0.Name) == null)
            {
                CharacterDevices.RegisterDevice(_serial0);
            }
            CharacterDevices.Attach(_serial0.Name, transport, transport.Name);
        }

        // Character device manager events: host thread. Only the list is touched here.
        private void OnHostLineTransportAttached(IMachineConsole device, IConsoleTransport transport)
        {
            if (!IsHostLineDevice(device))
            {
                return;
            }
            lock (_hostLineTransportsLock)
            {
                _hostLineTransports.Add(transport);
                // With a host connection the cable is a modem: before it raises carrier nothing
                // the host sends reaches the terminal (Ronny, 2026-12-12; BUGS.md, ESC lost before
                // the line is up). Set here, before the transport's first byte can be drained.
                _serial0.DiscardInputWithoutCarrier = true;
            }
        }

        private void OnHostLineTransportDetached(IMachineConsole device, IConsoleTransport transport)
        {
            if (!IsHostLineDevice(device))
            {
                return;
            }
            lock (_hostLineTransportsLock)
            {
                _hostLineTransports.Remove(transport);
                // No connection left, so no modem: bytes put straight into the port (a test, a
                // typed paste) go to the terminal as on a direct wire.
                if (_hostLineTransports.Count == 0)
                {
                    _serial0.DiscardInputWithoutCarrier = false;
                }
            }
        }

        /// <summary>
        /// True when <paramref name="device"/> is the host line: the SIO channel A port itself, or
        /// the port the base class registered for it.
        /// </summary>
        /// <remarks>
        /// The base class registers each console port wrapped in a history buffer, so the device a
        /// host attaches to by name ("serial0", as console.attach does) is that wrapper, not
        /// channel A's own object. Comparing objects only left the cable down in both hosts: the
        /// line never came up, CTS and DCD stayed inactive, and the terminal sent no key
        /// (live run on D102, 2026-12-06). The device manager resolves devices by name, so the
        /// name decides here too.
        /// </remarks>
        /// <param name="device">
        /// The device a transport was attached to or detached from.
        /// </param>
        /// <returns>
        /// True for the host line.
        /// </returns>
        private bool IsHostLineDevice(IMachineConsole device)
        {
            return ReferenceEquals(device, _serial0)
                || string.Equals(device.Name, _serial0.Name, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// True while at least one transport on serial0 is open: a COM port that opened, a TCP
        /// client that connected, a listener with a client.
        /// </summary>
        private bool HostLineIsOpen()
        {
            lock (_hostLineTransportsLock)
            {
                for (int i = 0; i < _hostLineTransports.Count; i++)
                {
                    if (_hostLineTransports[i].State == ConsoleTransportState.Open)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// The cable between serial0 and the host, stepped once per batch on the machine thread.
        /// While a transport is open, CTS comes up after <see cref="HostLineStepInstructions"/>
        /// and DCD after as many again; the firmware's external/status interrupt then takes an
        /// Online-configured terminal online. The transport closing, or a reset, drops both.
        /// </summary>
        /// <remarks>
        /// The line does not wait for the terminal's DTR to come up: the TDV-2215 only raises DTR
        /// when its setup memory says to, and a saved setup with that switch off left the line down
        /// for ever when the cable waited on DTR, so the terminal dropped every key it was given.
        /// But a DTR that was raised and is released again hangs the line up, as a modem does
        /// (Ronny, 2026-12-09), until DTR comes back.
        /// </remarks>
        /// <param name="instructions">
        /// Instructions the batch just ran.
        /// </param>
        private void ServiceHostLine(int instructions)
        {
            if (!HostLineIsOpen())
            {
                // The far end gone (TCP closed, cable out): carrier first, then CTS a step later,
                // the same order as a hang-up (see HangUpHostLine for why one at a time).
                if (_hostLineStage != 0)
                {
                    HangUpHostLine(instructions);
                }
                else
                {
                    DropHostLine();
                }
                return;
            }

            // The line acts as a modem (Ronny, 2026-12-09): a terminal that raised DTR and lets it
            // go again is hanging up, and the modem drops carrier and clear-to-send until DTR comes
            // back; then the call is up again over the same TCP connection. With Modem = Dialed
            // the firmware needs exactly that: the online key takes line state 6 to state 1, which
            // waits for CTS and DCD low, then 2 (timer, DTR off) and 4 (DTR and RTS on, waiting
            // for CTS and DCD) - see the line state machine in tdv2200-9s-hardware-facts.md. A
            // terminal that never raises DTR (a TDV-2215 set-up with that switch off) is never
            // taken for hanging up, so its line still comes up as before.
            bool dtr = _serial0.GetSignal(ConsoleSignal.Dtr);
            if (dtr)
            {
                _hostDtrRaised = true;
            }
            else if (_hostDtrRaised)
            {
                HangUpHostLine(instructions);
                return;
            }
            if (_hostLineStage == 3)
            {
                // DTR came back while the hang-up was still dropping CTS: finish it first, so
                // the firmware sees the line go fully down before the call comes up again.
                HangUpHostLine(instructions);
                return;
            }
            switch (_hostLineStage)
            {
                case 0:
                    _hostLineCountdown -= instructions;
                    if (_hostLineCountdown <= 0)
                    {
                        _serial0.SetSignal(ConsoleSignal.Cts, true);
                        _hostLineCountdown = HostLineStepInstructions;
                        _hostLineStage = 1;
                    }
                    break;
                case 1:
                    _hostLineCountdown -= instructions;
                    if (_hostLineCountdown <= 0)
                    {
                        _serial0.SetSignal(ConsoleSignal.Dcd, true);
                        // There is a host on the line now, so the terminal's flow control means
                        // "I can take more" or "stop", whichever kind its set-up chose
                        // (Communication Handshake: XON/XOFF, or DTR which drops DTR and RTS
                        // together, 3C1A). The port obeys it for the bytes already waiting in its
                        // ring, which the host cannot take back after it has seen the stop.
                        _serial0.HoldInputWhileDtrReleased = true;
                        _serial0.HoldInputWhileRtsReleased = true;
                        _serial0.HoldInputAfterXoff = true;
                        // The same wire feeds the status buffer's /CAR input, which the firmware
                        // POLLS at 0x0530 and re-evaluates the line state from. The SIO's DCD
                        // only arrives as an external/status interrupt, and that is missed when
                        // it lands at the wrong moment; the poll cannot be missed.
                        _parts.Ports.SetCarrier(true);
                        _hostLineStage = 2;
                    }
                    break;
                default:
                    break;
            }
        }

        /// <summary>
        /// The line going down, because the terminal released DTR (the modem hangs up) or the far
        /// end went away: carrier (DCD and the status
        /// buffer's /CAR) drops first, then CTS one step (<see cref="HostLineStepInstructions"/>)
        /// later, the reverse of the order the line comes up in.
        /// </summary>
        /// <remarks>
        /// The two wires drop one at a time because each must reach the firmware as its own
        /// change. The firmware updates its copy of CTS and DCD (5DF7 bits 5 and 3) only in the
        /// SIO's external/status interrupt (U93 03C9; the status-buffer poll at 0553 writes bits
        /// 1-0 only), and the line state machine (U32 9826, table 8477) reads that copy. Measured
        /// 2026-12-09: dropped together, the SIO's RR0 showed both low (54) but 5DF7 kept DCD set
        /// (0B), and line state 1 ("waiting for CTS and DCD low") waited for ever. The SIO holds its status bits from the first change until the
        /// firmware resets them; what the real chip does with a second change in that time is not
        /// stated in Zilog's manual (UM0081, RR0 and Command 2), so the chip model is left as it
        /// is and the line, like a real modem, does not move both wires in the same instant.
        /// </remarks>
        /// <param name="instructions">
        /// Instructions the batch just ran.
        /// </param>
        private void HangUpHostLine(int instructions)
        {
            switch (_hostLineStage)
            {
                case 1:
                case 2:
                    _serial0.SetSignal(ConsoleSignal.Dcd, false);
                    _parts.Ports.SetCarrier(false);
                    _hostLineCountdown = HostLineStepInstructions;
                    _hostLineStage = 3;
                    break;
                case 3:
                    _hostLineCountdown -= instructions;
                    if (_hostLineCountdown <= 0)
                    {
                        DropHostLine();
                    }
                    break;
                default:
                    break;
            }
        }

        /// <summary>
        /// Takes the cable model back to "line down": both inputs inactive, and the first step
        /// waits its full delay again.
        /// </summary>
        private void DropHostLine()
        {
            if (_hostLineStage != 0)
            {
                _serial0.SetSignal(ConsoleSignal.Dcd, false);
                _serial0.SetSignal(ConsoleSignal.Cts, false);
                _parts.Ports.SetCarrier(false);
            }
            if (_serial0.HoldInputWhileDtrReleased)
            {
                // No host to be told anything, so stop reading the pins and forget an XOFF: an
                // idle terminal drives DTR and RTS for its own reasons and must still be given
                // what it is sent.
                _serial0.HoldInputWhileDtrReleased = false;
                _serial0.HoldInputWhileRtsReleased = false;
                _serial0.HoldInputAfterXoff = false;
            }
            _hostLineStage = 0;
            _hostLineCountdown = HostLineSettleInstructions;
        }

        /// <summary>
        /// Reads an option written as a word rather than a number.
        /// </summary>
        /// <param name="text">
        /// What the user wrote.
        /// </param>
        /// <param name="fallback">
        /// What to keep when the text is not one of the words below.
        /// </param>
        /// <returns>
        /// True for "true", "1", "on" and "yes"; false for "false", "0", "off" and "no".
        /// </returns>
        private static bool ParseBoolean(string text, bool fallback)
        {
            string t = (text ?? string.Empty).Trim();
            if (t.Equals("true", StringComparison.OrdinalIgnoreCase) || t == "1"
                || t.Equals("on", StringComparison.OrdinalIgnoreCase) || t.Equals("yes", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (t.Equals("false", StringComparison.OrdinalIgnoreCase) || t == "0"
                || t.Equals("off", StringComparison.OrdinalIgnoreCase) || t.Equals("no", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            return fallback;
        }

        private static bool TryOpt(string arg, string key, out string value)
        {
            if (arg != null && arg.StartsWith(key, StringComparison.OrdinalIgnoreCase))
            {
                value = arg.Substring(key.Length);
                return true;
            }
            value = string.Empty;
            return false;
        }

        /// <summary>
        /// Programs the factory set-up memory: the parameter bytes from 0 and the power-on test
        /// table at 0x50..0x5F.
        /// </summary>
        /// <param name="earom">
        /// The chip to program.
        /// </param>
        /// <param name="parameters">
        /// Parameter bytes from 0.
        /// </param>
        /// <param name="testTable">
        /// The 16 bytes for 0x50..0x5F.
        /// </param>
        private static void ProgramFactoryContents(Er3400 earom, byte[] parameters, byte[] testTable)
        {
            earom.EraseBlock();
            for (int i = 0; i < parameters.Length; i++)
            {
                earom.ProgramPackedByte(i, parameters[i]);
            }
            for (int i = 0; i < testTable.Length; i++)
            {
                earom.ProgramPackedByte(0x50 + i, testTable[i]);
            }
            earom.ClearDirty();
        }

        private bool ReadSerialInputPin()
        {
            return false;
        }

        private void OnVtcVSync(bool level)
        {
            if (level)
            {
                _cpu.SetInterruptPending(Intel8080Registers.InterruptPin.RST7_5);
            }
        }

        private void OnKeyboardAciaIrq(bool asserted)
        {
            _keyboardIrqLevel = asserted;
            if (asserted)
            {
                _cpu.SetInterruptPending(Intel8080Registers.InterruptPin.RST5_5);
            }
            else
            {
                _cpu.ClearInterruptPending(Intel8080Registers.InterruptPin.RST5_5);
            }
        }

        private void OnPrinterAciaIrq(bool asserted)
        {
            // The level only: Run presents RST 6 on INTR when no other request is waiting there.
            // Writing it here replaced a waiting SIO request (see _sioIrqLevel).
            _printerIrqLevel = asserted;
        }

        private void OnSioInterrupt(byte index, byte state)
        {
            // The level only: Run presents RST 5 on INTR and acknowledges the chip when the CPU
            // takes it (see _sioIrqLevel).
            _sioIrqLevel = state != 0;
        }

        private void OnKeyboardClickEnabled(bool on)
        {
            _parts.Beeper.ClickEnabled = on;
        }

        private void OnKeyboardTransmit(byte value)
        {
            _parts.KeyboardAcia.ReceiveData(value);
        }

        private void OnKeyboardAciaTransmit(byte value)
        {
            _parts.Keyboard.ProcessCommand(value);
        }

        private void OnSioRts(byte index, byte state)
        {
            _parts.Ports.SetRts(index, state != 0);
        }

        private void OnSioDtr(byte index, byte state)
        {
            _parts.Ports.SetDtr(index, state != 0);
        }

        private void OnLineLoopbackChanged(bool on)
        {
            _serial0.LineLoopback = on;
        }

        private void OnSioTxd(byte index, byte value)
        {
            // /BAC: the line interface loop-back test feeds channel A's TxD back into its RxD.
            if (index == 0 && _parts.Ports.Bac)
            {
                _parts.Sio.SetRX(CHANNEL.A, value);
            }
        }

        /// <summary>
        /// Builds the device scheduler at the current 8085 clock and registers every timed chip at
        /// its real rate.
        /// </summary>
        private void RegisterScheduledDevices()
        {
            // Scheduler: the 8253 counts at its own clock, the video timer and the display are one
            // tick per frame. All of them are rates in real time, so they stay the same whatever
            // the CPU speed factor is.
            EnableDeviceScheduler(_cpuClockHz);
            RegisterDeviceByFrequency(_parts.Pit, _pitClockHz, "8253 PIT");
            RegisterDeviceByFrequency(_parts.Vtc, FrameHz, "TMS9927 VTC (50 Hz frame)");
            RegisterDeviceByFrequency(_parts.Display, FrameHz, "TDV display (50 Hz frame)");
            // The keyboard's serial line: one byte per character time, so a multi-byte reply (the
            // layout ID) reaches the one-byte keyboard ACIA a byte at a time instead of as an overrun.
            RegisterDeviceByFrequency(_parts.Keyboard, TdvKeyboardBase.BytesPerSecond, "TDV keyboard line (2400 bit/s)");
            // One tick per audio sample, so the sounder counts its tones out in emulated time.
            RegisterDeviceByFrequency(_parts.Beeper, AudioSampleRateHz, "ND-320 keyboard sounder");
        }

        private void OnPitClockOut(byte counter, bool state)
        {
            switch (counter)
            {
                case 0:
                    _parts.Sio.SetTXRXClock(CHANNEL.A, state);
                    break;
                case 1:
                    _parts.Sio.SetTXRXClock(CHANNEL.B, state);
                    break;
                case 2:
                    _parts.PrinterAcia.SetExternalClock(state);
                    break;
                default:
                    break;
            }
        }
    }
}
