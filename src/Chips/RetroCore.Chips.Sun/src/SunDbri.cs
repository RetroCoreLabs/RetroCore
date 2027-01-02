//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;
using RetroCore.Common;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The DBRI as an SBus master reads one 32-bit word of system memory at a DVMA address.
    /// </summary>
    /// <param name="address">
    /// The DVMA address, a multiple of four.
    /// </param>
    /// <param name="value">
    /// The word, as the host stores a command or a descriptor.
    /// </param>
    /// <returns>
    /// False when the address does not translate or nothing answers.
    /// </returns>
    public delegate bool SunDbriDvmaReadWord(uint address, out uint value);

    /// <summary>
    /// The DBRI as an SBus master writes one 32-bit word of system memory at a DVMA address.
    /// </summary>
    /// <param name="address">
    /// The DVMA address, a multiple of four.
    /// </param>
    /// <param name="value">
    /// The word to store.
    /// </param>
    /// <returns>
    /// False when the address does not translate or nothing answers.
    /// </returns>
    public delegate bool SunDbriDvmaWriteWord(uint address, uint value);

    /// <summary>
    /// The DBRI's INTR* pin changed.
    /// </summary>
    /// <param name="asserted">
    /// True while the pin is driven low, that is, while an interrupt is waiting to be read from REG1.
    /// </param>
    public delegate void SunDbriInterrupt(bool asserted);

    /// <summary>
    /// The DBRI executed one command from its command queue (a debug hook).
    /// </summary>
    /// <param name="pointer">
    /// The DVMA address of the command's first word.
    /// </param>
    /// <param name="command">
    /// The command's first word.
    /// </param>
    /// <param name="operand1">
    /// The second word for JMP, IIQ, SDP, SSP and DTS (its input time-slot descriptor); 0 for the others.
    /// </param>
    /// <param name="operand2">
    /// The third word for DTS (its output time-slot descriptor); 0 for the others.
    /// </param>
    public delegate void SunDbriCommandTrace(uint pointer, uint command, uint operand1, uint operand2);

    /// <summary>
    /// The host wrote REG2, the parallel I/O register (a debug hook).
    /// </summary>
    /// <param name="value">
    /// The value written: the PIO enables in bits 7 to 4, the PIO bits in 3 to 0.
    /// </param>
    public delegate void SunDbriPioWrite(uint value);

    /// <summary>
    /// The DBRI (Dual Basic Rate ISDN Interface, T5900FC, Sun STP4000) SBus slave side: its ID
    /// code (FCode) and its host registers REG0 to REG3, REG8 and REG9, and the command queue
    /// commands WAIT, PAUSE, JMP, IIQ and REX with the interrupt queue.
    /// </summary>
    /// <remarks>
    /// <para><b>Source</b></para>
    /// The DBRI data sheet, transcribed by Brent Baccala (freesoft.org/Linux/DBRI, dbrispec.pdf):
    /// "Internal Registers" (pages 17 to 21) and "SBus Operation" (page 53). Page numbers below
    /// are from there.
    /// <para><b>Chip addresses</b></para>
    /// PA0 and PA1 do not reach the chip; PA2 to PA7 select a word (page 53). The ID code
    /// registers are at 0x00 to 0x3F and read only; REG0, REG1, REG2 and REG3 are at 0x40,
    /// 0x44, 0x48 and 0x4C; REG8 and REG9 at 0x60 and 0x64 (page 17). Where a board puts the
    /// two halves is the board's choice, so this chip is the register window (chip addresses
    /// 0x40 to 0xFF, REG0 at its base) and <see cref="IdCode"/> is the ID code window (chip
    /// addresses 0x00 to 0x3F).
    /// <para><b>ID code</b></para>
    /// 48 bytes of FCode at chip addresses 0 to 47, given on pages 17 and 53. Their FCode
    /// header says length 48, checksum 0x09EA, and the 40 bytes after the header add up to
    /// 0x09EA, so the transcription is whole. They read back until REG8 is written. A byte or
    /// half-word read gets a word acknowledge with the whole word on the bus (page 53).
    /// <para><b>Errors (page 53)</b></para>
    /// The chip answers with an error acknowledge to:
    ///  - a write that is not a whole word.
    ///  - a write to the ID code.
    ///  - an access to an empty location.
    ///  - any burst.
    /// What the host does with an error acknowledge is the host's business; this model throws.
    /// <para><b>Reset</b></para>
    /// A hardware reset, or R written as 1 in REG0, releases all time slots, clears all pipes
    /// and clears REG0 (except R and F), REG1, REG2 and REG3 (page 19). F is set by both resets
    /// (page 18), and so is G (page 18). R clears itself when the ID code is available, and
    /// slave access is inhibited until then (page 19): the access waits, so whatever the host
    /// reads next finds R clear. That wait is not timed here: the access completes at once.
    /// <para><b>Command queue (pages 20, 22 to 24)</b></para>
    /// Writing REG8, or setting P in REG0, runs the commands from the pointer in REG8, read from
    /// system memory through <see cref="DvmaReadWord"/>. REG8 shows the command being executed.
    /// Modelled commands:
    ///  - WAIT: clears P and stops.
    ///  - PAUSE: it serves the long pipes; they are served as their commands run, so it continues at once.
    ///  - JMP: the second word is the new command pointer.
    ///  - IIQ: the second word is the new interrupt queue pointer; NULL disables interrupts.
    ///  - REX: reports its value; a no-op when I is clear.
    ///  - SDP and CDP for a long pipe: see <see cref="SunDbriLongPipe"/>.
    ///  - SDP for a short pipe, DTS, SSP, CHI, NT, TE, CDEC and CDM: the chip stores what
    ///    the command carries (the TEST 7 read-back on page 35 shows it does). DTS also keeps the
    ///    time-slot lists linked through the previous pipe it names (page 29), and CHI with bit 15
    ///    reports the CHI status at once (CHIL, page 42).
    /// <para><b>The CHI serial engine</b></para>
    /// With C set in REG0 <see cref="Tick"/> runs one frame, at 8 kHz in CHI master mode and at the
    /// rate of the <see cref="ChiDevice"/> in slave mode: the output time slots go out on CHIDX, from
    /// short pipes sending fixed data and from long pipes, the device answers on CHIDR, and the input
    /// time slots come in, to long pipes and as FXDT interrupts of short pipes receiving fixed data.
    /// Serial to serial pipes and the TE and NT interfaces are not modelled. Listed in BUGS.md.
    /// <para><b>Interrupts of a command</b></para>
    /// Bit 27 (I) of any command makes a CMDI interrupt on channel 38, with the opcode in
    /// bits 19 to 16 of the interrupt field and bits 15 to 0 of the command in 15 to 0 (page 40).
    /// <para><b>Interrupt queue (pages 38, 39)</b></para>
    /// An interrupt word has 10 in bits 31 and 30, the channel in 29 to 24, the code in 23 to 20
    /// and the field in 19 to 0. A segment is 64 words: word 0 is the pointer to the next
    /// segment, words 1 to 63 take interrupts. After word 63 the chip reads word 0 and goes on
    /// at word 1 of that segment, and REG9 then holds the new segment. Each interrupt sets IR in
    /// REG1 and asserts INTR*; reading REG1 clears both (page 19). With a NULL queue pointer no
    /// word is written and INTR* stays high.
    /// <para><b>Timing: ASSUMPTION</b></para>
    /// The chip runs commands on its own; here the whole list runs inside the host's write to
    /// REG8 (or REG0). No document available here gives the delay, and the host sees the
    /// interrupt at the next instruction boundary either way. A list that does not reach a WAIT
    /// within <see cref="MaxCommandsPerRun"/> commands throws instead of looping for ever.
    /// <para><b>Not modelled, each failing loudly</b></para>
    /// Not modelled:
    ///  - CDP for a short pipe, TEST, and the reserved opcode 0xF
    ///    (page 22). Reaching one throws, naming the command and its address.
    ///  - the PIO pins: a REG2 read takes the PIO bits from the pins (page 20). A bit whose
    ///    enable is set reads what was written. A bit whose enable is clear reads what the
    ///    board puts on the pin, and no document available here gives that for the LX: it is an
    ///    ASSUMPTION (see BoardPioPins and the BUGS.md row), counted in UndrivenPioReads.
    ///  - REG3, the manufacturer test register (page 20): a non-zero write throws.
    ///  - reserved bits in REG0 and REG1, which "should be programmed to 0" (page 17): a
    ///    non-zero write throws, except in a REG0 write with R set, which the reset
    ///    clears whatever it was (page 19).
    ///  - the sanity timer and the TE, NT and CHI interfaces. The MLE, LBG and MBE bits of
    ///    REG1 are never set: every transfer here is a single word, and only its error acknowledge
    ///    is modelled (page 57: one retry, then MRR and D are set).
    ///  - the time a slave access waits after a reset (about 64 to 100 clocks, pages 19, 53).
    ///  - a byte or half-word write is found by the order of the byte writes: a write must
    ///    come as bytes 0, 1, 2, 3 of one word. Anything else throws, but a single byte write
    ///    at byte 0 is only found when the next access arrives.
    /// </remarks>
    [Chip(0,
        Name = "DBRI",
        Description = "Dual Basic Rate ISDN Interface: ID code (FCode) and host registers REG0-REG3, REG8, REG9",
        Manufacturer = "AT&T",
        PartNumber = "T5900FC")]
    [ChipRegisterMap(typeof(SunDbriRegister), RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
    public sealed class SunDbri : ChipBase, IMemoryDevice, IWakeableDevice, ISunDbriPipeHost
    {
        private readonly SunDbriIdCode _idCode;

        private uint _registerBase;
        private ushort _memoryType;

        private uint _reg0;
        private uint _reg1;
        private uint _reg2;
        private uint _reg3;
        private uint _reg8;
        private uint _reg9;

        // The next free interrupt word in the current segment, 1 to 63; 64 means the segment is full.
        private uint _interruptIndex = 1;
        private bool _interruptLine;

        // What the serial controller stores from SDP, SSP, DTS, CHI, NT, TE, CDEC and CDM (the
        // TEST 7 read-back on page 35 lists CDM, TE, NT, CHI and CDEC). Pipes 16 to 31 are the
        // short pipes, indexed here from 0; time-slot descriptors are indexed by pipe 0 to 31.
        private readonly uint[] _sdp = new uint[16];
        private readonly uint[] _sdpPointer = new uint[16];
        private readonly bool[] _sdpValid = new bool[16];
        private readonly uint[] _sspData = new uint[16];
        private readonly uint[] _tsdIn = new uint[32];
        private readonly uint[] _tsdOut = new uint[32];
        private readonly uint[] _tsdInPrevious = new uint[32];
        private readonly uint[] _tsdOutPrevious = new uint[32];
        private readonly bool[] _tsdInValid = new bool[32];
        private readonly bool[] _tsdOutValid = new bool[32];
        private uint _chi;
        private uint _nt;
        private uint _te;
        private uint _cdec;
        private uint _cdm;

        // Pipes 0 to 15.
        private readonly SunDbriLongPipe[] _longPipes = new SunDbriLongPipe[16];

        // The clock the machine drives the chip with, and how many of its clocks are left to the next
        // CHI frame. Whole frames are counted when nothing gives a rate, so a machine or test that calls
        // Tick itself gets one frame for each call.
        private double _clockHz = ChiFrameRateHz;
        private double _clocksToFrame = 1.0;

        // One bit for each long pipe whose mode has been reported as not modelled.
        private uint _reportedModes;

        // The CHI serial engine. Per short pipe that receives fixed data: the last value taken in,
        // the value before it, and whether one has been taken in since the pipe was set up; they
        // decide which values an FXDT interrupt reports (SDP bits 19 and 18, page 42).
        private readonly uint[] _fixedReceived = new uint[16];
        private readonly uint[] _fixedReported = new uint[16];
        private readonly bool[] _fixedHasValue = new bool[16];
        private readonly bool[] _fixedHasReport = new bool[16];
        private readonly byte[] _chidx = new byte[MaxChiBitsPerFrame];
        private readonly byte[] _chidr = new byte[MaxChiBitsPerFrame];

        // A host write arrives as bytes 0 to 3 of one word, in order.
        private uint _writeWord = uint.MaxValue;
        private uint _writeValue;
        private int _writeNext;

        // A host read of a word arrives as bytes 0 to 3; the word is read once, at byte 0, so a
        // read that clears bits clears them once and all four bytes come from the same value.
        private uint _readWord = uint.MaxValue;
        private uint _readValue;
        private int _readNext;

        /// <summary>
        /// The size of the register window: chip addresses 0x40 to 0xFF.
        /// </summary>
        public const uint RegisterWindowSize = 0xC0;

        /// <summary>
        /// The CHI frame rate in master mode: CHIFS is an 8 kHz output (Table 25, page 31).
        /// </summary>
        public const double ChiFrameRateHz = 8000.0;

        /// <summary>
        /// The clock a machine registers the chip with. It is the 24.576 MHz crystal of the codec the CHI
        /// is made for: the frames of every rate made from that crystal then fall on a whole clock. The
        /// chip sleeps from frame to frame.
        /// </summary>
        public const double SchedulerClockHz = 24_576_000.0;

        /// <summary>
        /// Interrupt channel of the CHI status (CHIL): channel 36 (page 38).
        /// </summary>
        public const uint ChannelChi = 36;

        /// <summary>
        /// Interrupt code FXDT: fixed data change (page 38).
        /// </summary>
        public const uint CodeFxdt = 0xA;

        /// <summary>
        /// Interrupt code CHIL: CHI status (page 42).
        /// </summary>
        public const uint CodeChil = 0xB;

        // The DPLL clock the CHI clock is counted from: 12.288 MHz (Table 6, page 16).
        private const int DpllHz = 12_288_000;

        // The most CHICK cycles in a 125 us frame: CHICM 3 gives 4.096 MHz, 512 cycles.
        private const int MaxChiBitsPerFrame = 512;

        // CDM bits (Table 29, page 37).
        private const uint CdmThi = 1u << 8;
        private const uint CdmRhi = 1u << 7;
        private const uint CdmXen = 1u << 1;
        private const uint CdmRen = 1u << 0;

        // CHI command bit 15: an immediate CHIL report of the CHI status (page 31).
        private const uint ChiImmediateReport = 1u << 15;

        // SDP mode 6, fixed data, in bits 15 to 13, and D, bit 12 (Table 18, page 26).
        private const uint SdpModeFixed = 6;
        private const uint SdpD = 1u << 12;

        // The CHI anchor pipe: both CHI time-slot lists start and end there (page 29).
        private const uint ChiAnchorPipe = 16;

        /// <summary>
        /// The size of the ID code window: chip addresses 0x00 to 0x3F.
        /// </summary>
        public const uint IdCodeWindowSize = 0x40;

        /// <summary>
        /// REG0 bit 15, P: command queue pointer valid; the chip runs commands from REG8.
        /// </summary>
        public const uint Reg0P = 1u << 15;

        /// <summary>
        /// REG0 bit 14, G: 4-word SBus bursts allowed. Set by a reset.
        /// </summary>
        public const uint Reg0G = 1u << 14;

        /// <summary>
        /// REG0 bit 13, S: 16-word SBus bursts allowed.
        /// </summary>
        public const uint Reg0S = 1u << 13;

        /// <summary>
        /// REG0 bit 12, E: 8-word SBus bursts allowed.
        /// </summary>
        public const uint Reg0E = 1u << 12;

        /// <summary>
        /// REG0 bit 7, X: sanity timer disabled.
        /// </summary>
        public const uint Reg0X = 1u << 7;

        /// <summary>
        /// REG0 bit 6, T: the TE interface may be activated.
        /// </summary>
        public const uint Reg0T = 1u << 6;

        /// <summary>
        /// REG0 bit 5, N: the NT interface may be activated.
        /// </summary>
        public const uint Reg0N = 1u << 5;

        /// <summary>
        /// REG0 bit 4, C: the CHI interface may be activated.
        /// </summary>
        public const uint Reg0C = 1u << 4;

        /// <summary>
        /// REG0 bit 3, F: force a sanity timer time-out. Set by a reset.
        /// </summary>
        public const uint Reg0F = 1u << 3;

        /// <summary>
        /// REG0 bit 2, D: master mode disabled.
        /// </summary>
        public const uint Reg0D = 1u << 2;

        /// <summary>
        /// REG0 bit 1, H: halt the long data pipes for analysis.
        /// </summary>
        public const uint Reg0H = 1u << 1;

        /// <summary>
        /// REG0 bit 0, R: soft reset.
        /// </summary>
        public const uint Reg0R = 1u << 0;

        /// <summary>
        /// REG1 bit 8, BO: byte order of the data buffers, 1 little endian.
        /// </summary>
        public const uint Reg1BO = 1u << 8;

        /// <summary>
        /// REG1 bits 4 to 0: MRR, MLE, LBG, MBE and IR, read only and cleared by a read.
        /// </summary>
        public const uint Reg1InterruptBits = 0x1Fu;

        /// <summary>
        /// REG1 bit 0, IR: an interrupt has occurred. Read only and cleared by a read.
        /// </summary>
        public const uint Reg1IR = 1u << 0;

        /// <summary>
        /// REG1 bit 4, MRR: multiple error acknowledges on the SBus. Read only and cleared by a read.
        /// </summary>
        public const uint Reg1MRR = 1u << 4;

        // The bits of REG0 and REG1 the host may write; the rest are reserved.
        private const uint Reg0Writable = Reg0P | Reg0G | Reg0S | Reg0E | Reg0X | Reg0T | Reg0N | Reg0C
                                        | Reg0F | Reg0D | Reg0H | Reg0R;
        // REG1's interrupt bits are read only: a write leaves them as they are, BO is written.
        private const uint Reg1Writable = Reg1BO | Reg1InterruptBits;

        // REG2: the PIO enables in bits 7 to 4, the PIO bits in 3 to 0 (page 20).
        private const uint Reg2Mask = 0xFFu;

        /// <summary>
        /// What the LX board puts on the PIO pins that are not driven: PIO2 high, the others low.
        /// </summary>
        /// <remarks>
        /// ASSUMPTION, chosen by Ronny on 2026-10-30; not from a Sun document. The LX carries the
        /// onboard CS4215 codec (the PROM probe prints "mmcodec") and no speakerbox, and the
        /// audio drivers treat PIO2 high as "onboard codec present" and PIO0 high as "speakerbox
        /// present". PIO1 (the codec reset line) and PIO3 (the codec data or control mode line)
        /// are outputs that the driver enables itself; their undriven level is assumed 0.
        /// </remarks>
        public const uint BoardPioPins = 0x4u;

        /// <summary>
        /// The most commands one run of the command queue may execute before it is called a loop.
        /// </summary>
        public const int MaxCommandsPerRun = 65536;

        /// <summary>
        /// Interrupt channel of the command and interrupt status (CMDI, LINT): channel 38.
        /// </summary>
        public const uint ChannelCommand = 38;

        /// <summary>
        /// Interrupt code CMDI: the first word of a command has been read.
        /// </summary>
        public const uint CodeCmdi = 0x6;

        // Command opcodes, bits 31 to 28 (Table 12).
        private const uint OpWait = 0x0;
        private const uint OpPause = 0x1;
        private const uint OpJmp = 0x2;
        private const uint OpIiq = 0x3;
        private const uint OpRex = 0x4;
        private const uint OpSdp = 0x5;
        private const uint OpCdp = 0x6;
        private const uint OpDts = 0x7;
        private const uint OpSsp = 0x8;
        private const uint OpChi = 0x9;
        private const uint OpNt = 0xA;
        private const uint OpTe = 0xB;
        private const uint OpCdec = 0xC;
        private const uint OpCdm = 0xE;

        // The bits each configuration command carries (Tables 25 to 29); the rest are reserved.
        private const uint ChiMask = 0x00FF_FFFFu;
        private const uint NtTeMask = 0x0003_FFFFu;
        private const uint CdecMask = 0x03FF_FFFFu;
        private const uint CdmMask = 0x1FFu;

        // Bit 27 of a command: report it with a CMDI interrupt.
        private const uint CommandI = 1u << 27;
        private const uint InterruptSegmentWords = 64;

        // The register offsets in this window (chip address minus 0x40).
        private const uint OffsetReg0 = 0x00;
        private const uint OffsetReg1 = 0x04;
        private const uint OffsetReg2 = 0x08;
        private const uint OffsetReg3 = 0x0C;
        private const uint OffsetReg8 = 0x20;
        private const uint OffsetReg9 = 0x24;

        /// <summary>
        /// The INTR* pin changed; the machine routes it to the SBus level of the slot.
        /// </summary>
        public event SunDbriInterrupt? OnInterrupt;

        /// <summary>
        /// Each command run from the command queue, with its operand words (debug hook).
        /// </summary>
        public event SunDbriCommandTrace? OnCommand;

        /// <summary>
        /// Each host write to REG2, the parallel I/O register (debug hook).
        /// </summary>
        public event SunDbriPioWrite? OnPioWrite;

        /// <summary>
        /// Reads a word of system memory as an SBus master; the machine wires it through the IOMMU.
        /// </summary>
        public SunDbriDvmaReadWord? DvmaReadWord;

        /// <summary>
        /// Writes a word of system memory as an SBus master; the machine wires it through the IOMMU.
        /// </summary>
        public SunDbriDvmaWriteWord? DvmaWriteWord;

        /// <summary>
        /// Builds the DBRI with its register window and its ID code window at the given addresses.
        /// </summary>
        /// <param name="registerBase">
        /// Where the board puts chip address 0x40 (REG0).
        /// </param>
        /// <param name="idCodeBase">
        /// Where the board puts chip address 0x00 (the first ID code byte).
        /// </param>
        /// <param name="name">
        /// The chip's name.
        /// </param>
        public SunDbri(uint registerBase, uint idCodeBase, string name = "DBRI")
        {
            Name = name;
            _registerBase = registerBase;
            _idCode = new SunDbriIdCode(idCodeBase, name + " ID code");
            for (int i = 0; i < _longPipes.Length; i++)
            {
                _longPipes[i] = new SunDbriLongPipe(this, (uint)i);
            }
            Reset();
        }

        /// <summary>
        /// The ID code window: the chip's 48 bytes of FCode and the empty words after them.
        /// </summary>
        public IMemoryDevice IdCode => _idCode;

        /// <summary>
        /// REG0, the status and control register.
        /// </summary>
        public uint Reg0 => _reg0;

        /// <summary>
        /// REG1, the mode and interrupt register.
        /// </summary>
        public uint Reg1 => _reg1;

        /// <summary>
        /// REG2, the parallel I/O register as written.
        /// </summary>
        public uint Reg2 => _reg2;

        /// <summary>
        /// REG8, the command queue pointer: the command being executed, or the WAIT that stopped it.
        /// </summary>
        public uint Reg8 => _reg8;

        /// <summary>
        /// REG9, the top of the current interrupt queue segment; 0 when interrupts are disabled.
        /// </summary>
        public uint Reg9 => _reg9;

        /// <summary>
        /// True while INTR* is driven low: an interrupt was written and REG1 has not been read.
        /// </summary>
        public bool InterruptPending => (_reg1 & Reg1IR) != 0;

        /// <summary>
        /// The CHI command bits as stored (bits 23 to 0).
        /// </summary>
        public uint Chi => _chi;

        /// <summary>
        /// The NT command control bits as stored (bits 17 to 0).
        /// </summary>
        public uint Nt => _nt;

        /// <summary>
        /// The TE command control bits as stored (bits 17 to 0).
        /// </summary>
        public uint Te => _te;

        /// <summary>
        /// The CDEC command bits as stored (bits 25 to 0).
        /// </summary>
        public uint Cdec => _cdec;

        /// <summary>
        /// The CDM command bits as stored (bits 8 to 0).
        /// </summary>
        public uint Cdm => _cdm;

        /// <summary>
        /// The data an SSP command gave a short pipe.
        /// </summary>
        /// <param name="pipe">
        /// The pipe, 16 to 31.
        /// </param>
        /// <returns>
        /// The data word, 0 until an SSP names the pipe.
        /// </returns>
        public uint GetShortPipeData(int pipe) => _sspData[pipe - 16];

        /// <summary>
        /// The SDP command word a short pipe was set up with, and whether one has been given.
        /// </summary>
        /// <param name="pipe">
        /// The pipe, 16 to 31.
        /// </param>
        /// <param name="descriptorPointer">
        /// The SDP's second word.
        /// </param>
        /// <returns>
        /// The command word, or 0 when no SDP named the pipe.
        /// </returns>
        public uint GetShortPipeSetup(int pipe, out uint descriptorPointer)
        {
            descriptorPointer = _sdpPointer[pipe - 16];
            return _sdpValid[pipe - 16] ? _sdp[pipe - 16] : 0u;
        }

        /// <summary>
        /// The time-slot descriptor a DTS command stored for a pipe.
        /// </summary>
        /// <param name="pipe">
        /// The pipe, 0 to 31.
        /// </param>
        /// <param name="input">
        /// True for the input side, false for the output side.
        /// </param>
        /// <param name="descriptor">
        /// The descriptor word, 0 when none is defined.
        /// </param>
        /// <returns>
        /// True when a time slot is defined for that pipe and direction.
        /// </returns>
        public bool TryGetTimeSlot(int pipe, bool input, out uint descriptor)
        {
            descriptor = input ? _tsdIn[pipe] : _tsdOut[pipe];
            return input ? _tsdInValid[pipe] : _tsdOutValid[pipe];
        }

        /// <summary>
        /// How many REG2 reads took a PIO bit from an undriven pin, which is the assumed board
        /// level in <see cref="BoardPioPins"/> and not a measured one.
        /// </summary>
        public long UndrivenPioReads { get; private set; }

        /// <summary>
        /// The level of the four PIO pins, bits 3 to 0: a pin with its enable set is driven by its
        /// PIO bit, any other is at the board level in <see cref="BoardPioPins"/> (page 20).
        /// </summary>
        public uint PioPins
        {
            get
            {
                uint enables = (_reg2 >> 4) & 0xFu;
                return (_reg2 & enables) | (BoardPioPins & ~enables & 0xFu);
            }
        }

        /// <summary>
        /// The device on the concentration highway (the codec on the LX), or null for none.
        /// </summary>
        public ISunChiDevice? ChiDevice { get; set; }

        /// <summary>
        /// How many CHI bit times a receive time slot read while nobody drove CHIDR. Such a bit
        /// reads 1, an ASSUMPTION (see <see cref="Tick"/>).
        /// </summary>
        public long UndrivenChiBitReads { get; private set; }

        /// <summary>
        /// How many CHI frames have run.
        /// </summary>
        public long ChiFrames { get; private set; }

        /// <inheritdoc/>
        public uint StartAddress => _registerBase;

        /// <inheritdoc/>
        public uint EndAddress => _registerBase + RegisterWindowSize - 1;

        /// <inheritdoc/>
        public uint Size => RegisterWindowSize;

        /// <inheritdoc/>
        public ushort MemoryType
        {
            get => _memoryType;
            set => _memoryType = value;
        }

        /// <summary>
        /// A hardware reset (RESET*): the same initialisation as a soft reset.
        /// </summary>
        public override void Reset()
        {
            SoftReset();
            _writeWord = uint.MaxValue;
            _writeNext = 0;
            _readWord = uint.MaxValue;
            _readNext = 0;
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address)
            => address >= _registerBase && address - _registerBase < RegisterWindowSize;

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            uint offset = address - _registerBase;
            uint word = offset & ~3u;
            int lane = (int)(offset & 3u);
            uint value;
            if (lane == _readNext && word == _readWord && lane != 0)
            {
                value = _readValue;
            }
            else
            {
                value = ReadRegister(word, peek: false);
                _readValue = value;
                _readWord = word;
            }
            _readNext = lane + 1;
            if (_readNext == 4)
            {
                _readWord = uint.MaxValue;
                _readNext = 0;
            }
            return (byte)(value >> ((3 - lane) * 8));
        }

        /// <inheritdoc/>
        public override byte PeekByte(uint address)
        {
            uint offset = address - _registerBase;
            uint value = ReadRegister(offset & ~3u, peek: true);
            return (byte)(value >> ((3 - (int)(offset & 3u)) * 8));
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            uint offset = address - _registerBase;
            uint word = offset & ~3u;
            int lane = (int)(offset & 3u);
            if (lane == 0)
            {
                if (_writeNext != 0)
                {
                    throw PartialWrite(_writeWord);
                }
                _writeWord = word;
                _writeValue = 0;
            }
            else if (word != _writeWord || lane != _writeNext)
            {
                throw PartialWrite(word);
            }
            _writeValue |= (uint)value << ((3 - lane) * 8);
            _writeNext = lane + 1;
            if (_writeNext == 4)
            {
                _writeNext = 0;
                _writeWord = uint.MaxValue;
                WriteRegister(word, _writeValue);
            }
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            // The wake is not used: a sleep is never longer than a frame, and nothing the host does
            // makes the next frame come sooner.
            _clockHz = clockHz;
            _clocksToFrame = clockHz / ChiFrameRateHz;
        }

        /// <inheritdoc/>
        public long ClocksUntilWork() => Math.Max(0L, (long)Math.Ceiling(_clocksToFrame) - 1);

        /// <inheritdoc/>
        public override void Clock(in SchedulerTick tick)
        {
            _clocksToFrame -= tick.Clocks;
            while (_clocksToFrame <= 0.0)
            {
                Tick();
                _clocksToFrame += _clockHz / FrameRateHz();
            }
        }

        /// <summary>
        /// One CHI frame (125 us in master mode): the output time slots go out on CHIDX, the CHI device answers on
        /// CHIDR, and the input time slots are taken in.
        /// </summary>
        /// <remarks>
        /// <para><b>When a frame runs</b></para>
        /// Only with C set in REG0 ("permit activation of the CHI interface", page 18) and the CHI
        /// in master mode (CHICM 3 or more, Table 25, page 31): the DBRI then makes CHICK and the
        /// 8 kHz CHIFS itself (<see cref="ChiFrameRateHz"/>). Slave
        /// mode (CHICM 0 or 1) takes CHICK and CHIFS from the CHI device: a frame runs when the
        /// device drives them (<see cref="ISunChiDevice.TryGetClock"/>), with the device's bit
        /// times per frame and at its rate, and nothing happens while it does not.
        /// <para><b>Bit times per frame</b></para>
        /// 12.288 MHz divided by CHICM, over 8 kHz: CHICM 6 gives 256. BPF + 1 is the number of
        /// CHICK pulses when that is fewer (page 31). BPF 0 is taken as the whole frame: an
        /// ASSUMPTION, against the letter of page 31, because the SunOS 4.1.4 audio driver programs
        /// CHICM 6 with BPF 0 and then places its transmit time slot at cycle 256, which only
        /// exists in a 256-cycle frame.
        /// <para><b>Output</b></para>
        /// With XEN set in CDM, each time slot of the CHI output list (from the anchor pipe 16, by
        /// the next-pipe fields) sends LEN bits of its pipe, low-order bit first ("Short pipes
        /// transmit LSB first", page 26), or the next bits of a long pipe in transparent mode. A
        /// short pipe must send fixed data (SDP mode 6, D set, the data from SSP); any other mode of
        /// one throws. A long pipe in an HDLC mode drives nothing, which is written to the log.
        /// <para><b>Input</b></para>
        /// With REN set in CDM, each time slot of the CHI input list takes LEN bits, the first bit
        /// received as the low-order bit (page 42), or gives them to a long pipe in transparent mode.
        /// A short pipe must receive fixed data (SDP mode 6, D clear): its value goes to the FXDT interrupt as SDP bits 19 and 18
        /// say (page 42). A bit time nobody drives reads 1, an ASSUMPTION: no document available
        /// here gives the CHIDR level, and the drivers treat a codec version read as 0xFF as "no
        /// codec", which is what a line pulled high gives. Each such bit counts in
        /// <see cref="UndrivenChiBitReads"/>.
        /// </remarks>
        public override void Tick()
        {
            if ((_reg0 & Reg0C) == 0)
            {
                return;
            }
            uint chicm = (_chi >> 16) & 0xFFu;
            int bits;
            if (chicm < 3)
            {
                // Slave mode: CHICK and CHIFS come from the CHI device (Table 25, page 31).
                if (ChiDevice == null || !ChiDevice.TryGetClock(out bits, out _))
                {
                    return;
                }
                if (bits > MaxChiBitsPerFrame)
                {
                    throw new NotSupportedException(
                        $"{Name}: the CHI device clocks {bits} bit times per frame; more than the {MaxChiBitsPerFrame} this model holds.");
                }
            }
            else
            {
                bits = DpllHz / (int)chicm / (int)ChiFrameRateHz;
                uint bpf = _chi & 0x7FFu;
                if (bpf != 0 && bpf + 1 < (uint)bits)
                {
                    bits = (int)bpf + 1;
                }
            }
            if ((_cdm & (CdmThi | CdmRhi)) != 0)
            {
                throw new NotSupportedException(
                    $"{Name}: CDM {_cdm:X3} swaps CHIDX and CHIDR (THI or RHI, page 37); not modelled.");
            }
            Span<byte> chidx = _chidx.AsSpan(0, bits);
            Span<byte> chidr = _chidr.AsSpan(0, bits);
            chidx.Fill(ISunChiDevice.Undriven);
            chidr.Fill(ISunChiDevice.Undriven);

            if ((_cdm & CdmXen) != 0)
            {
                DriveOutputSlots(chidx, bits);
            }
            ChiDevice?.ExchangeFrame(bits, chidx, chidr);
            if ((_cdm & CdmRen) != 0)
            {
                TakeInputSlots(chidr, bits);
            }
            ChiFrames++;
        }

        /// <summary>
        /// Moves the register window, for a machine that places the chip after building it.
        /// </summary>
        /// <param name="registerBase">
        /// Where the board puts chip address 0x40 (REG0).
        /// </param>
        public void SetRegisterBaseAddress(uint registerBase)
        {
            _registerBase = registerBase;
            OnAddressesChanged();
        }

        // The soft reset, R written as 1, and the work of a hardware reset (page 19). R is left
        // clear: it clears when the ID code is available, and slave access waits until then.
        private void SoftReset()
        {
            _reg0 = Reg0F | Reg0G;
            _reg1 = 0;
            _reg2 = 0;
            _reg3 = 0;
            // The command queue is not running and the interrupt queue is gone: "after reset the
            // DBRI does not initiate any I/O until REG8 is written" (page 20). That a reset also
            // clears REG8 and REG9 is not stated; an ASSUMPTION, the host sets both again.
            _reg8 = 0;
            _reg9 = 0;
            _interruptIndex = 1;
            SetInterruptLine(false);

            // "Releases all time slots, clears all pipes" (page 19). That the stored CHI, NT, TE,
            // CDEC and CDM bits clear too is not stated; an ASSUMPTION (the host sets them again).
            Array.Clear(_sdp);
            Array.Clear(_sdpPointer);
            Array.Clear(_sdpValid);
            Array.Clear(_sspData);
            Array.Clear(_tsdIn);
            Array.Clear(_tsdOut);
            Array.Clear(_tsdInPrevious);
            Array.Clear(_tsdOutPrevious);
            Array.Clear(_tsdInValid);
            Array.Clear(_tsdOutValid);
            _chi = 0;
            _nt = 0;
            _te = 0;
            _cdec = 0;
            _cdm = 0;
            for (int i = 0; i < _longPipes.Length; i++)
            {
                _longPipes[i].Reset();
            }
            Array.Clear(_fixedReceived);
            Array.Clear(_fixedReported);
            Array.Clear(_fixedHasValue);
            Array.Clear(_fixedHasReport);
        }

        // The rate of the CHI frames now. A slave without a clock has none: the DBRI then looks again
        // after the time of an 8 kHz frame.
        private double FrameRateHz()
        {
            if ((_reg0 & Reg0C) != 0 && ((_chi >> 16) & 0xFFu) < 3
                && ChiDevice != null && ChiDevice.TryGetClock(out _, out double rate))
            {
                return rate;
            }
            return ChiFrameRateHz;
        }

        // Sends each time slot of the CHI output list (pages 29, 30).
        private void DriveOutputSlots(Span<byte> chidx, int bits)
        {
            uint pipe = NextOutputPipe(ChiAnchorPipe);
            for (int guard = 0; pipe != ChiAnchorPipe; guard++)
            {
                if (guard == 32)
                {
                    throw new NotSupportedException($"{Name}: the CHI output time-slot list does not come back to the anchor pipe 16.");
                }
                uint tsd = _tsdOut[pipe];
                if (((tsd >> 10) & 7u) != 0)
                {
                    throw new NotSupportedException($"{Name}: CHI output time slot of pipe {pipe} has mode {(tsd >> 10) & 7u} (Table 23, page 29); only mode 0 is modelled.");
                }
                int length = (int)(tsd >> 24);
                int cycle = (int)((tsd >> 14) & 0x3FFu);
                // Transmit cycle n is the first bit time of the frame, cycle k (1 to n - 1) the k-th
                // (pages 10, 11). A slot must lie inside the frame: "Avoid defining time slots
                // which wrap around a frame boundary" (page 12); one that does not throws.
                int start = cycle == bits ? 0 : cycle;
                if (cycle < 1 || cycle > bits || start + length > bits)
                {
                    throw new NotSupportedException(
                        $"{Name}: CHI output time slot of pipe {pipe} at cycle {cycle}, {length} bits, does not fit a frame of {bits} bit times.");
                }
                if (pipe < 16)
                {
                    if (LongPipeMoves(pipe, sends: true))
                    {
                        _longPipes[pipe].Send(chidx.Slice(start, length));
                    }
                }
                else
                {
                    uint data = OutputData(pipe);
                    for (int k = 0; k < length; k++)
                    {
                        chidx[start + k] = (byte)((data >> k) & 1u);
                    }
                }
                pipe = NextOutputPipe(pipe);
            }
        }

        // Takes in each time slot of the CHI input list (pages 29, 42).
        private void TakeInputSlots(ReadOnlySpan<byte> chidr, int bits)
        {
            uint pipe = NextInputPipe(ChiAnchorPipe);
            for (int guard = 0; pipe != ChiAnchorPipe; guard++)
            {
                if (guard == 32)
                {
                    throw new NotSupportedException($"{Name}: the CHI input time-slot list does not come back to the anchor pipe 16.");
                }
                uint tsd = _tsdIn[pipe];
                if (((tsd >> 10) & 7u) != 0)
                {
                    throw new NotSupportedException($"{Name}: CHI input time slot of pipe {pipe} has mode {(tsd >> 10) & 7u} (Table 23, page 29); only mode 0 is modelled.");
                }
                int length = (int)(tsd >> 24);
                int cycle = (int)((tsd >> 14) & 0x3FFu);
                // Receive cycle 0 is the first bit time of the frame (page 11).
                if (cycle + length > bits)
                {
                    throw new NotSupportedException(
                        $"{Name}: CHI input time slot of pipe {pipe} at cycle {cycle}, {length} bits, does not fit a frame of {bits} bit times.");
                }
                bool toMemory = pipe < 16 && LongPipeMoves(pipe, sends: false);
                uint value = 0;
                for (int k = 0; k < length; k++)
                {
                    byte bit = chidr[cycle + k];
                    if (bit == ISunChiDevice.Undriven)
                    {
                        UndrivenChiBitReads++;
                        bit = 1;
                    }
                    if (toMemory)
                    {
                        _longPipes[pipe].Receive(bit);
                    }
                    else
                    {
                        value |= (uint)bit << k;
                    }
                }
                if (pipe >= 16)
                {
                    ReceiveFixed(pipe, value);
                }
                pipe = NextInputPipe(pipe);
            }
        }

        // Whether a long pipe with a CHI time slot moves data in that direction. A pipe that is not set
        // up yet does not, and one in an HDLC mode is not modelled; the SunOS driver uses HDLC on the
        // ISDN interfaces only.
        private bool LongPipeMoves(uint pipe, bool sends)
        {
            SunDbriLongPipe longPipe = _longPipes[pipe];
            if (longPipe.IsTransparent && longPipe.Sends == sends)
            {
                return true;
            }
            if ((_reportedModes & (1u << (int)pipe)) == 0)
            {
                _reportedModes |= 1u << (int)pipe;
                Logger.Log($"{Name}: long pipe {pipe} has a CHI time slot and its SDP {longPipe.Command:X8} does not fit it (not set up, the other direction, or a mode other than transparent); no data moves.", Logger.LogLevel.Warning);
            }
            return false;
        }

        // The data a short output pipe sends: only fixed data is modelled.
        private uint OutputData(uint pipe)
        {
            if (pipe >= 16 && _sdpValid[pipe - 16])
            {
                uint sdp = _sdp[pipe - 16];
                if (((sdp >> 13) & 7u) == SdpModeFixed && (sdp & SdpD) != 0)
                {
                    return _sspData[pipe - 16];
                }
            }
            throw new NotSupportedException(
                $"{Name}: CHI output time slot of pipe {pipe}, which is not a short pipe sending fixed data; other pipe modes are not modelled.");
        }

        // A value a receive pipe took in. FXDT as SDP bits 19 and 18 say (page 42): 0 none, 1 the
        // second time in a row a value is received, 2 any change, 3 every value.
        private void ReceiveFixed(uint pipe, uint value)
        {
            if (pipe < 16 || !_sdpValid[pipe - 16])
            {
                throw new NotSupportedException(
                    $"{Name}: CHI input time slot of pipe {pipe}, which is not a short pipe receiving fixed data; other pipe modes are not modelled.");
            }
            int i = (int)pipe - 16;
            uint sdp = _sdp[i];
            if (((sdp >> 13) & 7u) != SdpModeFixed || (sdp & SdpD) != 0)
            {
                throw new NotSupportedException(
                    $"{Name}: CHI input time slot of pipe {pipe}, which is not a short pipe receiving fixed data; other pipe modes are not modelled.");
            }
            bool repeated = _fixedHasValue[i] && _fixedReceived[i] == value;
            bool changed = !_fixedHasReport[i] || _fixedReported[i] != value;
            uint irm = (sdp >> 18) & 3u;
            bool report = irm == 3u || (irm == 2u && changed) || (irm == 1u && repeated && changed);
            _fixedReceived[i] = value;
            _fixedHasValue[i] = true;
            if (report)
            {
                _fixedReported[i] = value;
                _fixedHasReport[i] = true;
                PostInterrupt(pipe, CodeFxdt, value & 0xFFFFFu);
            }
        }

        // The next pipe in a CHI list is bits 4 to 0 of the time-slot descriptor (page 27).
        private uint NextOutputPipe(uint pipe) => _tsdOut[pipe] & 0x1Fu;

        private uint NextInputPipe(uint pipe) => _tsdIn[pipe] & 0x1Fu;

        private uint ReadRegister(uint offset, bool peek)
        {
            switch (offset)
            {
                case OffsetReg0:
                    return _reg0;
                case OffsetReg1:
                {
                    uint value = _reg1;
                    if (!peek)
                    {
                        // "When REG1 is read ... all five interrupt bits are cleared" (page 19).
                        _reg1 &= ~Reg1InterruptBits;
                        // INTR* is released by the same read (page 19).
                        SetInterruptLine(false);
                    }
                    return value;
                }
                case OffsetReg2:
                {
                    // Page 20: a pin with its enable set is driven by its PIO bit, so the bit reads
                    // back what was written; any other pin reads the level the board puts on it.
                    uint enables = (_reg2 >> 4) & 0xFu;
                    uint undriven = ~enables & 0xFu;
                    if (undriven != 0 && !peek)
                    {
                        UndrivenPioReads++;
                    }
                    return (_reg2 & 0xF0u) | (_reg2 & enables) | (BoardPioPins & undriven);
                }
                case OffsetReg3:
                    return _reg3;
                case OffsetReg8:
                    return _reg8;
                case OffsetReg9:
                    return _reg9;
                default:
                    throw EmptyLocation(offset);
            }
        }

        private void WriteRegister(uint offset, uint value)
        {
            switch (offset)
            {
                case OffsetReg0:
                    // R first: the reset clears REG0 except R and F (page 19), so nothing of the
                    // other bits written with it is left, the reserved ones included. The
                    // SPARCstation 20 PROM resets the chip by writing FFFFFFFF.
                    if ((value & Reg0R) != 0)
                    {
                        SoftReset();
                        return;
                    }
                    if ((value & ~Reg0Writable) != 0)
                    {
                        throw Reserved("REG0", value);
                    }
                    _reg0 = value;
                    if ((value & Reg0P) != 0)
                    {
                        // "Overwriting the WAIT command with an active command and setting the
                        // program active bit in REG0" restarts the list at REG8 (page 22).
                        RunCommands();
                    }
                    return;
                case OffsetReg1:
                    if ((value & ~Reg1Writable) != 0)
                    {
                        throw Reserved("REG1", value);
                    }
                    // BO is the only bit the host writes; the interrupt bits are read only (page 19).
                    _reg1 = (_reg1 & Reg1InterruptBits) | (value & Reg1BO);
                    return;
                case OffsetReg2:
                    if ((value & ~Reg2Mask) != 0)
                    {
                        throw Reserved("REG2", value);
                    }
                    _reg2 = value;
                    OnPioWrite?.Invoke(value);
                    return;
                case OffsetReg3:
                    // "REG3 is an 8-bit test register" (page 17): bits 31 to 8 are not there. The
                    // SunOS 4.1.4 audio driver stores each interrupt word it takes off the queue
                    // here with its low byte cleared, so the register itself sees 0.
                    if ((value & 0xFFu) != 0)
                    {
                        throw new NotSupportedException(
                            $"{Name}: REG3 written with {value:X8}; a non-zero value in its 8 bits selects a manufacturer test mode (data sheet page 20), not modelled.");
                    }
                    _reg3 = 0;
                    return;
                case OffsetReg8:
                    // "When REG8 is written, the P bit in REG0 is set and the list of commands
                    // pointed to by REG8 is executed" (page 20).
                    _reg8 = value;
                    _reg0 |= Reg0P;
                    RunCommands();
                    return;
                case OffsetReg9:
                    // Page 21: "This pointer is initialized by the IIQ command." Whether the host
                    // may write it is not said, so it fails loudly.
                    throw new NotSupportedException(
                        $"{Name}: REG9 (interrupt queue pointer) written with {value:X8}; only the IIQ command sets it (data sheet page 21).");
                default:
                    throw EmptyLocation(offset);
            }
        }

        // Runs commands from REG8 until a WAIT clears P (pages 20, 22 to 24) or an SBus error sets
        // D. With D set the DBRI does nothing of its own accord: it stalls (page 18).
        private void RunCommands()
        {
            int executed = 0;
            while ((_reg0 & (Reg0P | Reg0D)) == Reg0P)
            {
                if (executed++ >= MaxCommandsPerRun)
                {
                    throw new NotSupportedException(
                        $"{Name}: {MaxCommandsPerRun} commands ran from the queue without a WAIT, last at {_reg8:X8}; the chip would run on, this model will not.");
                }
                uint pointer = _reg8;
                if (!TryReadMasterWord(pointer, "command", out uint command))
                {
                    return;
                }
                uint opcode = command >> 28;
                uint value = command & 0xFFFFu;
                uint operand1 = 0;
                uint operand2 = 0;

                // "If bit 27 (I bit) is set, a CMDI interrupt is issued with the corresponding
                // opcode in the interrupt field" (page 22); bits 15 to 0 come with it (page 40).
                // REX is a no-op without I, which this gives for free.
                if ((command & CommandI) != 0)
                {
                    PostInterrupt(ChannelCommand, CodeCmdi, (opcode << 16) | value);
                }

                switch (opcode)
                {
                    case OpWait:
                        // Clears P; the command stays at REG8 so overwriting it can restart the list.
                        _reg0 &= ~Reg0P;
                        break;
                    case OpPause:
                        // The long pipes are served when an SDP or CDP comes and in every frame.
                        _reg8 = pointer + 4;
                        break;
                    case OpRex:
                        _reg8 = pointer + 4;
                        break;
                    case OpJmp:
                        if (!TryReadMasterWord(pointer + 4, "JMP pointer", out operand1))
                        {
                            return;
                        }
                        _reg8 = operand1;
                        break;
                    case OpIiq:
                        if (!TryReadMasterWord(pointer + 4, "IIQ pointer", out operand1))
                        {
                            return;
                        }
                        _reg9 = operand1;
                        _interruptIndex = 1;
                        _reg8 = pointer + 8;
                        break;
                    case OpSdp:
                        if (!TryReadMasterWord(pointer + 4, "SDP descriptor pointer", out operand1))
                        {
                            return;
                        }
                        SetupDataPipe(command, operand1);
                        _reg8 = pointer + 8;
                        break;
                    case OpCdp:
                        // Page 27: valid for the long pipes 0 to 15 only.
                        if ((command & 0x10u) != 0)
                        {
                            throw new NotSupportedException(
                                $"{Name}: CDP {command:X8} at {pointer:X8} names short pipe {command & 0x1Fu}; it is valid for pipes 0 to 15 only (data sheet page 27).");
                        }
                        _longPipes[command & 0xFu].Continue();
                        _reg8 = pointer + 4;
                        break;
                    case OpDts:
                        if (!TryReadMasterWord(pointer + 4, "DTS input time-slot descriptor", out operand1)
                            || !TryReadMasterWord(pointer + 8, "DTS output time-slot descriptor", out operand2))
                        {
                            return;
                        }
                        DefineTimeSlot(command, operand1, operand2, pointer);
                        _reg8 = pointer + 12;
                        break;
                    case OpSsp:
                        // Page 30: bit 4 clear means a long pipe was named, and the command is ignored.
                        if (!TryReadMasterWord(pointer + 4, "SSP data", out uint data))
                        {
                            return;
                        }
                        operand1 = data;
                        if ((command & 0x10u) != 0)
                        {
                            _sspData[command & 0xFu] = data;
                        }
                        _reg8 = pointer + 8;
                        break;
                    case OpChi:
                        _chi = command & ChiMask;
                        if ((command & ChiImmediateReport) != 0)
                        {
                            // Bit 15 "forces an immediate report of the CHI status" (page 42): bit 0
                            // receiver active, bit 1 transmitter active. Active is taken as enabled
                            // in CDM with C set in REG0, an ASSUMPTION: the page does not define it.
                            uint status = 0;
                            if ((_reg0 & Reg0C) != 0)
                            {
                                status = ((_cdm & CdmRen) != 0 ? 1u : 0u) | ((_cdm & CdmXen) != 0 ? 2u : 0u);
                            }
                            PostInterrupt(ChannelChi, CodeChil, status);
                        }
                        _reg8 = pointer + 4;
                        break;
                    case OpNt:
                        _nt = command & NtTeMask;
                        _reg8 = pointer + 4;
                        break;
                    case OpTe:
                        _te = command & NtTeMask;
                        _reg8 = pointer + 4;
                        break;
                    case OpCdec:
                        _cdec = command & CdecMask;
                        _reg8 = pointer + 4;
                        break;
                    case OpCdm:
                        _cdm = command & CdmMask;
                        _reg8 = pointer + 4;
                        break;
                    default:
                        throw new NotSupportedException(
                            $"{Name}: command {command:X8} at {pointer:X8} has opcode 0x{opcode:X}, which is not modelled (data sheet page 22).");
                }
                OnCommand?.Invoke(pointer, command, operand1, operand2);
            }
        }

        // SDP (page 24 to 26): the pipe's parameters are stored. A long pipe also starts on its list.
        private void SetupDataPipe(uint command, uint descriptorPointer)
        {
            uint pipe = command & 0x1Fu;
            if (pipe < 16)
            {
                _reportedModes &= ~(1u << (int)pipe);
                _longPipes[pipe].Setup(command, descriptorPointer);
                return;
            }
            _sdp[pipe - 16] = command;
            _sdpPointer[pipe - 16] = descriptorPointer;
            _sdpValid[pipe - 16] = true;
            // A pipe set up again has taken in nothing yet, so its first value counts as a change.
            // ASSUMPTION: page 42 does not say what the first value is compared with.
            _fixedHasValue[pipe - 16] = false;
            _fixedHasReport[pipe - 16] = false;
        }

        // DTS (pages 27 to 30): the descriptors are stored. VI says the input descriptor and the
        // previous input pipe are valid, VO the same for the output side. Insert or delete (bit 15)
        // adds or removes the time slot from that list; a deleted slot loses its descriptor. The
        // chip keeps the list itself (page 29: the DTS "must always have a valid pointer to the
        // preceding time slot so the linked list can be maintained"): an insert points the previous
        // pipe's next-pipe field at this pipe, a delete points it at this pipe's next pipe. The
        // anchor DTS names pipe 16 as its own previous pipe, so it changes nothing there.
        private void DefineTimeSlot(uint command, uint inputTsd, uint outputTsd, uint at)
        {
            uint pipe = command & 0x1Fu;
            bool insert = (command & (1u << 15)) != 0;
            bool vi = (command & (1u << 17)) != 0;
            bool vo = (command & (1u << 16)) != 0;
            if (!vi && !vo)
            {
                throw new NotSupportedException(
                    $"{Name}: DTS {command:X8} at {at:X8} has neither VI nor VO set; it describes nothing (data sheet page 27).");
            }
            if (vi)
            {
                uint previous = (command >> 10) & 0x1Fu;
                uint next = insert ? pipe : _tsdIn[pipe] & 0x1Fu;
                _tsdInValid[pipe] = insert;
                _tsdIn[pipe] = insert ? inputTsd : 0;
                _tsdInPrevious[pipe] = previous;
                if (previous != pipe)
                {
                    _tsdIn[previous] = (_tsdIn[previous] & ~0x1Fu) | next;
                }
            }
            if (vo)
            {
                uint previous = (command >> 5) & 0x1Fu;
                uint next = insert ? pipe : _tsdOut[pipe] & 0x1Fu;
                _tsdOutValid[pipe] = insert;
                _tsdOut[pipe] = insert ? outputTsd : 0;
                _tsdOutPrevious[pipe] = previous;
                if (previous != pipe)
                {
                    _tsdOut[previous] = (_tsdOut[previous] & ~0x1Fu) | next;
                }
            }
        }

        // "If an Error Ack is received, DBRI retries the transaction once, and only once" (page 57).
        private bool TryReadMasterWord(uint address, string what, out uint value)
        {
            SunDbriDvmaReadWord read = DvmaReadWord
                ?? throw new InvalidOperationException($"{Name}: no SBus read path (DvmaReadWord) is connected.");
            if (read(address, out value) || read(address, out value))
            {
                return true;
            }
            StopOnSbusError(address, what);
            return false;
        }

        // The error acknowledge came again on the retry: "the DBRI terminates the transaction, sets
        // the MRR bit, generates an interrupt" and "sets the D bit in REG0, which disables the master
        // mode activity" until a reset or until the host clears D (page 57).
        private void StopOnSbusError(uint address, string what)
        {
            Logger.Log($"{Name}: the {what} at DVMA {address:X8} got an SBus error twice; MRR and D are set.", Logger.LogLevel.Warning);
            _reg0 |= Reg0D;
            _reg1 |= Reg1MRR;
            SetInterruptLine(true);
        }

        /// <inheritdoc/>
        bool ISunDbriPipeHost.PipesMayRun => (_reg0 & (Reg0D | Reg0H)) == 0;

        /// <inheritdoc/>
        bool ISunDbriPipeHost.LittleEndianData => (_reg1 & Reg1BO) != 0;

        /// <inheritdoc/>
        bool ISunDbriPipeHost.TryReadWord(uint address, string what, out uint value)
            => TryReadMasterWord(address, what, out value);

        /// <inheritdoc/>
        bool ISunDbriPipeHost.TryWriteWord(uint address, string what, uint value)
        {
            SunDbriDvmaWriteWord write = DvmaWriteWord
                ?? throw new InvalidOperationException($"{Name}: no SBus write path (DvmaWriteWord) is connected.");
            if (write(address, value) || write(address, value))
            {
                return true;
            }
            StopOnSbusError(address, what);
            return false;
        }

        /// <inheritdoc/>
        void ISunDbriPipeHost.PostPipeInterrupt(uint pipe, uint code, uint field) => PostInterrupt(pipe, code, field);

        // Writes one interrupt word into the queue and raises INTR* (pages 38, 39).
        private void PostInterrupt(uint channel, uint code, uint field)
        {
            if (_reg9 == 0)
            {
                // A NULL queue pointer disables interrupts (page 24).
                return;
            }
            if ((_reg0 & Reg0D) != 0)
            {
                // Master mode is off, so the word cannot be written (page 18). ASSUMPTION: it is
                // lost, as in the "overrun" the page names; it does not say more.
                return;
            }
            if (_interruptIndex >= InterruptSegmentWords)
            {
                // Full: read the pointer to the next segment and go on at its word 1 (page 39).
                if (!TryReadMasterWord(_reg9, "interrupt queue next-segment pointer", out uint next))
                {
                    return;
                }
                _reg9 = next;
                _interruptIndex = 1;
                if (_reg9 == 0)
                {
                    return;
                }
            }
            uint word = (2u << 30) | ((channel & 0x3Fu) << 24) | ((code & 0xFu) << 20) | (field & 0xFFFFFu);
            SunDbriDvmaWriteWord write = DvmaWriteWord
                ?? throw new InvalidOperationException($"{Name}: no SBus write path (DvmaWriteWord) is connected.");
            uint address = _reg9 + (_interruptIndex * 4);
            if (!write(address, word) && !write(address, word))
            {
                StopOnSbusError(address, "interrupt word write");
                return;
            }
            _interruptIndex++;
            _reg1 |= Reg1IR;
            SetInterruptLine(true);
        }

        private void SetInterruptLine(bool asserted)
        {
            if (asserted == _interruptLine)
            {
                return;
            }
            _interruptLine = asserted;
            OnInterrupt?.Invoke(asserted);
        }

        private NotSupportedException PartialWrite(uint offset) => new NotSupportedException(
            $"{Name}: a write that is not a whole word at register offset 0x{offset:X2}; the DBRI answers it with an error acknowledge (data sheet page 53), which is not modelled.");

        private NotSupportedException EmptyLocation(uint offset) => new NotSupportedException(
            $"{Name}: access to the empty location at chip address 0x{offset + 0x40:X2}; the DBRI answers it with an error acknowledge (data sheet page 53), which is not modelled.");

        private NotSupportedException Reserved(string register, uint value) => new NotSupportedException(
            $"{Name}: {register} written with {value:X8}, which sets reserved bits; they \"should be programmed to 0\" (data sheet page 17).");
    }

    /// <summary>
    /// The DBRI host registers, as offsets from the register window (chip address minus 0x40).
    /// </summary>
    public enum SunDbriRegister
    {
        /// <summary>
        /// REG0, the status and control register.
        /// </summary>
        [System.ComponentModel.Description("REG0: turns the serial interfaces and burst transfers on and off")]
        [ChipRegisterBits(typeof(SunDbriReg0Bits), Access = RegisterAccess.ReadWrite)]
        Reg0 = 0x00,

        /// <summary>
        /// REG1, the mode and interrupt register.
        /// </summary>
        [System.ComponentModel.Description("REG1: interrupt and bus error flags; a read clears them")]
        [ChipRegisterBits(typeof(SunDbriReg1Bits), Access = RegisterAccess.ReadHasSideEffects)]
        Reg1 = 0x04,

        /// <summary>
        /// REG2, the parallel I/O register.
        /// </summary>
        [System.ComponentModel.Description("REG2: four general-purpose pins")]
        [ChipRegisterBits(typeof(SunDbriReg2Bits), Access = RegisterAccess.ReadWrite)]
        Reg2 = 0x08,

        /// <summary>
        /// REG3, the manufacturer test register.
        /// </summary>
        [System.ComponentModel.Description("REG3: test register of the manufacturer, normally 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Reg3 = 0x0C,

        /// <summary>
        /// REG8, the command queue pointer.
        /// </summary>
        [System.ComponentModel.Description("REG8: address of the command being carried out; a write starts the list")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Reg8 = 0x20,

        /// <summary>
        /// REG9, the interrupt queue pointer.
        /// </summary>
        [System.ComponentModel.Description("REG9: address where interrupt words are stored")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Reg9 = 0x24,
    }

    /// <summary>
    /// The DBRI REG1 bits (data sheet page 19).
    /// </summary>
    [Flags]
    public enum SunDbriReg1Bits : uint
    {
        /// <summary>
        /// IR: an interrupt has occurred.
        /// </summary>
        [System.ComponentModel.Description("IR: an interrupt word was stored")]
        InterruptIndicator = 1u << 0,

        /// <summary>
        /// MBE: a burst error on the SBus.
        /// </summary>
        [System.ComponentModel.Description("MBE: a burst failed on the SBus")]
        BurstError = 1u << 1,

        /// <summary>
        /// LBG: a lost bus grant on the SBus.
        /// </summary>
        [System.ComponentModel.Description("LBG: the bus was lost during a transfer")]
        LostBusGrant = 1u << 2,

        /// <summary>
        /// MLE: multiple late errors on the SBus.
        /// </summary>
        [System.ComponentModel.Description("MLE: several late errors on the SBus")]
        MultipleLateError = 1u << 3,

        /// <summary>
        /// MRR: multiple error acknowledges on the SBus.
        /// </summary>
        [System.ComponentModel.Description("MRR: several error answers on the SBus")]
        MultipleErrorAck = 1u << 4,

        /// <summary>
        /// BO: data buffer byte order, 1 little endian.
        /// </summary>
        [System.ComponentModel.Description("BO: order of data bytes, 1 = lowest byte first")]
        ByteOrder = 1u << 8,
    }

    /// <summary>
    /// The DBRI ID code window: the 48 bytes of FCode at chip addresses 0 to 47.
    /// </summary>
    /// <remarks>
    /// The bytes are the FCode the data sheet gives for this silicon (pages 17 and 53). The
    /// words from chip address 48 to 63 are empty locations; any write is an error
    /// acknowledge (page 53). Both throw.
    /// </remarks>
    [Chip(0,
        Name = "DBRI ID code",
        Description = "The DBRI's 48 bytes of FCode (ID code registers, chip addresses 0x00 to 0x2F)",
        Manufacturer = "AT&T",
        PartNumber = "T5900FC")]
    public sealed class SunDbriIdCode : ChipBase, IMemoryDevice
    {
        private uint _base;
        private ushort _memoryType;

        // Data sheet pages 17 and 53: "The FCode provided by Sun for the current silicon".
        private static readonly byte[] s_fcode =
        {
            0xFD, 0x00, 0x09, 0xEA, 0x00, 0x00, 0x00, 0x30, 0x12, 0x0A, 0x53, 0x55, 0x4E,
            0x57, 0x2C, 0x44, 0x42, 0x52, 0x49, 0x65, 0x01, 0x14, 0x12, 0x04, 0x6E, 0x61,
            0x6D, 0x65, 0x01, 0x10, 0x01, 0x02, 0xA5, 0xA6, 0x7D, 0x1E, 0x01, 0x03, 0xA6,
            0x80, 0x01, 0x16, 0xA8, 0x63, 0xA5, 0x01, 0x17, 0x00,
        };

        /// <summary>
        /// Builds the ID code window at the given address.
        /// </summary>
        /// <param name="baseAddress">
        /// Where the board puts chip address 0x00.
        /// </param>
        /// <param name="name">
        /// The window's name.
        /// </param>
        public SunDbriIdCode(uint baseAddress, string name)
        {
            _base = baseAddress;
            Name = name;
        }

        /// <summary>
        /// The FCode bytes, 48 of them.
        /// </summary>
        public static ReadOnlySpan<byte> FCode => s_fcode;

        /// <inheritdoc/>
        public uint StartAddress => _base;

        /// <inheritdoc/>
        public uint EndAddress => _base + SunDbri.IdCodeWindowSize - 1;

        /// <inheritdoc/>
        public uint Size => SunDbri.IdCodeWindowSize;

        /// <inheritdoc/>
        public ushort MemoryType
        {
            get => _memoryType;
            set => _memoryType = value;
        }

        /// <inheritdoc/>
        public override void Reset()
        {
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address)
            => address >= _base && address - _base < SunDbri.IdCodeWindowSize;

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            uint offset = address - _base;
            if (offset >= (uint)s_fcode.Length)
            {
                throw new NotSupportedException(
                    $"{Name}: read of the empty location at chip address 0x{offset:X2}; the DBRI answers it with an error acknowledge (data sheet page 53), which is not modelled.");
            }
            return s_fcode[offset];
        }

        /// <summary>
        /// Reads a byte for a debugger. An empty location shows 0xFF: the error acknowledge is for the
        /// processor, and a memory window over the PROM must open.
        /// </summary>
        /// <param name="address">
        /// The bus address.
        /// </param>
        /// <returns>
        /// The FCode byte, or 0xFF.
        /// </returns>
        public override byte PeekByte(uint address)
        {
            uint offset = address - _base;
            return offset < (uint)s_fcode.Length ? s_fcode[(int)offset] : (byte)0xFF;
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            throw new NotSupportedException(
                $"{Name}: write to the ID code at chip address 0x{address - _base:X2}; the DBRI answers it with an error acknowledge (data sheet page 53), which is not modelled.");
        }
    }
}
