//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using NUnit.Framework;

namespace RetroCore.CPU.S370.Tests
{
    /// <summary>
    /// The operator stop key and the rate control's INSTRUCTION STEP setting, from GA22-7000-4
    /// pages 30-31 ("Stopped and Operating States") and pages 246-247 ("Rate Control", "Stop
    /// Key"). Every expected value below is read from those pages, cited at each test.
    /// </summary>
    [TestFixture]
    public sealed class S370StopKeyAndRateControlTests
    {
        private S370Cpu _cpu = null!;
        private byte[] _mem = null!;

        private S370Registers R => _cpu.Registers;

        [SetUp]
        public void SetUp()
        {
            (_cpu, _mem) = S370TestFixture.Create(S370Model.System370);

            // External new PSW at 88 -> 0x300, disabled BC; NOPRs from 0x100 and at 0x300.
            S370TestFixture.Load(_mem, 88, 0, 0, 0, 0, 0, 0, 0x03, 0x00);
            for (uint a = 0x100; a < 0x120; a += 2) S370TestFixture.Load(_mem, a, 0x07, 0x00);
            for (uint a = 0x300; a < 0x320; a += 2) S370TestFixture.Load(_mem, a, 0x07, 0x00);
            R.Psw = 0x0000000000000100ul;   // BC, every mask off
        }

        /// <summary>
        /// Page 31: "the transition from the operating to the stopped state occurs at the end of
        /// the current unit of operation"; page 247: the start key then makes it operating again.
        /// </summary>
        [Test]
        public void Stop_key_stops_after_the_current_instruction_and_start_runs_on()
        {
            Assert.That(_cpu.ExecuteOne(), Is.EqualTo(1));
            Assert.That(_cpu.PressStopKey(), Is.True, "effective in the operating state");
            Assert.That(_cpu.ExecuteOne(), Is.EqualTo(0), "no further instruction");
            Assert.That(_cpu.Stopped, Is.True, "stopped state (MANUAL lamp)");
            Assert.That(R.PC, Is.EqualTo(0x102u), "the NOPR at 0x100 completed, the one at 0x102 did not run");
            Assert.That(_cpu.ExecuteOne(), Is.EqualTo(0), "stays stopped");

            _cpu.Start();
            Assert.That(_cpu.Stopped, Is.False);
            Assert.That(_cpu.ExecuteOne(), Is.EqualTo(1));
            Assert.That(R.PC, Is.EqualTo(0x104u), "start continues where the stop left off");
        }

        /// <summary>
        /// Page 31: "All interruptions pending and not disallowed are taken while the CPU is still
        /// in the operating state. They cause the old PSW to be stored and the new PSW to be
        /// fetched before the stopped state is entered."
        /// </summary>
        [Test]
        public void Stop_key_takes_the_pending_enabled_interruption_before_stopping()
        {
            R.Psw = 0x0100000000000100ul;   // external mask on
            _cpu.PressInterruptKey();
            _cpu.PressStopKey();
            Assert.That(_cpu.ExecuteOne(), Is.EqualTo(1), "the external interruption is taken");
            Assert.That(S370TestFixture.Address(S370TestFixture.ReadPsw(_mem, 24)), Is.EqualTo(0x100u), "old PSW stored");
            Assert.That(_cpu.Stopped, Is.False, "still operating while it takes the interruption");
            Assert.That(_cpu.ExecuteOne(), Is.EqualTo(0));
            Assert.That(_cpu.Stopped, Is.True);
            Assert.That(R.PC, Is.EqualTo(0x300u), "stopped with the new PSW fetched and no instruction of it run");
        }

        /// <summary>
        /// Page 31: "When the CPU is in the stopped state, interruption conditions may be ignored or
        /// remain pending, the action being the same as when the CPU is disabled": a disabled
        /// request stays pending through the stop.
        /// </summary>
        [Test]
        public void Stop_key_leaves_a_disabled_request_pending()
        {
            _cpu.PressInterruptKey();   // external mask off
            _cpu.PressStopKey();
            Assert.That(_cpu.ExecuteOne(), Is.EqualTo(0));
            Assert.That(_cpu.Stopped, Is.True);
            Assert.That(R.PC, Is.EqualTo(0x100u));
            Assert.That(_cpu.ExternalInterruptionsPending, Is.EqualTo(0x0040), "still pending");
        }

        /// <summary>Page 247: "The stop key is effective only while the CPU is in the operating state."</summary>
        [Test]
        public void Stop_key_in_the_stopped_state_has_no_effect()
        {
            _cpu.PressStopKey();
            _cpu.ExecuteOne();
            Assert.That(_cpu.Stopped, Is.True);
            Assert.That(_cpu.PressStopKey(), Is.False);
            _cpu.Start();
            Assert.That(_cpu.ExecuteOne(), Is.EqualTo(1), "no stop left over from the ineffective press");
            Assert.That(_cpu.Stopped, Is.False);
        }

