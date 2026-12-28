//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Sources for this card (the plan is item 10, step 2 of src/docs/pcat386-boot-plan.md):
//
//  - The DSP program. "SB DSP Firmware, Disassembled", Eric Schlaepfer (TubeTime),
//    https://github.com/schlae/sb-firmware (commit a45580807f0aaec4469977e6b8a9d32f060319c9),
//    file sbv202.asm: the 8051 listing of Creative's DSP version 2.02, read from a real chip,
//    which assembles with as31 to the original machine code. Assembled 2026-11-12 and again
//    2026-11-16: 4096 bytes, CRC32 001AD348, SHA-1 b3a03c38395af16a1885e30c272bf8ac8c44f7b8,
//    MD5 e49590b0d13897cfa5cc8844533922f7. It is Creative's code and that repository carries no
//    licence ("provided purely for educational purposes"), so it is NOT part of this repository:
//    the card loads it through its ROM slot, and src/eng/scripts/build-sb-dsp-rom.ps1 builds the
//    file from the published listing on the user's own machine.
//  - The board around the 8051. "The Snark Barker - a SB 1.0 Clone", Eric Schlaepfer,
//    https://github.com/schlae/snark-barker (CC BY-SA 4.0): Sb202Spec.md (the DSP pin table and
//    how the 2.02 program uses each pin), SnarkBarker.pdf (the schematic) and
//    SnarkBarker.kicad_pcb (the board file, read for which pin goes to which net; the part
//    numbers U2-U30 below are its references). Its README says a real SB 2.0 DSP chip works in
//    it, and the sb-firmware README says the program is "meant for cards similar to the Snark
//    Barker". No schematic of Creative's own SB 2.0 board was found: the glue logic here is the
//    SB 1.0's as the clone draws it (Nuget/BUGS.md).
//  - The PC side of the card. Creative Technology, "Sound Blaster Series Hardware Programming
//    Guide", 1993-1996, chapter 2 (the DSP ports, reset, reading, writing, interrupts) and
//    appendix A (the SB 2.0 I/O address map). Copy read:
//    https://pdos.csail.mit.edu/6.1810/2004/readings/hardware/SoundBlaster.pdf
//  - The factory jumpers: 220h and IRQ 7, DMA 1 (Creative/Tandy faxback document 03162, quoted
//    in src/docs/architecture/isa-plugin-cards-design.md, "Typical cards").
//  - The 8051. Intel, "MCS-51 Microcontroller Family User's Manual", order number 272383-002,
//    February 1994. Copy read:
//    https://ftp.mirrorservice.org/sites/www.bitsavers.org/components/intel/8051/MCS-51_Users_Manual_Feb94.pdf
//  - The joystick port. Sound Blaster User Reference Manual (version 1.5), chapter 3: the port
//    "is identical to that on the standard PC Game Control Adaptor (or Game I/O port)"; "Disabling
//    the Sound Blaster joystick port can be done by removing the jumper JP1 on the card", "The
//    MIDI port is not affected by the removal of this jumper"; appendix B: "The Analog Joystick
//    port uses the standard joystick I/O addresses from 200H to 207H".
//  - The assembler used to rebuild the program image. as31, by Ken Stauffer, Martin Langer
//    and Paul Stoffregen, https://github.com/lhondareyte/as31 (BSD licence).
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Intel.DMA;
using RetroCore.SystemBus;
using RetroCore.Chips.Base;
using RetroCore.Buses.Isa;
using RetroCore.Buses.Isa.GamePort;
using RetroCore.Chips.Yamaha;
using RetroCore.CPU.MCS51;
using SystemBusType = RetroCore.SystemBus.SystemBus;

