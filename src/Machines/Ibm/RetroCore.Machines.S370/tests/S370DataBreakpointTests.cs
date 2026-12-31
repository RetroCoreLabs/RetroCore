//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.S370.Tests
{
    /// <summary>
    /// A data breakpoint on a plain address, the logical address of the program, stops the System/360 and the
    /// System/370, and who watches the bus sees every access.
    /// </summary>
    [TestFixture]
    public sealed class S370DataBreakpointTests
    {
        private static void Check(S370MachineBase machine, bool hostSpeed)
        {
            using (machine)
            {
                // At host speed the chips follow the clock of the host; at a speed that is set, one tick an instruction.
                if (!hostSpeed) machine.ConfigureFromArgs(new[] { "--instructions-per-second=1000000" });
                // A PSW with every interruption off that starts at 800.
                byte[] image = new byte[0x1000];
                image[6] = 0x08;
                Assert.That(((IProgramLoadable)machine).LoadProgram(image, false), Is.True);
                LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.S370, LogicalAccessProgram.ForS370(0x800, 0x900), hostTime: hostSpeed);
                LoopOnTheBusCheck.Run(machine, machine.S370, AccessLoop.ForS370(0x800, 0x900));
                DataBreakpointFormsCheck.Run(machine, machine.S370, AccessLoop.ForS370(0x800, 0x900));
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void DataAccesses_AreSeenOnTheSystem370(bool hostSpeed) => Check(new System370Machine(), hostSpeed);

        [TestCase(true)]
        [TestCase(false)]
        public void DataAccesses_AreSeenOnTheSystem360(bool hostSpeed) => Check(new System360Machine(), hostSpeed);

        [Test]
        public void ABreakpoint_StopsTheWholeMachine()
        {
            MachineBase machine = Ready(hostSpeed: false);
            WholeMachineStopsCheck.Run(machine, machine.Cpu, AccessLoop.ForS370(0x800, 0x900));
        }

        [Test]
        public void AfterABreakpoint_NothingIsLost()
            => WholeMachineStopsCheck.LosesNothing(() => Ready(hostSpeed: false), AccessLoop.ForS370(0x800, 0x900));

        // At host speed the chips follow the clock of the host, so only the time at the stop can be compared.
        [Test]
        public void AtHostSpeed_ABreakpointStopsTheWholeMachine()
        {
            using S370MachineBase machine = Ready(hostSpeed: true);
            WholeMachineStopsCheck.Run(machine, machine.Cpu, AccessLoop.ForS370(0x800, 0x900));
        }

        private static S370MachineBase Ready(bool hostSpeed)
        {
            S370MachineBase machine = new System370Machine();
            if (!hostSpeed) machine.ConfigureFromArgs(new[] { "--instructions-per-second=1000000" });
            byte[] image = new byte[0x1000];
            image[6] = 0x08;
            Assert.That(((IProgramLoadable)machine).LoadProgram(image, false), Is.True);
            return machine;
        }
    }
}