        /// <summary>
        /// Page 31: "When the CPU is in the wait state, the transition takes place immediately
        /// provided no interruptions are pending for which the CPU is enabled."
        /// </summary>
        [Test]
        public void Stop_key_in_a_disabled_wait_stops_at_once()
        {
            S370TestFixture.Load(_mem, 0x200, 0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00);   // wait PSW, masks off
            S370TestFixture.Load(_mem, 0x100, 0x82, 0x00, 0x02, 0x00);                          // LPSW 0x200
            _cpu.ExecuteOne();
            _cpu.ExecuteOne();
            Assert.That(R.State.WaitState, Is.True, "precondition: disabled wait");
            Assert.That(_cpu.PressStopKey(), Is.True);
            Assert.That(_cpu.Stopped, Is.True, "no step needed");
            Assert.That(R.PC, Is.EqualTo(0x100u), "the wait PSW's address");
        }

        /// <summary>Page 31, the same sentence, for a wait an interruption could end: stopped with no further step.</summary>
        [Test]
        public void Stop_key_in_an_enabled_wait_with_nothing_pending_stops_at_once()
        {
            R.Psw = 0x0102000000000100ul;   // external mask on, wait
            Assert.That(_cpu.PressStopKey(), Is.True);
            Assert.That(_cpu.Stopped, Is.True);
            Assert.That(R.PC, Is.EqualTo(0x100u), "no instruction ran");
        }

        /// <summary>
        /// Page 246: with the rate control at instruction step, "one instruction ... is executed,
        /// and all pending, allowed interruptions are subsequently taken. The CPU then returns to
        /// the stopped state." Page 30: that end of an instruction starts the stop function.
        /// </summary>
        [Test]
        public void Instruction_step_runs_one_instruction_per_start()
        {
            _cpu.InstructionStep = true;
            Assert.That(_cpu.ExecuteOne(), Is.EqualTo(1));
            Assert.That(_cpu.ExecuteOne(), Is.EqualTo(0));
            Assert.That(_cpu.Stopped, Is.True);
            Assert.That(R.PC, Is.EqualTo(0x102u), "one instruction");

            _cpu.Start();
            Assert.That(_cpu.ExecuteOne(), Is.EqualTo(1));
            Assert.That(_cpu.ExecuteOne(), Is.EqualTo(0));
            Assert.That(R.PC, Is.EqualTo(0x104u), "one more per start");

            _cpu.InstructionStep = false;
            _cpu.Start();
            _cpu.ExecuteOne();
            _cpu.ExecuteOne();
            Assert.That(_cpu.Stopped, Is.False, "PROCESS: runs on");
            Assert.That(R.PC, Is.EqualTo(0x108u));
        }

        /// <summary>Page 246: after the one instruction, the pending allowed interruptions are taken, then the CPU stops.</summary>
        [Test]
        public void Instruction_step_takes_pending_interruptions_after_the_instruction()
        {
            R.Psw = 0x0100000000000100ul;   // external mask on
            _cpu.InstructionStep = true;
            _cpu.ExecuteOne();
            _cpu.PressInterruptKey();
            Assert.That(_cpu.ExecuteOne(), Is.EqualTo(1), "interruption taken");
            Assert.That(_cpu.Stopped, Is.False);
            Assert.That(_cpu.ExecuteOne(), Is.EqualTo(0));
            Assert.That(_cpu.Stopped, Is.True);
            Assert.That(R.PC, Is.EqualTo(0x300u), "new PSW, no instruction of it");
            Assert.That(S370TestFixture.Address(S370TestFixture.ReadPsw(_mem, 24)), Is.EqualTo(0x102u), "old PSW after the stepped instruction");
        }

        /// <summary>
        /// Page 246: "When the CPU is in the wait state, no instruction is executed, but pending,
        /// allowed interruptions, if any, are taken before the CPU returns to the stopped state."
        /// </summary>
        [Test]
        public void Instruction_step_in_an_enabled_wait_runs_nothing_and_stops()
        {
            R.Psw = 0x0102000000000100ul;   // external mask on, wait
            _cpu.InstructionStep = true;
            _cpu.ExecuteOne();
            Assert.That(_cpu.ExecuteOne(), Is.EqualTo(0));
            Assert.That(_cpu.Stopped, Is.True);
            Assert.That(R.PC, Is.EqualTo(0x100u), "no instruction executed");
        }

        /// <summary>
        /// Page 246: "When the rate control is in the instruction-step setting, initial program
        /// loading is completed with the loading of the new PSW."
        /// </summary>
        [Test]
        public void Instruction_step_IPL_ends_stopped_with_the_new_PSW_loaded()
        {
            _cpu.InstructionStep = true;
            Assert.That(_cpu.LoadIplPsw(0x0000000000000104ul), Is.True);
            Assert.That(_cpu.Stopped, Is.True);
            Assert.That(R.PC, Is.EqualTo(0x104u));
            Assert.That(_cpu.ExecuteOne(), Is.EqualTo(0));

            _cpu.InstructionStep = false;
            Assert.That(_cpu.LoadIplPsw(0x0000000000000104ul), Is.True);
            Assert.That(_cpu.Stopped, Is.False, "PROCESS: the program runs");
        }
    }
}