namespace RetroCore.Chips.Creative
{
    /// <summary>
    /// The Creative Sound Blaster 2.0: Creative's DSP program running on an Intel 8051, two
    /// one-byte mailboxes to the PC, an 8-bit DAC, an interrupt line, a DMA request line, and a
    /// YM3812 FM chip.
    /// </summary>
    /// <remarks>
    /// <para><b>The DSP.</b> An 80C51 at 12 MHz (crystal XTL1; Sb202Spec.md, "Sample rate timer")
    /// with the program in its 4 KB ROM; EA is tied high. One machine cycle is 12 crystal periods,
    /// so the card is clocked once a microsecond and runs the 8051 one machine cycle at a time.
    /// Sb202Spec.md calls the part an 80C51 ("the 80C51's external memory access circuitry").</para>
    /// <para><b>The 8051's pins</b> (Sb202Spec.md, pin table; board file, U13):</para>
    ///  - P1.0-P1.7: the DAC (<see cref="SoundBlaster20Dac"/>).
    ///  - P2.0: MUTE_EN, high mutes the DAC. P2.1-P2.4 are not connected (the internal pull-ups
    ///    hold them high). P2.5: MIC_COMP, the microphone comparator; not modeled, so a program
    ///    read of it throws. P2.6: DAV_PC. P2.7: DAV_DSP.
    ///  - P3.0 and P3.1: the serial port, MIDI in and out. Nothing is connected, so RXD idles high
    ///    and what the program sends goes nowhere.
    ///  - P3.2: IREQUEST#, P3.3: DSP_BUSY, P3.4: DMA_EN#, P3.5: DREQUEST, P3.6 and P3.7: WR and RD
    ///    of MOVX (<see cref="SoundBlaster20DspMailboxes"/>).
    /// <para><b>The glue logic</b> (board file nets; the gates are 74LS parts):</para>
    ///  - Reset: a write to base + 6h clocks data bit 0 into U26A; its output, ORed with the bus
    ///    RESET DRV (U30), is the 8051's RST pin. The bus reset also clears U26A.
    ///  - DAV_DSP (U22B): set while the PC writes base + Ch, or a DMA write cycle lands; cleared by
    ///    the 8051's MOVX read and by the end of a DSP reset (its clock is the rising edge of the
    ///    inverted reset, with D at 0).
    ///  - DAV_PC (U22A): set by the 8051's MOVX write; cleared by a PC read of base + Ah, a DMA
    ///    read cycle, and the end of a DSP reset.
    ///  - Base + Ch read: bit 7 is DSP_BUSY OR DAV_DSP (U30B, U21B). Base + Eh read: bit 7 is DAV_PC
    ///    (U21A). Bits 0-6 of both are not driven on the card.
    ///  - Interrupt (U26B): a rising edge of IREQUEST# sets it; a read of base + Eh or a DSP reset
    ///    clears it. Its output goes to the IRQ jumper (2, 3, 5 or 7).
    ///  - DMA request (U20A): a rising edge of DREQUEST sets it; the DMA acknowledge (DACK1 while
    ///    DMA_EN# is low) or a DSP reset clears it. It reaches DRQ1 only while DMA_EN# is low
    ///    (U21D is a three-state buffer).
    ///  - DMA cycles count only while DMA_EN# is low (U30A: DMAOUT = DACK1 and DMA_EN#). The
    ///    terminal count line of the bus is not connected.
    /// <para><b>The joystick port</b> (jumper JP1): the PC game port (<see cref="PcGamePort"/>),
    /// the same circuit and the same code as the IBM Game Control Adapter, at 200h to 207h. With
    /// JP1 off the card does not claim those ports. The manual says only that removing JP1 turns
    /// the port off, so the card here comes with JP1 on (Nuget/BUGS.md, row "Sound Blaster 2.0,
    /// the joystick port").</para>
    /// <para><b>The C/MS sockets</b> (base + 0h-3h in the User Reference Manual 1.5, appendix B;
    /// 0h, 1h, 4h and 5h on the clone's board) are empty as the card leaves the factory: the two
    /// chips were sold separately (manual sections 4.3 and 9.5). Nothing answers there, so a write
    /// goes nowhere and a read gives the undriven bus. Fitting the chips is not offered: the
    /// Philips SAA1099 is not built (Nuget/BUGS.md).</para>
    /// <para><b>Not built</b> (each fails loudly, Nuget/BUGS.md): a DSP reset pulse shorter than
    /// two machine cycles.</para>
    /// </remarks>
    // The factory jumpers are 220h and IRQ 7 (faxback 03162). Year 0: when the SB 2.0 came out
    // was not found in a Creative document.
    [IsaCard(Id = CardId, Name = "Sound Blaster 2.0", Maker = "Creative Labs",
        Model = "Sound Blaster 2.0", Year = 0, Width = IsaSlotWidth.Bits8,
        Description = "8-bit sound card: Creative's DSP 2.02 program on an 8051 with an 8-bit DAC, DMA channel 1, and a YM3812 FM chip at 2x8h and 388h.")]
    [IsaJumper(IoJumper, "I/O base", Choices = "220|240", Default = "220", Hex = true,
        Labels = "220=220h-22Fh (factory setting)|240=240h-24Fh")]
    [IsaJumper(IrqJumper, "Interrupt", Choices = "2|3|5|7", Default = "7",
        Labels = "2=IRQ 2, which is IRQ 9 on an AT|3=IRQ 3 (COM2 uses it)|5=IRQ 5|7=IRQ 7 (factory setting)")]
    [IsaJumper(JoystickJumper, "Joystick port (JP1)", Choices = "on|off", Default = "on",
        Labels = "on=JP1 fitted: the joystick port answers at 200h-207h|off=JP1 removed: no joystick port (the MIDI port still works)")]
    [IsaCardRom(DspRomSlot, Files = new[] { DspRomFile }, Sizes = new[] { DspRomSize }, Md5 = new[] { DspRomMd5 },
        Required = true,
        Description = "Creative's DSP program, version 2.02 (4 KB), built from the published listing sbv202.asm with src/eng/scripts/build-sb-dsp-rom.ps1",
        ShortName = "DSP program", BuildCommand = "pwsh src/eng/scripts/build-sb-dsp-rom.ps1")]
    public sealed class SoundBlaster20 : IIsaCard, IWakeableDevice, IDmaPeripheral, IMidiPort, IAudioInputPort
    {
        // ── Fields ──

        private readonly byte[] _rom = new byte[DspRomSize];
        private readonly SystemBusType _dspBus;
        private readonly Mcs51Cpu _dsp;
        private readonly SoundBlaster20Dac _dac = new SoundBlaster20Dac();
        private readonly YM3812 _fm;

        // The joystick port (the PC game port), and its bus device while the card is fitted with
        // JP1 on.
        private readonly PcGamePort _gamePort;
        private PcGamePortDevice? _gamePortDevice;

        // The slot while the card is fitted; the IRQ line its jumper selects; its two port windows.
        private IIsaSlot? _slot;
        private int _irq;
        private SoundBlaster20Ports? _basePorts;
        private SoundBlaster20Ports? _highPorts;

