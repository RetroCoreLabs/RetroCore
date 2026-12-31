//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.Base.Console;
using RetroCore.Chips.Motorola.DUART.SCN2681;
using RetroCore.Chips.NorskData.OBCON;
using RetroCore.CPU.Base;
using RetroCore.CPU.MC68K;
using RetroCore.Machines.Accp.Devices;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Help;
using RetroCore.SystemBus;

namespace RetroCore.Machines.Accp
{
    /// <summary>
    /// Norsk Data Samson ACCess Processor — ND-324716 / PCB 5616. The ND-5000's
    /// access processor and octobus controller: an MC68000 with 128 KB of EPROM,
    /// 32 KB of SRAM, an SCN2681 DUART console, and an octobus / control-store
    /// interface that is still being reverse-engineered.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Phase 2 scope.</b> This build models CPU + ROM + SRAM and installs a
    /// logging stub on every other peripheral select. There is deliberately no DUART
    /// yet: the firmware's RAM walk-test runs before any peripheral is touched, so it
    /// validates the CPU core, the ROM mapping, the reset-vector fetch and the SRAM
    /// mapping all at once with nothing in the way.
    /// </para>
    /// <para>
    /// <b>Everything here is derived from the firmware image</b>, not from a
    /// schematic. See
    /// <c>$RETRO_REPOS\NDInsight\SINTRAN\ND5000\ACCP-COMPLETE-REFERENCE.md</c> part 1
    /// for the evidence behind each address, and the companion
    /// <c>$RETRO_REPOS\NDInsight\SINTRAN\ND5000\ACCP-EMULATION-STATUS-AND-HANDOFF.md</c>
    /// part 2 for the build plan. The ROM base address is the one INFERENCE in the map (standard
    /// 68000 arrangement; the reset vectors point at low offsets and read correctly).
    /// </para>
    /// <para>
    /// <b>Chip-select decode is nibble-replicated</b>: peripherals sit at
    /// <c>0xNN0000</c> with NN a repeated nibble. That is a strong tendency, NOT a
    /// law — <c>0x900007</c> is a verified exception. Do not use the pattern to
    /// reject an address.
    /// </para>
    /// </remarks>
    [Machine(
        FolderName = "Accp",
        WindowTitle = "Norsk Data Samson ACCess Processor (ND-324716)",
        Description = "ND-5000 access processor and octobus controller. MC68000, 128 KB EPROM, 32 KB SRAM, SCN2681 DUART console.",
        Id = "accp",
        DisplayName = "ND ACCP (Samson)",
        Family = "ND-5000",
        Vendor = "Norsk Data",
        CpuClockHz = AccpMachine.CpuHz,
        Tags = new[] { "nd", "norsk-data", "nd5000", "samson", "accp", "octobus", "mc68000" })]
    // Firmware home: the ROMs folder under this machine's folder in the user's data folder.
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "ACCP EPROM image: octo.bin (128 KB, the two AM27C512 halves merged)")]
    // The card firmware is REQUIRED and there are no bytes of it in the code: it is the file
    // octo.bin in the ROMs folder (or one picked in the ROM Manager, or the explicit file in
    // AccpMachineConfig.RomPath). With no good file the EPROM is empty (all zero bytes), the slot is
    // reported missing in the ROM report, and the host tells the user which file to put where.
    // The MD5 is that of the image every carved address in this package is an offset into.
    [MachineRom(RomSlot, Required = true,
        Description = "ACCP EPROM image octo.bin (128 KB): the SAMSON ACCESS PROCESSOR firmware, the two AM27C512 chips 51200J (even bytes) and 51201J (odd bytes) merged.",
        Files = new[] { "octo.bin" },
        Sizes = new[] { RomSize },
        Md5 = new[] { "39a21c86a74bfedfc0b996de7f5adb63" })]
    [MachineHelp("Accp")]
    public sealed class AccpMachine : MachineBase, IConsoleHost
    {
        /// <summary>
        /// The CPU's clock, in Hz: an MC68000 at 10 MHz (ND-05.020.01, chapter 5).
        /// </summary>
        /// <remarks>
        /// The manual says the clock is locked to that of the ND-5000. This machine is the card on its own,
        /// so here it is the 10 MHz itself.
        /// </remarks>
        public const double CpuHz = 10_000_000;

        // ── Memory map ────────────────────────────────────────────────────────
        // Every address below is proven from the firmware except the ROM base,
        // which is an inference (see the class remarks).

        /// <summary>First address of the 128 KB EPROM.</summary>
        public const uint RomStart = 0x00000000;

        /// <summary>Last address of the 128 KB EPROM.</summary>
        public const uint RomEnd = 0x0001FFFF;

        /// <summary>Expected size of the EPROM image in bytes.</summary>
        public const int RomSize = 0x20000;

        /// <summary>
        /// First address of the 32 KB SRAM (4x 8192x8 as two 16-bit-wide banks).
        /// PROVEN: the reset routine at 0x0BD6 walk-tests 0x110000..0x117FFF.
        /// </summary>
        public const uint RamStart = 0x00110000;

        /// <summary>Last address of the 32 KB SRAM.</summary>
        public const uint RamEnd = 0x00117FFF;

        // ── Firmware landmarks used as the boot oracle ────────────────────────

        /// <summary>Reset SSP read from 0x000000. Never actually used — the walk-test makes no call and then zero-fills over it.</summary>
        public const uint ExpectedResetSsp = 0x00113FFC;

        /// <summary>Reset PC read from 0x000004 — the firmware entry point.</summary>
        public const uint ExpectedResetPc = 0x00000BD6;

        /// <summary>First-half RAM error count, written with <c>move.l</c> at firmware 0x0C5A. 32-bit.</summary>
        public const uint RamErrorCountFirstHalf = 0x0011312A;

        /// <summary>Second-half RAM error count, written with <c>move.l</c> at firmware 0x0C60. 32-bit.</summary>
        public const uint RamErrorCountSecondHalf = 0x0011312E;

        /// <summary>RAM-test-completed flag, written with <c>move.w</c> at firmware 0x0C66. 16-bit, set to 1.</summary>
        public const uint RamTestCompleteFlag = 0x00113132;

        /// <summary>68000 fault code latch. 0x20 = unused TRAP, 0x2A = TRAP #10, 0x4D = reserved vector. 16-bit.</summary>
        public const uint FaultCode = 0x00113112;

        /// <summary>SR captured from the exception frame when a fault fires. 16-bit.</summary>
        public const uint FaultSr = 0x00113118;

        /// <summary>SP captured when a fault fires. 32-bit.</summary>
        public const uint FaultSp = 0x0011311E;

        /// <summary>PC captured when a fault fires. 32-bit. TRAP #10 rewinds this by 2 so it points at the trapping instruction.</summary>
        public const uint FaultPc = 0x00113122;

        /// <summary>A6 captured when a fault fires. 32-bit.</summary>
        public const uint FaultA6 = 0x00113126;

        /// <summary>
        /// CPU model identity word. Holds an <see cref="AccpCpuModel"/> code, which is
        /// simply the ND model number in hex.
        /// </summary>
        /// <remarks>
        /// The firmware hard-codes <see cref="AccpCpuModel.Nd5800"/> here at 0x11DA as
        /// its default, then asks the MFbus controller and adopts the reply only if it
        /// is ND-5800 or ND-5900. No reply means the validity flag at
        /// <see cref="CpuModelValidFlag"/> stays clear and the console prints
        /// "has incorrect CPU model setting" — which is the correct outcome on a card
        /// with nothing attached, not an error in the model.
        /// </remarks>
        public const uint IdentityWordAddress = 0x001131F8;

        /// <summary>
        /// Set to 1 at firmware 0x11EE when the controller-reported CPU model was
        /// accepted. Left 0 when nothing answered, which sets the error bit at
        /// <see cref="CpuModelErrorWord"/>.
        /// </summary>
        public const uint CpuModelValidFlag = 0x001131FA;

        /// <summary>
        /// Error accumulator. Bit 15 is OR'd in at firmware 0x120C when the CPU model
        /// could not be validated.
        /// </summary>
        public const uint CpuModelErrorWord = 0x001131E2;

        /// <summary>RAM shadow of the write-only control latch at 0x330000.</summary>
        public const uint Latch330000Shadow = 0x001144EE;

        /// <summary>RAM shadow of the write-only control latch at 0x330001.</summary>
        public const uint Latch330001Shadow = 0x001144EF;

        /// <summary>
        /// Init entry point reached *after* the RAM walk-test. Three separate firmware
        /// paths jump here to restart the card without re-running the memory test; a
        /// Phase 2 test should assert the CPU never re-enters it.
        /// </summary>
        public const uint RestartWithoutRamTest = 0x00000C72;

        /// <summary>
        /// The firmware's own <c>tst.l (0x0011312A)</c> / <c>bne</c> that chooses
        /// between the "ACCP local ram test OK" message and the failure report.
        /// Aiming a test at this instruction checks the firmware's verdict directly.
        /// </summary>
        public const uint RamVerdictBranch = 0x00000ECE;

        /// <summary>
        /// Autovector level the SCN2681 DUART interrupt is wired to.
        /// </summary>
        /// <remarks>
        /// PROVEN from the vector table plus the handler body: vector 29 (IRQ5) at
        /// ROM 0x074 points to 0x00000796, which tail-calls 0x1E0C. That routine
        /// writes 0 to <c>0xDD000B</c> (IMR — masking everything), reads the same
        /// address back (register 5 on read is the ISR) and tests bits 1, 5, 0 and 4
        /// — RxRDY A, RxRDY B, TxRDY A, TxRDY B. Nothing else in the image services
        /// the DUART.
        /// </remarks>
        public const int DuartInterruptLevel = 5;

        /// <summary>
        /// Autovector level the octobus message interrupt is wired to. Vector 27
        /// (IRQ3) at ROM 0x06C points to the kick handler at 0x00000510, which reads
        /// the message word from <c>0x880000</c>.
        /// </summary>
        public const int OctobusInterruptLevel = 3;

        /// <summary>First address of the SCN2681 DUART window. Register N sits at <c>0xDD0000 + 2N + 1</c>.</summary>
        public const uint DuartStart = 0x00DD0000;

        /// <summary>Last address of the DUART window — register 15 lives at <c>0xDD0000 + 31</c>.</summary>
        public const uint DuartEnd = 0x00DD001F;

        /// <summary>
        /// This card's own OCTObus station number — low 5 bits, read at firmware
        /// 0x122E before the MFbus scan. Must not read 0; station 0 is illegal.
        /// </summary>
        public const uint OwnStationNumberAddress = 0x00900001;

        /// <summary>
        /// Command port. Written with discrete command words, and READ sixteen times by
        /// the routine at 0x7D26 to build the signature matrix.
        /// </summary>
        /// <remarks>
        /// Writing <c>0x0005</c> here acknowledges an AIB read (firmware 0x730E,
        /// 0x73A4). The sixteen reads are transposed into the matrix at
        /// <c>0x00114550</c>, which is what selects the CPU model class - see
        /// <see cref="AccpSignatureMatrix"/>.
        /// </remarks>
        public const uint CommandPortAddress = 0x00220000;

        /// <summary>OCTObus 16-bit transmit data register — owned by the NDOBCON chip.</summary>
        public const uint OctobusTxDataAddress = 0x00770004;

        /// <summary>OCTObus 16-bit receive data register (the FIFO read port) — owned by the NDOBCON chip.</summary>
        public const uint OctobusRxDataAddress = 0x00880000;

        /// <summary>
        /// Octobus transmit-status byte. Bits decode as
        /// <see cref="AccpOctobusTxStatus"/>.
        /// </summary>
        public const uint OctobusTxStatusAddress = 0x00770007;

        /// <summary>
        /// Shared status byte, LOW half of the status word. Bits decode as
        /// <see cref="AccpHandshakeStatus"/> — four unbounded firmware spins read it,
        /// for three unrelated purposes.
        /// </summary>
        public const uint HandshakeStatusAddress = 0x00660001;

        /// <summary>
        /// Shared status byte, HIGH half of the status word. Bits decode as
        /// <see cref="AccpTransactionStatus"/>.
        /// </summary>
        public const uint TransactionStatusAddress = 0x00660000;

        /// <summary>
        /// The id of the machine's one ROM slot: the 128 KB EPROM image.
        /// </summary>
        /// <remarks>
        /// The firmware is not in the code. It is the file <c>octo.bin</c> in the machine's ROMs
        /// folder, found through this slot. Set <see cref="AccpMachineConfig.RomPath"/> only to
        /// run a different dump from an explicit file.
        /// </remarks>
        public const string RomSlot = "eprom";

        private readonly MC68KCpu _cpu;
        private readonly SystemBus.SystemBus _bus;
        private readonly AccpMachineConfig _config;
        private readonly SCN2681Duart _duart;
        private readonly NDOBCON _obcon;

        /// <summary>
        /// The signature-matrix read port, or null when no sequence was configured.
        /// </summary>
        private readonly AccpSignatureReadPort? _signaturePort;

        /// <summary>
        /// The ND-5000 control-store link, or null when no ND-5000 is attached.
        /// </summary>
        private readonly Nd5000ControlStoreLink? _controlStoreLink;

        // Stubs, kept in declaration order so tests can enumerate them.
        private readonly AccpLoggingStub[] _stubs;

        // Console capture. Channel A is the operator console; channel B is the
        // (likely) ND-100 serial link and is captured separately rather than mixed in.
        private readonly StringBuilder _consoleA = new StringBuilder();
        private readonly StringBuilder _consoleB = new StringBuilder();

        // IConsoleHost ports, so `console.show accp-console` in the Cli shows the
        // banner and typing there reaches the firmware's command reader.
        // TX-history retention for late `console.show` attach is NOT wired here —
        // MachineBase does it centrally for every IConsoleHost machine.
        private readonly MachineConsole _consolePortA;
        private readonly MachineConsole _consolePortB;
        private readonly IMachineConsole[] _consoles;

        /// <summary>Strongly-typed accessor for the MC68000 CPU.</summary>
        public MC68KCpu MC68K => _cpu;

        /// <summary>Direct bus accessor.</summary>
        public new SystemBus.SystemBus Bus => _bus;

        /// <summary>All logging stubs installed on unmodelled peripheral selects.</summary>
        public AccpLoggingStub[] Stubs => _stubs;

        /// <summary>The SCN2681 DUART. Channel A is the operator console.</summary>
        public SCN2681Duart Duart => _duart;

        /// <summary>
        /// The OCTObus adapter gate array. Use it to inject received frames, to watch
        /// what the firmware transmits, or to install a
        /// <see cref="NDOBCON.ReplyBuilder"/> that models a real peer.
        /// </summary>
        public NDOBCON Obcon => _obcon;

        /// <summary>
        /// Gets the signature-matrix read port, or null when
        /// <see cref="AccpMachineConfig.SignatureMatrixReads"/> was not set.
        /// </summary>
        /// <remarks>
        /// Exposed for diagnostics: its read and alignment counters tell a test whether
        /// the sixteen-read burst was served cleanly.
        /// </remarks>
        public AccpSignatureReadPort? SignaturePort => _signaturePort;

        /// <summary>
        /// The ND-5000 control-store link, or null when <see cref="AccpMachineConfig.ControlStoreSink"/>
        /// was not set - i.e. when no ND-5000 is attached to the card.
        /// </summary>
        /// <remarks>
        /// Exposed so a test can assert what the firmware actually achieved: how many microwords
        /// reached the ND-5000, at which addresses, and whether the operation-OK bit was earned.
        /// </remarks>
        public Nd5000ControlStoreLink? ControlStoreLink => _controlStoreLink;

        // ── Diagnostic word watch ─────────────────────────────────────────────
        // A carving instrument, not part of the hardware model. Some firmware values
        // cannot be traced statically: the CSA failure message reads its number from
        // the SHARED print-argument cell at 0x001131FC, which has 180 read sites across
        // the EPROM and only two writers, both absolute-to-absolute copies inside the
        // generic print helper. Reading ROM cannot say which path ran; watching the
        // cell while the firmware executes can, and hands back the PC for free.

        /// <summary>
        /// A recorded change of the watched word.
        /// </summary>
        /// <param name="Pc">
        /// Address of the instruction that had just finished when the change was seen
        /// (the CPU's PPC). NOT necessarily the storing instruction itself - the check
        /// runs after each instruction retires, so a value that changes as a side
        /// effect several instructions deep still reports the outermost one.
        /// </param>
        /// <param name="OldValue">Value before the change.</param>
        /// <param name="NewValue">Value after the change.</param>
        /// <param name="Instruction">Count of instructions executed when it was seen.</param>
        public readonly record struct WordWatchHit(uint Pc, ushort OldValue, ushort NewValue, long Instruction);

        /// <summary>
        /// Address of a 16-bit cell to watch for changes, or 0 to watch nothing.
        /// Costs one bus word read per instruction while set, so leave it off by default.
        /// </summary>
        public uint WatchWordAddress { get; set; }

        /// <summary>Maximum number of changes recorded before the watch stops appending.</summary>
        public int WatchWordLimit { get; set; } = 500;

        /// <summary>Every recorded change of <see cref="WatchWordAddress"/>, oldest first.</summary>
        public List<WordWatchHit> WatchWordHits { get; } = new List<WordWatchHit>();

        // Last observed value, and whether one has been observed at all. Kept separate
        // so a genuine change to 0 on the very first sample is not mistaken for "no
        // change yet".
        private ushort _watchLastValue;
        private bool _watchPrimed;
        private long _watchInstructions;

        // ── Diagnostic PC trap ────────────────────────────────────────────────
        // Companion to the word watch above, for the case where the interesting value
        // is in a REGISTER or a stack frame rather than at a fixed address - a frame
        // local has no address to watch until you know what A6 was.

        /// <summary>A register snapshot taken just after a watched instruction retired.</summary>
        /// <param name="Pc">The trapped address (always <see cref="TrapPcAddress"/>).</param>
        /// <param name="D0">D0 after the instruction.</param>
        /// <param name="A6">A6 after the instruction - the PLANC frame pointer.</param>
        /// <param name="FrameWord">The 16-bit word at <c>A6 + <see cref="TrapFrameOffset"/></c>.</param>
        /// <param name="Instruction">Count of instructions executed when it fired.</param>
        public readonly record struct PcTrapHit(uint Pc, uint D0, uint A6, ushort FrameWord, long Instruction);

        /// <summary>Instruction address to trap on, or 0 for none.</summary>
        public uint TrapPcAddress { get; set; }

        /// <summary>Offset from A6 whose word is captured on each trap hit.</summary>
        public int TrapFrameOffset { get; set; } = 0x20;

        /// <summary>Maximum number of trap hits recorded.</summary>
        public int TrapPcLimit { get; set; } = 200;

        /// <summary>Every recorded trap hit, oldest first.</summary>
        public List<PcTrapHit> TrapPcHits { get; } = new List<PcTrapHit>();

        /// <summary>Everything channel A (the console) has transmitted since the last <see cref="ClearConsole"/>.</summary>
        public string ConsoleText => _consoleA.ToString();

        /// <summary>Everything channel B (the likely ND-100 serial link) has transmitted.</summary>
        public string ChannelBText => _consoleB.ToString();

        /// <summary>True parameterless constructor — required by the catalogue's reflective instantiation.</summary>
        public AccpMachine()
            : this(new AccpMachineConfig())
        {
        }

        /// <summary>Constructs the machine from an explicit configuration.</summary>
        /// <param name="config">Construction options. Must not be <see langword="null"/>.</param>
        public AccpMachine(AccpMachineConfig config)
            : this(BuildComponents(config ?? throw new ArgumentNullException(nameof(config))))
        {
        }

        private AccpMachine((SystemBus.SystemBus bus, MC68KCpu cpu, AccpLoggingStub[] stubs,
                            SCN2681Duart duart, NDOBCON obcon, AccpMachineConfig config,
                            AccpSignatureReadPort? signaturePort,
                            Nd5000ControlStoreLink? controlStoreLink,
                            IReadOnlyList<RomSlotResult> romReport) c)
            : base(c.bus, c.cpu)
        {
            // The ROM lookup ran while the bus was built. Record its result so the host can tell
            // the user about a missing or wrong EPROM file.
            SetRomReport(c.romReport);
            _bus = c.bus;
            _cpu = c.cpu;
            _stubs = c.stubs;
            _duart = c.duart;
            _obcon = c.obcon;
            _config = c.config;
            _signaturePort = c.signaturePort;
            _controlStoreLink = c.controlStoreLink;

            // 9600 baud is what DuartInit programs on both channels; declaring it
            // lets the host pace output realistically if it wants to.
            _consolePortA = new MachineConsole("accp-console", ConsoleKind.Serial, baudRate: 9600);
            _consolePortB = new MachineConsole("accp-nd100", ConsoleKind.Serial, baudRate: 9600);
            _consoles = new IMachineConsole[] { _consolePortA, _consolePortB };

            _duart.OnTransmit += OnDuartTransmit;
            _duart.ReceiveLine = TakeTypedCharacter;
            RegisterScheduledDevices();
            Reset();
        }

        /// <summary>Gives every timed chip its clock. One scheduler tick is one CPU cycle.</summary>
        private void RegisterScheduledDevices()
        {
            EnableDeviceScheduler(CpuHz);
            RegisterDeviceByFrequency(_duart, SCN2681Duart.CrystalHz, "SCN2681 DUART");
            RegisterDeviceByFrequency(_obcon, NDOBCON.FrameHz, "OBCON");
        }

        /// <summary>The operator console — SCN2681 channel A.</summary>
        public IMachineConsole PrimaryConsole => _consolePortA;

        /// <inheritdoc/>
        IReadOnlyList<IMachineConsole> IConsoleHost.Consoles => _consoles;

        /// <summary>Discards captured console text from both channels.</summary>
        public void ClearConsole()
        {
            _consoleA.Clear();
            _consoleB.Clear();
        }

        /// <summary>
        /// Types a character into the console (channel A receiver).
        /// </summary>
        /// <param name="value">Character to deliver.</param>
        /// <returns><see langword="false"/> when the 3-deep FIFO was full and the character was lost.</returns>
        public bool TypeConsoleChar(byte value) => _duart.ReceiveByte(0, value);

        /// <summary>
        /// Types a string into the console one character at a time, running the CPU
        /// between characters so the firmware can drain the 3-deep receive FIFO.
        /// </summary>
        /// <param name="text">Text to type.</param>
        /// <param name="instructionsPerChar">CPU instructions to run after each character.</param>
        public void TypeConsoleText(string text, int instructionsPerChar = 200_000)
        {
            if (text == null) return;
            for (int i = 0; i < text.Length; i++)
            {
                // The FIFO is only three deep, so feed one character then let the
                // firmware's RX interrupt drain it before offering the next.
                while (!_duart.ReceiveByte(0, (byte)text[i]))
                {
                    if (Run(instructionsPerChar) == 0) return;
                }
                Run(instructionsPerChar);
            }
        }

        private void OnDuartTransmit(int channel, byte value)
        {
            // The firmware turns its own '$' newline marker into CR LF via
            // ConsPutCrLf (0x1D32), so the host sees ordinary CR LF here — no
            // translation is needed or wanted.
            if (channel == 0)
            {
                _consoleA.Append((char)value);
                _consolePortA.EmitByteToHost(value);
            }
            else
            {
                _consoleB.Append((char)value);
                _consolePortB.EmitByteToHost(value);
            }
        }

        /// <summary>
        /// Moves any host-typed characters from the console ports into the DUART
        /// receive FIFOs.
        /// </summary>
        /// <remarks>
        /// Called from <see cref="Run"/> between instruction batches rather than on
        /// the host thread, so the FIFO is only touched from the emulation thread.
        /// The FIFO is three deep, so this drains at most that many per pump and
        /// leaves the rest queued for the next batch — feeding more would just
        /// overrun the receiver and lose characters.
        /// </remarks>
        /// <summary>
        /// Presents the card's interrupt sources to the CPU, highest level first.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Two sources are modelled: the SCN2681 on <see cref="DuartInterruptLevel"/>
        /// and the octobus message path on <see cref="OctobusInterruptLevel"/>. The
        /// 68000 services the highest pending level, so DUART traffic wins over an
        /// octobus message — which is correct, since IRQ5 &gt; IRQ3 on this card.
        /// </para>
        /// <para>
        /// <b>Wiring the DUART interrupt is not optional.</b> The firmware enables RX
        /// interrupts (IMR = 0x22) and reads received characters from its IRQ5
        /// handler at 0x1E0C — it never polls the receiver. With the interrupt
        /// unconnected the console prints its banner and prompt perfectly but
        /// silently ignores everything typed, because nothing ever calls the reader.
        /// </para>
        /// </remarks>
        private void UpdatePendingInterrupt()
        {
            int level = 0;

            if (_duart.InterruptAsserted) level = DuartInterruptLevel;
            else if (_obcon.ReceiveAvailable) level = OctobusInterruptLevel;

            if (level > _cpu.PendingInterruptLevel)
            {
                _cpu.PendingInterruptLevel = level;
            }
        }

        private void PumpConsoleInput()
        {
            _duart.LookAtReceiveLine(0);
            _duart.LookAtReceiveLine(1);
        }

        // The next typed character for a channel, at the start of its time on the line. The chip asks only
        // when it has room, so pasted text waits here instead of being lost. That was decided for the host's
        // keyboard; on a real line the characters would go on arriving and be lost.
        private bool TakeTypedCharacter(int channel, out byte value)
            => (channel == 0 ? _consolePortA : _consolePortB).TryDequeueInput(out value);

        /// <summary>Finds a stub by the name it was registered under, or <see langword="null"/>.</summary>
        /// <param name="name">Select name, e.g. "OBCON-33".</param>
        /// <returns>The matching stub, or <see langword="null"/> when there is none.</returns>
        public AccpLoggingStub? FindStub(string name)
        {
            for (int i = 0; i < _stubs.Length; i++)
            {
                if (string.Equals(_stubs[i].Name, name, StringComparison.Ordinal)) return _stubs[i];
            }
            return null;
        }

        /// <summary>Reads a big-endian 16-bit word from the bus.</summary>
        /// <param name="address">Address of the high byte.</param>
        /// <returns>The 16-bit value.</returns>
        public ushort ReadWordBE(uint address)
        {
            return (ushort)((_bus.ReadMemory(address) << 8) | _bus.ReadMemory(address + 1));
        }

        /// <summary>Reads a big-endian 32-bit longword from the bus.</summary>
        /// <param name="address">Address of the most significant byte.</param>
        /// <returns>The 32-bit value.</returns>
        public uint ReadLongBE(uint address)
        {
            return ((uint)_bus.ReadMemory(address) << 24)
                 | ((uint)_bus.ReadMemory(address + 1) << 16)
                 | ((uint)_bus.ReadMemory(address + 2) << 8)
                 | _bus.ReadMemory(address + 3);
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            for (int i = 0; i < _stubs.Length; i++)
            {
                _stubs[i].Reset();
            }

            _duart.Reset();
            _obcon.Reset();
            _cpu.Reset();

            // The identity word lives in SRAM, so it can only be seeded after the
            // CPU is reset — and the firmware's zero-fill would wipe it anyway if we
            // wrote it before the walk-test. Callers that need it must set it after
            // the boot reaches the point where it is read; the config value is stored
            // for that purpose rather than applied blindly here.
            RunState = MachineRunState.Stopped;
        }

        /// <inheritdoc/>
        public override void ColdReset()
        {
            ResetDeviceScheduler();
            base.ColdReset();
        }

        /// <summary>
        /// Writes the configured identity word into <see cref="IdentityWordAddress"/>.
        /// </summary>
        /// <remarks>
        /// Separate from <see cref="Reset"/> on purpose: the firmware zero-fills the
        /// whole 32 KB of SRAM during its walk-test, so anything written before that
        /// completes is destroyed. Call this after the RAM test has finished if a test
        /// needs a specific variant.
        /// </remarks>
        /// <returns><see langword="true"/> when a value was configured and written.</returns>
        public bool ApplyIdentityWord()
        {
            if (_config.IdentityWord == null) return false;
            ushort value = _config.IdentityWord.Value;
            _bus.WriteMemory(IdentityWordAddress, (byte)((value >> 8) & 0xFF));
            _bus.WriteMemory(IdentityWordAddress + 1, (byte)(value & 0xFF));
            return true;
        }

        /// <inheritdoc/>
        public override long Run(int maxInstructions)
        {
            if (maxInstructions <= 0)
            {
                RunState = MachineRunState.Stopped;
                return 0;
            }

            if (IsHeldByDebugger(_cpu)) return 0;
            EnterRunning();
            long executed = 0;
            try
            {
                while (executed < maxInstructions && !StopRequested)
                {
                    // Deliver host keystrokes on the emulation thread, between
                    // batches — never from the host's input thread.
                    PumpConsoleInput();

                    int batch = Math.Min(1024, maxInstructions - (int)executed);
                    for (int i = 0; i < batch; i++)
                    {
                        // Re-present the interrupt sources EVERY instruction, not once
                        // per batch. Two things make the batch-granular version wrong:
                        //
                        //  - UpdatePendingInterrupt only ever RAISES the level, and it
                        //    picks a single highest source. While the DUART asserts
                        //    IRQ5 the octobus IRQ3 is not presented at all, so it can
                        //    only be seen in a window where the DUART happens to be
                        //    quiet. Sampling 1024 instructions apart misses those
                        //    windows; sampling every instruction does not.
                        //  - The receive ISR at 0x0510 takes ONE frame per interrupt,
                        //    so a ten-frame reply needs ten separate interrupts. Any
                        //    that are not presented before MFCRECEIVE's 10000-iteration
                        //    poll expires are lost, and the message never completes.
                        //
                        // The symptom was slice-size-dependent discovery: single
                        // stepping accepted the MFbus reply, Run(16K) did not.
                        //
                        // PERF (measured 2026-07-30, AccpBootTests fixture):
                        //   call present in the inner loop  -> 18.3 s
                        //   call removed from the inner loop -> 50.8 s
                        // Presenting the interrupt every instruction is not a cost, it
                        // is a SPEEDUP of roughly 2.8x. Without it the firmware never
                        // makes progress, so every test that runs until a console
                        // condition appears burns its whole instruction budget instead
                        // of finishing early.
                        //
                        // Everything read here is a bare field anyway —
                        // SCN2681Duart.InterruptAsserted is `_irqAsserted`,
                        // NDOBCON.ReceiveAvailable is `_rxCount > 0`, and
                        // MC68KCpu.PendingInterruptLevel is a plain auto-property — so
                        // there was never a per-instruction cost worth removing.
                        //
                        // Do NOT replace this with an edge-driven scheme to "save
                        // time". It would trade a correctness-critical guarantee for a
                        // measured slowdown. The fixture's wall-clock is dominated by
                        // contention when fixtures run together (the same boot test
                        // takes 4 s alone and 37 s inside the full run), not by this.
                        UpdatePendingInterrupt();

                        // ExecuteOneSafe wraps ExecuteOne in the trap-vectoring catch.
                        // The ACCP firmware installs a full vector table and reports
                        // faults into its own RAM block at 0x113112, so a trap must
                        // dispatch through the table rather than tear the host down.
                        int cycles = _cpu.ExecuteOneSafe();
                        // A CPU waiting in STOP gives its cycles too, so the chips go on and one of
                        // them can wake it. At a breakpoint nothing ran and there are no cycles; a data
                        // breakpoint stops after an instruction, which has them.
                        DeviceScheduler!.ProcessTicks(cycles);
                        if (_cpu.StopMode != StopMode.NONE)
                        {
                            EnterStoppedByCpu(_cpu.StopMode, _cpu.LastStopReason);
                            return executed;
                        }

                        executed++;
                        _watchInstructions++;

                        // Guarded by the address being set, so an unwatched run pays a
                        // single field compare and nothing else.
                        if (WatchWordAddress != 0)
                        {
                            ushort now = ReadWordBE(WatchWordAddress);
                            if (!_watchPrimed)
                            {
                                _watchLastValue = now;
                                _watchPrimed = true;
                            }
                            else if (now != _watchLastValue)
                            {
                                if (WatchWordHits.Count < WatchWordLimit)
                                {
                                    WatchWordHits.Add(new WordWatchHit(
                                        _cpu.State.PPC, _watchLastValue, now, _watchInstructions));
                                }
                                _watchLastValue = now;
                            }
                        }

                        if (TrapPcAddress != 0
                            && _cpu.State.PPC == TrapPcAddress
                            && TrapPcHits.Count < TrapPcLimit)
                        {
                            uint a6 = _cpu.State.A6;
                            TrapPcHits.Add(new PcTrapHit(
                                TrapPcAddress,
                                _cpu.State.D0,
                                a6,
                                ReadWordBE((uint)(a6 + TrapFrameOffset)),
                                _watchInstructions));
                        }
                    }
                }
            }
            finally
            {
                if (RunState == MachineRunState.Running)
                {
                    EnterStopped();
                }
            }
            return executed;
        }

        private static (SystemBus.SystemBus bus, MC68KCpu cpu, AccpLoggingStub[] stubs,
                        SCN2681Duart duart, NDOBCON obcon, AccpMachineConfig config,
                        AccpSignatureReadPort? signaturePort,
                        Nd5000ControlStoreLink? controlStoreLink,
                        IReadOnlyList<RomSlotResult> romReport)
            BuildComponents(AccpMachineConfig config)
        {
            // There are no firmware bytes in the code. The EPROM is the file the ROM lookup
            // finds for the slot: octo.bin in the machine's ROMs folder, or one picked in the
            // ROM Manager. A RomPath in the config is an OVERRIDE for loading a different dump
            // from an explicit file, not the normal path.
            byte[] rom;
            RomSlotResult[] romReport;

            if (config.RomPath == null)
            {
                romReport = ResolveRomReport(null);

                // With no good file the EPROM is EMPTY: 128 KB of zero bytes, and the slot is
                // reported missing. Nothing stands in for the firmware.
                RomSlotResult eprom = romReport[0];
                rom = eprom.IsSatisfied && eprom.Data.Length == RomSize ? eprom.Data : new byte[RomSize];
            }
            else
            {
                // Fail loudly on a missing explicit file. The caller asked for THIS dump by
                // name; silently booting something else (or nothing) would make any resulting
                // behaviour impossible to trust. A clear exception here beats debugging that.
                if (!File.Exists(config.RomPath))
                {
                    throw new FileNotFoundException(
                        "ACCP EPROM image not found at the overriding RomPath. Leave " +
                        "AccpMachineConfig.RomPath null to use the octo.bin in the machine's ROMs folder.", config.RomPath);
                }

                // The explicit file goes through the same lookup, as an override of the slot,
                // so the ROM report names it.
                Dictionary<string, string> overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [RomSlot] = config.RomPath,
                };
                romReport = ResolveRomReport(overrides);
                RomSlotResult eprom = romReport[0];
                if (eprom.State == RomSlotState.SizeMismatch || (eprom.IsSatisfied && eprom.Data.Length != RomSize))
                {
                    throw new InvalidDataException(
                        $"ACCP EPROM image '{config.RomPath}' is {new FileInfo(config.RomPath).Length} bytes; expected exactly {RomSize} " +
                        "(the two AM27C512 halves interleaved even/odd).");
                }
                if (!eprom.IsSatisfied)
                {
                    throw new IOException("ACCP EPROM image '" + config.RomPath + "' could not be read: " + eprom.Message);
                }
                rom = eprom.Data;
            }

            AccpLoggingStub[] stubs = CreateStubs(config.StubReadValue);

            // The ND-5000 data pair is NOT a status register — it carries values, and
            // several selftests read an ERROR COUNT from it and treat zero as success.
            // Leaving it at the blanket 0x00 makes those tests print "completed OK" for
            // hardware that is not present. See AccpMachineConfig.AbsentDeviceDataValue.
            for (int i = 0; i < stubs.Length; i++)
            {
                if (stubs[i].IsMappedAddress(0x00440000) || stubs[i].IsMappedAddress(0x00550000))
                {
                    stubs[i].ReadValue = config.AbsentDeviceDataValue;
                }
            }

            ApplyHandshakeBits(stubs, config);

            // The card's OWN station number, read from 0x900001 low 5 bits at
            // firmware 0x122E before the MFbus scan. Station 0 is illegal on the
            // OCTObus, so a stub returning 0 gives the card an invalid identity. See
            // AccpMachineConfig.StationNumber.
            for (int i = 0; i < stubs.Length; i++)
            {
                if (stubs[i].IsMappedAddress(OwnStationNumberAddress))
                {
                    stubs[i].SetAddressValue(OwnStationNumberAddress, (byte)(config.StationNumber & 0x1F));
                    break;
                }
            }


            // The SCN2681 exposes a canonical 16-byte window; the ACCP wires it on
            // ODD bytes at 0xDD0000 + 2N + 1. GappedAddressDecoder bridges the two
            // with shift 1 / mask 0xF — verified: (addr - 0xDD0000) = 2N+1, >>1 = N.
            SCN2681Duart duart = new SCN2681Duart(0);

            // The OCTObus adapter gate array. Its registers live on two different
            // chip selects, so it hands out one bus view per register rather than
            // claiming a contiguous window.
            NDOBCON obcon = new NDOBCON
            {
                // Keep the controller's idea of our station number in step with the
                // byte the firmware reads from 0x900001, so a future peer model sees
                // one consistent identity.
                StationNumber = (byte)(config.StationNumber & 0x1F)
            };

            // Held in a local rather than inlined into the .Device(...) call so it can
            // also be registered for chip discovery below - MemoryBuilder.Device()
            // installs into the mapper but, unlike .Chip<T>(), does NOT register the
            // instance for `chip.list` / `chip.info`.
            AccpStatusPort statusPort = BuildStatusPort(obcon, config);

            MemoryBuilder memory = new MachineBuilder()
                .WithCpuType(CpuArchitecture.MC68000)
                .Memory()
                    .ROM(RomStart, RomEnd, "ACCP-EPROM").LoadArray(rom)
                    .Ram(RamStart, RamEnd, "ACCP-SRAM")
                    .Device(new GappedAddressDecoder(duart, DuartStart, DuartEnd, shift: 1, mask: 0xF), "SCN2681")
                    .Device(obcon.CreateTransmitPort(OctobusTxDataAddress), "OBCON-TX")
                    .Device(obcon.CreateStatusPort(OctobusTxStatusAddress), "OBCON-STATUS")
                    .Device(obcon.CreateReceivePort(OctobusRxDataAddress), "OBCON-RX")
                    .Device(statusPort, "ACCP-STATUS-66");

            // The signature-matrix read port, when one is configured. It must be
            // registered BEFORE the CMD-22 stub so it wins the 0x220000 window; writes
            // are forwarded to that stub so command traffic still shows up in a trace.
            //
            // Without this the 0x220000 reads return the stub's constant, the transposed
            // matrix at 0x114550 is all zeros, and the firmware always derives CPU model
            // class 3 - which accepts only ND-5800 and ND-5900. See
            // AccpSignatureMatrix for the transpose and the class rules.
            AccpSignatureReadPort? signaturePort = null;
            if (config.SignatureMatrixReads != null)
            {
                AccpLoggingStub? cmdStub = null;
                for (int i = 0; i < stubs.Length; i++)
                {
                    if (stubs[i].IsMappedAddress(CommandPortAddress))
                    {
                        cmdStub = stubs[i];
                        break;
                    }
                }

                if (cmdStub != null)
                {
                    signaturePort = new AccpSignatureReadPort(
                        cmdStub.StartAddress, cmdStub.EndAddress, config.SignatureMatrixReads, cmdStub);
                    memory = memory.Device(signaturePort, signaturePort.Name);
                }
            }

            // ── ND-5000 control-store link ────────────────────────────────────────
            // With an ND-5000 attached, the four windows the firmware uses to reach it stop
            // being logging stubs and become a live port pair: LOAD-CONTROL-STORE really writes
            // microwords, and 0x660000 bit 0 ("control-store operation OK") is EARNED rather
            // than held low. With no ND-5000 the stubs stay exactly as they were, which is the
            // honest model of an absent card - see AccpMachineConfig.ControlStoreSink.
            Nd5000ControlStoreLink? controlStoreLink = null;
            Nd5000LinkWindow[] linkWindows = Array.Empty<Nd5000LinkWindow>();
            if (config.ControlStoreSink != null)
            {
                controlStoreLink = new Nd5000ControlStoreLink(config.ControlStoreSink);
                linkWindows = new[]
                {
                    new Nd5000LinkWindow(controlStoreLink, Nd5000WindowRole.Command, CommandPortAddress),
                    new Nd5000LinkWindow(controlStoreLink, Nd5000WindowRole.Latch, 0x00330000),
                    new Nd5000LinkWindow(controlStoreLink, Nd5000WindowRole.DataLow, 0x00440000),
                    new Nd5000LinkWindow(controlStoreLink, Nd5000WindowRole.DataHigh, 0x00550000)
                };

                for (int i = 0; i < linkWindows.Length; i++)
                {
                    memory = memory.Device(linkWindows[i], linkWindows[i].Name);
                }

                // The live contributor to the status word. Without this the firmware would write
                // microwords successfully and still read "not OK".
                statusPort.LiveHighBits = controlStoreLink;
            }

            for (int i = 0; i < stubs.Length; i++)
            {
                // Skip the command-port stub when the signature port has taken over its
                // window - it stays reachable as that port's write log.
                if (signaturePort != null && stubs[i].IsMappedAddress(CommandPortAddress)) continue;

                // Skip any stub whose window the ND-5000 link now owns.
                bool takenByLink = false;
                for (int w = 0; w < linkWindows.Length; w++)
                {
                    if (stubs[i].IsMappedAddress(linkWindows[w].StartAddress))
                    {
                        takenByLink = true;
                        break;
                    }
                }
                if (takenByLink) continue;

                memory = memory.Device(stubs[i], stubs[i].Name);
            }

            SystemBus.SystemBus bus = memory.Build();

            // ── Chip discovery ────────────────────────────────────────────────────
            // Everything above went in through MemoryBuilder.Device(), which installs
            // the device in the mapper but does NOT call RegisterChipForDiscovery the
            // way .Chip<T>() does. Without the calls below the Cli reports "No chips on
            // the attached machine" for a card that has a DUART, an octobus controller,
            // a live status port and a dozen selects.
            //
            // The DUART is wrapped in a GappedAddressDecoder on the bus, so the chip
            // registered here is the SCN2681 itself - the decoder is address plumbing,
            // not silicon, and has nothing worth inspecting.
            bus.RegisterDevice(duart);
            bus.RegisterDevice(obcon);
            bus.RegisterDevice(statusPort);
            if (signaturePort != null) bus.RegisterDevice(signaturePort);

            for (int i = 0; i < stubs.Length; i++)
            {
                // The command-port stub stays registered even when the signature port
                // has taken its window: it is still the write log for that window, and
                // its access ring is what the census reads.
                bus.RegisterDevice(stubs[i]);
            }

            for (int i = 0; i < linkWindows.Length; i++)
            {
                bus.RegisterDevice(linkWindows[i]);
            }

            MC68KCpu cpu = new MC68KCpu(bus, CpuLevel.M68000);
            return (bus, cpu, stubs, duart, obcon, config, signaturePort, controlStoreLink, romReport);
        }

        /// <summary>
        /// Runs the ROM lookup for the machine's one slot and gives the report the constructor
        /// records.
        /// </summary>
        /// <remarks>
        /// One thing is done on top of the plain lookup: an image picked by an override that is
        /// not 128 KB is reported as a size mismatch, because the lookup takes an override as it
        /// is and the EPROM sockets cannot be fitted with it. A file found by name was already
        /// checked against the slot's size.
        /// </remarks>
        /// <param name="overrides">
        /// Slot id to file path for an explicit file (<see cref="AccpMachineConfig.RomPath"/>), or
        /// <see langword="null"/> for the plain lookup (which still reads the user's own
        /// override file).
        /// </param>
        /// <returns>
        /// One result: the <see cref="RomSlot"/> slot.
        /// </returns>
        private static RomSlotResult[] ResolveRomReport(Dictionary<string, string>? overrides)
        {
            IReadOnlyList<RomSlotResult> resolved = RomManager.Resolve(typeof(AccpMachine), overrides);
            RomSlotResult[] report = new RomSlotResult[resolved.Count];
            for (int i = 0; i < resolved.Count; i++)
            {
                RomSlotResult result = resolved[i];
                if (result.IsSatisfied && result.Data.Length != RomSize)
                {
                    result = new RomSlotResult(result.Slot, RomSlotState.SizeMismatch, result.Required, result.Description,
                        result.ResolvedPath, Array.Empty<byte>(), result.Md5,
                        Path.GetFileName(result.ResolvedPath) + " is " + result.Data.Length
                            + " bytes; the EPROM image is " + RomSize + " bytes");
                }
                report[i] = result;
            }
            return report;
        }

        /// <summary>
        /// Composes the two shared status bytes the firmware polls, and installs them
        /// as stub read overrides.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>The ACCP firmware contains exactly SIX unbounded spin loops</b> — bare
        /// branch-back polls with no timeout and no escape. They are the only ways the
        /// firmware can hang, and <b>the polarity is not uniform</b>:
        /// </para>
        /// <list type="table">
        ///   <listheader><term>Site</term><description>Register / bit — meaning — required level</description></listheader>
        ///   <item><term>0x078BA</term><description><c>0x660000</c> bit 4 — transaction complete — must be SET</description></item>
        ///   <item><term>0x072FC</term><description><c>0x660001</c> bit 0 — MF-bus command done — must be SET</description></item>
        ///   <item><term>0x07384</term><description><c>0x660001</c> bit 0 — MF-bus command done — must be SET</description></item>
        ///   <item><term>0x0591A</term><description><c>0x660001</c> bit 1 — AOB busy — must be CLEAR (<b>this one spins on <c>bne</c></b>)</description></item>
        ///   <item><term>0x07874</term><description><c>0x660001</c> bit 2 — octobus RX available — leave CLEAR</description></item>
        ///   <item><term>0x0789C</term><description><c>0x770007</c> bit 3 — octobus TX ready — must be SET</description></item>
        /// </list>
        /// <para>
        /// Four of the six share the byte at <c>0x660001</c>, so the value must be
        /// COMPOSED here rather than set by whichever handshake was wired last.
        /// </para>
        /// <para>
        /// Bits that must stay LOW matter as much as the ones raised:
        /// </para>
        /// <list type="bullet">
        ///   <item><description><c>0x660001</c> bit 1 = <b>AOB busy</b> — inverted polarity; high makes
        ///   the AOB path spin.</description></item>
        ///   <item><description><c>0x660001</c> bit 2 = octobus RX available. Measured: holding it high
        ///   gets the boot <i>less</i> far, because it was never the blocker and the firmware then
        ///   tries to interpret fabricated frames.</description></item>
        ///   <item><description><c>0x660000</c> bit 0 = <b>control-store operation OK</b>. Raising it
        ///   would make the microprogram selftests print success with no ND-5000 present — a
        ///   fabricated pass.</description></item>
        ///   <item><description><c>0x660000</c> bit 5 steers the firmware into a restart path.</description></item>
        /// </list>
        /// <para>
        /// <b>Modelling caveat.</b> "Transaction complete is always true" works here only
        /// because the firmware never reads <c>0x660000</c> bit 4 before issuing a command. A
        /// real ND-5000 model should instead raise it in response to a command write to
        /// <c>0x220000</c>. Preferred once there is an ND-5000 to respond.
        /// </para>
        /// </remarks>
        /// <summary>
        /// Builds the live status port for <c>0x660000</c>/<c>0x660001</c>.
        /// </summary>
        /// <remarks>
        /// The receive-available bit is NOT passed in — the port reads it from the
        /// controller on every access, so an auto-reply that lands mid-run is seen.
        /// </remarks>
        private static AccpStatusPort BuildStatusPort(NDOBCON obcon, AccpMachineConfig config)
        {
            AccpTransactionStatus high = AccpTransactionStatus.None;
            if (config.HoldTransactionComplete) high |= AccpTransactionStatus.TransactionComplete;

            AccpHandshakeStatus low = AccpHandshakeStatus.None;
            if (config.HoldMfBusCommandDone) low |= AccpHandshakeStatus.MfBusCommandDone;
            if (config.HoldMfBusComplete) low |= AccpHandshakeStatus.MfBusComplete;

            // AobBusy and RestartRequest are never OR'd in — those are the two that
            // must read 0.
            return new AccpStatusPort(obcon, TransactionStatusAddress, high, low);
        }

        private static void ApplyHandshakeBits(AccpLoggingStub[] stubs, AccpMachineConfig config)
        {
            // Compose each shared byte from its flags. AobBusy and RestartRequest are
            // never OR'd in — they are the two that must read 0.
            AccpTransactionStatus high = AccpTransactionStatus.None;
            if (config.HoldTransactionComplete) high |= AccpTransactionStatus.TransactionComplete;

            AccpHandshakeStatus low = AccpHandshakeStatus.None;
            if (config.HoldMfBusCommandDone) low |= AccpHandshakeStatus.MfBusCommandDone;
            if (config.HoldMfBusComplete) low |= AccpHandshakeStatus.MfBusComplete;
            if (config.HoldOctobusReceiveAvailable) low |= AccpHandshakeStatus.OctobusRxAvailable;

            AccpOctobusTxStatus tx = AccpOctobusTxStatus.None;
            if (config.HoldOctobusTransmitReady) tx |= AccpOctobusTxStatus.TransmitReady;

            for (int i = 0; i < stubs.Length; i++)
            {
                if (stubs[i].IsMappedAddress(TransactionStatusAddress))
                {
                    stubs[i].SetAddressValue(TransactionStatusAddress, (byte)high);
                    stubs[i].SetAddressValue(HandshakeStatusAddress, (byte)low);
                }

                if (stubs[i].IsMappedAddress(OctobusTxStatusAddress))
                {
                    stubs[i].SetAddressValue(OctobusTxStatusAddress, (byte)tx);
                }
            }
        }

        /// <summary>
        /// Builds the logging stubs for every peripheral select the firmware is known
        /// to touch.
        /// </summary>
        /// <remarks>
        /// The list has grown twice after being called complete — first 0x44/0x55,
        /// then 0x77 — so each select is given a generous 64 KB window rather than
        /// just the bytes observed. An unmodelled access then lands in the log
        /// instead of becoming a bus error.
        /// </remarks>
        private static AccpLoggingStub[] CreateStubs(byte readValue)
        {
            return new[]
            {
                // Command / function port. Takes discrete command words AND acts as a
                // shift clock (0x0010 / 0x000F pairs) inside transfer sequences.
                new AccpLoggingStub("CMD-22", 0x00220000, 0x0022FFFF, readValue),

                // Write-only control latches, shadowed at 0x1144EE / 0x1144EF.
                new AccpLoggingStub("LATCH-33", 0x00330000, 0x0033FFFF, readValue),

                // 32-bit data pair, low and high halves. Bidirectional: 0x71F8 writes
                // both, issues four commands, then reads both back.
                new AccpLoggingStub("DATA-LO-44", 0x00440000, 0x0044FFFF, readValue),
                new AccpLoggingStub("DATA-HI-55", 0x00550000, 0x0055FFFF, readValue),

                // Status. bit 0 = control-store op OK, bit 1 = AOB busy,
                // bit 2 = message available at 0x880000, bit 4 = MF-bus complete,
                // bits 3 and 5 also tested.
                new AccpLoggingStub("STATUS-66-rest", 0x00660002, 0x0066FFFF, readValue),

                // NOTE: 0x77 and 0x88 are NOT stubbed — the NDOBCON chip owns
                // 0x770004 (TX data), 0x770007 (TX status) and 0x880000 (RX FIFO).
                // Only the surrounding, still-unidentified parts of those selects
                // are logged, so an access outside the known registers still shows
                // up instead of becoming a bus error.
                new AccpLoggingStub("XFER-77-rest", 0x00770008, 0x0077FFFF, readValue),
                new AccpLoggingStub("MSG-88-rest", 0x00880002, 0x0088FFFF, readValue),

                // 0x90 breaks the repeated-nibble pattern but is real: the firmware
                // reads 0x900007 at 0x07D2 and latches it to 0x1143B8.
                new AccpLoggingStub("MISC-90", 0x00900000, 0x0090FFFF, readValue),

                // Real but role unknown — found in the full-image sweep.
                new AccpLoggingStub("UNK-AA", 0x00AA0000, 0x00AAFFFF, readValue),

                // Written 0 in the IRQ7 path immediately before the card restarts.
                new AccpLoggingStub("CTL-BB", 0x00BB0000, 0x00BBFFFF, readValue),
            };
        }
    }
}
