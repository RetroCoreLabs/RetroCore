//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using RetroCore.Chips.Sun;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4c.Tests
{
    /// <summary>
    /// The software reset and the watchdog reset: SPARCstation-1 Programmer's Model, Draft 8.4,
    /// chapter 6, pages 19 and 20.
    /// </summary>
    [TestFixture]
    public sealed class Sun4cResetTests
    {
        private const int PromBytes = 128 * 1024;
        private const uint SethiG1ControlSpaceSystemEnable = 0x0310_0000;   // sethi %hi(0x40000000), %g1
        private const uint MovResetBitToG2 = 0x8410_2004;                   // mov 4, %g2
        private const uint StoreG2ToSystemEnable = 0xC4A8_4040;             // stba %g2, [%g1] 2
        private const uint TrapAlways = 0x91D0_2000;                        // ta 0
        private const uint Nop = 0x0100_0000;

        [Test]
        public void WritingTheResetBit_StartsTheMachineAgainFromAddressZero()
        {
            Sun4cMachine machine = BuildWith(SethiG1ControlSpaceSystemEnable, MovResetBitToG2, StoreG2ToSystemEnable, Nop);
            Phys(machine).WritePhysical(0x5000, (int)Sun4cMemorySpace.OBMEM, 0x5A);
            machine.MmuChip.Context = 3;

            machine.Step();
            machine.Step();
            Assert.That(machine.Sparc.State.PC, Is.EqualTo(8u), "in front of the store");
            machine.Step();

            Assert.That(machine.Sparc.State.PC, Is.EqualTo(0u), "control is not returned to the program");
            Assert.That(machine.MmuChip.BootState, Is.True);
            Assert.That(machine.MmuChip.Context, Is.EqualTo(0));
            Assert.That(machine.SystemEnable.Register, Is.EqualTo(0), "all bits are zero after a reset");
            Assert.That(Phys(machine).ReadPhysical(0x5000, (int)Sun4cMemorySpace.OBMEM), Is.EqualTo(0x5A), "RAM keeps its contents");
            Assert.That(machine.MmuChip.ErrorRegisters.SyncError & (uint)Sun4cSyncErrorBits.Watchdog, Is.EqualTo(0u));
            Assert.That(machine.WatchdogResets, Is.EqualTo(0));

            machine.Step();
            Assert.That(machine.Sparc.State.PC, Is.EqualTo(4u), "and it runs on from there");
        }

        [Test]
        public void ATrapWhileTrapsAreOff_IsAWatchdogReset()
        {
            Sun4cMachine machine = BuildWith(Nop, TrapAlways, Nop);

            machine.Step();
            machine.Step();

            Assert.That(machine.WatchdogResets, Is.EqualTo(1));
            Assert.That(machine.Sparc.State.PC, Is.EqualTo(0u));
            Assert.That(machine.Sparc.State.HaltedFlag, Is.EqualTo(0), "the CPU runs again");
            Assert.That(machine.MmuChip.ErrorRegisters.SyncError, Is.EqualTo((uint)Sun4cSyncErrorBits.Watchdog));
        }

        private static SystemBus.SystemBus Phys(Sun4cMachine machine) => (SystemBus.SystemBus)machine.Bus;

        // A machine whose PROM starts with the given instructions, as after power-on: traps off.
        private static Sun4cMachine BuildWith(params uint[] program)
        {
            byte[] prom = new byte[PromBytes];
            for (int i = 0; i < program.Length; i++)
            {
                BinaryPrimitives.WriteUInt32BigEndian(prom.AsSpan(i * sizeof(uint)), program[i]);
            }
            Sun4cMachine machine = new Sun4cMachine("ss1+", prom);
            machine.Reset();
            return machine;
        }
    }
}
