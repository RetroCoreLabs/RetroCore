//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Machines.Accp.Devices;
using NUnit.Framework;

namespace RetroCore.Machines.Accp.Tests
{
    /// <summary>
    /// An ACCP with an ND-5000 attached behind its control-store windows.
    /// <para>
    /// These tests drive the machine's REAL system bus, so they prove the windows are actually
    /// mapped where the firmware will reach them - not just that the link class works in
    /// isolation. They stop short of booting the firmware, which takes about twenty minutes;
    /// that run is the confirmation step, this is the fast feedback that the map is right.
    /// </para>
    /// </summary>
    [TestFixture]
    public class Nd5000AttachedMachineTests
    {
        /// <summary>
        /// The machine holds no firmware bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when the EPROM file is not
        /// installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(AccpMachine));
        }

        private sealed class RecordingSink : IControlStoreSink
        {
            public readonly List<(int Address, ulong Hi, ulong Lo)> Writes =
                new List<(int, ulong, ulong)>();

            public int WordCount => 16384;

            public void WriteWord(int address, ulong hi, ulong lo) => Writes.Add((address, hi, lo));

            /// <summary>Serves read-back from what was actually stored, newest write winning.</summary>
            public bool TryReadWord(int address, out ulong hi, out ulong lo)
            {
                for (int i = Writes.Count - 1; i >= 0; i--)
                {
                    if (Writes[i].Address == address)
                    {
                        hi = Writes[i].Hi;
                        lo = Writes[i].Lo;
                        return true;
                    }
                }
                hi = 0;
                lo = 0;
                return false;
            }
        }

        private const uint CommandPort = 0x00220000;
        private const uint LatchPort = 0x00330000;
        private const uint DataHighPort = 0x00550000;
        private const uint StatusPort = 0x00660000;

        /// <summary>Writes a 16-bit value over the bus the way a 68000 <c>move.w</c> does.</summary>
        private static void MoveWord(AccpMachine machine, uint address, ushort value)
        {
            machine.Bus.WriteMemory(address, (byte)(value >> 8));
            machine.Bus.WriteMemory(address + 1, (byte)(value & 0xFF));
        }

        /// <summary>
        /// With no ND-5000 configured the machine must be EXACTLY what it was before this
        /// feature existed - no link, and the windows still served by stubs. An absent card is a
        /// real configuration, not a degraded one.
        /// </summary>
        [Test]
        public void WithoutAnNd5000_TheMachineIsUnchanged()
        {
            AccpMachine machine = new AccpMachine(new AccpMachineConfig());

            Assert.That(machine.ControlStoreLink, Is.Null,
                "no sink configured means no link - the stubs stay in charge");
        }

        /// <summary>Attaching a control store exposes the link.</summary>
        [Test]
        public void WithAnNd5000_TheLinkIsExposed()
        {
            RecordingSink sink = new RecordingSink();
            AccpMachine machine = new AccpMachine(new AccpMachineConfig { ControlStoreSink = sink });

            Assert.That(machine.ControlStoreLink, Is.Not.Null);
        }

        /// <summary>
        /// THE ONE THAT MATTERS: the full control-store write sequence, driven over the machine's
        /// real bus at the real addresses, lands a microword in the ND-5000.
        /// <para>
        /// If the windows were not mapped, these writes would fall into logging stubs and the
        /// sink would stay empty - which is exactly what happened before this change.
        /// </para>
        /// </summary>
        [Test]
        public void ControlStoreSequenceOverTheBus_ReachesTheNd5000()
        {
            RecordingSink sink = new RecordingSink();
            AccpMachine machine = new AccpMachine(new AccpMachineConfig { ControlStoreSink = sink });

            ushort[] words = { 0x1122, 0x3344, 0x5566, 0x7788, 0x99AA, 0xBBCC, 0xDDEE, 0xF001 };

            // ROM 0x73B2, through the bus windows. The gate is NOT part of a write.
            AccpControlStoreSequences.WriteOneMicroword(
                v => MoveWord(machine, CommandPort, v),
                v => MoveWord(machine, DataHighPort, v),
                0x0123, words);

            Assert.That(sink.Writes.Count, Is.EqualTo(1),
                "the sequence must reach the ND-5000 through the mapped windows");
            Assert.Multiple(() =>
            {
                Assert.That(sink.Writes[0].Address, Is.EqualTo(0x0123));
                Assert.That(sink.Writes[0].Hi, Is.EqualTo(0x1122334455667788UL));
                Assert.That(sink.Writes[0].Lo, Is.EqualTo(0x99AABBCCDDEEF001UL));
            });
        }

        /// <summary>
        /// The status bit the firmware tests at <c>0x741E:744E</c>, read over the bus at
        /// <c>0x660000</c>. Low before anything lands, high afterwards.
        /// <para>
        /// This is the bit that was previously held LOW by a stub on purpose, so the card would
        /// not print microprogram selftest passes for hardware that was not there. It is now
        /// earned, and reading it over the bus is what proves the status port composes it.
        /// </para>
        /// </summary>
        [Test]
        public void OperationOkBit_ReadOverTheBus_IsEarnedNotStubbed()
        {
            RecordingSink sink = new RecordingSink();
            AccpMachine machine = new AccpMachine(new AccpMachineConfig { ControlStoreSink = sink });

            byte before = machine.Bus.ReadMemory(StatusPort);
            Assert.That(before & Nd5000ControlStoreLink.StatusOperationOkBit, Is.Zero,
                "before any control-store operation the card must report NOT OK");

            ushort[] words = { 0x0001, 0x0002, 0x0003, 0x0004, 0x0005, 0x0006, 0x0007, 0x0008 };

            // ROM 0x73B2, through the bus windows. The gate is NOT part of a write.
            AccpControlStoreSequences.WriteOneMicroword(
                v => MoveWord(machine, CommandPort, v),
                v => MoveWord(machine, DataHighPort, v),
                0x0007, words);

            byte after = machine.Bus.ReadMemory(StatusPort);
            Assert.That(after & Nd5000ControlStoreLink.StatusOperationOkBit, Is.Not.Zero,
                "after a real microword the operation-OK bit must read high over the bus");
        }

        /// <summary>
        /// NEGATIVE: with no ND-5000 attached the operation-OK bit must stay low no matter what
        /// is written to the windows. This is the guard against the whole feature quietly
        /// becoming a fabricated pass.
        /// </summary>
        [Test]
        public void WithoutAnNd5000_TheOperationOkBitStaysLow()
        {
            AccpMachine machine = new AccpMachine(new AccpMachineConfig());

            ushort[] words = new ushort[8];
            for (int w = 0; w < 8; w++) { words[w] = (ushort)(0x2000 + w); }
            AccpControlStoreSequences.WriteOneMicroword(
                v => MoveWord(machine, CommandPort, v),
                v => MoveWord(machine, DataHighPort, v),
                0x0001, words);

            byte status = machine.Bus.ReadMemory(StatusPort);
            Assert.That(status & Nd5000ControlStoreLink.StatusOperationOkBit, Is.Zero,
                "an absent ND-5000 cannot raise the operation-OK bit");
        }
    }
}
