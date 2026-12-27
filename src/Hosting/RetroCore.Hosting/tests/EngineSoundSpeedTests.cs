//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.CPU.Base;
using RetroCore.Machines.Base;
using RetroCore.Hosting.Tests.Fakes;

namespace RetroCore.Hosting.Tests
{
    /// <summary>
    /// The speed setting reaches the machine's sound mixer, so its sound fits the device.
    /// </summary>
    [TestFixture]
    public class EngineSoundSpeedTests
    {
        /// <summary>The setting before the machine is attached and a change after it both count.</summary>
        [Test]
        public void SpeedSetting_ReachesTheMixer()
        {
            using EmulationEngine engine = new EmulationEngine();
            engine.SpeedPercent = 50;
            SoundMachine machine = new SoundMachine();

            engine.AttachMachine(machine);
            Assert.That(machine.LastSpeed, Is.EqualTo(0.5), "set before the machine was attached");

            engine.SpeedPercent = 200;
            Assert.That(machine.LastSpeed, Is.EqualTo(2.0), "changed while it is attached");
        }

        /// <summary>A machine that is its own mixer and notes the speed it is told.</summary>
        private sealed class SoundMachine : MachineBase, IAudioMachine, ISoundMixer
        {
            /// <summary>Creates the machine.</summary>
            public SoundMachine() : this(new NullBus())
            {
            }

            /// <summary>Creates the machine over a bus.</summary>
            /// <param name="bus">The bus; never read.</param>
            private SoundMachine(ISystemBus bus) : base(bus, new IdleCpu(bus))
            {
            }

            /// <summary>Gets the speed the mixer was told last.</summary>
            public double LastSpeed { get; private set; }

            /// <inheritdoc/>
            public ISoundMixer Mixer => this;

            /// <inheritdoc/>
            public int SampleRate => 44100;

            /// <inheritdoc/>
            public void SetRunSpeed(double speed)
            {
                LastSpeed = speed;
            }

            /// <inheritdoc/>
            public void PushSample(ISoundChip chip, float sample)
            {
            }

            /// <inheritdoc/>
            public void Render(float[] outputBuffer, int offset, int frameCount)
            {
            }

            /// <inheritdoc/>
            public override long Run(int maxInstructions) => maxInstructions;

            /// <inheritdoc/>
            public override void Reset()
            {
            }
        }

        /// <summary>A CPU that does nothing.</summary>
        private sealed class IdleCpu : CpuBase
        {
            /// <summary>Creates the CPU over a bus.</summary>
            /// <param name="bus">The bus; never read.</param>
            public IdleCpu(ISystemBus bus) : base(bus)
            {
            }
        }
    }
}
