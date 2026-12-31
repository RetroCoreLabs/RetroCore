//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Scheduling;
using RetroCore.CPU.Base.Perf;
using NUnit.Framework;

namespace RetroCore.CPU.S370.Tests
{
    /// <summary>
    /// How many instructions a second the core runs: single instructions and an instruction mix,
    /// in real mode, with dynamic address translation, and with translation plus what MVS keeps on
    /// (the timers, the channels, a nonzero key in the problem state).
    /// </summary>
    /// <remarks>
    /// The difference between two cases is what one part of the instruction cycle costs. Results go
    /// to the package's <c>perf/perf-history.jsonl</c>, one line per case and run. Only the
    /// 1,000,000 instructions/second floor fails the test (s370-cpu-plan.md, item 11).
    /// </remarks>
    [TestFixture]
    [Category("Performance")]
    public sealed class S370HotPathPerfTests
    {
        /// <summary>Main storage: 1 MB.</summary>
        private const uint Storage = 0x100000;

        /// <summary>Instructions measured per round.</summary>
        private const int Instructions = 2_000_000;

        /// <summary>Rounds; the fastest is recorded.</summary>
        private const int Rounds = 7;

        /// <summary>The floor every case but the long move must reach.</summary>
        private const double Floor = 1_000_000.0;

        // A move of 256 bytes is 512 accesses of the bus, one for each byte fetched and stored.
        private const double LongMoveFloor = 200_000.0;

        /// <summary>Where the program is (a logical address).</summary>
        private const uint Program = 0x10000;

        /// <summary>Where the data is (a logical address).</summary>
        private const uint Data = 0x22000;

        /// <summary>Translation is on, and each logical page is another real page.</summary>
        private const int Dat = 1;

        /// <summary>External and I/O masks on, both timer submasks on, a clock and channels attached.</summary>
        private const int Masks = 2;

        /// <summary>The PSW key is 8, problem state, and the storage keys match.</summary>
        private const int Key8 = 4;

        /// <summary>The compute loop: 16 common instructions of four formats.</summary>
        private static readonly byte[] s_mix =
        {
            0x58, 0x30, 0xD0, 0x00,               // L    3,0(,13)
            0x5A, 0x30, 0xD0, 0x04,               // A    3,4(,13)
            0x50, 0x30, 0xD0, 0x08,               // ST   3,8(,13)
            0x41, 0x43, 0x00, 0x01,               // LA   4,1(3)
            0x18, 0x64,                           // LR   6,4
            0x17, 0x65,                           // XR   6,5
            0x1A, 0x56,                           // AR   5,6
            0x59, 0x30, 0xD0, 0x08,               // C    3,8(,13)
            0x47, 0x70, 0xC0, 0x00,               // BNE  0(,12)
            0x43, 0x70, 0xD0, 0x0B,               // IC   7,11(,13)
            0x42, 0x70, 0xD0, 0x10,               // STC  7,16(,13)
            0x89, 0x70, 0x00, 0x02,               // SLL  7,2
            0xD2, 0x07, 0xD0, 0x14, 0xD0, 0x00,   // MVC  20(8,13),0(13)
            0x95, 0x00, 0xD0, 0x10,               // CLI  16(13),0
            0x47, 0x80, 0xC0, 0x00,               // BE   0(,12)
            0x46, 0x20, 0xC0, 0x00,               // BCT  2,0(,12)
        };

