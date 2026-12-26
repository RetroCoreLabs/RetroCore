//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Scheduling;
using NUnit.Framework;
using RetroCore.CPU.IBM3705;
using static RetroCore.Devices.S370.Comm3705.Tests.Comm3705TestRig;

namespace RetroCore.Devices.S370.Comm3705.Tests
{
    /// <summary>The load, the panel and the clock of the controller (GC30-3004-6 pages 5-6 to 5-8).</summary>
    [TestFixture]
    public sealed class Ibm3705ControllerTests
    {
        private const byte WriteIpl = 0x05;

        /// <summary>
        /// A busy processor runs as many instructions in a millisecond of machine time as the
        /// model's cycle allows, whether the scheduler calls it every microsecond or once: a
        /// branch to itself is one cycle on the 3705 (GC30-3004-6 figure 4-1, as in the
        /// instruction table), the models E to H have a 1,000 ns cycle, so 1,000 instructions.
        /// </summary>
        /// <param name="tickNanoseconds">How far machine time moves in each call.</param>
        [TestCase(1_000)]
        [TestCase(250)]
        [TestCase(1_000_000)]
        public void A_busy_processor_runs_one_instruction_per_cycle_of_machine_time(long tickNanoseconds)
        {
            // Level 1: the store it must begin with, then B to itself, forever.
            Comm3705TestRig rig = new Comm3705TestRig(Image(0x10, 0x0082, 0xA803));
            rig.Tick(1_000_000);
            Assert.That(rig.Controller.Cpu.Registers.State.Level, Is.EqualTo(1));
            long before = rig.Controller.Cpu.TotalInstructionsExecuted;
            for (long t = 0; t < 1_000_000; t += tickNanoseconds) rig.Tick(tickNanoseconds);
            Assert.That(rig.Controller.Cpu.TotalInstructionsExecuted - before, Is.EqualTo(1_000));
            Assert.That(rig.Controller.ClocksUntilWork(), Is.Zero, "a busy processor has work on every clock");
        }

        [Test]
        public void Without_read_only_storage_the_load_stops_loudly_and_nothing_answers()
        {
            Comm3705TestRig rig = new Comm3705TestRig(null);
            Assert.That(rig.Controller.LastProblem, Does.Contain("no read-only storage"));
            Assert.That(rig.Controller.LoadLight, Is.True);
            Assert.That(rig.Controller.HardStopLight, Is.True);
            Assert.That(rig.Controller.Cpu.IplPhase, Is.EqualTo(2));
            rig.Ticks(5);
            Assert.That(rig.Start(WriteIpl), Is.EqualTo(3));
            Assert.That(rig.Controller.Storage, Is.All.Zero);
            Assert.That(rig.Controller.ClocksUntilWork(), Is.EqualTo(IWakeableDevice.NoWorkUntilWoken));
            string said = string.Empty;
            rig.Controller.Problem += message => said = message;
            rig.Controller.PressLoad();
            Assert.That(said, Does.Contain("no read-only storage"));
            Assert.That(rig.Start(WriteIpl), Is.EqualTo(3));
        }

        [Test]
        public void Read_only_storage_is_copied_in_machine_time()
        {
            Comm3705TestRig rig = new Comm3705TestRig(Image(0x1FE, 0x1234));
            rig.Tick(255_000);
            Assert.That(rig.Controller.Cpu.IplPhase, Is.EqualTo(2));
            Assert.That(rig.Controller.Storage[0x1FE], Is.Zero);
            rig.Tick(1_000);
            Assert.That(rig.Controller.Cpu.IplPhase, Is.EqualTo(3));
            Assert.That(rig.Controller.Storage[0x1FE], Is.EqualTo(0x12));
        }

        /// <summary>
        /// The whole load by a program: the read-only storage's program waits for the Write IPL's
        /// level 3, sets a control word, takes the data by cycle steal, ends the command and runs
        /// what was loaded.
        /// </summary>
        [Test]
        public void Write_IPL_loads_a_program_that_runs()
        {
            byte[] ros = new byte[Ibm3705Cpu.BootstrapSize];
            BuildLoader(ros);
            Comm3705TestRig rig = new Comm3705TestRig(ros);
            rig.Tick(1_000_000);
            Assert.That(rig.Controller.Cpu.IplPhase, Is.EqualTo(3));

            // The program it loads: LA 1,X'0440'; OUT X'79' (load and test lights off); LA 1,X'0BEE'; OUT X'72'; EXIT.
            Put(rig.Memory, 0x400, 0xB920, 0x0440, Out(0x79), 0xB920, 0x0BEE, Out(0x72), 0xB840);
            Assert.That(rig.Start(WriteIpl, 0x400, 0, 14), Is.Zero);
            ulong csw = rig.Interruption();
            Assert.That(Unit(csw), Is.EqualTo(CE));
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(DE));
            rig.Ticks(20);
            Assert.That(rig.Controller.Cpu.Registers.State.Display2, Is.EqualTo(0x0BEEu));
            Assert.That(rig.Controller.LoadLight, Is.False);
            Assert.That(rig.Controller.Cpu.IplPhase, Is.Zero);
            Assert.That(rig.Adapter.NotInitialized, Is.False);
            Assert.That(rig.Controller.WaitLight, Is.True);

