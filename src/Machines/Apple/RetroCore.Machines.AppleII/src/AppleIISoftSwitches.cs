//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Controllers;
using RetroCore.Chips.Base;
using RetroCore.Machines.Base.Cassette;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// Apple II / IIe soft switch state machine — the memory-mapped control
    /// registers in the <c>$C000..$C0FF</c> I/O page that drive video mode,
    /// memory-bank routing, and Language Card banking.
    ///
    /// <para>Installed as an <see cref="RetroCore.Abstractions.Chips.IMemoryDevice"/>
    /// in the <c>$C000..$C0FF</c> range. The Apple II memory-map chip reads the
    /// public flag properties to decide where reads and writes should land
    /// (main RAM, aux RAM, ROM, or Language Card RAM). The keyboard chip — also
    /// mapped here — is installed first so it wins <c>$C000..$C01F</c> via the
    /// mapper's first-match-wins policy.</para>
    ///
    /// <para><b>Critical IIe rules</b>:</para>
    /// <list type="bullet">
    ///   <item><description><c>$C010..$C01F</c> reads return STATUS bit 7, they DO NOT toggle. Many ROM routines use <c>BIT $C01x / BPL …</c> to test switch state — my old code toggled on read and returned 0, which corrupted state and left the CPU hanging at <c>$C3FA</c>.</description></item>
    ///   <item><description><c>$C050..$C057</c> toggle on BOTH read and write — legacy II+ behaviour, ROM uses <c>LDA</c> as a "latch these switches" side-effect.</description></item>
    ///   <item><description><c>$C080..$C08F</c> drive the Language Card. Bits of the low nibble select bank (1/2), read source (ROM/LC-RAM), and — via a two-read latch — whether writes into <c>$D000..$FFFF</c> land in LC-RAM.</description></item>
    /// </list>
    /// </summary>
    [Chip(0,
        Name = "Apple II soft switches",
        Description = "Switches of the display, the memory and the game connector at $C000-$C08F",
        Manufacturer = "Apple Computer")]
    [ChipRegisterMap(typeof(AppleIISoftSwitch))]
    [ChipIndirectRegisterMap(typeof(AppleIISwitchStateRegister), RegionName = "State of the switches")]
    public sealed class AppleIISoftSwitches : RetroCore.Abstractions.Chips.IMemoryDevice, IIndirectRegisterFile, IChipHost
    {
        private ushort _memoryType;

        // ── IChip ─────────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public string Name => "AppleIISoftSwitches";

        /// <inheritdoc/>
        public string ChipType => "AppleIISoftSwitches";

        /// <inheritdoc/>
        public bool IsEnabled { get; set; } = true;

        // ── IMemoryDevice ─────────────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => 0xC000;

        /// <inheritdoc/>
        public uint EndAddress => 0xC0FF;

        /// <inheritdoc/>
        public uint Size => 0x100;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= 0xC000 && address <= 0xC0FF;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public byte ReadByte(uint address) => Read(address);

        /// <summary>
        /// Reads a byte for a debugger and works no switch.
        /// </summary>
        /// <param name="address">
        /// The bus address.
        /// </param>
        /// <returns>
        /// The byte <see cref="ReadByte"/> would return.
        /// </returns>
        public byte PeekByte(uint address)
        {
            uint reg = address & 0x00FF;
            if (reg >= 0x90) return SlotManager != null ? SlotManager.PeekDeviceIo(address) : (byte)0;

            // These two report a switch, and start the paddle timers besides.
            if (reg >= 0x7E && reg <= 0x7F) return ReadDoubleHighResSwitch(reg);

            // $C011-$C01F and $C060-$C06F only report. Every other address of the page works a switch
            // when it is read and answers nothing (see Read).
            bool reports = (reg >= 0x11 && reg <= 0x1F) || (reg >= 0x60 && reg <= 0x6F);
            return reports ? Read(address) : ByteOnTheBus();
        }

        /// <summary>
        /// Gives the state of a group of switches, one bit for each. No program sees these four bytes: they are the
        /// switches themselves.
        /// </summary>
        /// <param name="channel">
        /// Not used, there is one set.
        /// </param>
        /// <param name="registerIndex">
        /// An <see cref="AppleIISwitchStateRegister"/>.
        /// </param>
        /// <returns>
        /// The switches that are on.
        /// </returns>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            switch ((AppleIISwitchStateRegister)registerIndex)
            {
                case AppleIISwitchStateRegister.Display:
                    return (byte)((_textMode ? AppleIIDisplaySwitchBits.Text : 0)
                        | (_mixedMode ? AppleIIDisplaySwitchBits.Mixed : 0)
                        | (_page2 ? AppleIIDisplaySwitchBits.Page2 : 0)
                        | (_hiRes ? AppleIIDisplaySwitchBits.HighResolution : 0)
                        | (_col80 ? AppleIIDisplaySwitchBits.Columns80 : 0)
                        | (_altCharSet ? AppleIIDisplaySwitchBits.AlternateCharacters : 0)
                        | (_dhires ? AppleIIDisplaySwitchBits.DoubleHighResolution : 0));
                case AppleIISwitchStateRegister.Memory:
                    return (byte)((_store80 ? AppleIIMemorySwitchBits.Store80 : 0)
                        | (_auxRead ? AppleIIMemorySwitchBits.RamRead : 0)
                        | (_auxWrite ? AppleIIMemorySwitchBits.RamWrite : 0)
                        | (_altZp ? AppleIIMemorySwitchBits.AlternateZeroPage : 0)
                        | (_intCxRom ? AppleIIMemorySwitchBits.InternalRom : 0)
                        | (_slotC3Rom ? AppleIIMemorySwitchBits.Slot3Rom : 0));
                case AppleIISwitchStateRegister.BankSelect:
                    return (byte)((_lcBank2 ? AppleIIBankSwitchBits.Bank2 : 0)
                        | (_lcReadRam ? AppleIIBankSwitchBits.ReadRam : 0)
                        | (_lcWriteRam ? AppleIIBankSwitchBits.WriteRam : 0)
                        | (_lcPreWriteCount != 0 ? AppleIIBankSwitchBits.FirstReadDone : 0));
                case AppleIISwitchStateRegister.Outputs:
                    return (byte)((_an0 ? AppleIIOutputSwitchBits.Annunciator0 : 0)
                        | (_an2 ? AppleIIOutputSwitchBits.Annunciator2 : 0)
                        | (_an3 ? AppleIIOutputSwitchBits.Annunciator3 : 0)
                        | (_iouDis ? AppleIIOutputSwitchBits.IouDisable : 0));
                default:
                    return 0;
            }
        }

        /// <summary>
        /// The chips on the cards in the slots: the bus of the machine knows the slots only through these addresses.
        /// </summary>
        public IReadOnlyList<object> ChipsOnBoard => SlotManager != null ? SlotManager.ChipsOnCards() : System.Array.Empty<object>();

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value) => Write(address, value);

        // ── Video / display mode flags ────────────────────────────────────────
        private bool _textMode = true;
        private bool _mixedMode;
        private bool _page2;
        private bool _hiRes;
        private bool _store80;         // 80STORE: when 1, PAGE2 switches aux mem instead of video page
        private bool _col80;           // SET80COL: 80-column mode
        private bool _altCharSet;      // SETALTCHAR: alternate character set (MouseText on IIe)
        private bool _an0;             // Annunciator 0 ($C058/$C059), which no reset changes
        private bool _an2;             // Annunciator 2 ($C05C/$C05D) — J-Plus katakana glyph-set select
        private bool _an3;             // Annunciator 3 ($C05E/$C05F)
        private bool _iouDis = true;   // //e: $C058-$C05F work DHIRES and not the annunciators
        private bool _dhires;          // //e: double high resolution

        /// <summary>
        /// When <c>true</c> the IIe memory-management soft switches are live: the
        /// <c>$C000-$C00F</c> control pairs and the <c>$C010-$C01F</c> status-bit
        /// reads. The original ][ / ][+ have none of this (those addresses float),
        /// so the owning machine sets this <c>false</c> for the pre-IIe models.
        /// Default <c>true</c> preserves the original IIe-superset behaviour.
        /// </summary>
        public bool IIeMemoryManagement { get; set; } = true;

        // ── Memory-routing flags ──────────────────────────────────────────────
        private bool _auxRead;         // RAMRD: reads from $0200..$BFFF go to aux memory
        private bool _auxWrite;        // RAMWRT: writes to $0200..$BFFF go to aux memory
        private bool _altZp;           // ALTZP: zero page, stack and LC come from aux memory
        private bool _intCxRom;        // SETINTCXROM: all $C100..$CFFF reads internal ROM
        private bool _slotC3Rom;       // SLOTC3ROM: $C300..$C3FF reads peripheral slot 3 ROM

        // ── Language Card state ($D000..$FFFF bank switching) ────────────────
        private bool _lcBank2;         // selects $D000..$DFFF bank (1 or 2).
        private bool _lcReadRam;       // when true, reads from $D000..$FFFF come from LC RAM; otherwise ROM.
        private bool _lcWriteRam;      // when true, writes land in LC RAM (needs two consecutive odd-address reads to arm).
        private int _lcPreWriteCount;  // counts consecutive reads of $C08x where x & 1 == 1 (arming write).

        // ── Paddle / game-port state ($C060..$C06F) ──────────────────────────
        /// <summary>True while the host "Open Apple" key (Left Alt on PC) is held — drives IIe paddle button 0 read at <c>$C061</c> bit 7.</summary>
        public bool OpenAppleDown { get; set; }

        /// <summary>True while the host "Solid Apple" key (Right Alt / AltGr on PC) is held — drives IIe paddle button 1 read at <c>$C062</c> bit 7.</summary>
        public bool SolidAppleDown { get; set; }

        /// <summary>Speaker chip — toggled on every <c>$C030</c> access. Set by the machine constructor; may be null when no audio is wired.</summary>
        public AppleIISpeaker? Speaker { get; set; }

        /// <summary>Cassette interface — TAPEOUT toggles ($C020) and TAPEIN reads ($C060). Set by the machine; null when no tape support is wired.</summary>
        public AppleCassette? Cassette { get; set; }

        /// <summary>Peripheral-slot bus. When set, device-I/O accesses in <c>$C090-$C0FF</c> are routed to the installed cards. Null when no slot bus is wired.</summary>
        public AppleIISlotManager? SlotManager { get; set; }

        // ── Game I/O: paddles (PADDL0-3) + the NE558 one-shot timers ──────────
        // Apple IIe Technical Reference Manual, pages 41-42 ("Analog Inputs") and 190-191
        // ("Game I/O Signals"): "The hand-control inputs are connected to the timing inputs of an
        // NE558 quadruple 555-type analog timer. Addressing $C07X ... resets all four timers and
        // causes their outputs to go to 1 (high). A variable resistance of up to 150K ohms
        // connected between one of these inputs and the +5V supply controls the charging time of
        // one of four .022-microfarad capacitors." The shared NE558 (Chips.Base) runs on the CPU's
        // cycle count; the time is R x C, the NE558 sheet's t = RC (no series resistor and no
        // factor are in the Apple manual).

        /// <summary>
        /// The largest resistance a hand control has: 150K ohms (Apple IIe Technical Reference
        /// Manual, page 41).
        /// </summary>
        public const long PaddleMaxOhms = 150_000;

        /// <summary>
        /// The timing capacitor of each paddle input: 0.022 microfarad, in picofarads (page 190).
        /// </summary>
        public const long PaddlePicofarads = 22_000;

        /// <summary>
        /// The CPU clock the timers are counted on, in cycles per second (<see cref="AppleIIClock.CpuHz"/>).
        /// </summary>
        public const long PaddleClockHz = (long)(AppleIIClock.CpuHz + 0.5);

        // The four paddle one-shots, counted in CPU cycles. Built in the constructor.
        private readonly Ne558QuadTimer _paddleTimer;

        // Host joystick/gamepad button state (OR'd with Open/Solid-Apple).
        private bool _joyButton0;
        private bool _joyButton1;
        private bool _joyButton2;

        // Reads the CPU's running cycle count (CpuBase.TotalCycles) so the 558
        // one-shot can be timed against real CPU cycles. Set by the machine.
        private System.Func<long>? _cpuCycles;

        /// <summary>Wire the CPU cycle source used to time the paddle 558 one-shots. The machine sets this to <c>() =&gt; cpu.TotalCycles</c>.</summary>
        /// <param name="cycles">Delegate returning the CPU's running total cycle count.</param>
        public void SetCpuCycleSource(System.Func<long> cycles) => _cpuCycles = cycles;

        /// <summary>
        /// Tells whether the picture is in its blank lines.
        /// </summary>
        /// <returns>
        /// True in the blank lines.
        /// </returns>
        public delegate bool VerticalBlankingState();

        /// <summary>
        /// Gets or sets where $C019 reads the vertical blanking from. The machine sets it; without it
        /// the register says that the picture is being shown.
        /// </summary>
        public VerticalBlankingState? VerticalBlanking { get; set; }

        /// <summary>
        /// Gives the byte that is on the data bus when nothing answers the CPU.
        /// </summary>
        /// <returns>The byte.</returns>
        public delegate byte OpenBusByte();

        /// <summary>
        /// Gets or sets where the byte of an address that nothing answers comes from: the one the display has just
        /// read. The machine sets it; without it such a read gives 0.
        /// </summary>
        public OpenBusByte? OpenBus { get; set; }

        /// <summary>
        /// Gets or sets the keyboard, whose character is in the low seven bits of every read of $C000-$C01F of a
        /// //e ("Understanding the Apple IIe", chapter 7).
        /// </summary>
        public AppleIIKeyboard? Keyboard { get; set; }

        /// <summary>The byte a read gets when nothing answers it.</summary>
        /// <returns>The byte.</returns>
        public byte ByteOnTheBus() => OpenBus?.Invoke() ?? 0;

        // An input that drives bit 7 only.
        private byte WithBit7(bool on) => (byte)((ByteOnTheBus() & 0x7F) | (on ? 0x80 : 0));

        /// <summary>
        /// Something the picture is made of is about to change: a switch, or a byte of a display page.
        /// </summary>
        public delegate void BeforeDisplayChange();

        /// <summary>
        /// Gets or sets what is called before a switch of the display changes. The machine lets the display
        /// draw up to the present place of the beam.
        /// </summary>
        public BeforeDisplayChange? DisplayChanging { get; set; }

        /// <summary>
        /// Gets the game I/O port as a controller port: a joystick on PDL0 (across) and PDL1 (up
        /// and down), each 0 to 150K ohms, and the three push buttons.
        /// </summary>
        public static ControllerPortInfo GamePort { get; } =
            new ControllerPortInfo("gameport", "Game I/O port", ControllerPortKind.AnalogStick, fireButtons: 3,
                axisMinimum: 0, axisMaximum: (int)PaddleMaxOhms);

        /// <summary>
        /// Gets the four paddle timers (the NE558).
        /// </summary>
        public Ne558QuadTimer PaddleTimer => _paddleTimer;

        /// <summary>
        /// Sets the resistance on one paddle input.
        /// </summary>
        /// <param name="index">
        /// The paddle, 0 to 3.
        /// </param>
        /// <param name="ohms">
        /// 0 to 150K ohms, or <see cref="Ne558QuadTimer.OpenInput"/> for nothing connected.
        /// </param>
        public void SetPaddleOhms(int index, long ohms)
        {
            _paddleTimer.SetResistance(index, ohms);
        }

        /// <summary>
        /// Takes what the game I/O port sees now: the stick through the shared conversion
        /// (<see cref="AnalogInput.Ohms"/>; full left or up is 0 ohm) on PDL0 and PDL1, and fire
        /// buttons 1 to 3 on PB0 to PB2.
        /// </summary>
        /// <param name="state">
        /// The port state.
        /// </param>
        public void SetGamePort(in ControllerPortState state)
        {
            _paddleTimer.SetResistance(0, AnalogInput.Ohms(state.X, 0, PaddleMaxOhms));
            _paddleTimer.SetResistance(1, AnalogInput.Ohms(state.Y, 0, PaddleMaxOhms));
            SetButton(0, state.IsFireDown(1));
            SetButton(1, state.IsFireDown(2));
            SetButton(2, state.IsFireDown(3));
        }

        /// <summary>Set game pushbutton <paramref name="index"/> (0..2) pressed state from a host joystick/gamepad button.</summary>
        /// <param name="index">Button index 0..2.</param>
        /// <param name="down">True while held.</param>
        public void SetButton(int index, bool down)
        {
            switch (index)
            {
                case 0: _joyButton0 = down; break;
                case 1: _joyButton1 = down; break;
                case 2: _joyButton2 = down; break;
            }
        }

        // PTRIG ($C070-$C07F, any access): fire the four NE558 one-shots. Bit 7 of $C064+n then
        // reads 1 until that timer's R x C has passed.
        private void TriggerPaddleTimers()
        {
            _paddleTimer.TriggerAll();
        }

        // The CPU's cycle count for the paddle timers; the machine must have wired it.
        private long PaddleCycles()
        {
            System.Func<long> cycles = _cpuCycles ?? throw new System.InvalidOperationException(
                "The Apple II paddle timers were used before the machine gave them the CPU's cycle count (SetCpuCycleSource).");
            return cycles();
        }

        /// <summary>Parameterless constructor — switch state is self-contained. The display queries the public Page2 / TextMode / HiRes properties during rendering.</summary>
        public AppleIISoftSwitches()
        {
            // No series resistor, the sheet's t = R x C (factor 1.000). The joystick on PDL0 and
            // PDL1 starts centred (75K); nothing is connected to PDL2 and PDL3, so once fired they
            // stay 1 ("If these inputs are open ... the corresponding bits may remain high
            // indefinitely", page 42).
            _paddleTimer = new Ne558QuadTimer(PaddleCycles, PaddleClockHz, 0, PaddlePicofarads, 1_000);
            _paddleTimer.SetResistance(0, PaddleMaxOhms / 2);
            _paddleTimer.SetResistance(1, PaddleMaxOhms / 2);
            SetBankSwitches();
        }

        // ── Video flag accessors (bus / display consume these) ───────────────

        /// <summary>True when text mode is active (set by <c>$C051</c> TEXTON, cleared by <c>$C050</c> TEXTOFF).</summary>
        public bool TextMode => _textMode;

        /// <summary>True when mixed mode (graphics + 4 bottom rows of text) is active.</summary>
        public bool MixedMode => _mixedMode;

        /// <summary>True when text page 2 is selected (<c>$0800..$0BFF</c> instead of <c>$0400..$07FF</c>).</summary>
        public bool Page2 => _page2;

        /// <summary>True when hi-res mode is active.</summary>
        public bool HiRes => _hiRes;

        /// <summary>True when 80STORE is enabled — makes PAGE2 switch aux memory banking instead of video page.</summary>
        public bool Store80 => _store80;

        /// <summary>True when 80-column mode is active.</summary>
        public bool Col80 => _col80;

        /// <summary>True when the alternate character set (MouseText on the IIe Enhanced) is selected.</summary>
        public bool AltCharSet => _altCharSet;

        /// <summary>Annunciator 0 ($C058 off / $C059 on). The switch of a Videoterm is on it.</summary>
        public bool An0 => _an0;

        /// <summary>Annunciator 2 state ($C05C off / $C05D on). On the J-Plus $C05C shows the katakana.</summary>
        public bool An2 => _an2;

        /// <summary>
        /// Annunciator 3 state ($C05E off / $C05F on). On a //e the same addresses work
        /// <see cref="DoubleHighRes"/> while IOUDIS is on.
        /// </summary>
        public bool An3 => _an3;

        /// <summary>
        /// The DHIRES switch of a //e: $C05E turns it on and $C05F off, while the switch IOUDIS is on (Apple IIe
        /// Technical Reference Manual, page 29).
        /// </summary>
        public bool DoubleHighRes => _dhires;

        // ── Memory-routing flag accessors (bus consumes these) ───────────────

        /// <summary>Reads from <c>$0200..$BFFF</c> come from aux memory when true.</summary>
        public bool AuxRead => _auxRead;

        /// <summary>Writes to <c>$0200..$BFFF</c> go to aux memory when true.</summary>
        public bool AuxWrite => _auxWrite;

        /// <summary>Zero page (<c>$0000..$01FF</c>) and Language Card reside in aux memory when true.</summary>
        public bool AltZp => _altZp;

        /// <summary>True when <c>$C100..$CFFF</c> should serve the internal ROM instead of peripheral slot ROMs.</summary>
        public bool IntCxRom => _intCxRom;

        /// <summary>True when <c>$C300..$C3FF</c> should serve the peripheral slot 3 card ROM (overrides <see cref="IntCxRom"/> for that page).</summary>
        public bool SlotC3Rom => _slotC3Rom;

        /// <summary>True when Language Card bank 2 is selected for <c>$D000..$DFFF</c>.</summary>
        public bool LcBank2 => _lcBank2;

        /// <summary>True when reads from <c>$D000..$FFFF</c> should come from Language Card RAM.</summary>
        public bool LcReadRam => _lcReadRam;

        /// <summary>True when writes to <c>$D000..$FFFF</c> should go to Language Card RAM (armed by two consecutive reads of the odd LC addresses).</summary>
        public bool LcWriteRam => _lcWriteRam;

        /// <summary>
        /// The RESET line: text mode, full screen, page 1, 40 columns, main memory. The bank switches of
        /// <c>$D000-$FFFF</c> go back to reading the ROM and writing bank 2 of the RAM on a //e only; on a
        /// ][+ the language card keeps them (Apple IIe Technical Reference Manual, page 81).
        /// </summary>
        public void Reset()
        {
            DisplayChanging?.Invoke();
            _textMode = true;
            _mixedMode = false;
            _page2 = false;
            _hiRes = false;
            _store80 = false;
            _col80 = false;
            _altCharSet = false;
            _an2 = false;
            _an3 = false;
            _iouDis = true;             // the ROM never writes it and "normally leaves IOUDIS on" (page 29)
            _dhires = false;
            _auxRead = false;
            _auxWrite = false;
            _altZp = false;
            _intCxRom = false;          // On power-up, slot ROMs are the default. IIe boot code sets INTCXROM shortly afterward.
            _slotC3Rom = false;
            if (IIeMemoryManagement) SetBankSwitches();
        }

        /// <summary>
        /// Power on: the RAM of the language card is closed for reading and open for writing, like that of a //e
        /// (J. Sather, "Understanding the Apple II", chapter 5).
        /// </summary>
        public void PowerOn() => SetBankSwitches();

        // Reading the ROM, writing bank 2 of the RAM.
        private void SetBankSwitches()
        {
            _lcBank2 = true;
            _lcReadRam = false;
            _lcWriteRam = true;
            _lcPreWriteCount = 0;
        }

        // ── Bus read handler ──────────────────────────────────────────────────

        /// <summary>
        /// Bus-facing read. Behaviour depends on the register:
        /// <list type="bullet">
        ///   <item><description><c>$C010..$C01F</c>: status register. Returns bit 7 = current switch state, does NOT toggle.</description></item>
        ///   <item><description><c>$C050..$C057</c>, <c>$C058..$C05F</c>: video / annunciator toggles. Read acts like a write — flips the switch. Nothing answers.</description></item>
        ///   <item><description><c>$C061..$C063</c>: push buttons PB0-PB2, bit 7 = 1 while held; <c>$C064..$C067</c>: paddle timers PDL0-PDL3, bit 7 = 1 while running; <c>$C060</c>: cassette input.</description></item>
        ///   <item><description><c>$C070..$C07F</c>: fires the four paddle timers (any access). On a //e <c>$C07E</c> and <c>$C07F</c> return IOUDIS and DHIRES.</description></item>
        ///   <item><description><c>$C080..$C08F</c>: Language Card state machine — reads drive the LC state.</description></item>
        /// </list>
        /// <para>Where nothing answers, and for the bits an input does not drive, the read gets the byte the display
        /// has just read (<see cref="OpenBus"/>).</para>
        /// </summary>
        public byte Read(uint address)
        {
            uint reg = address & 0x00FF;

            // The multiplexer of the game inputs has three address lines (Apple IIe Technical Reference
            // Manual, page 190), so $C068-$C06F are $C060-$C067 again.
            if ((reg & 0xF0) == 0x60) reg &= 0x67;

            if (reg >= 0x11 && reg <= 0x1F)
            {
                // The status registers of a //e. A ][ has the keyboard strobe there.
                return IIeMemoryManagement ? ReadStatus(reg) : ByteOnTheBus();
            }

            // $C020..$C02F — TAPEOUT: each access flips the cassette output line.
            if (reg >= 0x20 && reg <= 0x2F)
            {
                Cassette?.ToggleOutput();
                return ByteOnTheBus();
            }

            // $C030 — speaker toggle. Real silicon flips the cone on every
            // access (read OR write).
            if (IsSpeaker(reg))
            {
                Speaker?.Click();
                return ByteOnTheBus();
            }

            // $C060 — TAPEIN: bit 7 = cassette input line level.
            if (reg == 0x60)
            {
                return WithBit7(Cassette != null && Cassette.ReadInput() != 0);
            }

            if (reg >= 0x50 && reg <= 0x5F)
            {
                ToggleVideoAnnunciator(reg);
                return ByteOnTheBus();
            }

            if (reg >= 0x80 && reg <= 0x8F)
            {
                ApplyLanguageCard(reg, isRead: true);
                return ByteOnTheBus();
            }

            // $C090..$C0FF — peripheral-slot device I/O (slots 1-7).
            if (reg >= 0x90)
            {
                byte openBus = ByteOnTheBus();
                return SlotManager != null ? SlotManager.ReadDeviceIo(address, openBus) : openBus;
            }

            // $C070 (and its $C07x mirror) — PTRIG: trigger the paddle 558 timers.
            if (reg >= 0x70 && reg <= 0x7F)
            {
                TriggerPaddleTimers();
                return ReadDoubleHighResSwitch(reg);
            }

            // $C061..$C063 — game pushbuttons 0/1/2. Bit 7 high = pressed. PB0/PB1
            // mirror the Open-Apple / Solid-Apple keys; all three are also driven
            // by host joystick/gamepad buttons.
            if (reg == 0x61) return WithBit7(OpenAppleDown || _joyButton0);
            if (reg == 0x62) return WithBit7(SolidAppleDown || _joyButton1);
            if (reg == 0x63) return WithBit7(_joyButton2);

            // $C064..$C067 — PADDL0..3 analog reads. After PTRIG ($C070) the 558
            // one-shot holds bit 7 high for a time proportional to the paddle
            // position, then drops it. The Apple's PREAD routine counts loop
            // iterations until bit 7 clears to recover the 0..255 value.
            if (reg >= 0x64 && reg <= 0x67)
            {
                int p = (int)(reg - 0x64);
                return WithBit7(_paddleTimer.IsRunning(p));
            }

            return ByteOnTheBus();
        }

        // The board of a ][ selects the speaker for the whole group $C030-$C03F (Apple II Reference Manual,
        // page 98). The manual of the //e names $C030 only.
        private bool IsSpeaker(uint reg) => reg == 0x30 || (!IIeMemoryManagement && reg > 0x30 && reg <= 0x3F);

        // ── Bus write handler ─────────────────────────────────────────────────

        /// <summary>
        /// Bus-facing write. Behaviour depends on the register:
        /// <list type="bullet">
        ///   <item><description><c>$C000..$C00F</c>: memory / video control pairs. Even address clears, odd address sets the corresponding flag.</description></item>
        ///   <item><description><c>$C050..$C057</c>, <c>$C058..$C05F</c>: video / annunciator toggles.</description></item>
        ///   <item><description><c>$C080..$C08F</c>: Language Card state machine (two-read write-arm latch is reset by any write).</description></item>
        /// </list>
        /// </summary>
        public void Write(uint address, byte value)
        {
            uint reg = address & 0x00FF;

            if (reg <= 0x0F)
            {
                // IIe memory-management control pairs. Inert on the ][ / ][+,
                // which have no aux memory or bank-switch hardware here.
                if (IIeMemoryManagement) ApplyC00xControl(reg);
                return;
            }

            // $C020..$C02F — TAPEOUT: flip the cassette output line on write too.
            if (reg >= 0x20 && reg <= 0x2F)
            {
                Cassette?.ToggleOutput();
                return;
            }

            // $C070..$C07F — PTRIG: start the paddle 558 timers (any access).
            if (reg >= 0x70 && reg <= 0x7F)
            {
                TriggerPaddleTimers();
                if (reg == 0x7E) _iouDis = true;
                else if (reg == 0x7F) _iouDis = false;
                return;
            }

            // $C030 — speaker toggle on write as well as read.
            if (IsSpeaker(reg))
            {
                Speaker?.Click();
                return;
            }

            if (reg >= 0x50 && reg <= 0x5F)
            {
                ToggleVideoAnnunciator(reg);
                return;
            }

            if (reg >= 0x80 && reg <= 0x8F)
            {
                ApplyLanguageCard(reg, isRead: false);
                return;
            }

            // $C090..$C0FF — peripheral-slot device I/O (slots 1-7).
            if (reg >= 0x90)
            {
                SlotManager?.WriteDeviceIo(address, value);
            }
        }

        // ── $C010..$C01F: STATUS REGISTER READS ──────────────────────────────
        //
        // Bit 7 is the switch, the others are the character of the keyboard.
        //
        private byte ReadStatus(uint reg)
        {
            bool bit7 = reg switch
            {
                0x11 => _lcBank2,
                0x12 => _lcReadRam,
                0x13 => _auxRead,
                0x14 => _auxWrite,
                0x15 => _intCxRom,
                0x16 => _altZp,
                0x17 => _slotC3Rom,
                0x18 => _store80,

                // RDVBLBAR: low in the blank lines (Apple IIe Technical Reference Manual, page 175).
                0x19 => VerticalBlanking == null || !VerticalBlanking(),
                0x1A => _textMode,
                0x1B => _mixedMode,
                0x1C => _page2,
                0x1D => _hiRes,
                0x1E => _altCharSet,
                0x1F => _col80,
                _ => false,
            };
            return (byte)((bit7 ? 0x80 : 0x00) | (Keyboard != null ? Keyboard.KeyboardRegister & 0x7F : 0));
        }

        // ── $C000..$C00F: CONTROL WRITES ─────────────────────────────────────
        //
        // Most pairs are even=OFF, odd=ON. A few pairs swap the meaning.
        //
        private void ApplyC00xControl(uint reg)
        {
            // 80STORE, 80COL and ALTCHAR; the others are about memory only.
            if (reg <= 0x01 || reg >= 0x0C) DisplayChanging?.Invoke();
            switch (reg)
            {
                case 0x00: _store80 = false; break;      // 80STOREOFF
                case 0x01: _store80 = true; break;       // 80STOREON
                case 0x02: _auxRead = false; break;      // RAMRDOFF (main)
                case 0x03: _auxRead = true; break;       // RAMRDON (aux)
                case 0x04: _auxWrite = false; break;     // RAMWRTOFF (main)
                case 0x05: _auxWrite = true; break;      // RAMWRTON (aux)
                case 0x06: _intCxRom = false; break;     // CLRINTCXROM
                case 0x07: _intCxRom = true; break;      // SETINTCXROM
                case 0x08: _altZp = false; break;        // ALTZPOFF
                case 0x09: _altZp = true; break;         // ALTZPON
                case 0x0A: _slotC3Rom = false; break;    // CLRC3ROM (internal at $C300)
                case 0x0B: _slotC3Rom = true; break;     // SETC3ROM (peripheral at $C300)
                case 0x0C: _col80 = false; break;        // CLR80COL
                case 0x0D: _col80 = true; break;         // SET80COL
                case 0x0E: _altCharSet = false; break;   // CLRALTCHAR
                case 0x0F: _altCharSet = true; break;    // SETALTCHAR
            }
        }

        // ── $C050..$C057 video toggles + $C058..$C05F annunciators ───────────

        private void ToggleVideoAnnunciator(uint reg)
        {
            DisplayChanging?.Invoke();
            switch (reg)
            {
                case 0x50: _textMode = false; break;    // GRAPHICS
                case 0x51: _textMode = true; break;     // TEXT
                case 0x52: _mixedMode = false; break;   // FULL
                case 0x53: _mixedMode = true; break;    // MIXED
                case 0x54: _page2 = false; break;   // PAGE1
                case 0x55: _page2 = true; break;    // PAGE2
                case 0x56: _hiRes = false; break;       // LORES
                case 0x57: _hiRes = true; break;        // HIRES
                // $C058..$C05F — annunciators (game-I/O output pins on the DB-19
                // connector). AN0 works the video switch of a Videoterm. AN1 ($C05A-$C05B) has
                // no observable behaviour here. AN2 selects the J-Plus katakana glyph set.
                case 0x58: _an0 = false; break;
                case 0x59: _an0 = true; break;
                case 0x5C: _an2 = false; break;         // AN2 off (J-Plus: katakana)
                case 0x5D: _an2 = true; break;          // AN2 on  (J-Plus: Latin only)
                case 0x5E: SetAnnunciator3(on: false); break;
                case 0x5F: SetAnnunciator3(on: true); break;
            }
        }

        // One address pair, two switches: annunciator 3, or on a //e with IOUDIS on, DHIRES the other way round.
        private void SetAnnunciator3(bool on)
        {
            if (IIeMemoryManagement && _iouDis) _dhires = !on;
            else _an3 = on;
        }

        // $C07E "Read IOUDIS switch (1 = off)", $C07F "Read DHIRES switch (1 = on)", bit 7: Apple IIe
        // Technical Reference Manual, page 29.
        private byte ReadDoubleHighResSwitch(uint reg)
        {
            if (!IIeMemoryManagement || reg < 0x7E) return ByteOnTheBus();
            return WithBit7(reg == 0x7E ? !_iouDis : _dhires);
        }

        // ── $C080..$C08F: LANGUAGE CARD STATE MACHINE ────────────────────────
        //
        // The low nibble of the address drives three pieces of state:
        //   - bit 3 = 0 → bank 2 selected, = 1 → bank 1 selected (for $D000..$DFFF)
        //   - bits 0..1: decode to read/write enable:
        //       00 → READ RAM, WRITE disabled
        //       01 → READ ROM, WRITE enabled (needs two consecutive reads)
        //       10 → READ ROM, WRITE disabled
        //       11 → READ RAM, WRITE enabled (needs two consecutive reads)
        //
        // The "write-arm" latch: writes into LC RAM require TWO consecutive
        // reads (with bit 0 = 1) of an LC switch. Any write into $C080..$C08F
        // or read of an even-bit-0 register resets the latch. Once open, the RAM
        // stays open for writing until an even address is used (J. Sather,
        // "Understanding the Apple II", chapter 5).
        //
        private void ApplyLanguageCard(uint reg, bool isRead)
        {
            uint x = reg & 0x0F;

            // Bit 3 selects bank: bit 3 = 0 → bank 2, bit 3 = 1 → bank 1.
            _lcBank2 = (x & 0x08) == 0;

            // Bits 0..1 encode the read/write plan.
            uint rwBits = x & 0x03;
            switch (rwBits)
            {
                case 0x00:
                    _lcReadRam = true;
                    _lcWriteRam = false;
                    _lcPreWriteCount = 0;
                    break;
                case 0x01:
                    _lcReadRam = false;
                    CountOddAccess(isRead);
                    break;
                case 0x02:
                    _lcReadRam = false;
                    _lcWriteRam = false;
                    _lcPreWriteCount = 0;
                    break;
                case 0x03:
                    _lcReadRam = true;
                    CountOddAccess(isRead);
                    break;
            }
        }

        private void CountOddAccess(bool isRead)
        {
            _lcPreWriteCount = isRead ? _lcPreWriteCount + 1 : 0;
            if (_lcPreWriteCount >= 2) _lcWriteRam = true;
        }
    }
}
