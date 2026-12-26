//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base;
using NUnit.Framework;

namespace RetroCore.CPU.IBM3705.Tests
{
    /// <summary>
    /// The IPL of the hardware (GC30-3004-6 pages 5-6 to 5-8). The read-only storage here holds
    /// numbers and a few instructions made for the test; it is not a bootstrap.
    /// </summary>
    [TestFixture]
    public sealed class Ibm3705IplTests
    {
        /// <summary>Phase 1 sets the Load and Test lights, phase 2 takes one cycle for each halfword, phase 3 starts at X'0010' in level 1.</summary>
        [Test]
        public void Read_only_storage_is_copied_and_then_run()
        {
            Ibm3705TestFixture f = WithBootstrap(0);
            f.State.Load = false;
            f.State.TestMode = false;
            f.State.ProtectionEnabled = true;
            f.Cpu.BeginIpl();
            Assert.That(f.State.Load, Is.True);
            Assert.That(f.State.TestMode, Is.True);
            Assert.That(f.State.ProtectionEnabled, Is.False);
            int cycles = 0;
            while (f.Cpu.IplPhase == 2) cycles += f.Cpu.ExecuteOne();
            Assert.That(cycles, Is.EqualTo(256));
            Assert.That(f.Cpu.IplPhase, Is.EqualTo(3));
            Assert.That(f.Half(0x1FE), Is.EqualTo(0x1FE));
            Assert.That(f.Half(0x200), Is.Zero);
            f.Cpu.ExecuteOne();
            Assert.That(f.State.Level, Is.EqualTo(1));
            Assert.That(f.Cpu.Registers.PC, Is.EqualTo(0x12u));
        }

        /// <summary>Output X'77' 0.0 ends phase 3; the Load light stays on until Output X'79' 1.1.</summary>
        [Test]
        public void The_program_ends_phase_three()
        {
            Ibm3705TestFixture f = WithBootstrap(0);
            f.Cpu.BeginIpl();
            for (int i = 0; i < 257; i++) f.Cpu.ExecuteOne();
            f.Out(0x77, 0x8000);
            Assert.That(f.Cpu.IplPhase, Is.Zero);
            Assert.That(f.State.Load, Is.True);
            f.Out(0x79, 0x0440);
            Assert.That(f.State.Load, Is.False);
        }

        /// <summary>Output X'79' 0.2 starts an IPL when the instruction has ended.</summary>
        [Test]
        public void Output_79_starts_an_ipl()
        {
            Ibm3705TestFixture f = WithBootstrap(3);
            f.Out(0x79, 0x2400);
            Assert.That(f.Cpu.IplPhase, Is.EqualTo(2));
            Assert.That(f.State.Level, Is.Zero);
        }

        /// <summary>A CCU check is an automatic IPL at PROCESS, a hard stop or nothing at the other positions.</summary>
        [TestCase(Ibm3705DiagnosticControl.Process, 2, StopMode.NONE)]
        [TestCase(Ibm3705DiagnosticControl.CcuCheckHardStop, 0, StopMode.STOP)]
        [TestCase(Ibm3705DiagnosticControl.BypassCcuCheckStop, 0, StopMode.NONE)]
        public void Ccu_check(Ibm3705DiagnosticControl position, int phase, StopMode stop)
        {
            Ibm3705TestFixture f = WithBootstrap(1);
            f.Cpu.DiagnosticControl = position;
            f.Out(0x79, 0x04C0);
            f.Run(0x0000);
            Assert.That(f.Cpu.IplPhase, Is.EqualTo(phase));
            Assert.That(f.Cpu.StopMode, Is.EqualTo(stop));
        }