        // The two mailbox latches (U18 towards the DSP, U19 towards the PC) and the flip-flops.
        private byte _toDsp;
        private byte _toPc;
        private bool _davDsp;
        private bool _davPc;
        private bool _irqLatch;
        private bool _drqLatch;

        // What the card drives on its IRQ and DRQ1 pins now (the slot is told on each change).
        private bool _irqLine;
        private bool _drqLine;

        // The reset latch (U26A) and how many machine cycles the 8051's RST pin has been high.
        private bool _resetLatch;
        private int _resetCycles;

        // Machine cycles left of the instruction the 8051 started (it runs a whole instruction at
        // once, then waits out the rest of its cycles).
        private int _cycleDebt;

        // Machine cycles the card sleeps at most: 0.1 ms.
        private const int LongestSleep = 100;

        // The scheduler's call that brings the card up to date after a sleep (ClocksUntilWork).
        private DeviceWake? _wake;

        // The P3 pins at the last port change, for the IREQUEST# and DREQUEST edges.
        private byte _p3Pins = 0xFF;

        // The level at the microphone comparator's input, as a fraction of the DAC's full scale.
        private float _microphoneLevel;

        // The recorded sound that feeds the microphone input (null: nothing plugged in), and how
        // far the machine's time has gone towards its next sample, in sample-rate units per
        // machine cycle (a sample is due each time it reaches one million, a machine cycle being
        // one microsecond).
        private IAudioInputSource? _audioInput;
        private long _audioInputPhase;

        // MIDI in: the bytes waiting to be sent onto RXD, the frame being sent (start bit, eight
        // data bits from bit 0, stop bit; 0 when idle), the bit of it on the line now, and the
        // machine cycles left of that bit.
        private readonly Queue<byte> _midiInQueue = new Queue<byte>();
        private int _midiInFrame;
        private int _midiInBit;
        private int _midiInCycles;

        // ── Constants ──

        /// <summary>
        /// The card's id in card lists and ROM slot names.
        /// </summary>
        public const string CardId = "sb20";

        /// <summary>
        /// The name of the I/O base jumper.
        /// </summary>
        public const string IoJumper = "io";

        /// <summary>
        /// The name of the interrupt jumper.
        /// </summary>
        public const string IrqJumper = "irq";

        /// <summary>
        /// The name of the joystick port jumper, JP1.
        /// </summary>
        public const string JoystickJumper = "joystick";

        /// <summary>
        /// The first port of the joystick port (appendix B: 200h to 207h).
        /// </summary>
        public const uint JoystickFirstPort = 0x200;

        /// <summary>
        /// The last port of the joystick port.
        /// </summary>
        public const uint JoystickLastPort = 0x207;

        /// <summary>
        /// The DMA channel: the card is wired to DRQ1 and DACK1 only (board file, J1 pins B17 and B18).
        /// </summary>
        public const int DmaChannel = 1;

        /// <summary>
        /// The second window of ports the board decodes (U17), which holds the FM chip at 388h and 389h.
        /// </summary>
        public const uint HighWindowBase = 0x380;

        /// <summary>
        /// The name of the DSP program's ROM slot on the card; the machine looks it up as
        /// <c>sb20.dsp</c>.
        /// </summary>
        public const string DspRomSlot = "dsp";

        /// <summary>
        /// The file the ROM slot looks for: what as31 makes from sbv202.asm.
        /// </summary>
        public const string DspRomFile = "sbv202.bin";

        /// <summary>
        /// The 8051's crystal (board file, XTL1 "12MHz"; Sb202Spec.md, "Sample rate timer").
        /// </summary>
        public const int DspCrystalHz = 12_000_000;

        /// <summary>
        /// How often the card is clocked: once per 8051 machine cycle.
        /// </summary>
        public const double DspMachineCycleHz = DspCrystalHz / (double)Mcs51Cpu.OscillatorPeriodsPerMachineCycle;

        /// <summary>
        /// The size of the DSP's program ROM.
        /// </summary>
        public const int DspRomSize = 4096;

        /// <summary>
        /// The CRC32 of the DSP 2.02 program assembled from sbv202.asm.
        /// </summary>
        public const uint DspRomCrc32 = 0x001AD348;

        /// <summary>
        /// The MD5 of the DSP 2.02 program assembled from sbv202.asm.
        /// </summary>
        public const string DspRomMd5 = "e49590b0d13897cfa5cc8844533922f7";

        /// <summary>
        /// The FM chip's master clock: the bus oscillator, 14.31818 MHz, divided by four by U23
        /// (board file: CLK_14M318 to CLK_7M159 to CLK_3M579, the YM3812's clock pin).
        /// </summary>
        public const int FmMasterClockHz = 3_579_545;

        // The machine cycles RST must stay high for a reset (MCS-51 User's Manual, page 3-26:
        // "holding the RST pin high for at least two machine cycles").
        private const int ResetMachineCycles = 2;

        // Port 2 and port 3 pins.
        private const byte P2MuteEnable = 0x01;
        private const byte P2MicComparator = 0x20;
        private const byte P2DavPc = 0x40;
        private const byte P2DavDsp = 0x80;
        private const byte P3Irequest = 0x04;
        private const byte P3DspBusy = 0x08;
        private const byte P3DmaEnableLow = 0x10;
        private const byte P3Drequest = 0x20;

