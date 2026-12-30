//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Storage;
using RetroCore.CPU.Jit;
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

        [TestCase("ss10")]
        [TestCase("ss20")]
        public void TheOption_SwitchesGeneratedCode_WhichIsOnByDefault(string model)
        {
            Sun4mMachine machine = new Sun4mMachine(model, new byte[512 * 1024]);
            Assert.That(machine.Sparc.JitEnabled, Is.True);
            machine.ConfigureFromArgs(new[] { "--jit=false" });
            Assert.That(machine.Sparc.JitEnabled, Is.False);
            machine.ConfigureFromArgs(new[] { "--jit=TRUE" });
            Assert.That(machine.Sparc.JitEnabled, Is.True);
            Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--jit=maybe" }));
        }

        [Test]
        public void TheOtherModels_RunWithoutGeneratedCode()
        {
            Assert.That(new Sun4mSs5Machine(new byte[256 * 1024]).Sparc.JitEnabled, Is.False);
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
