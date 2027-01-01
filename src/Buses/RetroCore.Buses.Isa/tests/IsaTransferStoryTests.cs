//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Buses.Isa.Tests
{
    /// <summary>The story of the ISA bus: each stretch of work with a card is told as one thing.</summary>
    [TestFixture]
    public class IsaTransferStoryTests
    {
        /// <summary>Accesses close together are one piece of work; after a quiet time a new one begins.</summary>
        [Test]
        public void WorkWithACard_IsOneLine_UntilItIsQuiet()
        {
            ulong now = 1000;
            IsaBusTests.TestBoard board = new IsaBusTests.TestBoard();
            IsaBus bus = new IsaBus(board, new[] { IsaSlotWidth.Bits8 });
            bus.Insert(1, new TestCard8("Test 8-bit card"), IsaJumperSettings.Defaults(typeof(TestCard8)), IsaCardRoms.Empty);
            IsaBusActivitySource trace = bus.Activity;
            trace.Clock = () => now;
            trace.SetTracing(true);

            board.Bus.WriteIO(0x302, 0x5A);
            now += 10;
            board.Bus.WriteIO(0x302, 0x5B);
            now += 10;
            board.Bus.ReadIO(0x302);
            IReadOnlyList<BusTransfer> all = trace.Transfers;
            Assert.That(all, Has.Count.EqualTo(1));
            Assert.That(all[0].IsFinished, Is.False, "it may go on");
            Assert.That(all[0].What, Does.StartWith("Slot 1, Test 8-bit card: "));
            Assert.That(all[0].Steps, Has.Count.EqualTo(2), "writes to one port are one step");
            Assert.That(all[0].DataToDevice, Is.EqualTo(new byte[] { 0x5A, 0x5B }));
            Assert.That(all[0].DataFromDevice, Is.EqualTo(new byte[] { 0x5B }));
            List<BusMember> members = new List<BusMember>();
            trace.ReadMembers(members);
            Assert.That(members[1].State, Is.EqualTo("is being used"));
            Assert.That(members[1].Kind, Is.EqualTo(BusMemberKind.Card));

            ulong last = now;
            now += IsaTransferReader.QuietCycles + 1;
            Assert.That(trace.Transfers[0].IsFinished, Is.True);
            Assert.That(trace.Transfers[0].End, Is.EqualTo(last), "it ended with its last access");
            board.Bus.ReadIO(0x302);
            Assert.That(trace.Transfers, Has.Count.EqualTo(2));
        }
    }
}