        // Bits 0-6 of the two status ports, and every bit of a port nothing answers on: no chip
        // drives the card's data lines then, and the 74LS245 bus buffer (U2) passes its open
        // inputs as ones. That an open LS-TTL input reads high is the usual TTL behaviour, not
        // read from a page (NOT VERIFIED; Nuget/BUGS.md).
        private const byte UndrivenBits = 0x7F;

        // P3.0 is RXD, the MIDI input.
        private const byte P3Rxd = 0x01;

        // A MIDI bit lasts 32 microseconds: the MIDI 1.0 rate of 31.25 kbaud, which is also what
        // the DSP program sets its serial port to (timer 1 reload FEh with SMOD set, sbv202.asm
        // lines 866-869). One machine cycle is one microsecond.
        private const int MidiBitMachineCycles = 32;

        // Machine cycles in a second: the 12 MHz crystal over 12 oscillator periods a cycle.
        private const long MachineCyclesPerSecond = 1_000_000;

        // ── Events ──

        /// <summary>
        /// Raised when the DSP's serial port has sent a byte on MIDI OUT (P3.1), at the machine
        /// cycle the 8051 sets TI for it.
        /// </summary>
        public event MidiByteHandler? MidiByteSent;

        // ── Constructors ──

        /// <summary>
        /// Builds the card with an empty DSP ROM; <see cref="Install"/> gives it the program.
        /// </summary>
        public SoundBlaster20()
        {
            // The joystick port measures its one-shots on the machine's time, which the slot gives
            // while the card is fitted.
            _gamePort = new PcGamePort(SlotNanoseconds);
            Array.Fill(_rom, (byte)0xFF);
            _dspBus = new MachineBuilder()
                .Memory()
                .Space(Mcs51Cpu.CodeSpace, "CODE").Rom(0x0000, DspRomSize - 1, _rom, "DSP mask ROM")
                .Device(new SoundBlaster20ExternalProgram(), "DSP external program space")
                .Space(Mcs51Cpu.ExternalDataSpace, "XDATA").Device(new SoundBlaster20DspMailboxes(this), "DSP mailboxes")
                .Build();
            _dsp = new Mcs51Cpu(_dspBus, Mcs51Variant.I80C51);
            _dsp.PortLatchChanged += OnDspPortLatchChanged;
            _dsp.SerialTransmitted += OnDspSerialTransmitted;
            _fm = new YM3812("Sound Blaster 2.0 YM3812", FmMasterClockHz);
            PowerOn();
        }

        // ── Properties ──

        /// <summary>
        /// Gets the DSP's 8051.
        /// </summary>
        public Mcs51Cpu Dsp => _dsp;

        /// <summary>
        /// Gets the DAC, the card's digitized sound output.
        /// </summary>
        public SoundBlaster20Dac Dac => _dac;

        /// <summary>
        /// Gets the FM chip.
        /// </summary>
        public YM3812 Fm => _fm;

        /// <summary>
        /// Gets the joystick port (the PC game port), whether or not JP1 is fitted.
        /// </summary>
        public PcGamePort GamePort => _gamePort;

        /// <summary>
        /// Gets whether the card is fitted with its joystick port on (JP1 fitted).
        /// </summary>
        public bool GamePortFitted => _gamePortDevice != null;

        /// <summary>
        /// Gets whether the card is in a slot.
        /// </summary>
        public bool Fitted => _slot != null;

        /// <summary>
        /// Gets whether the card drives its interrupt line now.
        /// </summary>
        public bool InterruptAsserted => _irqLine;

        /// <summary>
        /// Gets whether the card asks for a DMA transfer on channel 1 now.
        /// </summary>
        public bool DmaRequested => _drqLine;

        /// <summary>
        /// Gets whether the 8051 is held in reset.
        /// </summary>
        public bool DspInReset => _resetLatch;

        /// <summary>
        /// Gets the byte in the latch towards the DSP (what the PC or a DMA cycle wrote last).
        /// </summary>
        public byte ToDspLatch => _toDsp;

        /// <summary>
        /// Gets or sets the level of the recorded sound at the microphone comparator's input, as
        /// a fraction of the DAC's full scale (-1 to +1, 0 is silence).
        /// </summary>
        /// <remarks>
        /// The host sets it as the sound it records changes. The microphone amplifier with its
        /// automatic gain control (User Reference Manual 1.5, section 9.2) is not modeled, so this
        /// is the level after it (Nuget/BUGS.md, "Sound Blaster 2.0, recording").
        /// </remarks>
        public float MicrophoneLevel
        {
            get => _microphoneLevel;
            set
            {
                _wake?.Invoke();
                _microphoneLevel = value;
                UpdatePort2Inputs();
            }
        }

        /// <summary>
        /// Gets how many MIDI IN bytes are still waiting to be sent onto the DSP's RXD pin,
        /// counting the one being sent.
        /// </summary>
        public int MidiInPending => _midiInQueue.Count + (_midiInFrame != 0 ? 1 : 0);

        /// <inheritdoc/>
        public string MidiPortName => "Sound Blaster 2.0 MIDI";

        /// <inheritdoc/>
        public string AudioInputName => "Sound Blaster 2.0 microphone";

        /// <inheritdoc/>
        /// <remarks>
        /// The card takes one sample each time the machine's time has gone one sample period of the
        /// source on, and puts it on the microphone comparator's input
        /// (<see cref="MicrophoneLevel"/>). When the source has no sample waiting the level stays
        /// where it was. Setting a new source (or null) starts the count again; null leaves the
        /// level where it was, as <see cref="MicrophoneLevel"/> may also be set by hand.
        /// </remarks>
        public IAudioInputSource? AudioInput
        {
            get => _audioInput;
            set
            {
                _audioInput = value;
                _audioInputPhase = 0;
            }
        }

