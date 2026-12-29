//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Threading;

using NUnit.Framework;

using RetroCore.Abstractions;
using RetroCore.Abstractions.Persistence;
using RetroCore.CPU.Base;
using RetroCore.Machines.Base;

namespace RetroCore.Hosting.Tests
{
    /// <summary>
    /// A machine that is paused does not run, so its own check for changed battery-backed memory
    /// does not come round: the engine writes the last change when the machine pauses.
    /// </summary>
    [TestFixture]
    public sealed class EnginePauseSavesBatteryMemoryTests
    {
        private string _folder = string.Empty;

        /// <summary>Makes the folder for the memory files.</summary>
        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "RetroCorePauseTests_" + Guid.NewGuid().ToString("N"));
        }

        /// <summary>Removes the folder.</summary>
        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }

        /// <summary>
        /// A change just before the pause is in the file, although the machine's own time to save
        /// never came; a machine paused with no change writes no file; a change made while the
        /// machine is paused (a debugger's) is written as well.
        /// </summary>
        [Test]
        public void A_pause_writes_the_change_that_is_not_saved_yet()
        {
            using EmulationEngine engine = new EmulationEngine();
            BatteryMachine machine = new BatteryMachine { NvramDirectoryOverride = _folder };
            engine.AttachMachine(machine);
            engine.Start();
            try
            {
                engine.SetAutoRun(true);
                Assert.That(machine.Ran.Wait(10000), Is.True, "it runs");
                engine.SetAutoRun(false);
                engine.Invoke(() => { });
                Assert.That(machine.Memory.Saved.Wait(200), Is.False, "nothing changed, nothing written");

                machine.ChangeTo = 7;
                engine.SetAutoRun(true);
                Assert.That(machine.Changed.Wait(10000), Is.True);
                Assert.That(machine.Memory.Saved.IsSet, Is.False, "running: this machine never saves by itself");
                engine.SetAutoRun(false);
                Assert.That(machine.Memory.Saved.Wait(10000), Is.True, "the pause saves");
                engine.Invoke(() => { });
                Assert.That(File.ReadAllBytes(Path.Combine(_folder, "one.bin")), Is.EqualTo(new byte[] { 7 }));

                machine.Memory.Saved.Reset();
                engine.Invoke(() => machine.Memory.Write(8));
                Assert.That(machine.Memory.Saved.Wait(10000), Is.True, "a change while it stands");
                engine.Invoke(() => { });
                Assert.That(File.ReadAllBytes(Path.Combine(_folder, "one.bin")), Is.EqualTo(new byte[] { 8 }));
            }
            finally
            {
                engine.Stop();
            }
        }

        /// <summary>A machine with one byte of battery-backed memory that never saves by itself.</summary>
        private sealed class BatteryMachine : MachineBase
        {
            private readonly CountingCpu _cpu;

            public BatteryMachine() : this(new Fakes.NullBus())
            {
            }

            private BatteryMachine(ISystemBus bus) : this(bus, new CountingCpu(bus))
            {
            }

            private BatteryMachine(ISystemBus bus, CountingCpu cpu) : base(bus, cpu)
            {
                _cpu = cpu;
                CpuClockHz = 1_000_000;
                RegisterNonVolatileMemory(Memory);
            }

            public OneByte Memory { get; } = new OneByte();

            public volatile byte ChangeTo;

            public ManualResetEventSlim Ran { get; } = new ManualResetEventSlim();

            public ManualResetEventSlim Changed { get; } = new ManualResetEventSlim();

            public override long Run(int maxInstructions)
            {
                EnterRunning();
                int done = 0;
                while (done < maxInstructions && !StopRequested)
                {
                    _cpu.Retire();
                    done++;
                }
                if (ChangeTo != 0)
                {
                    Memory.Write(ChangeTo);
                    ChangeTo = 0;
                    Changed.Set();
                }
                EnterStopped();
                Ran.Set();
                return done;
            }

            public override void Reset()
            {
            }
        }

        /// <summary>The memory: one byte that tells when it was saved.</summary>
        private sealed class OneByte : IBatteryBackedMemory
        {
            private byte _value;

            public ManualResetEventSlim Saved { get; } = new ManualResetEventSlim();

            public string NvramId => "one";

            public int NvramSize => 1;

            public bool NvramDirty { get; private set; }

            public void Write(byte value)
            {
                _value = value;
                NvramDirty = true;
            }

            public byte[] GetNvramSnapshot() => new[] { _value };

            public void LoadNvramSnapshot(ReadOnlySpan<byte> data) => _value = data[0];

            public void ClearNvramDirty()
            {
                NvramDirty = false;
                Saved.Set();
            }
        }

        private sealed class CountingCpu : CpuBase
        {
            public CountingCpu(ISystemBus bus) : base(bus)
            {
            }

            public void Retire()
            {
                TotalCycles++;
            }
        }
    }
}