            // Initialized now: another Write IPL starts the whole load again and holds its data.
            Assert.That(rig.Start(WriteIpl, 0x400, 0, 14), Is.Zero);
            Assert.That(rig.Controller.Cpu.IplPhase, Is.EqualTo(2));
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE));
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(DE));
        }

        [Test]
        public void Write_IPL_waits_for_the_program_and_turns_nonstandard_commands_off()
        {
            Comm3705TestRig rig = Parked();
            rig.Request();
            rig.Output(0x56, 0x0001);
            rig.ResetLevel3();
            Assert.That(rig.Start(WriteIpl, 0x400, 0, 2), Is.Zero);
            Assert.That(rig.Level3, Is.True);
            Assert.That(rig.Controller.Cpu.IplPhase, Is.EqualTo(2));
            Assert.That(rig.Input(0x5C), Is.EqualTo(0x0001));
            rig.Tick(1_000_000);
            Assert.That(rig.Level3, Is.True);
            Assert.That(rig.Input(0x55) & 0x0100, Is.EqualTo(0x0100));
            rig.Memory[0x400] = 0x5A;
            rig.SetControlWords(true, Word(2, false, false, 2, 0x2000));
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE));
            Assert.That(rig.Controller.Storage[0x2000], Is.EqualTo(0x5A));
            rig.Output(0x54, 0x0400);
            rig.ResetLevel3();
            rig.Interruption();
            Assert.That(rig.Start(0x31), Is.EqualTo(1));
            Assert.That(rig.CswUnit, Is.EqualTo(UC));
        }

        /// <summary>
        /// SY27-0107-6 page 9-340: for Write IPL the control word fetch is set by "X'05' Write IPL
        /// CMD" and "End L3 Intrpt"; "CWAR Valid" is not an input (it is for Read and Write, page
        /// 9-440). IBM's read-only storage program loads INCWAR and resets level 3, and never sets
        /// the valid bit with Output X'55'.
        /// </summary>
        [Test]
        public void Write_IPL_fetches_its_first_control_word_without_the_valid_bit()
        {
            Comm3705TestRig rig = Parked();
            Put(rig.Memory, 0x400, 0x5AA5);
            Assert.That(rig.Start(WriteIpl, 0x400, 0, 2), Is.Zero);
            rig.Tick(1_000_000);
            Assert.That(rig.Level3, Is.True);
            uint word = Word(2, false, false, 2, 0x2000);
            Put(rig.Controller.Storage, 0x800, (int)(word >> 16), (int)(word & 0xFFFF));
            rig.Output(0x50, 0x800);
            rig.ResetLevel3();
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE));
            Assert.That(rig.Controller.Storage[0x2000], Is.EqualTo(0x5A));
            Assert.That(rig.Controller.Storage[0x2001], Is.EqualTo(0xA5));
            Assert.That(rig.Input(0x55) & 0x2000, Is.Zero, "the valid bit stays as the program left it");
        }

        [Test]
        public void A_write_without_the_valid_bit_is_refused_with_unit_exception()
        {
            Comm3705TestRig rig = Parked();
            Assert.That(rig.Start(0x01, 0x400, 0, 2), Is.EqualTo(1));
            Assert.That(rig.CswUnit & UE, Is.EqualTo(UE));
        }

        [Test]
        public void In_phase_three_the_program_asks_the_host_for_a_load()
        {
            Comm3705TestRig rig = new Comm3705TestRig(Image(0x10, 0x0082, 0xA803));
            rig.Tick(1_000_000);
            rig.Output(0x57, 0x1908);
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(DE | UC));
        }

        [Test]
        public void The_load_button_starts_a_load()
        {
            Comm3705TestRig rig = Parked();
            rig.Controller.PressLoad();
            Assert.That(rig.Controller.Cpu.IplPhase, Is.EqualTo(2));
            Assert.That(rig.Controller.LoadLight, Is.True);
            rig.Tick(1_000_000);
            Assert.That(rig.Controller.Cpu.IplPhase, Is.Zero);
        }

        [Test]
        public void The_interrupt_button_is_a_panel_request()
        {
            Comm3705TestRig rig = Parked();
            rig.Controller.PressInterrupt();
            Assert.That(rig.Controller.Cpu.Registers.State.Requests7F, Is.EqualTo(0x0200));
        }

        [Test]
        public void The_enable_switch_waits_for_the_command_to_end()
        {
            Comm3705TestRig rig = Parked();
            rig.SetControlWords(false, Word(0, false, false, 2, 0x2000));
            Assert.That(rig.Start(0x02, 0x400, 0, 2), Is.Zero);
            rig.Adapter.EnableSwitch = false;
            Assert.That(rig.Adapter.Operational, Is.True);
            rig.Interruption();
            rig.Output(0x54, 0x0400);
            rig.ResetLevel3();
            rig.Interruption();
            rig.Tick();
            Assert.That(rig.Start(0x03), Is.EqualTo(3));
            rig.Adapter.EnableSwitch = true;
            Assert.That(rig.Start(0x03), Is.EqualTo(1));
            Assert.That(rig.Adapter.NotInitialized, Is.True);
        }

        [Test]
        public void A_hard_stop_ends_what_runs_and_goes_off_the_interface()
        {
            Comm3705TestRig rig = Parked();
            rig.SetControlWords(false, Word(0, false, false, 100, 0x2000));
            Assert.That(rig.Start(0x02, 0x400, 0, 100), Is.Zero);
            rig.Ticks(3);
            rig.Controller.Cpu.EnterStopMode(RetroCore.CPU.Base.StopMode.STOP, "Hard stop", 0);
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE | DE | UC));
            rig.Ticks(3);
            Assert.That(rig.Start(0x03), Is.EqualTo(3));
            Assert.That(rig.Controller.LastProblem, Is.EqualTo("Hard stop"));
            rig.Controller.PressLoad();
            Assert.That(rig.Start(0x03), Is.EqualTo(1));
        }

        [Test]
        public void A_waiting_controller_sleeps_until_its_timer_and_wakes_up_to_date()
        {
            Comm3705TestRig rig = Parked();
            rig.Controller.AttachWake(() => { }, 1_000_000);
            long clocks = rig.Controller.ClocksUntilWork();
            Assert.That(clocks, Is.InRange(95_000, 100_000));
            rig.Tick(clocks * 1000);
            Assert.That(rig.Controller.Cpu.Registers.State.Requests7F, Is.Zero);
            rig.Tick(5_000_000);
            Assert.That(rig.Controller.Cpu.Registers.State.Requests7F, Is.EqualTo(Ibm3705Requests.TimerL3));
            int woken = 0;
            rig.Controller.AttachWake(() => woken++, 1_000_000);
            rig.Start(0x03);
            Assert.That(woken, Is.GreaterThan(0));
        }

        [Test]
        public void Machine_time_that_begins_again_does_not_stop_the_controller()
        {
            Comm3705TestRig rig = Parked();
            rig.Tick(500_000_000);
            rig.Controller.Clock(new SchedulerTick(0, 0));
            rig.Controller.Cpu.Registers.State.Requests7F = 0;
            rig.Controller.Clock(new SchedulerTick(100_000_000, 0));
            Assert.That(rig.Controller.Cpu.Registers.State.Requests7F, Is.EqualTo(Ibm3705Requests.TimerL3));
        }

        [Test]
        public void A_3704_and_a_wrong_image_are_refused()
        {
            Assert.That(() => new Ibm3705Controller(Ibm3705Model.Ibm3704, 64 * 1024, default), Throws.ArgumentException);
            Assert.That(() => new Ibm3705Controller(Ibm3705Model.Ibm3705I, 48 * 1024, new byte[511]), Throws.ArgumentException);
            Assert.That(() => new Ibm3705Controller(Ibm3705Model.Ibm3705I, 32 * 1024, default), Throws.TypeOf<ArgumentOutOfRangeException>());
        }

        /// <summary>The test's loader at X'0010', with the control word at X'0080'.</summary>
        private static void BuildLoader(byte[] ros)
        {
            // BB 3(1,m),T with m the bit of byte 1 and T the distance.
            static int Bb(int m, int t) => 0xCB00 | ((m & 4) << 11) | ((m & 2) << 11) | ((m & 1) << 7) | t;

            Put(
                ros,
                0x10,
                0x0082,                             // 10 the store level 1 begins with
                0xB920, 0x0008, Out(0x57),          // 12 select CA-1
                In(0x77),                           // 18
                Bb(4, 4),                           // 1A CA-1 level 3: to 20
                0xA807,                             // 1C B back to 18
                0xA800,                             // 1E
                In(0x5C),                           // 20
                Bb(7, 8),                           // 22 Write IPL: to 2C
                0xB920, 0x001E, Out(0x57),          // 24 reset system reset, channel stop, level 3
                0xA815,                             // 2A B back to 18 (2C - 14)
                0xB920, 0x0080, Out(0x50),          // 2C the control word's address
                0xB920, 0x2000, Out(0x55),          // 32 valid
                0xB920, 0x0018, Out(0x57),          // 38 reset level 3: the data comes
                In(0x77),                           // 3E
                Bb(4, 4),                           // 40 level 3 after channel end: to 46
                0xA807,                             // 42 B back to 3E
                0xA800,                             // 44
                0xB920, 0x0400, Out(0x54),          // 46 device end
                0xB920, 0x0018, Out(0x57),          // 4C reset level 3: it is presented
                0xB920, 0x8000, Out(0x77),          // 52 end of the load
                0xB900, 0x1000);                    // 58 BAL 1,X'1000'
            uint word = Word(2, false, false, 14, 0x1000);
            Put(ros, 0x80, (int)(word >> 16), (int)(word & 0xFFFF));
        }
    }
}