        /// <summary>A CCU check in phase 3 is a hard stop, whatever the latches say (page 5-8).</summary>
        [Test]
        public void Ccu_check_in_phase_three_stops()
        {
            Ibm3705TestFixture f = WithBootstrap(0);
            f.Cpu.BeginIpl();
            for (int i = 0; i < 257; i++) f.Cpu.ExecuteOne();
            f.Out(0x79, 0x04C0);
            f.Run(0x0000);
            Assert.That(f.Cpu.IplPhase, Is.EqualTo(3));
            Assert.That(f.Cpu.StopMode, Is.EqualTo(StopMode.STOP));
        }

        /// <summary>Without read-only storage the load stops in phase 2 and says why; the Load light stays on and storage is untouched.</summary>
        [Test]
        public void No_read_only_storage_stops_loudly()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(0);
            Assert.That(() => f.Cpu.BeginIpl(), Throws.TypeOf<NotSupportedException>());
            Assert.That(f.Cpu.StopMode, Is.EqualTo(StopMode.CRASHED));
            Assert.That(f.Cpu.LastStopReason, Does.Contain("no read-only storage"));
            Assert.That(f.Cpu.IplPhase, Is.EqualTo(2));
            Assert.That(f.State.Load, Is.True);
            Assert.That(f.Cpu.ExecuteOne(), Is.Zero);
            Assert.That(f.Half(0), Is.Zero);
        }

        /// <summary>Only an image of 512 bytes is read-only storage.</summary>
        [TestCase(0)]
        [TestCase(511)]
        [TestCase(1024)]
        public void Image_of_another_size_is_refused(int size)
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(0);
            Assert.That(() => f.Cpu.InstallBootstrap(new byte[size]), Throws.ArgumentException);
            Assert.That(f.Cpu.HasBootstrap, Is.False);
        }

        /// <summary>Idle cycles passed at once are the same as one by one: the timer asks on the same cycle.</summary>
        [Test]
        public void Idle_cycles_pass_at_once()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(0);
            f.Cpu.ExecuteOne();
            long idle = f.Cpu.IdleCycles;
            Assert.That(idle, Is.EqualTo(99_999));
            f.Cpu.SkipIdleCycles(idle - 1);
            Assert.That(f.State.Requests7F, Is.Zero);
            f.Cpu.ExecuteOne();
            Assert.That(f.State.Requests7F, Is.EqualTo(Ibm3705Requests.TimerL3));
            Assert.That(f.Cpu.IdleCycles, Is.Zero);
            Assert.That(() => f.Cpu.SkipIdleCycles(1), Throws.TypeOf<ArgumentOutOfRangeException>());
        }

        /// <summary>A byte stored by cycle steal keeps the other byte of its halfword, and is protected.</summary>
        [Test]
        public void Cycle_steal_of_a_byte()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            f.Load(0x2000, 0x1234);
            Assert.That(f.Cpu.CycleStealWriteByte(0x2001, 0xAB, 1), Is.EqualTo(Ibm3705CycleStealResult.Ok));
            Assert.That(f.Half(0x2000), Is.EqualTo(0x12AB));
            f.State.ProtectionEnabled = true;
            f.State.ProtectKeys[1] = 3;
            f.State.StorageKeys[4] = 2;
            Assert.That(f.Cpu.CycleStealWriteByte(0x2000, 0xCD, 1), Is.EqualTo(Ibm3705CycleStealResult.ProtectionException));
            Assert.That(f.Half(0x2000), Is.EqualTo(0x12AB));
        }

        /// <summary>A processor with a made-up image: every halfword its own address, and the store that enters level 1 at X'0010'.</summary>
        private static Ibm3705TestFixture WithBootstrap(int level)
        {
            byte[] image = new byte[Ibm3705Cpu.BootstrapSize];
            for (int i = 0; i < image.Length; i += 2)
            {
                image[i] = (byte)(i >> 8);
                image[i + 1] = (byte)i;
            }

            image[0x10] = 0;
            image[0x11] = 0x82;
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(level);
            f.Cpu.InstallBootstrap(image);
            return f;
        }
    }
}
