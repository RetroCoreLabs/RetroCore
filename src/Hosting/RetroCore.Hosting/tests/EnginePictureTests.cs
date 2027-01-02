//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Threading;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.CPU.Base;
using RetroCore.Hosting.Tests.Fakes;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Hosting.Tests
{
    /// <summary>
    /// A frame of the engine ends where a picture of the machine ends, whatever the picture rate.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class EnginePictureTests
    {
        /// <summary>The fake machine's clock.</summary>
        private const int ClockHz = 1_000_000;

        /// <summary>How many frames are looked at.</summary>
        private const int FramesChecked = 40;

        /// <summary>Frames before the check starts: the engine learns the machine's speed and picture time.</summary>
        private const int FramesToSettle = 40;

        /// <summary>
        /// Every frame ends within a fiftieth of a picture after a picture's end, and no picture is left
        /// out. The check is in the machine's own ticks, so the computer's load does not matter.
        /// </summary>
        /// <param name="ticksPerPicture">The ticks of a picture: 50, 60 and 70 a second.</param>
        /// <param name="cyclesPerInstruction">What one unit of the machine's Run costs.</param>
        [TestCase(20_000, 1)]
        [TestCase(20_000, 4)]
        [TestCase(16_667, 3)]
        [TestCase(14_286, 7)]
        public void Frames_EndWhereAPictureEnds(int ticksPerPicture, int cyclesPerInstruction)
        {
            using EmulationEngine engine = new EmulationEngine();
            PictureMachine machine = new PictureMachine(ticksPerPicture, cyclesPerInstruction);
            long[] after = new long[FramesChecked];
            long[] pictures = new long[FramesChecked];
            int frames = 0;
            using ManualResetEventSlim done = new ManualResetEventSlim(false);
            engine.AttachMachine(machine);
            engine.AddFrameServiceHook(() =>
            {
                int i = frames++ - FramesToSettle;
                if (i < 0 || i >= FramesChecked) return;
                after[i] = machine.Screen.TicksSincePicture;
                pictures[i] = machine.Screen.Pictures;
                if (i == FramesChecked - 1) done.Set();
            });

            engine.Start();
            bool finished = done.Wait(30_000);
            engine.Stop();

            Assert.That(finished, Is.True, "the engine did not run its frames");
            for (int i = 0; i < FramesChecked; i++)
            {
                Assert.That(after[i], Is.LessThan(ticksPerPicture / 50), "ticks after the picture's end, frame " + i);
                if (i > 0) Assert.That(pictures[i] - pictures[i - 1], Is.EqualTo(1), "pictures in frame " + i);
            }
        }

        /// <summary>A screen chip that only counts: it finishes a picture every so many ticks.</summary>
        private sealed class CountingScreen : DisplayChipBase
        {
            /// <summary>The ticks of a picture.</summary>
            private readonly int _ticksPerPicture;

            /// <summary>Gets the ticks since the last picture ended.</summary>
            public int TicksSincePicture { get; private set; }

            /// <summary>Gets how many pictures are finished.</summary>
            public long Pictures { get; private set; }

            /// <summary>Creates the screen.</summary>
            /// <param name="ticksPerPicture">The ticks of a picture.</param>
            public CountingScreen(int ticksPerPicture) : base(0, 1, "counting-screen")
            {
                _ticksPerPicture = ticksPerPicture;
                Framebuffer = new uint[1];
            }

            /// <inheritdoc/>
            public override void Tick()
            {
                if (++TicksSincePicture < _ticksPerPicture) return;
                TicksSincePicture = 0;
                Pictures++;
                HasFrame();
            }

            /// <inheritdoc/>
            public override byte Read(uint address) => 0;

            /// <inheritdoc/>
            public override byte PeekByte(uint address) => 0;

            /// <inheritdoc/>
            public override void Write(uint address, byte value)
            {
            }

            /// <inheritdoc/>
            public override void Reset()
            {
            }
        }

        /// <summary>A machine whose Run counts instructions of a fixed number of cycles.</summary>
        private sealed class PictureMachine : MachineBase, IGraphicsMachine
        {
            /// <summary>The CPU whose cycle counter the machine advances.</summary>
            private readonly CountingCpu _cpu;

            /// <summary>The cycles of an instruction.</summary>
            private readonly int _cyclesPerInstruction;

            /// <summary>Gets the screen.</summary>
            public CountingScreen Screen { get; }

            /// <inheritdoc/>
            public IDisplayChip Display => Screen;

            /// <summary>Creates the machine.</summary>
            /// <param name="ticksPerPicture">The ticks of a picture.</param>
            /// <param name="cyclesPerInstruction">The cycles of an instruction.</param>
            public PictureMachine(int ticksPerPicture, int cyclesPerInstruction)
                : this(new NullBus(), ticksPerPicture, cyclesPerInstruction)
            {
            }

            /// <summary>Creates the machine over a bus.</summary>
            /// <param name="bus">The bus; never read.</param>
            /// <param name="ticksPerPicture">The ticks of a picture.</param>
            /// <param name="cyclesPerInstruction">The cycles of an instruction.</param>
            private PictureMachine(ISystemBus bus, int ticksPerPicture, int cyclesPerInstruction)
                : this(bus, new CountingCpu(bus), ticksPerPicture, cyclesPerInstruction)
            {
            }

            /// <summary>Creates the machine over a bus and its CPU.</summary>
            /// <param name="bus">The bus.</param>
            /// <param name="cpu">The counting CPU.</param>
            /// <param name="ticksPerPicture">The ticks of a picture.</param>
            /// <param name="cyclesPerInstruction">The cycles of an instruction.</param>
            private PictureMachine(ISystemBus bus, CountingCpu cpu, int ticksPerPicture, int cyclesPerInstruction)
                : base(bus, cpu)
            {
                _cpu = cpu;
                _cyclesPerInstruction = cyclesPerInstruction;
                Screen = new CountingScreen(ticksPerPicture);
                EnableDeviceScheduler(ClockHz);
                RegisterDeviceByFrequency(Screen, ClockHz);
            }

            /// <inheritdoc/>
            public override long Run(int maxInstructions)
            {
                for (int i = 0; i < maxInstructions; i++)
                {
                    _cpu.Retire(_cyclesPerInstruction);
                    DeviceScheduler!.ProcessTicks(_cyclesPerInstruction);
                }

                return maxInstructions;
            }

            /// <inheritdoc/>
            public override void Reset()
            {
            }
        }

        /// <summary>A CPU that only counts cycles.</summary>
        private sealed class CountingCpu : CpuBase
        {
            /// <summary>Creates the CPU over a bus.</summary>
            /// <param name="bus">The bus; never read.</param>
            public CountingCpu(ISystemBus bus) : base(bus)
            {
            }

            /// <summary>Retires cycles.</summary>
            /// <param name="cycles">How many.</param>
            public void Retire(long cycles)
            {
                TotalCycles += cycles;
            }
        }
    }
}
