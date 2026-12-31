//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base;
using RetroCore.Abstractions.Chips;
using System.Collections.Generic;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.OperatorPanel;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Help;
using RetroCore.Machines.TdvFamily;

namespace RetroCore.Machines.TDV2200
{
    /// <summary>
    /// Tandberg TDV 2200/9 S terminal, sold by Norsk Data as the ND-320: the 8085 main board running
    /// the real 9 S firmware, with the 4580 keyboard.
    /// </summary>
    /// <remarks>
    /// <para><b>What differs from the TDV 2215</b></para>
    /// The board is the TDV 2200 family board (<see cref="TdvTerminalMachine"/>): same ports, same
    /// interrupt vectors, same set-up memory. The 9 S has its own firmware (U93 16 KB at 0000, U32
    /// 8 KB at 8000), its own mapper PROM U27 965190 (work RAM on select 7 at 5800-5FFF), a 16 KB
    /// character generator and the 4580 keyboard. Every one of these is read in the ROM dumps; the
    /// list with addresses is src/docs/tdv2200-9s-hardware-facts.md.
    /// <para><b>The graphics board</b></para>
    /// The TD720 (<see cref="Td720GraphicsBoard"/>) runs its own Z80 in step with the 8085: after each
    /// 8085 instruction it gets the same stretch of time in Z80 cycles. The link is
    /// <see cref="Td720Link"/>, main board ports 80/90. The firmware uses it only when set-up byte 0Bh
    /// is <c>G</c> (21CB), so option <c>graphics</c> keeps that byte in step with the board: <c>G</c>
    /// when fitted, cleared when not (with <c>G</c> and no board the firmware waits for ever, 9700).
    /// <para><b>Two assumptions, chosen 2026-12-05 until the board is photographed</b></para>
    /// Not read anywhere, marked as assumptions in BUGS.md and the hardware facts file:
    ///  - The board's NMI is the main board's frame tick (the TMS9927's VSYNC, the same edge that
    ///    raises RST 7.5). The firmware needs some periodic NMI to start at all.
    ///  - The Z80 runs at <see cref="Td720AssumedCpuHz"/>. With the frame tick that puts the
    ///    firmware's start-up count (0DF3) in its third timing set, the one that keeps display chip
    ///    register 2 at the value of its own table (18h).
    /// </remarks>
    [Machine(
        CpuClockHz = 3_686_400,
        FolderName = "TDV2200",
        WindowTitle = "Tandberg TDV 2200/9 S",
        Description = "Tandberg TDV 2200/9 S terminal (ND-320): Intel 8085 running the real 9 S firmware on the TDV 2200 family board, 4580 keyboard read from its own ROM.",
        ScreenWidth = Tdv2200CombinedDisplay.PixelWidth,
        ScreenHeight = Tdv2200CombinedDisplay.PixelHeight,
        XFactor = 2,
        YFactor = 2,
        // F11 is HJELP on this terminal, and MODE with Ctrl. Without this the window takes it for full screen.
        ClaimedHostKeys = new[] { RetroCore.Abstractions.Input.HostKey.F11 },
        Id = "tdv2200",
        DisplayName = "Tandberg TDV 2200/9 S",
        Family = "8085",
        Vendor = "Tandberg",
        Tags = new[] { "terminal", "8085", "tandberg", "norsk-data", "nd-320", "1984" })]
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "ROM dumps: the firmware, the PROMs, the character generator and the keyboard ROM")]
    // Every slot is REQUIRED: the machine holds no bytes of any chip. Each is a file in the ROMs
    // folder (or one picked in the ROM Manager); with no good file the chip is empty, the slot is
    // reported missing in the ROM report, and the host tells the user which file to put where.
    // That goes for the character generator U63 too: the display reads its characters from the
    // loaded file's bytes.
    // MD5s are those of the Tandberg ROM archive's dumps; the file names are the archive's.
    [MachineRom("u93", Required = true,
        Description = "U93 firmware 965090-24, part 1 (27128, 16 KB at 0x0000).",
        Files = new[] { "965090-24 -1-.27128.u93", "u93.bin" },
        Sizes = new[] { 0x4000 },
        Md5 = new[] { "6f4961cbcd83e53a961bfc311e66f3a5" })]
    [MachineRom("u32", Required = true,
        Description = "U32 firmware 965094-24, part 2 (2764, 8 KB at 0x8000).",
        Files = new[] { "965094-24 -3-.2764.u32", "u32.bin" },
        Sizes = new[] { 0x2000 },
        Md5 = new[] { "9552fe2a7a18acb3c70233cae73d9e99" })]
    [MachineRom("u27", Required = true,
        Description = "U27 memory mapper PROM 965190 (82S129, 256 bytes).",
        Files = new[] { "965190 -0-.82S129.u27", "u27.bin" },
        Sizes = new[] { 256 },
        Md5 = new[] { "258ea6e326013cced61fec35b3b65f8d" })]
    [MachineRom("u55", Required = true,
        Description = "U55 attribute lookup PROM 961127 (82S131, 512 x 4).",
        Files = new[] { "961127 -0-.82S131.u55", "u55.bin" },
        Sizes = new[] { 512 },
        Md5 = new[] { "da55c95b991b2360f144ed4d3f61df85" })]
    [MachineRom("u63", Required = true,
        Description = "U63 character generator 965115 (27128, 16 KB).",
        Files = new[] { "965115 -2-.27128.u63", "u63.bin" },
        Sizes = new[] { 0x4000 },
        Md5 = new[] { "1c46e32bf277cc0fa5d95367b49580d4" })]
    [MachineRom("kbd", Required = true,
        Description = "4580 keyboard ROM 965313 (2716, 2 KB): the key tables.",
        Files = new[] { "965313 -0-.2716.u8", "keyboard-965313.bin" },
        Sizes = new[] { 0x800 },
        Md5 = new[] { "196f06270444166a040b291b88f37209" })]
    [MachineRom("u61", Required = true,
        Description = "U61 graphics board firmware 067141, part 1 (2764, 8 KB at Z80 0x0000, sum 92AF).",
        Files = new[] { "067141 92AF.2764.u61", "u61.bin" },
        Sizes = new[] { 0x2000 },
        Md5 = new[] { "fdf91cda6786736df0c918ff8a9f84ee" })]
    [MachineRom("u53", Required = true,
        Description = "U53 graphics board firmware 067142, part 2 (2764, 8 KB at Z80 0x2000, sum 229C).",
        Files = new[] { "067142 229C.2764.u53", "u53.bin" },
        Sizes = new[] { 0x2000 },
        Md5 = new[] { "19a82d17491d8d94eb8b6ae834ac943c" })]
    [MediaDirectory(MachineMediaType.SaveStates, "SaveStates", "Setup memory (ER3400 image) and save states")]
    [MediaDirectory(MachineMediaType.Screenshots, "Screenshots", "Screenshot files")]
    [RetroCore.Abstractions.Machines.MachineOption(Tab = RetroCore.Abstractions.Machines.MachineOptionTab.Ports, Name = "serial0", Default = RetroCore.Machines.Base.Console.SerialConnectionSetting.Terminal, RequiresReset = false,
        Values = RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedValues, ValueLabels = RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedLabels,
        ValueDescriptions = RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedDescriptions,
        Description = "What the host line (serial0, SIO channel A) is connected to. With shared, a telnet or SSH client is the host: the cable raises carrier when it connects and drops it when it goes, as for a TCP or COM host line: " + RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedHelp + ". In an .ini script: machine.start ID --args \"--serial0=shared\".")]
    [RetroCore.Abstractions.Machines.MachineOption(Tab = RetroCore.Abstractions.Machines.MachineOptionTab.Ports, Name = "serial1", Default = RetroCore.Machines.Base.Console.SerialConnectionSetting.Terminal, RequiresReset = false,
        Values = RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedValues, ValueLabels = RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedLabels,
        ValueDescriptions = RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedDescriptions,
        Description = "What serial port 1 (SIO channel B) is connected to: " + RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedHelp + ". In an .ini script: machine.start ID --args \"--serial1=shared\".")]
    [RetroCore.Abstractions.Machines.MachineOption(Name = "cpu-speed", Default = "1", RequiresReset = true,
        Values = "1|2|4|8", ValueLabels = "1=Real speed|2=2x|4=4x|8=8x",
        ValueDescriptions = "1=The real terminal: 8085 at 3.6864 MHz.|2=Both processors twice as fast.|4=Four times as fast.|8=Eight times as fast.",
        Description = "How many times faster than the real terminal the 8085 and the graphics board's Z80 run. The host line, printer, keyboard and frame keep their real speeds, so a faster terminal keeps up with a fast host line (19200 baud) while it draws. In an .ini script: machine.start ID --args \"--cpu-speed=2\".")]
    [RetroCore.Abstractions.Machines.MachineOption(Name = "graphics", Default = "fitted", RequiresReset = true,
        Values = "fitted|none", ValueLabels = "fitted=Fitted|none=None",
        ValueDescriptions = "fitted=The TD720 graphics board is in the terminal: Tektronix graphics drawn by its own Z80.|none=Text terminal only.",
        Description = "Whether the TD720 graphics board is fitted. Set-up byte 0Bh follows it (G when fitted). In an .ini script: machine.start ID --args \"--graphics=none\".")]
    [RetroCore.Abstractions.Machines.MachineOption(Name = "setup", Default = "sgr", RequiresReset = true,
        Values = "sgr|tdv2115", ValueLabels = "sgr=SGR, Extended Control On|tdv2115=TDV 2115 compatible",
        ValueDescriptions = "sgr=Graphic Rendition SGR, Extended Control Mode On, Modem Leased: the 9 S's own mode, and the line comes back online by itself after the host cable is plugged in again.|tdv2115=The older set-up: Graphic Rendition Attr., Extended Control Mode Off (TDV 2115 compatible), Modem Dialed (after a re-plug the online key is needed).",
        Description = "The set-up the terminal starts with when it has no saved set-up of its own (no set-up file yet, or the factory set-up restored). A saved set-up (Make Switches Permanent) always wins. In an .ini script: machine.start ID --args \"--setup=tdv2115\".")]
    [SerialPort("serial0", Baud = 9600, Label = "Host line, SIO channel A")]
    [SerialPort("serial1", Baud = 9600, Label = "SIO channel B")]
    [MachineHelp("Tdv2200")]
    public sealed class TDV2200Machine : TdvTerminalMachine, IVirtualKeyboardMachine, IMultiCpuDebugMachine, IPointerInputMachine, IAbsolutePointerMachine, IOperatorPanelMachine
    {
        // 8085 cycles run, the clock the keyboard lamps blink by (see LampLit).
        private long _lampCycles;

        private OperatorPanelElement[]? _operatorPanel;

        /// <summary>
        /// The 8085 cycles one blink tick of the 4580 keyboard lasts.
        /// </summary>
        /// <remarks>
        /// NOT MEASURED. The 965313 ROM counts a RAM byte (0D) up to overflow, starting at D1h for
        /// the "off" part and A2h for the "on" part (listing 0212-022F), so the ratio is 2Fh off to
        /// 5Eh on. How often that byte is counted depends on the keyboard processor's clock and
        /// loop, which are not run here (TODO.md). This value gives about 0.4 s off and 0.8 s on.
        /// </remarks>
        private const long LampBlinkTickCycles = 31_500;

        /// <summary>
        /// The names of the eight lamps the terminal switches through keyboard commands 01-08, lamp 0
        /// first: the lamp row of a 4580 left to right (photograph of a 4580 in the hardware folder).
        /// </summary>
        /// <remarks>
        /// That lamp n is the n-th lamp from the left is checked only for LINE (4) and WAIT (6): the
        /// firmware sends 05 (lamp 4 on) when the line is online and 07 / 17 (lamp 6 on / blinking)
        /// while it waits for the line or has lost it (tdv2200-9s-hardware-facts.md, line state
        /// machine). L1-L4, CAR and ERROR follow the photograph's order and are NOT checked.
        /// </remarks>
        private static readonly string[] s_lampNames = { "L1", "L2", "L3", "L4", "LINE", "CAR", "WAIT", "ERROR" };

        // The machine argument that sets the CPU speed factor (option cpu-speed).
        private const string CpuSpeedArg = "--cpu-speed=";

        // The machine argument that picks the factory set-up (option setup).
        private const string SetupArg = "--setup=";

        /// <summary>
        /// The Z80 clock of the graphics board. ASSUMPTION, not read anywhere (see the class remarks).
        /// </summary>
        public const double Td720AssumedCpuHz = 4_000_000.0;

        /// <summary>
        /// The 8085 clock of the TDV 2200/9 S: 3.6864 MHz, 1.5 times the 2215's.
        /// </summary>
        /// <remarks>
        /// Read from the firmware's delay loops. Both firmwares have the same loop (9 S U93 1F0C,
        /// 2215 U31 06C0: 28 states a turn), and every count the two share is 1.5 times larger in the
        /// 9 S: set-up memory erase 1983 (10AB) against 1322, write 198 (10B7) against 132, a pause of
        /// 34944 (0883) against 23296. At 3.6864 MHz they last exactly what they last in the 2215 at
        /// 2.4576 MHz: 15.06 ms, 1.50 ms and 265.4 ms. At 2.4576 MHz the erase would last 22.6 ms and
        /// the write 2.26 ms, outside what the ER3400 set-up memory allows (10-20 ms and 1-2 ms). The
        /// 8253 runs at half this clock (<see cref="Tdv2200PitClockHz"/>), as in the 2215. The crystal
        /// on the board has not been read.
        /// </remarks>
        public const double Tdv2200CpuHz = 3_686_400;

        /// <summary>
        /// The clock into the 8253 baud-rate timer of the TDV 2200/9 S: 1.8432 MHz, read from the
        /// 9 S firmware's own divisor table (U93 0B2B), not the 2215's.
        /// </summary>
        /// <remarks>
        /// U93 0B20 loads HL with 0B2Bh and steps two bytes per set-up value. All three counters
        /// are loaded from that one table, each in mode 3: counter 0 (0A1A, control 36h, SIO
        /// channel A, the host line) by the set-up field 5F07, counter 1 (0A35, control 76h, SIO
        /// channel B) by 5F03, counter 2 (0B13, control B6h, the printer ACIA) by 5F0B. The table
        /// holds 2304, 1536, 1047, 856, 576, 384, 192, 96, 48, 24, 12, 6. The printer ACIA divides
        /// by 16 (every control byte in the format table at 0B43 has CR1-CR0 = 01), and the SIO's
        /// WR4 is built at 0A85 with x16 (40h) when 5F0F is 0. With that divide by 16 the table
        /// gives 50, 75, 110, 134.5, 200, 300, 600, 1200, 2400, 4800, 9600 and
        /// 19200 baud at 1843200 Hz (6 x 16 x 19200). Every entry is 1.5 times the 2215's table
        /// at 0A78, so the 2215's 1.2288 MHz (<see cref="TdvTerminalMachine.PitClockHz"/>) runs
        /// every 9 S line 1.5 times too slow. It is half the CPU clock (<see cref="Tdv2200CpuHz"/>);
        /// the wiring on the board has not been read.
        /// </remarks>
        public const double Tdv2200PitClockHz = 1_843_200;

        // The set-up byte the main board reads at 21CB to switch the graphics link on, and its value.
        private const int GraphicsSetupByte = 0x0B;
        private const byte GraphicsSetupValue = (byte)'G';

        private readonly Td720Link _link;
        private readonly Td720GraphicsBoard _board;
        private readonly Tdv2200CombinedDisplay _screen;
        private bool _graphicsFitted = true;
        private bool _tdv2115Setup;

        // 8085 cycles times the Z80 clock not yet handed to the board, so no fraction of a cycle is lost.
        private long _boardCycleRemainder;
        private int _penX;
        private int _penY;
        private bool _penDown;
        private bool _absolutePointer = true;

        /// <summary>
        /// Set-up parameter bytes 0..11 the emulated terminal starts with when it has no saved
        /// set-up: the owner's chosen default (2026-12-07), Graphic Rendition SGR, Extended Control
        /// Mode On, Modem Leased.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The 9 S unpacks bytes 0..10 at 10D3 through the mask table whose address start-up puts in
        /// 5DFA at 2140: 9200 (E8 E8 E8 FF F8 AF DE DB C4 D6 E8, READ). An earlier note here named
        /// 0999 (E8 E8 E8 FF F8 AF 80 80 80 80 80, the same as the 2215's table at 0AA0); that table
        /// agrees with 9200 for bytes 0..5 only. Each mask bit set ends a field; the fields go one
        /// after another into 5F00 upward.
        /// </para>
        /// <para>
        /// Changed from <see cref="Tdv2115CompatibleParameters"/>:
        /// byte 6 = 0Ah: bit 3 goes to 5F22 (Extended Control Mode, 1 = On; keys from 80h go to
        /// U32 8000 when set, READ in the keyboard path) and bits 1-0 to 5F24 (Graphic Rendition,
        /// 2 = SGR). Byte 6 is exactly what the firmware wrote after Function Switches, Graphic
        /// Rendition SGR, Extended Control On, Make Switches Permanent
        /// (<c>Tdv2200DefaultSetupTests</c> measures it again).
        /// Byte 7 = 00h: bits 6-5 go to 5F26 (Modem, 0 Leased, 1 Dialed, 2 Inhibit, the menu text
        /// at 90A9). Leased goes back online by itself when CTS and DCD return (line state 4 to 5);
        /// Dialed waits in state 6 for the online key.
        /// </para>
        /// <para>
        /// The real terminal's factory set-up has not been read; the other bytes are the 2215's.
        /// </para>
        /// </remarks>
        public static readonly byte[] FactoryParameters =
        {
            0x00, 0x8B, 0x10, 0x23, 0x80, 0x00, 0x0A, 0x00, 0x10, 0x00, 0x00, 0x00,
        };

        /// <summary>
        /// The older set-up the emulator started with before 2026-12-07, kept as option
        /// <c>setup=tdv2115</c>: Graphic Rendition Attr., Extended Control Mode Off (TDV 2115
        /// compatible), Modem Dialed.
        /// </summary>
        /// <remarks>
        /// Carried over from the 2215 (themselves from the legacy machine), not read from a real
        /// terminal. Byte 7 = 20h is Modem Dialed (5F26 = 1): after the host cable is unplugged
        /// and plugged in again the terminal waits for the online key. The spec generator's state A
        /// is these bytes.
        /// </remarks>
        public static readonly byte[] Tdv2115CompatibleParameters =
        {
            0x00, 0x8B, 0x10, 0x23, 0x80, 0x00, 0x00, 0x20, 0x10, 0x00, 0x00, 0x00,
        };

        /// <summary>
        /// The power-on test table at set-up memory bytes 0x50..0x5F.
        /// </summary>
        /// <remarks>
        /// The 9 S walks it differently from the 2215 (READ, 069B-06DB and 0740-0776): 0x50 and 0x5F
        /// must be 0x80 (else error 1A); in between are two-byte records, the first byte the type
        /// (bits 7-6: 10 = add to the ROM sum, 01 = RAM test) and the length in KB (bits 4-0), the
        /// second the start address's high byte. The ROM sum must come to AAh, else error 19h.
        /// U93 (0000-3FFF) sums to F5h and U32 (8000-9FFF) to B5h, AAh together, so the table names
        /// those two. Built from that rule; the real terminal's table has not been read.
        /// </remarks>
        public static readonly byte[] FactoryPowerOnTestTable =
        {
            0x80,       // 0x50 signature
            0x90, 0x00, // 0x51 add 16 KB from 0000 (U93)
            0x88, 0x80, // 0x53 add 8 KB from 8000 (U32)
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, // 0x55..0x5E no record
            0x80,       // 0x5F signature
        };

        /// <summary>
        /// Creates the machine with the ROM dumps in the machine's ROMs folder (see the
        /// <c>[MachineRom]</c> slots) and the factory set-up memory, then loads a saved set-up
        /// memory when one exists.
        /// </summary>
        public TDV2200Machine()
            : this(new Td720Link())
        {
        }

        private TDV2200Machine(Td720Link link)
            : base(BuildTdv2200Parts(link), Tdv2200CpuHz, Tdv2200PitClockHz, "TDV2200")
        {
            _link = link;
            // The graphics board's two firmware chips come from the ROM report the base constructor
            // recorded (the one lookup made while the main board's parts were built). With no good
            // file a chip is empty: there is no built-in dump.
            IReadOnlyList<RomSlotResult> slots = RomReport;
            _board = new Td720GraphicsBoard(RomOrEmpty(slots, "u61", 0x2000), RomOrEmpty(slots, "u53", 0x2000),
                link, Td720AssumedCpuHz);
            _screen = new Tdv2200CombinedDisplay(Display, _board.Memory, _board.DisplayChip);
            Vtc.OnVSync += OnFrameTick;
            Reset();
        }

        /// <summary>
        /// The keyboard: the 4580 with layout 965313.
        /// </summary>
        public new Tdv4580Keyboard Keyboard => (Tdv4580Keyboard)base.Keyboard;

        /// <summary>
        /// Gets the 4580 keyboard's lamps (L1-L4, LINE, CAR, WAIT, ERROR) and its LOKAL key, for the
        /// hosts' operator panel strip and the panel commands.
        /// </summary>
        /// <value>
        /// The panel elements, built once.
        /// </value>
        public IReadOnlyList<OperatorPanelElement> OperatorPanel => _operatorPanel ??= BuildOperatorPanel();

        /// <summary>
        /// The TD720 graphics board.
        /// </summary>
        public Td720GraphicsBoard GraphicsBoard => _board;

        /// <summary>
        /// The combined picture of text and graphics.
        /// </summary>
        public Tdv2200CombinedDisplay CombinedDisplay => _screen;

        /// <summary>
        /// The picture the hosts show: text with the graphics dots overlaid. While the base
        /// constructor runs (before the board exists) it is the text display alone.
        /// </summary>
        protected override IDisplayChip Screen => _screen ?? (IDisplayChip)Display;

        /// <summary>
        /// The link between the two boards.
        /// </summary>
        public Td720Link Link => _link;

        /// <summary>
        /// Whether the graphics board is fitted (option <c>graphics</c>). Takes effect at the next
        /// reset.
        /// </summary>
        public bool GraphicsFitted
        {
            get => _graphicsFitted;
            set => _graphicsFitted = value;
        }

        /// <summary>
        /// True when the factory set-up is the older TDV 2115 compatible one
        /// (<see cref="Tdv2115CompatibleParameters"/>, option <c>setup=tdv2115</c>) instead of
        /// <see cref="FactoryParameters"/>. Used by <see cref="TdvTerminalMachine.ProgramFactorySetupMemory"/>.
        /// </summary>
        public bool Tdv2115Setup
        {
            get => _tdv2115Setup;
            set => _tdv2115Setup = value;
        }

        /// <summary>
        /// The factory bytes option <c>setup</c> picks.
        /// </summary>
        protected override byte[] FactorySetupParameters => _tdv2115Setup ? Tdv2115CompatibleParameters : FactoryParameters;

        /// <summary>
        /// Both processors for the debugger: the main board's 8085 first, then the board's Z80.
        /// </summary>
        /// <returns>
        /// The two processors.
        /// </returns>
        public IReadOnlyList<DebuggableCpu> GetDebuggableCpus()
        {
            List<DebuggableCpu> list = new List<DebuggableCpu>(2);
            list.Add(new DebuggableCpu("8085", Intel8085, true, CurrentCpuHz));
            list.Add(new DebuggableCpu("z80", _board.Cpu, false, Td720AssumedCpuHz * CpuSpeedFactor));
            return list;
        }

        /// <summary>
        /// True: a click lands on the dot under the host pointer.
        /// </summary>
        public bool AbsolutePointerSupported => true;

        /// <summary>
        /// Absolute pointing on or off.
        /// </summary>
        public bool AbsolutePointerEnabled
        {
            get => _absolutePointer;
            set => _absolutePointer = value;
        }

        /// <summary>
        /// The host pointer stays visible: the pen has no cursor of its own on the screen.
        /// </summary>
        public bool ShowHostCursor => true;

        /// <summary>
        /// Width of the screen the pointer moves over: the combined picture.
        /// </summary>
        public int PointerScreenWidth => Tdv2200CombinedDisplay.PixelWidth;

        /// <summary>
        /// Height of the screen the pointer moves over.
        /// </summary>
        public int PointerScreenHeight => Tdv2200CombinedDisplay.PixelHeight;

        /// <summary>
        /// The light pen at a screen dot: button 1 down is the pen touching the screen there.
        /// </summary>
        /// <param name="x">
        /// Screen dot across.
        /// </param>
        /// <param name="y">
        /// Screen line from the top.
        /// </param>
        /// <param name="button1">
        /// The pen touches the screen.
        /// </param>
        /// <param name="button2">
        /// Not used.
        /// </param>
        /// <returns>
        /// Always true.
        /// </returns>
        public bool MovePointerAbsolute(int x, int y, bool button1, bool button2)
        {
            _penX = Math.Clamp(x, 0, Tdv2200CombinedDisplay.PixelWidth - 1);
            _penY = Math.Clamp(y, 0, Tdv2200CombinedDisplay.PixelHeight - 1);
            _penDown = button1;
            ApplyPen();
            return true;
        }

        /// <summary>
        /// Relative motion moves the pen point; button 1 is the pen touching the screen.
        /// </summary>
        /// <param name="deltaX">
        /// Dots across.
        /// </param>
        /// <param name="deltaY">
        /// Lines down.
        /// </param>
        /// <param name="button1">
        /// The pen touches the screen.
        /// </param>
        /// <param name="button2">
        /// Not used.
        /// </param>
        public void MovePointer(int deltaX, int deltaY, bool button1, bool button2)
        {
            MovePointerAbsolute(_penX + deltaX, _penY + deltaY, button1, button2);
        }

        /// <summary>
        /// Power-on: the main board as in the base, then the link and the graphics board, and set-up
        /// byte 0Bh brought in step with option <c>graphics</c>.
        /// </summary>
        public override void Reset()
        {
            base.Reset();
            // The base constructor resets before this class has made its board.
            if (_board == null)
            {
                return;
            }
            _link.Reset();
            _board.Reset();
            _boardCycleRemainder = 0;
            _penDown = false;
            ApplyPen();
            SyncGraphicsSetupByte();
        }

        /// <summary>
        /// The on-screen keyboard: the 4580's keys with the codes its ROM gives them.
        /// </summary>
        /// <returns>
        /// The layout.
        /// </returns>
        public override KeyboardLayout GetKeyboardLayout() => Tdv4580KeyboardLayout.Build(Keyboard);

        /// <summary>
        /// The lamps of the on-screen keyboard: LOCK and CAPS from the keyboard's own latches, the eight
        /// above the keys as the terminal switches them.
        /// </summary>
        /// <param name="id">
        /// The lamp id, <see cref="Tdv4580KeyboardLayout.LockLampId"/>, <see cref="Tdv4580KeyboardLayout.CapsLampId"/>
        /// or <see cref="Tdv4580KeyboardLayout.LineLampPrefix"/> and the number of the lamp.
        /// </param>
        /// <param name="on">
        /// True when the lamp is lit.
        /// </param>
        /// <returns>
        /// True when the machine has a lamp with that id.
        /// </returns>
        public bool TryGetIndicatorState(string id, out bool on)
        {
            if (id == Tdv4580KeyboardLayout.LockLampId)
            {
                on = Keyboard.ShiftLock;
                return true;
            }
            if (id == Tdv4580KeyboardLayout.CapsLampId)
            {
                on = Keyboard.CapsOn;
                return true;
            }
            if (id.StartsWith(Tdv4580KeyboardLayout.LineLampPrefix, StringComparison.Ordinal)
                && int.TryParse(id.AsSpan(Tdv4580KeyboardLayout.LineLampPrefix.Length), out int lamp) && lamp >= 0 && lamp < s_lampNames.Length)
            {
                on = LampLit(lamp);
                return true;
            }
            on = false;
            return false;
        }

        /// <summary>
        /// The 9 S chip-select table: U93 on select 0, U32 on select 2, work RAM on select 7.
        /// </summary>
        /// <remarks>
        /// Read from U27 965190: 0000-3FFF select 0, 4000-57FF select 1, 5800-5FFF select 7,
        /// 6000-7FFF the window, 8000-9FFF select 2, A000-BFFF 3, C000-DFFF 4, E000-FFFF 5. The
        /// firmware runs from 0000 and jumps to 8000 (23D5), keeps its stack and work bytes in
        /// 5800-5FFF and tests RAM 5800-5FF0 at power-on (065F). It never reads selects 1, 3 and 5;
        /// select 4 is only looked at for a start signature at C000 (0262), which a socket with
        /// nothing in it does not have. What those four enable is not known, so they are empty.
        /// </remarks>
        /// <param name="u93">
        /// Firmware part 1.
        /// </param>
        /// <param name="u32">
        /// Firmware part 2.
        /// </param>
        /// <returns>
        /// The eight entries.
        /// </returns>
        public static TdvChipSelectEntry[] BuildSelects(byte[] u93, byte[] u32)
        {
            return new TdvChipSelectEntry[]
            {
                TdvChipSelectEntry.Rom(u93, 0x3FFF),                                // 0000-3FFF U93
                TdvChipSelectEntry.Empty,                                           // 4000-57FF not known
                TdvChipSelectEntry.Rom(u32, 0x1FFF),                                // 8000-9FFF U32
                TdvChipSelectEntry.Empty,                                           // A000-BFFF not known
                TdvChipSelectEntry.Empty,                                           // C000-DFFF not known
                TdvChipSelectEntry.Empty,                                           // E000-FFFF not known
                TdvChipSelectEntry.Empty,                                           // the window
                TdvChipSelectEntry.Ram(new byte[0x800], 0x7FF, clearOnReset: true), // 5800-5FFF work RAM
            };
        }

        /// <summary>
        /// Takes <c>--graphics=fitted</c> or <c>--graphics=none</c>, <c>--cpu-speed=1</c>, 2, 4 or 8,
        /// and <c>--setup=sgr</c> or <c>--setup=tdv2115</c>. A changed set-up choice is programmed
        /// into the set-up memory only when the terminal started without a saved set-up.
        /// </summary>
        /// <param name="arg">
        /// One machine argument.
        /// </param>
        protected override void ConfigureModelArg(string arg)
        {
            if (string.Equals(arg, "--graphics=none", StringComparison.OrdinalIgnoreCase))
            {
                _graphicsFitted = false;
            }
            else if (string.Equals(arg, "--graphics=fitted", StringComparison.OrdinalIgnoreCase))
            {
                _graphicsFitted = true;
            }
            else if (arg.StartsWith(CpuSpeedArg, StringComparison.OrdinalIgnoreCase))
            {
                string value = arg.Substring(CpuSpeedArg.Length);
                if (!int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int factor)
                    || (factor != 1 && factor != 2 && factor != 4 && factor != 8))
                {
                    throw new ArgumentException("cpu-speed must be 1, 2, 4 or 8, not '" + value + "'.", nameof(arg));
                }
                CpuSpeedFactor = factor;
            }
            else if (arg.StartsWith(SetupArg, StringComparison.OrdinalIgnoreCase))
            {
                string value = arg.Substring(SetupArg.Length);
                bool tdv2115;
                if (string.Equals(value, "tdv2115", StringComparison.OrdinalIgnoreCase))
                {
                    tdv2115 = true;
                }
                else if (string.Equals(value, "sgr", StringComparison.OrdinalIgnoreCase))
                {
                    tdv2115 = false;
                }
                else
                {
                    throw new ArgumentException("setup must be sgr or tdv2115, not '" + value + "'.", nameof(arg));
                }
                bool changed = tdv2115 != _tdv2115Setup;
                _tdv2115Setup = tdv2115;
                // A saved set-up is the user's own; the choice only replaces factory contents.
                if (changed && !SetupMemoryRestored)
                {
                    ProgramFactorySetupMemory();
                    SyncGraphicsSetupByte();
                }
            }
        }

        /// <summary>
        /// Runs the graphics board for the time the 8085 instruction took.
        /// </summary>
        /// <param name="cycles">
        /// The 8085 cycles of the instruction.
        /// </param>
        protected override void OnInstructionExecuted(int cycles)
        {
            _lampCycles += cycles;
            if (!_graphicsFitted || _board == null)
            {
                return;
            }
            _boardCycleRemainder += cycles * (long)Td720AssumedCpuHz;
            // The Z80 gets its clock's share of each 8085 cycle at the real ratio, so a higher CPU
            // speed factor speeds both processors up together.
            long z80Cycles = _boardCycleRemainder / (long)Tdv2200CpuHz;
            _boardCycleRemainder -= z80Cycles * (long)Tdv2200CpuHz;
            if (z80Cycles > 0)
            {
                _board.RunFor(z80Cycles, (Cpu.StopMode & StopMode.PAUSED) != 0);
            }
        }

        private void OnFrameTick(bool level)
        {
            // ASSUMPTION (class remarks): the board's NMI follows the main board's frame tick.
            if (level && _graphicsFitted)
            {
                _board.PulseNmi();
            }
        }

        // Puts the pen's state on the graphics board's inputs. Pen up: tip switch open (port 20 bit
        // 2 high), no hit (bit 3 low). Pen down over the graphics picture: switch closed, a hit
        // latched, the display chip's pen address and port 60 as Td720LightPen reconstructs them.
        // ASSUMPTION (BUGS.md): the screen dot is the graphics dot (the picture alignment).
        private void ApplyPen()
        {
            if (_board == null)
            {
                return;
            }
            Td720Ports ports = _board.Ports;
            int offset = _screen == null ? -1 : _screen.GraphicsColumnOffset;
            if (!_penDown || offset < 0 || _penY >= Tdv2200CombinedDisplay.GraphicsHeight)
            {
                ports.StatusInputs = 0x04;
                return;
            }
            Td720LightPen.Encode(_penX, _penY, offset, out int address, out byte port60);
            _board.DisplayChip.StrobeLightPen(address);
            ports.GraphicInput = port60;
            ports.StatusInputs = 0x08;
        }

        // Set-up byte 0Bh brought in step with option graphics (G when the board is fitted).
        private void SyncGraphicsSetupByte()
        {
            _link.Board = _graphicsFitted ? _board : null;
            byte wanted = _graphicsFitted ? GraphicsSetupValue : (byte)0x00;
            byte current = Earom.ReadPackedByte(GraphicsSetupByte);
            if (_graphicsFitted ? current != GraphicsSetupValue : current == GraphicsSetupValue)
            {
                Earom.ProgramPackedByte(GraphicsSetupByte, wanted);
            }
        }

        private static TdvTerminalParts BuildTdv2200Parts(Td720Link link)
        {
            // One ROM lookup for the whole machine. Every chip is its file's bytes, or an empty
            // chip when the file is missing: there is no built-in dump of any of them.
            RomSlotResult[] slots = ResolveRomReport(typeof(TDV2200Machine));
            byte[] u93 = RomOrEmpty(slots, "u93", 0x4000);
            byte[] u32 = RomOrEmpty(slots, "u32", 0x2000);
            byte[] u27 = RomOrEmpty(slots, "u27", 256);
            byte[] u55 = RomOrEmpty(slots, "u55", 512);
            byte[] u63 = RomOrEmpty(slots, "u63", 0x4000);
            byte[] keyboardRom = RomOrEmpty(slots, "kbd", 0x800);
            TdvTerminalParts parts = BuildParts(u27, BuildSelects(u93, u32), u63, u55, new Tdv4580Keyboard(keyboardRom),
                FactoryParameters, FactoryPowerOnTestTable, attributeBits: 8);
            // The base constructor records this as the machine's ROM report.
            parts.RomReport = slots;
            parts.Bus.AttachIODevice(new Td720MainPorts(link));
            return parts;
        }

        /// <summary>
        /// Tells whether keyboard lamp <paramref name="lamp"/> shows lit now.
        /// </summary>
        /// <param name="lamp">
        /// The lamp, 0-7.
        /// </param>
        /// <returns>
        /// True when it is lit steady, or set to blink and in the "on" part of the blink.
        /// </returns>
        public bool LampLit(int lamp)
        {
            int bit = 1 << lamp;
            if ((Keyboard.LampsBlinking & bit) != 0)
            {
                // One blink: 2Fh ticks off, then 5Eh ticks on (965313 listing 0212-022F).
                long tick = (_lampCycles / LampBlinkTickCycles) % (0x2F + 0x5E);
                return tick >= 0x2F;
            }
            return (Keyboard.LampsOn & bit) != 0;
        }

        private OperatorPanelElement[] BuildOperatorPanel()
        {
            OperatorPanelElement[] list = new OperatorPanelElement[s_lampNames.Length + 1];
            for (int i = 0; i < s_lampNames.Length; i++)
            {
                int lamp = i;
                OperatorLampColour colour = lamp == 6 ? OperatorLampColour.Amber
                    : lamp == 7 ? OperatorLampColour.Red : OperatorLampColour.Green;
                list[i] = new OperatorLamp(s_lampNames[i].ToLowerInvariant(), s_lampNames[i],
                    "4580 keyboard lamp " + s_lampNames[i] + " (lamp " + lamp + ", switched by the terminal).",
                    () => LampLit(lamp)) { Colour = colour };
            }
            list[s_lampNames.Length] = new OperatorKey("lokal", "LOKAL",
                "LOKAL key (Pause): the online key. Brings a Dialed line back after it was lost.",
                _ => PressLokal());
            return list;
        }

        private string PressLokal()
        {
            Keyboard.KeyDown(HostKey.Pause);
            Keyboard.KeyUp(HostKey.Pause);
            return "tdv2200: LOKAL pressed.";
        }
    }
}