        // DSP_BUSY (P3.3) as the gate U30B sees it.
        private bool DspBusy => (_dsp.GetPortPins(3) & P3DspBusy) != 0;

        // DMA_EN# (P3.4) low: the card answers DMA cycles and drives DRQ1.
        private bool DmaEnabled => (_dsp.GetPortPins(3) & P3DmaEnableLow) == 0;

        // ── Public methods ──

        /// <summary>
        /// Gets the I/O base a jumper setting selects.
        /// </summary>
        /// <param name="settings">
        /// The card's jumper values.
        /// </param>
        /// <returns>
        /// The first of the 16 ports.
        /// </returns>
        public static uint BasePort(IsaJumperSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            return (uint)settings.GetNumber(IoJumper);
        }

        /// <summary>
        /// Gets the interrupt line a jumper setting selects, named by its pin on the slot (2 is the
        /// pin the AT routes to IRQ 9).
        /// </summary>
        /// <param name="settings">
        /// The card's jumper values.
        /// </param>
        /// <returns>
        /// The line: 2, 3, 5 or 7.
        /// </returns>
        public static int IrqLine(IsaJumperSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            return settings.GetNumber(IrqJumper);
        }

        /// <inheritdoc/>
        public IsaResources GetResources(IsaJumperSettings settings)
        {
            uint basePort = BasePort(settings);
            IsaResources resources = new IsaResources()
                .AddPorts(basePort, basePort + SoundBlaster20Ports.PortCount - 1)
                .AddPorts(HighWindowBase, HighWindowBase + SoundBlaster20Ports.PortCount - 1)
                .AddIrq(IrqLine(settings))
                .AddDma(DmaChannel);
            if (JoystickPortOn(settings))
            {
                resources.AddPorts(JoystickFirstPort, JoystickLastPort);
            }
            return resources;
        }

        /// <summary>
        /// Gets whether a jumper setting has the joystick port on (JP1 fitted).
        /// </summary>
        /// <param name="settings">
        /// The card's jumper values.
        /// </param>
        /// <returns>
        /// True when JP1 is fitted.
        /// </returns>
        public static bool JoystickPortOn(IsaJumperSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            return string.Equals(settings.Get(JoystickJumper), "on", StringComparison.OrdinalIgnoreCase);
        }