        /// <summary>Measure one case and record it.</summary>
        /// <param name="name">What the history file calls it.</param>
        /// <param name="code">The instructions, in hexadecimal, repeated to 16 and followed by a branch back.</param>
        /// <param name="mode">The machine's state: the sum of <see cref="Dat"/>, <see cref="Masks"/> and <see cref="Key8"/>.</param>
        [TestCase("BranchToSelf", "", 0)]
        [TestCase("BranchToSelfDat", "", Dat)]
        [TestCase("BranchToSelfMvs", "", Dat | Masks | Key8)]
        [TestCase("LoadRegister", "1834", 0)]
        [TestCase("LoadRegisterDat", "1834", Dat)]
        [TestCase("LoadRegisterMasks", "1834", Masks)]
        [TestCase("LoadRegisterKey8", "1834", Key8)]
        [TestCase("Load", "5830D000", 0)]
        [TestCase("LoadDat", "5830D000", Dat)]
        [TestCase("Store", "5030D000", 0)]
        [TestCase("StoreDat", "5030D000", Dat)]
        [TestCase("LoadMultiple12Dat", "980BD100", Dat)]
        [TestCase("Move8", "D207D014D000", 0)]
        [TestCase("Move8Dat", "D207D014D000", Dat)]
        [TestCase("Move256Dat", "D2FFD200D000", Dat)]
        [TestCase("Compare8Dat", "D507D014D000", Dat)]
        [TestCase("InstructionMix", "mix", 0)]
        [TestCase("InstructionMixDat", "mix", Dat)]
        [TestCase("InstructionMixMvs", "mix", Dat | Masks | Key8)]
        public void Instruction_rate_is_recorded_and_the_floor_holds(string name, string code, int mode)
        {
            (S370Cpu cpu, byte[] memory) = S370TestFixture.Create(S370Model.System370, Storage);
            uint shift = (mode & Dat) != 0 ? 0x40000u : 0u;
            S370Registers r = cpu.Registers;
            r.SetGeneral(12, Program);
            r.SetGeneral(13, Data);
            r.SetGeneral(2, 0x7FFFFFFF);

            byte[] program = code == "mix" ? s_mix : Repeat(code);
            Array.Copy(program, 0, memory, (int)(Program + shift), program.Length);
            uint end = Program + shift + (uint)program.Length;
            S370TestFixture.Load(memory, end, 0x47, 0xF0, 0xC0, 0x00);

            uint control0 = 0x00800000;             // 4K pages, 64K segments
            if ((mode & Dat) != 0)
            {
                // The first 512K of logical storage, each page 256K higher in real storage.
                r.SetControl(1, 0x00001000);
                for (uint segment = 0; segment < 8; segment++)
                {
                    Put32(memory, 0x1000 + (segment * 4), 0xF0001100 + (segment * 32));
                    for (uint page = 0; page < 16; page++)
                    {
                        uint entry = 0x1100 + (segment * 32) + (page * 2);
                        uint real = (((segment << 4) + page) << 4) + (shift >> 8);
                        memory[entry] = (byte)(real >> 8);
                        memory[entry + 1] = (byte)real;
                    }
                }
            }

            ulong psw = 0x0008000000000000ul | Program;   // extended control
            if ((mode & Dat) != 0) psw |= 0x0400000000000000ul;
            if ((mode & Masks) != 0)
            {
                psw |= 0x0300000000000000ul;
                control0 |= 0x00000C00;
                r.SetControl(2, 0xFFFFFFFF);
                long clocks = 0;
                S370MachineTimeSource time = new S370MachineTimeSource(() => clocks * 1000, () => clocks, () => 1_000_000.0);
                cpu.TodClock = new S370TodClock(time);
                cpu.SetClockComparator(ulong.MaxValue);
                cpu.SetCpuTimer(0x7000000000000000ul);
                cpu.Channels = new QuietChannels();
                cpu.NoteTick(0);
            }

            if ((mode & Key8) != 0)
            {
                psw |= 0x0081000000000000ul;
                for (int block = 0; block < cpu.StorageKeys.BlockCount; block++) cpu.StorageKeys.Set(block, 0x40);
            }

            r.SetControl(0, control0);
            r.Psw = psw;

            RunBatches(cpu);
            TimeSpan best = TimeSpan.MaxValue;
            double fastest = 0;
            for (int round = 0; round < Rounds; round++)
            {
                long done = 0;
                double speed = PerfHarness.MeasureWork(() => done = RunBatches(cpu), Instructions, out TimeSpan wall);
                Assert.That(done, Is.EqualTo((long)Instructions), name + ": every instruction ran");
                if (wall < best) best = wall;
                if (speed > fastest) fastest = speed;
            }

            Assert.That(cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.None), name + ": no program interruption");
            PerfResult result = PerfRecorder.BuildResult("RetroCore.CPU.S370", "System370", name, Instructions, best);
            string folder = PerfRecorder.ResolvePerfFolder(Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..")));
            PerfRecorder.Record(result, folder, PerfRecorder.DefaultRegressionTolerance, out PerfOutcome outcome);
            TestContext.Out.WriteLine($"[S370 perf] {name}: {result.InstructionsPerSecond:N0} instr/s ({result.NanosecondsPerInstruction:F2} ns), {outcome}");
            // The history has the wall clock; the floor is for the processor time, whatever else the computer does.
            Assert.That(fastest, Is.GreaterThan(name == "Move256Dat" ? LongMoveFloor : Floor), name + ": instructions a second");
        }

        /// <summary>Run the instructions in batches of 64, as a machine at host speed does.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <returns>Instructions run.</returns>
        private static long RunBatches(S370Cpu cpu)
        {
            long done = 0;
            for (int n = 0; n < Instructions / 64; n++) done += cpu.ExecuteBatch(64);
            return done;
        }

        /// <summary>One instruction 16 times.</summary>
        /// <param name="code">The instruction in hexadecimal; empty for none.</param>
        /// <returns>The bytes.</returns>
        private static byte[] Repeat(string code)
        {
            byte[] one = Convert.FromHexString(code);
            byte[] all = new byte[one.Length * 16];
            for (int n = 0; n < 16; n++) Array.Copy(one, 0, all, n * one.Length, one.Length);
            return all;
        }

        /// <summary>Put a word into storage.</summary>
        /// <param name="memory">Storage.</param>
        /// <param name="address">Where.</param>
        /// <param name="value">The word.</param>
        private static void Put32(byte[] memory, uint address, uint value)
        {
            memory[address] = (byte)(value >> 24);
            memory[address + 1] = (byte)(value >> 16);
            memory[address + 2] = (byte)(value >> 8);
            memory[address + 3] = (byte)value;
        }

        /// <summary>Channels with nothing pending.</summary>
        internal sealed class QuietChannels : IS370Channels, IS370InterruptionSignal
        {
            /// <inheritdoc/>
            public S370InterruptionSignal InterruptionSignal { get; } = new S370InterruptionSignal();

            /// <inheritdoc/>
            public bool TryTakeInterruption(uint enabledChannels, out ushort ioAddress, out ulong csw)
            {
                ioAddress = 0;
                csw = 0;
                return false;
            }

            /// <inheritdoc/>
            public int StartIo(ushort ioAddress, bool fastRelease) => 3;

            /// <inheritdoc/>
            public int TestIo(ushort ioAddress, bool clear) => 3;

            /// <inheritdoc/>
            public int HaltIo(ushort ioAddress, bool deviceOnly) => 3;

            /// <inheritdoc/>
            public int TestChannel(int channel) => 3;

            /// <inheritdoc/>
            public int StoreChannelId(int channel) => 3;
        }
    }
}
