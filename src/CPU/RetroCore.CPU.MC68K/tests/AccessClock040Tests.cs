//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// The caches of a 68040 and a 68060: which accesses cost time on the bus. The rules are in section 4 of the M68040
    /// User's Manual and section 5 of the M68060 User's Manual.
    /// </summary>
    [TestFixture]
    public class AccessClock040Tests
    {
        private const uint Program = 0x1000;
        private const uint Stack = 0x8000;
        private const uint Data = 0x3000;
        private const uint Handler = 0x2000;

        private const uint BothOn040 = 0x8000_8000;
        private const uint InstructionsOnly = 0x0000_8000;

        // A transparent block for all addresses and both privileges. Bits 6 and 5 are the cache mode (figure 3-5).
        private const uint AllMemory = 0x00FF_C000;
        private const uint CopyBack = 0x20;
        private const uint Serialized = 0x40;
        private const uint NotSerialized = 0x60;

        private const ushort Nop = 0x4E71;

        private MockSystemBus _bus = null!;
        private MC68KCpu _cpu = null!;
        private Notes _notes = null!;

        private sealed class Notes : ICpuAccessClock
        {
            public readonly List<string> Seen = new List<string>();
            public bool IsDataCachable = true;

            public int BeforeAccess(int clocks, uint address, bool isWrite)
            {
                Seen.Add((isWrite ? "W" : "R") + address.ToString("X"));
                return 0;
            }

            public void AfterInstruction(int clocks)
            {
            }

            public bool Is32BitsWide(uint address) => true;

            public bool MayCache(uint address, bool isInstruction) => isInstruction || IsDataCachable;
        }

        [SetUp]
        public void SetUp() => Start(CpuLevel.M68040, BothOn040);

        private void Start(CpuLevel level, uint cacheControl)
        {
            _bus = new MockSystemBus();
            _bus.WriteMemory32(0, Stack);
            _bus.WriteMemory32(4, Program);
            _notes = new Notes();
            _cpu = new MC68KCpu(_bus, level);
            _cpu.AttachAccessClock(_notes);
            _cpu.Reset();
            Execute(0xF4D8);   // CINVA BC: a reset leaves the caches as they are
            _cpu.State.D7 = cacheControl;
            Execute(0x4E7B, 0x7002);   // MOVEC D7,CACR
        }

        // One instruction at the start of a line of its own, so its fetch is not among the accesses that are looked at.
        private List<string> Execute(params ushort[] words)
        {
            for (int i = 0; i < words.Length; i++) _bus.WriteMemory16(Program + (uint)(i * 2), words[i]);
            _cpu.State.PC = Program;
            _cpu.State.FetchedAddress = CpuState.NothingFetched;
            _notes.Seen.Clear();
            _cpu.ExecuteOneSafe();
            List<string> data = new List<string>();
            for (int i = 0; i < _notes.Seen.Count; i++)
            {
                uint address = System.Convert.ToUInt32(_notes.Seen[i].Substring(1), 16);
                if (address < Program || address >= Program + 0x10) data.Add(_notes.Seen[i]);
            }
            return data;
        }

        private List<string> Read(uint address)
        {
            _cpu.State.A0 = address;
            return Execute(0x2010);   // MOVE.L (A0),D0
        }

        private List<string> Write(uint address, uint value = 0)
        {
            _cpu.State.A0 = address;
            _cpu.State.D0 = value;
            return Execute(0x2080);   // MOVE.L D0,(A0)
        }

        private void SetDataMode(uint mode)
        {
            _cpu.State.D7 = AllMemory | mode;
            Execute(0x4E7B, 0x7006);   // MOVEC D7,DTT0
        }

        private void SetInstructionMode(uint mode)
        {
            _cpu.State.D7 = AllMemory | mode;
            Execute(0x4E7B, 0x7004);   // MOVEC D7,ITT0
        }

        private void RunLoop(int rounds)
        {
            // Six instructions over two lines: NOP five times and a branch back.
            uint at = Handler + 8;
            for (uint i = 0; i < 5; i++) _bus.WriteMemory16(at + (i * 2), Nop);
            _bus.WriteMemory16(at + 10, 0x60F4);
            _cpu.State.PC = at;
            _notes.Seen.Clear();
            for (int i = 0; i < rounds * 6; i++) _cpu.ExecuteOneSafe();
        }

        [TestCase(CpuLevel.M68040)]
        [TestCase(CpuLevel.M68060)]
        public void ALoop_IsReadOnce_AsWholeLines_FromTheWantedLongOn(CpuLevel level)
        {
            Start(level, BothOn040);

            RunLoop(rounds: 1);
            Assert.That(_notes.Seen, Is.EqualTo(new[] { "R2008", "R200C", "R2000", "R2004", "R2010", "R2014", "R2018", "R201C" }));

            RunLoop(rounds: 3);
            Assert.That(_notes.Seen, Is.Empty);
        }

        [Test]
        public void WithTheInstructionCacheOff_EachRoundIsReadAgain()
        {
            Start(CpuLevel.M68040, 0x8000_0000);

            RunLoop(rounds: 3);

            Assert.That(_notes.Seen, Has.Count.EqualTo(9));
        }

        [TestCase(Serialized)]
        [TestCase(NotSerialized)]
        public void ALoopInABlockThatIsNotCached_IsReadInEachRound(uint mode)
        {
            SetInstructionMode(mode);

            RunLoop(rounds: 3);

            Assert.That(_notes.Seen, Has.Count.EqualTo(9));
        }

        [Test]
        public void TheSecondReadOfALine_CostsNothing_AndStillReadsTheBus()
        {
            Assert.That(Read(Data + 4), Is.EqualTo(new[] { "R3004", "R3008", "R300C", "R3000" }));

            // Memory is changed behind the processor: each read goes to the bus, so the new value is seen.
            _bus.WriteMemory32(Data + 8, 0x1234_5678);
            Assert.That(Read(Data + 8), Is.Empty);
            Assert.That(_cpu.State.D0, Is.EqualTo(0x1234_5678u));
        }

        [Test]
        public void AHit_IsShorterThanAnAccessToTheBus()
        {
            Read(Data);
            int inside = ClocksOfRead();

            SetDataMode(Serialized);
            Assert.That(ClocksOfRead() - inside, Is.EqualTo(2));   // one bus cycle, C1 and C2 (section 7.4.1)
        }

        private int ClocksOfRead()
        {
            Execute(Nop);
            _bus.WriteMemory16(Program, 0x2010);
            _cpu.State.PC = Program;
            _cpu.State.FetchedAddress = CpuState.NothingFetched;
            _cpu.State.A0 = Data;
            return _cpu.ExecuteOneSafe();
        }

        [Test]
        public void WithTheDataCacheOff_EachReadIsOneAccess()
        {
            Start(CpuLevel.M68040, InstructionsOnly);

            Assert.That(Read(Data), Is.EqualTo(new[] { "R3000" }));
            Assert.That(Read(Data), Is.EqualTo(new[] { "R3000" }));
        }

        [Test]
        public void WriteThrough_WritesEachTime_AndAMissBringsNoLineIn()
        {
            Assert.That(Write(Data), Is.EqualTo(new[] { "W3000" }));
            Assert.That(Read(Data), Has.Count.EqualTo(4));
            Assert.That(Write(Data), Is.EqualTo(new[] { "W3000" }));
            Assert.That(Read(Data), Is.Empty);
        }

        [Test]
        public void CopyBack_BringsTheLineIn_AndWritesItWhenItIsPushed()
        {
            SetDataMode(CopyBack);

            Assert.That(Write(Data + 4, 0xCAFE), Is.EqualTo(new[] { "R3004", "R3008", "R300C", "R3000" }));
            Assert.That(_bus.ReadMemory32(Data + 4), Is.EqualTo(0xCAFEu), "memory always has the data, only the time comes later");
            Assert.That(Write(Data + 4), Is.Empty);

            Assert.That(Execute(0xF478), Is.EqualTo(new[] { "W3004" }), "CPUSHA DC with one long that was written");
            Assert.That(Execute(0xF478), Is.Empty);
            Assert.That(Read(Data), Has.Count.EqualTo(4), "a push also takes the line out");
        }

        [Test]
        public void ALineWithTwoWrittenLongs_IsPushedWhole()
        {
            SetDataMode(CopyBack);
            Write(Data);
            Write(Data + 12);

            Assert.That(Execute(0xF478), Is.EqualTo(new[] { "W3000", "W3004", "W3008", "W300C" }));
        }

        [Test]
        public void A68060_PushesAWholeLine_ForOneWrittenLong_AndCanKeepIt()
        {
            const uint KeepPushed = 0x1000_0000;   // DPI
            Start(CpuLevel.M68060, BothOn040 | KeepPushed);
            SetDataMode(CopyBack);
            Write(Data);

            Assert.That(Execute(0xF478), Has.Count.EqualTo(4));
            Assert.That(Execute(0xF478), Is.Empty);
            Assert.That(Read(Data), Is.Empty);
        }

        [Test]
        public void A68060_BringsNothingNewIn_WhenItIsToldSo()
        {
            const uint NoNewData = 0x4000_0000;    // NAD
            Start(CpuLevel.M68060, BothOn040 | NoNewData);
            SetDataMode(CopyBack);

            Assert.That(Read(Data), Has.Count.EqualTo(4));
            Assert.That(Read(Data), Has.Count.EqualTo(4));
            Assert.That(Write(Data), Is.EqualTo(new[] { "W3000" }));
        }

        [Test]
        public void AnAccessThatIsNotCached_PushesTheLineFirst()
        {
            SetDataMode(CopyBack);
            Write(Data);
            SetDataMode(Serialized);

            Assert.That(Read(Data), Is.EqualTo(new[] { "W3000", "R3000" }));
            Assert.That(Read(Data), Is.EqualTo(new[] { "R3000" }));
        }

        [Test]
        public void ADeviceThatRefuses_IsReadAsALine_AndNotKept()
        {
            _notes.IsDataCachable = false;

            Assert.That(Read(Data), Has.Count.EqualTo(4));
            Assert.That(Read(Data), Has.Count.EqualTo(4));
        }

        // CINVL, CINVP and CINVA of the data cache with A1: which of two lines in one page and one in the next are out.
        [TestCase((ushort)0xF449, true, false, false)]
        [TestCase((ushort)0xF451, true, true, false)]
        [TestCase((ushort)0xF458, true, true, true)]
        [TestCase((ushort)0xF498, false, false, false)]   // the cache of instructions
        public void Cinv_TakesOutALine_APage_OrAll(ushort opcode, bool first, bool second, bool other)
        {
            Read(Data);
            Read(Data + 0x20);
            Read(Data + 0x1000);
            _cpu.State.A1 = Data + 4;

            Execute(opcode);

            Assert.That(Read(Data).Count != 0, Is.EqualTo(first));
            Assert.That(Read(Data + 0x20).Count != 0, Is.EqualTo(second));
            Assert.That(Read(Data + 0x1000).Count != 0, Is.EqualTo(other));
        }

        [TestCase(CpuLevel.M68040, 0x400u)]
        [TestCase(CpuLevel.M68060, 0x800u)]
        public void FourLinesOfASetStay_AndTheFifthTakesAPlace(CpuLevel level, uint distance)
        {
            Start(level, BothOn040);
            for (uint i = 0; i < 4; i++) Read(Data + (i * distance));
            for (uint i = 0; i < 4; i++) Assert.That(Read(Data + (i * distance)), Is.Empty);

            Read(Data + (4 * distance));

            int gone = 0;
            for (uint i = 0; i < 4; i++) gone += Read(Data + (i * distance)).Count != 0 ? 1 : 0;
            Assert.That(gone, Is.GreaterThan(0));
        }

        [Test]
        public void ALineThatWasWritten_IsPushedWhenItsPlaceIsTaken()
        {
            SetDataMode(CopyBack);
            for (uint i = 0; i < 4; i++) Write(Data + (i * 0x400));

            List<string> fifth = Read(Data + 0x1000);

            Assert.That(fifth, Has.Count.EqualTo(5));
            Assert.That(fifth.FindAll(s => s[0] == 'W'), Has.Count.EqualTo(1));
        }

        [Test]
        public void TheStackOfAnException_BringsNoLineIn()
        {
            SetDataMode(CopyBack);
            _bus.WriteMemory32(0x80, Handler);

            Execute(0x4E40);   // TRAP #0

            Assert.That(Read(Stack - 4), Has.Count.EqualTo(4));
        }

        [Test]
        public void Tas_GoesPastTheCache_AndTakesTheLineOut()
        {
            Read(Data);
            _cpu.State.A0 = Data;

            Assert.That(Execute(0x4AD0), Is.EqualTo(new[] { "R3000", "W3000" }));
            Assert.That(Read(Data), Has.Count.EqualTo(4));
        }

        [Test]
        public void Move16_ReadsFromTheCache_ButBringsNothingIn()
        {
            Read(Data);
            _cpu.State.A0 = Data;
            _cpu.State.A1 = Data + 0x100;

            // MOVE16 (A0)+,(A1)+
            Assert.That(Execute(0xF620, 0x9000), Is.EqualTo(new[] { "W3100", "W3104", "W3108", "W310C" }));
            Assert.That(Read(Data + 0x100), Has.Count.EqualTo(4));
        }

        [TestCase(0x00u, 0)]
        [TestCase(Serialized, 1)]
        public void TheCacheModeOfAPage_IsTaken(uint mode, int expected)
        {
            // One table for everything: root 0x4000, pointer 0x4200, page 0x4400, each page at its own address.
            _bus.WriteMemory32(0x4000, 0x4200 | 2);
            _bus.WriteMemory32(0x4200, 0x4400 | 2);
            for (uint i = 0; i < 64; i++) _bus.WriteMemory32(0x4400 + (i * 4), (i << 12) | 0x18 | (i == Data >> 12 ? mode : 0) | 1);
            _cpu.State.D7 = 0x4000;
            Execute(0x4E7B, 0x7807);   // MOVEC D7,SRP
            _cpu.State.D7 = 0x8000;
            Execute(0x4E7B, 0x7003);   // MOVEC D7,TC

            Read(Data);

            Assert.That(Read(Data), Has.Count.EqualTo(expected));
        }

        [Test]
        public void TheDefaultModeOfA68060_IsTaken()
        {
            Start(CpuLevel.M68060, BothOn040);
            const uint DataNotCached = 0x200;   // DCO = 10
            _cpu.State.D7 = DataNotCached;
            Execute(0x4E7B, 0x7003);

            Assert.That(Read(Data), Has.Count.EqualTo(1));
            Assert.That(Read(Data), Has.Count.EqualTo(1));
        }

        [Test]
        public void AReset_SwitchesTheCachesOff_AndLeavesTheLines()
        {
            Read(Data);
            _cpu.Reset();
            Assert.That(Read(Data), Has.Count.EqualTo(1));

            _cpu.State.D7 = BothOn040;
            Execute(0x4E7B, 0x7002);

            Assert.That(Read(Data), Is.Empty);
        }

        [Test]
        public void ADebuggerThatWatches_ChangesNothing()
        {
            Read(Data);
            List<uint> watched = new List<uint>();
            _cpu.WatchLogicalAccesses((address, space, value, isWrite, name, type) => watched.Add(address));

            Assert.That(Read(Data), Is.Empty);
            Assert.That(Read(Data + 0x40), Has.Count.EqualTo(4));
            Assert.That(watched, Does.Contain(Data).And.Contain(Data + 0x40));
        }
    }
}