        /// <inheritdoc/>
        public IReadOnlyList<IsaSerialPort> GetSerialPorts(IsaJumperSettings settings)
        {
            return Array.Empty<IsaSerialPort>();
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Loads the DSP program from <paramref name="roms"/>, puts both port windows on the bus,
        /// the card on DMA channel 1, the card's clock at one call per 8051 machine cycle, the FM
        /// chip at one call per sample period, and the DAC and the FM chip in the mixer.
        /// </remarks>
        /// <exception cref="InvalidOperationException">
        /// When <paramref name="roms"/> has no DSP program or it is not 4096 bytes.
        /// </exception>
        public void Install(IIsaSlot slot, IsaJumperSettings settings, IsaCardRoms roms)
        {
            if (slot == null) throw new ArgumentNullException(nameof(slot));
            if (roms == null) throw new ArgumentNullException(nameof(roms));
            if (!roms.TryGet(DspRomSlot, out byte[]? image) || image == null)
            {
                throw new InvalidOperationException("The Sound Blaster 2.0 has no DSP program: the file " + DspRomFile
                    + " (ROM " + IsaCardRoms.SlotName(CardId, DspRomSlot) + ") was not found.");
            }
            if (image.Length != DspRomSize)
            {
                throw new InvalidOperationException("The Sound Blaster 2.0's DSP program must be " + DspRomSize + " bytes, not "
                    + image.Length + ".");
            }
            bool joystick = JoystickPortOn(settings);
            Array.Copy(image, _rom, DspRomSize);
            uint basePort = BasePort(settings);
            _irq = IrqLine(settings);
            _basePorts = new SoundBlaster20Ports(this, basePort, "Sound Blaster 2.0 at " + basePort.ToString("X3") + "h");
            _highPorts = new SoundBlaster20Ports(this, HighWindowBase, "Sound Blaster 2.0 at 380h");
            _slot = slot;
            slot.MapIo(_basePorts);
            slot.MapIo(_highPorts);
            if (joystick)
            {
                _gamePortDevice = new PcGamePortDevice(_gamePort, JoystickFirstPort, JoystickLastPort,
                    "Sound Blaster 2.0 joystick port in slot " + slot.Number);
                slot.MapIo(_gamePortDevice);
            }
            slot.AttachDma(DmaChannel, this);
            slot.Clock(this, DspMachineCycleHz, "Sound Blaster 2.0 DSP");
            slot.Clock(_fm, FmMasterClockHz / (double)YM3812.MasterClocksPerSample, "Sound Blaster 2.0 YM3812");
            slot.AddSound(_dac);
            slot.AddSound(_fm);
            // The card goes in with the power off: the 8051 starts the program from its reset.
            PowerOn();
        }

        /// <inheritdoc/>
        public void Uninstall()
        {
            _slot = null;
            _basePorts = null;
            _highPorts = null;
            _gamePortDevice = null;
            _irqLine = false;
            _drqLine = false;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// RESET DRV reaches the 8051's RST pin (through U30), clears the reset latch U26A, and
        /// is the YM3812's IC pin (through U29). The bus reset lasts far longer than two machine
        /// cycles, so the 8051 is reset at once.
        /// </remarks>
        public void Reset()
        {
            _wake?.Invoke();
            PowerOn();
        }

        /// <summary>
        /// One machine cycle of the 8051: 1 microsecond.
        /// </summary>
        /// <param name="tick">
        /// The scheduler's tick.
        /// </param>
        /// <exception cref="Mcs51NotModeledException">
        /// When the DSP program reaches something the 8051 core does not model.
        /// </exception>
        /// <exception cref="SoundBlaster20NotModeledException">
        /// When the DSP program reaches something the board model does not have.
        /// </exception>
        public void Clock(in SchedulerTick tick)
        {
            if (tick.Clocks > 1) PassCycles((int)tick.Clocks - 1);
            if (_resetLatch)
            {
                // RST is sampled once every machine cycle; the reset is done after two (page 3-26).
                if (_resetCycles < ResetMachineCycles)
                {
                    _resetCycles++;
                    if (_resetCycles == ResetMachineCycles)
                    {
                        ResetDsp();
                    }
                }
            }
            else if (_cycleDebt > 0)
            {
                _cycleDebt--;
            }
            else
            {
                int used = _dsp.ExecuteOne();
                _cycleDebt = used > 0 ? used - 1 : 0;
            }
            HoldDac(1);
            ClockMidiIn();
            ClockAudioInput();
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz) => _wake = wake;

        /// <summary>
        /// How many of the next machine cycles the 8051 does nothing in, with the DAC holding its level: the
        /// rest of the instruction it has begun, the loop in which it waits for a pin, or its reset.
        /// </summary>
        /// <remarks>
        /// The answer stops before the cycle that hands the mixer a sample, so every sample goes out at its
        /// own time. Everything the PC and the DMA controller do that the 8051 can see at its pins, and a
        /// reset, wakes the card first. A MIDI byte, recorded sound or a mixer that is switched on comes from
        /// the host, at no exact time: the card stays awake while one of the first two comes in, and finds a
        /// new one at the end of its sleep, <see cref="LongestSleep"/> cycles later at most.
        /// </remarks>
        /// <returns>
        /// The machine cycles to skip.
        /// </returns>
        public long ClocksUntilWork()
        {
            if (_midiInFrame != 0 || _midiInQueue.Count != 0 || _audioInput != null) return 0;
            int waiting = _cycleDebt + _dsp.WaitCycles();
            if (_resetLatch) waiting = _resetCycles < ResetMachineCycles ? 0 : LongestSleep;
            return Math.Min(Math.Min(waiting, LongestSleep), _dac.CyclesToSample - 1);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A DMA read cycle (device to memory, the card recording): with DMA_EN# low it opens the
        /// latch towards the PC and clears DAV_PC and the DMA request, as a PC read of base + Ah
        /// does. With DMA_EN# high the card does not see the cycle and nothing drives the bus.
        /// </remarks>
        public byte DmaRead()
        {
            if (!DmaEnabled)
            {
                return 0xFF;
            }
            _wake?.Invoke();
            _drqLatch = false;
            SetDavPc(false);
            UpdateDmaRequest();
            return _toPc;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A DMA write cycle (memory to device, the card playing): with DMA_EN# low the byte goes
        /// into the latch towards the DSP, DAV_DSP is set and the DMA request is cleared, as a PC
        /// write of base + Ch does. With DMA_EN# high the card does not see the cycle.
        /// </remarks>
        public void DmaWrite(byte value)
        {
            if (!DmaEnabled)
            {
                return;
            }
            _wake?.Invoke();
            _toDsp = value;
            _drqLatch = false;
            SetDavDsp(true);
            UpdateDmaRequest();
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The bus's terminal count line is not connected on the board (board file, J1 pin B27),
        /// so the end of the count changes nothing; the DSP program counts the bytes itself.
        /// </remarks>
        public void TerminalCount()
        {
        }

        /// <summary>
        /// A byte arriving on MIDI IN: it is sent onto the DSP's RXD pin (P3.0) as a serial frame
        /// at 31.25 kbaud (a start bit, eight data bits from bit 0, a stop bit), after any bytes
        /// still waiting.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void MidiIn(byte value)
        {
            _midiInQueue.Enqueue(value);
        }

        // ── Internal methods ──

        /// <summary>
        /// A PC read of one of the card's ports.
        /// </summary>
        /// <param name="offset">
        /// The port's offset in its window, 0 to 15.
        /// </param>
        /// <param name="peek">
        /// True to leave every side effect out (the debugger's view).
        /// </param>
        /// <returns>
        /// The byte on the bus.
        /// </returns>
        internal byte ReadPort(int offset, bool peek)
        {
            switch (offset)
            {
                case 0x8:
                    return _fm.ReadStatus();
                case 0xA:
                case 0xB:
                    if (!peek)
                    {
                        _wake?.Invoke();
                        SetDavPc(false);
                    }
                    return _toPc;
                case 0xC:
                case 0xD:
                    return (byte)(UndrivenBits | (DspBusy || _davDsp ? 0x80 : 0x00));
                case 0xE:
                case 0xF:
                    byte status = (byte)(UndrivenBits | (_davPc ? 0x80 : 0x00));
                    if (!peek)
                    {
                        _irqLatch = false;
                        UpdateInterrupt();
                    }
                    return status;
                default:
                    // 0h-5h: the C/MS music ports, write only even with the chips fitted
                    // (User Reference Manual 1.5, appendix B), and the two chip sockets are empty
                    // as the card leaves the factory (section 4.3 and 9.5: the chips are bought
                    // separately and "plug into the empty sockets"). 2h, 3h on the clone's board:
                    // decoder output 1 goes nowhere. 6h, 7h: the reset latch only listens
                    // to writes. 9h: what the YM3812 gives with A0 high is not in its manual (the
                    // same reading as the AdLib card's, Nuget/BUGS.md). Nothing drives the card's
                    // data lines, so the bus buffer passes all ones (see UndrivenBits).
                    return 0xFF;
            }
        }

        /// <summary>
        /// A PC write to one of the card's ports.
        /// </summary>
        /// <param name="offset">
        /// The port's offset in its window, 0 to 15.
        /// </param>
        /// <param name="value">
        /// The byte written.
        /// </param>
        /// <exception cref="SoundBlaster20NotModeledException">
        /// For a DSP reset pulse shorter than the 8051 needs.
        /// </exception>
        internal void WritePort(int offset, byte value)
        {
            switch (offset)
            {
                case 0x6:
                case 0x7:
                    SetResetLatch((value & 0x01) != 0);
                    return;
                case 0x8:
                case 0x9:
                    _fm.Write(offset == 0x9, value);
                    return;
                case 0xC:
                case 0xD:
                    _wake?.Invoke();
                    _toDsp = value;
                    SetDavDsp(true);
                    return;
                default:
                    // 0h-5h: the C/MS sockets are empty as the card leaves the factory (User
                    // Reference Manual 1.5, sections 4.3 and 9.5), so nothing takes the byte.
                    // 2h, 3h: nothing listens on the clone's board either. Ah, Bh, Eh, Fh: the gates there only act on a read
                    // (U27: ISA_RD and RD_DAV are ORed with RD#).
                    return;
            }
        }

        /// <summary>
        /// The 8051's MOVX read: the byte from the PC, and DAV_DSP goes low (U22 pin 13).
        /// </summary>
        /// <returns>
        /// The byte in the latch towards the DSP.
        /// </returns>
        internal byte DspReadsMailbox()
        {
            SetDavDsp(false);
            return _toDsp;
        }

        /// <summary>
        /// The 8051's MOVX write: the byte goes to the latch towards the PC and DAV_PC goes high
        /// (U22 pin 4).
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        internal void DspWritesMailbox(byte value)
        {
            _toPc = value;
            SetDavPc(true);
        }

        // ── Private methods ──

        // Power on, or RESET DRV: everything the bus reset reaches.
        private void PowerOn()
        {
            _resetLatch = false;
            _resetCycles = 0;
            _fm.Reset();
            _dac.Reset();
            ResetDsp();
            EndDspReset();
        }

        // The 8051's internal reset (page 3-26): SFRs to their reset values, port latches to FFh
        // (which raises DSP_BUSY and leaves IREQUEST# high), internal RAM kept. While RST is high
        // the interrupt and DMA request flip-flops are held clear (U26B and U20A clear inputs).
        private void ResetDsp()
        {
            _dsp.Reset();
            _cycleDebt = 0;
            _p3Pins = _dsp.GetPortPins(3);
            _irqLatch = false;
            _drqLatch = false;
            UpdateInterrupt();
            UpdateDmaRequest();
        }

        // RST goes low: the rising edge of the inverted reset clocks 0 into DAV_PC and DAV_DSP.
        private void EndDspReset()
        {
            SetDavPc(false);
            SetDavDsp(false);
        }

        // A write to the reset port: bit 0 into U26A.
        private void SetResetLatch(bool high)
        {
            if (high == _resetLatch)
            {
                return;
            }
            _wake?.Invoke();
            if (high)
            {
                _resetLatch = true;
                _resetCycles = 0;
                _irqLatch = false;
                _drqLatch = false;
                UpdateInterrupt();
                UpdateDmaRequest();
                return;
            }
            if (_resetCycles < ResetMachineCycles)
            {
                throw new SoundBlaster20NotModeledException("the DSP reset was held for " + _resetCycles
                    + " machine cycle(s); the 8051 needs two (MCS-51 User's Manual, page 3-26), and what a shorter pulse does is not known."
                    + " Creative's guide asks for 3 microseconds between writing 1 and 0 to the reset port.");
            }
            _resetLatch = false;
            EndDspReset();
        }

        // The 8051 wrote a port latch: follow the pins the board listens to.
        private void OnDspPortLatchChanged(int port, byte latch)
        {
            if (port == 1)
            {
                // The DAC moved: the microphone comparator follows it.
                UpdatePort2Inputs();
                return;
            }
            if (port != 3)
            {
                // P2.0 (mute) is read every machine cycle by Clock.
                return;
            }
            byte pins = _dsp.GetPortPins(3);
            byte rising = (byte)(pins & ~_p3Pins);
            _p3Pins = pins;
            // While RST is high the two flip-flops are held clear, whatever their clocks do.
            if (!_resetLatch)
            {
                if ((rising & P3Irequest) != 0)
                {
                    _irqLatch = true;
                }
                if ((rising & P3Drequest) != 0)
                {
                    _drqLatch = true;
                }
            }
            UpdateInterrupt();
            UpdateDmaRequest();
        }

        // The DSP's serial port sent a byte: it goes out on MIDI OUT.
        private void OnDspSerialTransmitted(byte data, bool ninthBit)
        {
            MidiByteSent?.Invoke(data);
        }

        // Machine cycles slept through (ClocksUntilWork).
        private void PassCycles(int cycles)
        {
            HoldDac(cycles);
            if (_resetLatch) return;
            _cycleDebt -= cycles;
            if (_cycleDebt < 0)
            {
                // Past the instruction the 8051 had begun: whole turns of its waiting loop, the last of
                // them perhaps only begun.
                int waited = -_cycleDebt;
                _cycleDebt = waited & 1;
                _dsp.Wait(waited + _cycleDebt);
            }
        }

        // The DAC holds the level on P1, or is muted by P2.0, for a number of machine cycles.
        private void HoldDac(int cycles)
        {
            _dac.Advance(_dsp.GetPortPins(1), (_dsp.GetPortPins(2) & P2MuteEnable) != 0, cycles);
        }

        // One machine cycle of the MIDI IN line: the bits of the waiting bytes onto RXD, each
        // held for 32 machine cycles; the line idles high.
        private void ClockMidiIn()
        {
            if (_midiInFrame == 0)
            {
                if (_midiInQueue.Count == 0)
                {
                    return;
                }
                // Start bit (0), the data bits, stop bit (1), read from bit 0 up.
                _midiInFrame = (_midiInQueue.Dequeue() << 1) | 0x200;
                _midiInBit = 0;
                _midiInCycles = MidiBitMachineCycles;
                SetRxd(false);
            }
            _midiInCycles--;
            if (_midiInCycles > 0)
            {
                return;
            }
            _midiInBit++;
            if (_midiInBit == 10)
            {
                _midiInFrame = 0;
                SetRxd(true);
                return;
            }
            _midiInCycles = MidiBitMachineCycles;
            SetRxd(((_midiInFrame >> _midiInBit) & 1) != 0);
        }

        // One machine cycle (one microsecond) of the recorded sound: when a sample period of the
        // source has gone by, its next sample goes onto the comparator's input.
        private void ClockAudioInput()
        {
            IAudioInputSource? source = _audioInput;
            if (source == null)
            {
                return;
            }
            _audioInputPhase += source.SampleRate;
            if (_audioInputPhase < MachineCyclesPerSecond)
            {
                return;
            }
            _audioInputPhase -= MachineCyclesPerSecond;
            if (source.TryRead(out float sample))
            {
                _microphoneLevel = sample;
                UpdatePort2Inputs();
            }
        }

        // The level the MIDI input drives on P3.0; nothing else on the board drives port 3.
        private void SetRxd(bool high)
        {
            _dsp.SetPortInput(3, high ? (byte)0xFF : (byte)(0xFF & ~P3Rxd));
        }

        // DAV_DSP changed: P2.7 follows it.
        private void SetDavDsp(bool value)
        {
            _davDsp = value;
            UpdatePort2Inputs();
        }

        // DAV_PC changed: P2.6 follows it.
        private void SetDavPc(bool value)
        {
            _davPc = value;
            UpdatePort2Inputs();
        }

        // What the board drives on P2: the two flags on P2.6 and P2.7, and the microphone
        // comparator on P2.5; P2.1-P2.4 left high.
        //
        // The comparator compares the DAC's output with the recorded sound. Its polarity is read
        // from the DSP program's successive approximation (sbv202.asm lines 171-210): with the
        // pin high the program clears the DAC bit it just tried, so the pin is high while the
        // DAC's output is above the input. The DAC's output is the same linear (code - 128) / 128
        // the DAC model gives the mixer. Equal levels read low. The comparator is taken as
        // settling at once: the program waits two NOPs between a DAC change and its read.
        private void UpdatePort2Inputs()
        {
            byte level = 0xFF;
            float dac = (_dsp.GetPortLatch(1) - 128) / 128f;
            if (!(dac > _microphoneLevel)) level = (byte)(level & ~P2MicComparator);
            if (!_davPc) level = (byte)(level & ~P2DavPc);
            if (!_davDsp) level = (byte)(level & ~P2DavDsp);
            _dsp.SetPortInput(2, level);
        }

        // The IRQ pin follows U26B while the card is fitted.
        private void UpdateInterrupt()
        {
            if (_irqLatch == _irqLine)
            {
                return;
            }
            _irqLine = _irqLatch;
            _slot?.SetIrq(_irq, _irqLine);
        }

        // DRQ1 is U20A's output through U21D, which only drives while DMA_EN# is low. The line is
        // recorded before the slot is told, because the PC/AT's 8237 may run the transfer (and
        // call DmaWrite, which clears the request) inside that call.
        private void UpdateDmaRequest()
        {
            bool line = _drqLatch && DmaEnabled;
            if (line == _drqLine)
            {
                return;
            }
            _drqLine = line;
            _slot?.SetDmaRequest(DmaChannel, line);
        }

        // The machine's time, from the slot the card is in; the joystick port is on the bus only
        // while the card is fitted, so nothing reads it otherwise.
        private long SlotNanoseconds()
        {
            IIsaSlot slot = _slot ?? throw new InvalidOperationException("The Sound Blaster 2.0's joystick port was used while the card is in no slot.");
            return slot.Nanoseconds();
        }
    }
}
