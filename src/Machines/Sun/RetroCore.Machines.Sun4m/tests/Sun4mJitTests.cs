//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using NUnit.Framework;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Cpu;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Memory;
using RetroCore.Abstractions.Storage;
using RetroCore.CPU.Base;
using RetroCore.Chips.Sun;
using RetroCore.NativeCode;
using RetroCore.CPU.SPARC;
using RetroCore.Testing;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// The SPARCstation 10 and 20 with and without generated code: the same machine, clock for clock.
    /// </summary>
    /// <remarks>
    /// Two machines get the same input at the same machine time, one of them with <c>--jit=false</c>, and
    /// are compared again and again: the CPU, the scheduler's clock and at the end the whole memory.
    /// </remarks>
    [TestFixture]
    public class Sun4mJitTests
    {
        private const int KeyboardMilliseconds = 100;

        private string _folder = null!;

        [SetUp]
        public void SetUp()
        {
            if (!ExecutableMemory.IsSupported) Assert.Ignore("Generated code needs x86-64 Windows or Linux.");
            _folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "Sun4mJitTests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
        }

        [TestCase("LINUX", true)]
        [TestCase("WINDOWS", false)]
        [TestCase("OSX", false)]
        [TestCase("FREEBSD", false)]
        public void GeneratedCode_IsOnByDefault_OnLinuxOnly(string system, bool on)
        {
            Assert.That(SPARCCpu.JitByDefault(OSPlatform.Create(system)), Is.EqualTo(on));
        }

        [Test]
        public void TheOption_StandsAtAutomatic([Values(typeof(Sun4mSS10Machine), typeof(Sun4mSS20Machine))] Type model)
        {
            MachineOptionAttribute[] options = (MachineOptionAttribute[])Attribute.GetCustomAttributes(model, typeof(MachineOptionAttribute), inherit: false);
            MachineOptionAttribute? jit = Array.Find(options, option => option.Name == Sun4mMachine.JitOption);
            Assert.That(jit, Is.Not.Null);
            Assert.That(jit!.Default, Is.EqualTo("auto"));
            Assert.That(jit.Values.Split('|'), Is.EqualTo(new[] { "auto", "true", "false" }));
        }

        [TestCase("ss10")]
        [TestCase("ss20")]
        public void TheOption_SwitchesGeneratedCode_WhichIsOnByDefaultOnLinux(string model)
        {
            Sun4mMachine machine = new Sun4mMachine(model, new byte[512 * 1024]);
            bool byDefault = OperatingSystem.IsLinux();
            Assert.That(machine.Sparc.RunsAs.Jit, Is.EqualTo(byDefault ? CpuJitState.On : CpuJitState.Off));
            machine.ConfigureFromArgs(new[] { "--jit=" + (byDefault ? "false" : "true") });
            Assert.That(machine.Sparc.RunsAs.Jit, Is.EqualTo(!byDefault ? CpuJitState.On : CpuJitState.Off));
            machine.ConfigureFromArgs(new[] { "--jit=auto" });
            Assert.That(machine.Sparc.RunsAs.Jit, Is.EqualTo(byDefault ? CpuJitState.On : CpuJitState.Off));
            machine.ConfigureFromArgs(new[] { "--jit=false" });
            Assert.That(machine.Sparc.RunsAs.Jit, Is.EqualTo(CpuJitState.Off));
            machine.ConfigureFromArgs(new[] { "--jit=TRUE" });
            Assert.That(machine.Sparc.RunsAs.Jit, Is.EqualTo(CpuJitState.On));
            Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--jit=maybe" }));
        }

        /// <summary>
        /// A store to a page table does not reach the TLB of the SuperSPARC: the old translation stays until
        /// software demaps the page.
        /// </summary>
        /// <param name="model">
        /// The model.
        /// </param>
        [TestCase("ss10")]
        [TestCase("ss20")]
        public void AStoreToAPageTable_LeavesTheTlbAsItIs(string model)
        {
            const uint Tables = 0x10_0000;
            const uint Page = 0x5000;
            const uint EntireSpacePte = 0x80u | (3u << 2) | 2u;      // cacheable, all accesses, a PTE for 4 GB
            const uint OtherSpace = 1u << 28;                        // PA bits 35:32, all such a PTE says of the address
            Sun4mMachine machine = new Sun4mMachine(model, new byte[512 * 1024]);
            SuperSparcMmu mmu = (SuperSparcMmu)machine.Sparc.State.Translator!;
            machine.Bus.WriteMemory32(Tables, EntireSpacePte);
            mmu.WriteRegister(0x100, Tables >> 4);
            mmu.WriteRegister(0x000, 1);
            Assert.That(mmu.Translate(Page, AccessKind.Read, 0x0B, out _, out int before, out _), Is.True);
            Assert.That(before, Is.Zero);

            machine.Bus.WriteMemory32(Tables, EntireSpacePte | OtherSpace);
            Assert.That(machine.Mmu.TlbSnoopFlushes, Is.Zero);
            Assert.That(mmu.Translate(Page, AccessKind.Read, 0x0B, out _, out int after, out _), Is.True);
            Assert.That(after, Is.EqualTo(before));

            mmu.Demap(4u << 8);
            Assert.That(mmu.Translate(Page, AccessKind.Read, 0x0B, out _, out int demapped, out _), Is.True);
            Assert.That(demapped, Is.EqualTo(1));
        }

        [Test]
        public void TheOtherModels_RunWithoutGeneratedCode()
        {
            SPARCCpu cpu = new Sun4mSs5Machine(new byte[256 * 1024]).Sparc;
            Assert.That(cpu.RunsAs.Jit, Is.EqualTo(CpuJitState.Off));
            Assert.That(cpu.RunsAs.Why, Is.Empty, "nobody asked for it");
            cpu.Use(new CpuOptions { Jit = CpuJit.On });
            Assert.That(cpu.RunsAs.Jit, Is.EqualTo(CpuJitState.Off));
            Assert.That(cpu.RunsAs.Why, Does.Contain("this machine does not give"));
        }

        /// <summary>
        /// The real PROM from power-on through its self test: caches and MMU on and off, traps, register
        /// windows, timers and interrupts.
        /// </summary>
        [TestCase("ss10", "ss10_v2.25_rom")]
        [TestCase("ss20", "ss20_v2.25_rom")]
        public void ThePromStart_IsTheSame(string model, string prom)
        {
            Pair pair = new Pair(model, prom, _folder);
            // An odd number, so that the machines stop at ever other places of the PROM's loops. The PROM
            // turns the caches on after some 90 million instructions; there is no generated code before.
            for (int i = 0; i < 1500; i++) pair.Run(99_991, "PROM slice " + i);
            pair.CompareMemory("the PROM start");
            Assert.That(pair.Generated.Sparc.JitInstructions, Is.GreaterThan(10_000_000), "enough of it as generated code");
            Assert.That(pair.Plain.Sparc.JitInstructions, Is.Zero);
        }

        /// <summary>
        /// Whoever watches the bus is told the same accesses, in the same order, with and without generated
        /// code: through the recorder's place (the bus activity window and the bus trace sit there) and
        /// through <c>MemoryAccessed</c>. Both begin to watch while the machine runs.
        /// </summary>
        [TestCase("ss10", "ss10_v2.25_rom")]
        [TestCase("ss20", "ss20_v2.25_rom")]
        public void WhoWatchesTheBus_SeesTheSameAccesses(string model, string prom)
        {
            Pair pair = new Pair(model, prom, _folder);
            for (int i = 0; i < 1000; i++) pair.Run(99_991, "before the watching, slice " + i);
            long before = pair.Generated.Sparc.JitInstructions;
            BusWatcher plain = new BusWatcher(pair.Plain.Bus);
            BusWatcher generated = new BusWatcher(pair.Generated.Bus);
            for (int i = 0; i < 300; i++)
            {
                pair.Run(99_991, "watched slice " + i);
                Assert.That(generated.Recorded, Is.EqualTo(plain.Recorded), "accesses recorded, slice " + i);
                Assert.That(generated.RecordedSum, Is.EqualTo(plain.RecordedSum), "which accesses, slice " + i);
                Assert.That(generated.Told, Is.EqualTo(plain.Told), "MemoryAccessed, slice " + i);
                Assert.That(generated.ToldSum, Is.EqualTo(plain.ToldSum), "which MemoryAccessed, slice " + i);
            }
            TestContext.Out.WriteLine($"{plain.Recorded:N0} recorded, {plain.Told:N0} told by MemoryAccessed, {pair.Generated.Sparc.JitInstructions - before:N0} instructions as generated code");
            Assert.That(plain.Recorded, Is.GreaterThan(1000));
            Assert.That(pair.Generated.Sparc.JitInstructions - before, Is.GreaterThan(1_000_000), "generated code ran while the bus was watched");
        }

        /// <summary>
        /// A data breakpoint, set in the middle of a run that generated code does the most of: the machine stops
        /// at the very next access, at the same instruction as without generated code. With the breakpoint gone
        /// generated code goes on.
        /// </summary>
        /// <remarks>
        /// One kind is on an address of the program. The other is on a physical address, and sees what goes over the
        /// bus and what the data cache of the SuperSPARC answers.
        /// </remarks>
        /// <param name="model">
        /// The model.
        /// </param>
        /// <param name="isWrite">
        /// Whether the breakpoint is for stores or for loads.
        /// </param>
        /// <param name="isPhysical">
        /// Whether it is on a physical address.
        /// </param>
        [Test]
        public void ADataBreakpoint_StopsAtTheNextAccess(
            [Values("ss10", "ss20")] string model, [Values] bool isWrite, [Values] bool isPhysical)
        {
            Pair pair = new Pair(model, model + "_v2.25_rom", _folder);
            for (int i = 0; i < 1000; i++) pair.Run(99_991, "before the breakpoint, slice " + i);
            for (int round = 0; round < 8; round++)
            {
                // The plain machine tells which addresses are used now; the one used most often is taken, because
                // it is the likeliest to come again.
                Dictionary<uint, int> uses = new Dictionary<uint, int>();
                uint watched = 0;
                int most = 1;
                MemoryAccessedHandler look = (address, space, _, write, _, _) =>
                {
                    if (space != 0 || write != isWrite) return;
                    uses[address] = uses.GetValueOrDefault(address) + 1;
                    if (uses[address] <= most) return;
                    most = uses[address];
                    watched = address;
                };
                // The other one is watched too: a watched CPU takes nothing from its data window, and that is counted.
                MemoryAccessedHandler ignore = (_, _, _, _, _, _) => { };
                Watch(pair.Plain, isPhysical, look, on: true);
                Watch(pair.Generated, isPhysical, ignore, on: true);
                for (int i = 0; i < 50; i++) pair.Run(20_011, "looking for an address");
                Watch(pair.Plain, isPhysical, look, on: false);
                Watch(pair.Generated, isPhysical, ignore, on: false);
                Assert.That(watched, Is.Not.Zero, "an address used twice");
                long before = pair.Generated.Sparc.JitInstructions;
                pair.Run(99_991, "without a breakpoint");
                Assert.That(pair.Generated.Sparc.JitInstructions, Is.GreaterThan(before), "generated code runs, round " + round);

                int hits = 0;
                int hitsGenerated = 0;
                MemoryAccessedHandler stop = StopAt(pair.Plain, watched, isWrite, () => hits++);
                MemoryAccessedHandler stopGenerated = StopAt(pair.Generated, watched, isWrite, () => hitsGenerated++);
                Watch(pair.Plain, isPhysical, stop, on: true);
                Watch(pair.Generated, isPhysical, stopGenerated, on: true);
                pair.Run(20_000_000, "to the breakpoint, round " + round);
                Assert.That(hits, Is.GreaterThan(0), $"round {round}: the program came to {watched:X8} again");
                Assert.That(hitsGenerated, Is.EqualTo(hits));
                Assert.That(pair.Generated.Sparc.StopMode, Is.EqualTo(StopMode.PAUSED));
                Watch(pair.Plain, isPhysical, stop, on: false);
                Watch(pair.Generated, isPhysical, stopGenerated, on: false);
                pair.Plain.Sparc.ClearStopMode();
                pair.Generated.Sparc.ClearStopMode();
            }
        }

        // As the debugger does it: the CPU reports the program's addresses, the bus and the CPU's cache the physical ones.
        private static void Watch(Sun4mMachine machine, bool isPhysical, MemoryAccessedHandler handler, bool on)
        {
            if (!isPhysical) machine.Sparc.WatchLogicalAccesses(on ? handler : null);
            else
            {
                if (on) machine.Bus.MemoryAccessed += handler;
                else machine.Bus.MemoryAccessed -= handler;
                machine.Sparc.WatchCachedAccesses(on ? handler : null);
            }
        }

        private static MemoryAccessedHandler StopAt(Sun4mMachine machine, uint watched, bool isWrite, Action hit)
        {
            return (address, space, _, write, _, _) =>
            {
                if (space != 0 || address != watched || write != isWrite) return;
                hit();
                machine.Sparc.EnterStopMode(StopMode.PAUSED, "data breakpoint");
            };
        }

        /// <summary>
        /// SunOS 4.1.4 from its disk to a root shell, then a long directory listing: page faults, other
        /// processes at the same addresses, programs loaded over old ones, the disk's DMA.
        /// </summary>
        [Explicit("Starts SunOS from a 2 GB disk on two machines; many minutes")]
        [TestCase("ss10", "ss10_v2.25_rom")]
        [TestCase("ss20", "ss20_v2.25_rom")]
        public void SunOsFromDisk_IsTheSame(string model, string prom)
        {
            string image = Sun4mDiskImages.Require(Sun4mDiskImages.LxClean);
            string first = SunDiskImages.CopyOf(image);
            string second = SunDiskImages.CopyOf(image);
            try
            {
                Pair pair = new Pair(model, prom, _folder);
                pair.Mount(first, second);
                pair.RunMilliseconds(45_000, "the network start");
                pair.Press(HostKey.F11, HostKey.A);
                pair.Type("n");
                pair.Type("boot disk");
                pair.RunMilliseconds(90_000, "the start from the disk");
                Assert.That(pair.Text, Does.Contain("SunOS Release 4.1.4").And.Contain("login:"), "SunOS started: " + pair.Text);
                pair.Type("root");
                pair.RunMilliseconds(8_000, "the login");
                pair.Type("ls -lR /usr > /dev/null; echo listed");
                pair.RunMilliseconds(20_000, "the listing");
                TestContext.Out.WriteLine(pair.Text);
                Assert.That(pair.Text, Does.Contain("Last login").Or.Contain("# "), "root is logged in");
                pair.CompareMemory("SunOS");
                TestContext.Out.WriteLine($"{pair.Generated.Sparc.JitInstructions:N0} of {pair.Generated.Sparc.TotalInstructionsExecuted:N0} instructions as generated code");
                Assert.That(pair.Generated.Sparc.JitInstructions, Is.GreaterThan(pair.Generated.Sparc.TotalInstructionsExecuted / 2));
            }
            finally
            {
                File.Delete(first);
                File.Delete(second);
            }
        }

        /// <summary>
        /// Counts what a bus tells, and folds address, value, kind and order into one number.
        /// </summary>
        private sealed class BusWatcher : IMemoryStreamer
        {
            private const ulong Prime = 0x0000_0100_0000_01B3UL;    // the 64-bit FNV prime

            public long Recorded;
            public ulong RecordedSum;
            public long Told;
            public ulong ToldSum;

            public BusWatcher(ISystemBus bus)
            {
                bus.MemoryStreamer = this;
                bus.MemoryAccessed += OnMemoryAccessed;
            }

            public bool IsEnabled => true;

            public void RecordMemoryAccess(uint address, uint value, MemoryAccessType accessType)
            {
                RecordMemoryAccess(address, value, accessType, -1);
            }

            public void RecordMemoryAccess(uint address, uint value, MemoryAccessType accessType, int space)
            {
                Recorded++;
                RecordedSum = Fold(Fold(RecordedSum, address, value), (uint)accessType, (uint)space);
            }

            private void OnMemoryAccessed(uint address, int space, byte value, bool isWrite, string deviceName, MemoryAccessType accessType)
            {
                Told++;
                ToldSum = Fold(Fold(ToldSum, address, value), isWrite ? 1u : 0u, (uint)space);
            }

            private static ulong Fold(ulong sum, uint first, uint second)
            {
                return (((sum ^ first) * Prime) ^ second) * Prime;
            }
        }

        /// <summary>
        /// Two machines of one model that get the same input.
        /// </summary>
        private sealed class Pair
        {
            public readonly Sun4mMachine Plain;
            public readonly Sun4mMachine Generated;

            // What the plain machine sent to ttya: it has no screen card.
            private readonly StringBuilder _text = new StringBuilder();

            public string Text => _text.ToString();

            public Pair(string model, string prom, string folder)
            {
                string path = Path.Combine(RetroCore.Abstractions.Paths.RetroCorePaths.ResolveUserDataRoot(), "Machines", "Sun4m", "ROMs", prom);
                Assert.That(File.Exists(path), Is.True, $"Sun PROM not at {path}. This boot needs the real OBP.");
                byte[] image = File.ReadAllBytes(path);
                // The clock chip takes the host's time once, when it is made; both must get the same second.
                int second;
                do
                {
                    second = DateTime.Now.Second;
                    Plain = Make(model, image, Path.Combine(folder, "plain"));
                    Generated = Make(model, image, Path.Combine(folder, "generated"));
                }
                while (second != DateTime.Now.Second);
                Plain.SccConsole.OnChannelATransmit += value => _text.Append((char)(value & 0x7F));
                Plain.ConfigureFromArgs(new[] { "--jit=false" });
                Generated.ConfigureFromArgs(new[] { "--jit=true" });     // off by default on Windows
                Plain.Reset();
                Generated.Reset();
            }

            private static Sun4mMachine Make(string model, byte[] prom, string nvramFolder)
            {
                Directory.CreateDirectory(nvramFolder);
                Sun4mMachine machine = new Sun4mMachine(model, prom);
                machine.NvramDirectoryOverride = nvramFolder;
                machine.LoadNonVolatileMemory();
                return machine;
            }

            public void Mount(string plainDisk, string generatedDisk)
            {
                Assert.That(((IStorageMountable)Plain).MountFile("scsi0", 3, plainDisk, readOnly: false), Is.True);
                Assert.That(((IStorageMountable)Generated).MountFile("scsi0", 3, generatedDisk, readOnly: false), Is.True);
            }

            public void Run(int instructions, string when)
            {
                long plain = Plain.Run(instructions);
                long generated = Generated.Run(instructions);
                Assert.That(generated, Is.EqualTo(plain), when);
                Compare(when);
            }

            public void RunMilliseconds(long milliseconds, string when)
            {
                long end = Now + (milliseconds * 1_000_000);
                while (Now < end) Run(199_999, when);
            }

            public void Press(params HostKey[] keys)
            {
                for (int i = 0; i < keys.Length; i++)
                {
                    Plain.KeyDown(keys[i]);
                    Generated.KeyDown(keys[i]);
                    RunMilliseconds(KeyboardMilliseconds, "a key");
                }
                for (int i = keys.Length - 1; i >= 0; i--)
                {
                    Plain.KeyUp(keys[i]);
                    Generated.KeyUp(keys[i]);
                }
                RunMilliseconds(KeyboardMilliseconds * 3, "a key let go");
            }

            public void Type(string line)
            {
                for (int i = 0; i < line.Length; i++)
                {
                    Plain.TextInput(line[i]);
                    Generated.TextInput(line[i]);
                    RunMilliseconds(KeyboardMilliseconds, "typing");
                }
                Press(HostKey.Return);
            }

            public void CompareMemory(string when)
            {
                SystemBus.SystemBus plain = (SystemBus.SystemBus)Plain.Bus;
                SystemBus.SystemBus generated = (SystemBus.SystemBus)Generated.Bus;
                for (uint address = 0; address < 32 * 1024 * 1024; address += 4)
                {
                    uint wanted = plain.ReadPhysical32(address, 0);
                    uint found = generated.ReadPhysical32(address, 0);
                    if (wanted != found) Assert.Fail($"{when}: memory at {address:X8} is {found:X8}, not {wanted:X8}");
                }
            }

            private long Now => Plain.DeviceScheduler!.CurrentTime.Nanoseconds;

            private void Compare(string when)
            {
                SparcCpuComparison.AssertSame(Plain.Sparc, Generated.Sparc, when);
                Assert.That(Generated.DeviceScheduler!.CurrentTick, Is.EqualTo(Plain.DeviceScheduler!.CurrentTick), when + ": the machine's clock");
            }
        }
    }
}
