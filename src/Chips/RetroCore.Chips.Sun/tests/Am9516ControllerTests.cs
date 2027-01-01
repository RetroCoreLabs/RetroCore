//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Chips.Sun.SCSI;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// Checks the Am9516A against its data sheet: AMD MOS Microprocessors and Peripherals Data Book
    /// 1985, pages 2-399 to 2-424. The page is named at each test.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public class Am9516ControllerTests
    {
        // Register numbers of channel 1 (Figure 3, page 2-402).
        private const int MasterMode = 0x38;
        private const int Command = 0x2E;
        private const int Status = 0x2E;
        private const int ChainLow = 0x22;
        private const int ChainHigh = 0x26;
        private const int CurrentBLow = 0x02;
        private const int CurrentALow = 0x0A;
        private const int CurrentAHigh = 0x1A;
        private const int InterruptSave = 0x2A;
        private const int CurrentCount = 0x32;
        private const int ModeLow = 0x52;
        private const int ModeHigh = 0x56;

        // Commands (Figure 19, page 2-420), channel 1.
        private const ushort CommandReset = 0x00;
        private const ushort CommandClearEnable = 0x30;
        private const ushort CommandSetEnable = 0x32;
        private const ushort CommandClearPending = 0x24;
        private const ushort CommandStartChain = 0xA0;

        // Status bits (Figure 6, page 2-404).
        private const int Enabled = 1 << 15;
        private const int Pending = 1 << 13;
        private const int ChainAborted = 1 << 12;
        private const int NoReload = 1 << 11;
        private const int WaitingForBus = 1 << 10;
        private const int SecondInterrupt = 1 << 9;
        private const int EndOfProcess = 1 << 1;
        private const int TerminalCount = 1 << 0;

        private const uint Table = 0x051000;

        private FakeBoard _board = null!;
        private Am9516Controller _chip = null!;

        /// <summary>
        /// A chip on a board that only keeps notes.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _board = new FakeBoard();
            _chip = new Am9516Controller(_board);
            _board.Chip = _chip;
        }

        private int StatusNow() => _chip.Read(Status);

        // Writes a chain table and starts channel 1 on it.
        private void Start(params ushort[] table)
        {
            for (int i = 0; i < table.Length; i++) _board.Memory[Table + ((uint)i * 2)] = table[i];
            _chip.Write(MasterMode, 1);
            _chip.Write(ChainHigh, 0x0500);
            _chip.Write(ChainLow, 0x1000);
            _chip.Write(Command, CommandStartChain);
        }

        // A table for words from the device to memory at 0x061000: ARB, count, mode.
        private void StartReceive(ushort count, ushort modeLow) => Start(0x0182, 0x0600, 0x1000, count, 0x0000, modeLow);

        private bool Word()
        {
            _chip.SetRequest(true);
            bool moved = _chip.ServeRequest();
            _chip.SetRequest(false);
            return moved;
        }

        /// <summary>
        /// A reset leaves CA and NAC set, so a start command is not heard until an address is loaded
        /// (pages 2-403 and 2-420).
        /// </summary>
        [Test]
        public void Reset_ChannelWaitsForAChainAddress()
        {
            Assert.That(StatusNow(), Is.EqualTo(ChainAborted | NoReload));
            _chip.Write(MasterMode, 1);
            _chip.Write(Command, CommandStartChain);
            Assert.That(_board.Reads, Is.Empty);

            _chip.Write(ChainLow, 0x1000);
            Assert.That(StatusNow(), Is.EqualTo(NoReload));
        }

        /// <summary>
        /// The CPU writes and reads back the address and count registers of both channels, each in its own
        /// place (Figure 3).
        /// </summary>
        [Test]
        public void CpuWrites_ReachEveryAddressAndCountRegister()
        {
            int[] registers =
            {
                0x00, 0x02, 0x04, 0x06, 0x08, 0x0A, 0x0C, 0x0E, 0x10, 0x12, 0x14, 0x16, 0x18, 0x1A, 0x1C, 0x1E,
                0x30, 0x32, 0x34, 0x36,
            };
            for (int i = 0; i < registers.Length; i++) _chip.Write(registers[i], (ushort)(0x1100 + i));
            for (int i = 0; i < registers.Length; i++)
            {
                Assert.That(_chip.Read(registers[i]), Is.EqualTo(0x1100 + i), $"register {registers[i]:X2}");
            }
        }

        /// <summary>
        /// The reload word names the registers; they come in the order of its bits from 9 down, an
        /// address as two words with the upper one first (pages 2-406 and 2-407).
        /// </summary>
        [Test]
        public void Chaining_LoadsTheRegistersTheReloadWordNames()
        {
            Start(0x0382, 0x1200, 0x3456, 0x7800, 0x9ABC, 0x0123, 0x0004, 0x00D2);

            Assert.That(_chip.Read(CurrentAHigh), Is.EqualTo(0x1200));
            Assert.That(_chip.Read(CurrentALow), Is.EqualTo(0x3456));
            Assert.That(_chip.Read(0x12), Is.EqualTo(0x7800));
            Assert.That(_chip.Read(CurrentBLow), Is.EqualTo(0x9ABC));
            Assert.That(_chip.Read(CurrentCount), Is.EqualTo(0x0123));
            Assert.That(_chip.Read(ModeHigh), Is.EqualTo(0x0004));
            Assert.That(_chip.Read(ModeLow), Is.EqualTo(0x00D2));
            Assert.That(_board.Reads, Has.Count.EqualTo(8));
            Assert.That(_chip.Read(ChainLow), Is.EqualTo(0x1010), "the chain address counts on");
            Assert.That(StatusNow(), Is.Zero);
        }

        /// <summary>
        /// The flip bit picks the direction: from the address in ARA to the device, or from the device to the
        /// address in ARB (page 2-415). The address counts by 2, the count by 1.
        /// </summary>
        [Test]
        public void Flyby_MovesAWordEachRequest()
        {
            StartReceive(3, 0x0012);
            Assert.That(Word(), Is.True);
            Assert.That(Word(), Is.True);
            Assert.That(_board.Cycles, Is.EqualTo(new[] { "in 061000", "in 061002" }));
            Assert.That(_chip.Read(CurrentCount), Is.EqualTo(1));
            Assert.That(_chip.Read(CurrentBLow), Is.EqualTo(0x1004));

            _board.Cycles.Clear();
            Start(0x0282, 0x07FF, 0xFFFE, 2, 0x0000, 0x0002);
            // The tag 0xFF has "hold" in bits 4 and 3; take a counting one, over a 64 KB edge.
            _chip.Write(CurrentAHigh, 0x0700);
            Word();
            Word();
            Assert.That(_board.Cycles, Is.EqualTo(new[] { "out 07FFFE", "out 080000" }));
        }

        /// <summary>
        /// Tag bits 4 and 3 count the address up, down or not at all (Figure 5, page 2-403).
        /// </summary>
        /// <param name="tag">
        /// The low byte of the upper address word.
        /// </param>
        /// <param name="expected">
        /// The low address word after one transfer from 0x1000.
        /// </param>
        [TestCase(0x00, 0x1002)]
        [TestCase(0x08, 0x0FFE)]
        [TestCase(0x10, 0x1000)]
        [TestCase(0x18, 0x1000)]
        public void AddressTag_PicksTheStep(int tag, int expected)
        {
            Start(0x0182, (ushort)(0x0600 | tag), 0x1000, 5, 0, 0x0012);
            Word();
            Assert.That(_chip.Read(CurrentBLow), Is.EqualTo(expected));
        }

        /// <summary>
        /// At count zero the channel stops: TC and, with nothing to reload, NAC (pages 2-404 and 2-419).
        /// </summary>
        [Test]
        public void TerminalCount_StopsTheChannel()
        {
            StartReceive(1, 0x0012);
            Assert.That(Word(), Is.True);
            Assert.That(StatusNow(), Is.EqualTo(NoReload | TerminalCount));
            Assert.That(Word(), Is.False);
            Assert.That(_board.Cycles, Has.Count.EqualTo(1));
        }

        /// <summary>
        /// Interrupt on EOP is not interrupt on terminal count: each has its bit in the mode (Figure 8, page 2-405).
        /// </summary>
        /// <param name="mode">
        /// The low mode word.
        /// </param>
        /// <param name="external">
        /// True when the board drives EOP, false when the count runs out.
        /// </param>
        /// <param name="interrupt">
        /// True when the chip must interrupt.
        /// </param>
        [TestCase(0x0092, false, false)]
        [TestCase(0x0092, true, true)]
        [TestCase(0x0212, false, true)]
        [TestCase(0x0212, true, false)]
        public void Interrupt_ComesForTheReasonTheModeNames(int mode, bool external, bool interrupt)
        {
            StartReceive((ushort)(external ? 9 : 1), (ushort)mode);
            _chip.Write(Command, CommandSetEnable);
            _board.EndOfProcessOnCycle = external;
            Word();

            Assert.That(_chip.InterruptOutput, Is.EqualTo(interrupt));
            Assert.That(StatusNow() & 3, Is.EqualTo(external ? EndOfProcess : TerminalCount));
            Assert.That(StatusNow() & Pending, Is.EqualTo(interrupt ? Pending : 0));
        }

        /// <summary>
        /// The output follows IP only while CIE is set (page 2-419).
        /// </summary>
        [Test]
        public void InterruptOutput_NeedsTheEnableBit()
        {
            StartReceive(1, 0x0212);
            Word();
            Assert.That(_chip.InterruptOutput, Is.False);

            _chip.Write(Command, CommandSetEnable);
            Assert.That(_chip.InterruptOutput, Is.True);
            Assert.That(StatusNow() & Enabled, Is.EqualTo(Enabled));
            _chip.Write(Command, CommandClearEnable);
            Assert.That(_chip.InterruptOutput, Is.False);
            _chip.Write(Command, CommandSetEnable);
            _chip.Write(Command, CommandClearPending);
            Assert.That(_chip.InterruptOutput, Is.False);
            Assert.That(_board.OutputChanges, Is.EqualTo(4));
        }

        /// <summary>
        /// A second end while the first interrupt waits sets SIP and holds the chaining back until the first
        /// is cleared (page 2-419).
        /// </summary>
        [Test]
        public void SecondInterrupt_HoldsTheChainBack()
        {
            // Interrupt and chain on terminal count; the table names itself as the next one.
            Start(0x0183, 0x0600, 0x1000, 1, 0x0000, 0x8212, 0x0500, 0x1000);
            _chip.Write(Command, CommandSetEnable);

            Word();
            Assert.That(StatusNow() & (Pending | SecondInterrupt), Is.EqualTo(Pending));
            Assert.That(_chip.Read(CurrentCount), Is.EqualTo(1), "chained and ready again");
            int reads = _board.Reads.Count;

            Word();
            Assert.That(StatusNow() & (Pending | SecondInterrupt), Is.EqualTo(Pending | SecondInterrupt));
            Assert.That(_board.Reads, Has.Count.EqualTo(reads));
            Assert.That(Word(), Is.False);

            _chip.Write(Command, CommandClearPending);
            Assert.That(StatusNow() & (Pending | SecondInterrupt), Is.EqualTo(Pending));
            Assert.That(_chip.InterruptOutput, Is.True);
            Assert.That(_board.Reads, Has.Count.EqualTo(reads + 8));
            Assert.That(Word(), Is.True);
        }

        /// <summary>
        /// Base to current reload puts addresses and count back and lets the channel go on (page 2-419).
        /// </summary>
        [Test]
        public void BaseReload_StartsTheOperationAgain()
        {
            // ARB, count, base ARB, base count, mode with reload on terminal count.
            Start(0x01B2, 0x0600, 0x1000, 1, 0x0600, 0x2000, 2, 0x0000, 0x1012);
            Word();
            Assert.That(_chip.Read(CurrentBLow), Is.EqualTo(0x2000));
            Assert.That(_chip.Read(CurrentCount), Is.EqualTo(2));
            Assert.That(StatusNow() & NoReload, Is.Zero);
            Assert.That(Word(), Is.True);
        }

        /// <summary>
        /// EOP while the chain table is read stops the channel and interrupts (pages 2-403 and 2-404).
        /// </summary>
        [Test]
        public void EndOfProcessInTheChain_AbortsIt()
        {
            _chip.Write(Command, CommandSetEnable);
            _board.EndOfProcessOnCycle = true;
            StartReceive(4, 0x0012);

            Assert.That(StatusNow() & (ChainAborted | NoReload), Is.EqualTo(ChainAborted | NoReload));
            Assert.That(_board.Reads, Has.Count.EqualTo(1));
            Assert.That(_chip.InterruptOutput, Is.True);
            Assert.That(_chip.Read(InterruptSave) & (1 << 12), Is.Not.Zero);
        }

        /// <summary>
        /// Without chip enable in the master mode register the channel cannot take the bus and says so (pages
        /// 2-402 and 2-403).
        /// </summary>
        [Test]
        public void ChipEnable_LetsTheChannelRun()
        {
            StartReceive(4, 0x0012);
            _chip.Write(MasterMode, 0);
            _chip.SetRequest(true);
            Assert.That(_chip.ServeRequest(), Is.False);
            Assert.That(StatusNow() & WaitingForBus, Is.EqualTo(WaitingForBus));

            _chip.Write(MasterMode, 1);
            Assert.That(_chip.ServeRequest(), Is.True);
            Assert.That(StatusNow() & WaitingForBus, Is.Zero);
        }

        /// <summary>
        /// The reset command clears the enable and the interrupt bits (page 2-420).
        /// </summary>
        [Test]
        public void ResetCommand_ClearsTheInterrupt()
        {
            StartReceive(1, 0x0212);
            _chip.Write(Command, CommandSetEnable);
            Word();
            _chip.Write(Command, CommandReset);
            Assert.That(_chip.InterruptOutput, Is.False);
            Assert.That(StatusNow(), Is.EqualTo(ChainAborted | NoReload));
            Assert.That(_chip.Read(MasterMode), Is.Zero);
        }

        private sealed class FakeBoard : IAm9516Board
        {
            public readonly Dictionary<uint, ushort> Memory = new Dictionary<uint, ushort>();
            public readonly List<uint> Reads = new List<uint>();
            public readonly List<string> Cycles = new List<string>();
            public Am9516Controller Chip = null!;
            public bool EndOfProcessOnCycle;
            public int OutputChanges;

            public ushort ReadMemory(uint address)
            {
                Reads.Add(address);
                if (EndOfProcessOnCycle) Chip.EndOfProcess();
                return Memory[address];
            }

            public void DeviceToMemory(uint address) => Cycle($"in {address:X6}");

            public void MemoryToDevice(uint address) => Cycle($"out {address:X6}");

            public void InterruptOutputChanged() => OutputChanges++;

            private void Cycle(string text)
            {
                Cycles.Add(text);
                if (EndOfProcessOnCycle) Chip.EndOfProcess();
            }
        }
    }
}
