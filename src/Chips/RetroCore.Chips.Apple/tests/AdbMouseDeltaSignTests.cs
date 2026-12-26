//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Apple.ADB;
using NUnit.Framework;

namespace RetroCore.Chips.Apple.Tests
{
    /// <summary>
    /// A large movement must never arrive at the guest pointing the other way.
    /// </summary>
    /// <remarks>
    /// <para><b>The bug: "it goes up when I drag down"</b></para>
    /// The ADB register-0 mouse packet gives each axis SEVEN bits, two's complement, so it can
    /// carry -64 to +63. The sign is bit 6; bit 7 is the button.
    ///
    /// <para>The bus accumulates the host's relative deltas and used to hand the whole
    /// accumulator to <c>(byte)</c>, letting the packing mask it with 0x7F. A movement of +100
    /// then arrives as 0x64, whose bit 6 is set — the guest reads -28 and the cursor jumps
    /// backwards. Drag far enough or fast enough and the pointer fights you.
    ///
    /// <para>MAME never needed this clamp because it works the other way round: macadb.cpp's
    /// adb_accummouse reads absolute 8-bit counters and diffs them against the last poll, so its
    /// delta is bounded by how far the mouse moved between two polls. Here the host supplies
    /// relative deltas and nothing bounds the accumulation, so the limit must be explicit.</para>
    ///
    /// <para>These tests read the packet through the same 7-bit field the guest does, rather than
    /// inspecting the accumulator — the accumulator was never the thing that was wrong.</para>
    /// </remarks>
    [TestFixture]
    public class AdbMouseDeltaSignTests
    {
        /// <summary>Decodes one axis of an ADB mouse byte the way the guest does.</summary>
        /// <param name="packetByte">A register-0 packet byte: bit 7 button, bits 6-0 delta.</param>
        /// <returns>The signed movement the guest sees.</returns>
        private static int DecodeAxis(byte packetByte)
        {
            int v = packetByte & 0x7F;
            return (v & 0x40) != 0 ? v - 0x80 : v;   // 7-bit two's complement
        }

        /// <summary>Builds a bus, injects movement, and returns what the guest would decode.</summary>
        /// <param name="deltaX">Horizontal movement to inject.</param>
        /// <param name="deltaY">Vertical movement to inject.</param>
        /// <param name="seenX">Horizontal movement the guest decodes.</param>
        /// <param name="seenY">Vertical movement the guest decodes.</param>
        /// <param name="bus">The bus, so a caller can poll it again for the remainder.</param>
        private static void InjectAndRead(int deltaX, int deltaY, out int seenX, out int seenY, out ADBBus bus)
        {
            bus = new ADBBus();
            bus.SetMouseDelta(deltaX, deltaY, false, false);
            ReadPacket(bus, out seenX, out seenY);
        }

        /// <summary>Polls one mouse packet out of the bus.</summary>
        /// <param name="bus">The bus to poll.</param>
        /// <param name="seenX">Horizontal movement the guest decodes.</param>
        /// <param name="seenY">Vertical movement the guest decodes.</param>
        private static void ReadPacket(ADBBus bus, out int seenX, out int seenY)
        {
            // The same call AdbTalk makes when the guest reads mouse register 0, then decoded
            // through the same 7-bit field the packing puts it in.
            bus.AccumMouse(out byte packedX, out byte packedY);
            seenX = DecodeAxis(packedX);
            seenY = DecodeAxis(packedY);
        }

        /// <summary>
        /// A small movement passes through unchanged and keeps its direction.
        /// </summary>
        /// <param name="delta">Movement to inject on each axis.</param>
        [TestCase(1)]
        [TestCase(-1)]
        [TestCase(20)]
        [TestCase(-20)]
        [TestCase(63)]
        [TestCase(-63)]
        public void SmallMovementsKeepTheirValueAndSign(int delta)
        {
            InjectAndRead(delta, delta, out int seenX, out int seenY, out _);

            Assert.That(seenX, Is.EqualTo(delta), "horizontal movement changed on the way through");
            Assert.That(seenY, Is.EqualTo(delta), "vertical movement changed on the way through");
        }

        /// <summary>
        /// A movement past the packet's range must stay in the SAME direction.
        /// </summary>
        /// <param name="delta">A movement larger than one packet can carry.</param>
        /// <remarks>
        /// This is the actual reported fault. Before the clamp, +100 decoded as -28.
        /// </remarks>
        [TestCase(64)]
        [TestCase(100)]
        [TestCase(500)]
        [TestCase(-64)]
        [TestCase(-100)]
        [TestCase(-500)]
        public void LargeMovementsNeverReverseDirection(int delta)
        {
            InjectAndRead(delta, delta, out int seenX, out int seenY, out _);

            Assert.That(System.Math.Sign(seenX), Is.EqualTo(System.Math.Sign(delta)),
                "a movement of " + delta + " decoded as " + seenX + " — the guest sees it going "
                + "the OTHER WAY. That is the 'cursor goes up when I drag down' fault.");
            Assert.That(System.Math.Sign(seenY), Is.EqualTo(System.Math.Sign(delta)),
                "vertical movement of " + delta + " decoded as " + seenY);
        }

        /// <summary>
        /// Movement too big for one packet is carried over, not thrown away.
        /// </summary>
        /// <remarks>
        /// Dropping the remainder would be an easy way to pass the sign test above while quietly
        /// losing distance on every fast movement, so the pointer would lag the hand for ever.
        /// </remarks>
        [Test]
        public void TheRemainderIsDeliveredByLaterPackets()
        {
            InjectAndRead(150, 0, out int firstX, out _, out ADBBus bus);

            int total = firstX;
            for (int i = 0; i < 5 && total < 150; i++)
            {
                ReadPacket(bus, out int nextX, out _);
                total += nextX;
            }

            Assert.That(total, Is.EqualTo(150),
                "150 pixels of movement went in; the guest received " + total + " across "
                + "successive packets. The overflow must be carried, not discarded.");
        }

        /// <summary>
        /// Once the queued movement is delivered, the mouse reports still.
        /// </summary>
        [Test]
        public void MovementStopsOnceTheQueueIsEmpty()
        {
            InjectAndRead(10, -10, out _, out _, out ADBBus bus);

            ReadPacket(bus, out int seenX, out int seenY);

            Assert.That(seenX, Is.Zero, "the mouse kept moving after the delta was consumed");
            Assert.That(seenY, Is.Zero, "the mouse kept moving after the delta was consumed");
        }
    }
}
