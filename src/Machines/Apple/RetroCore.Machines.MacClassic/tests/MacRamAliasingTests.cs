//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// RAM must repeat across the whole $00_0000-$3F_FFFF window, as the hardware does.
    /// </summary>
    /// <remarks>
    /// <para><b>The port regression this exists to prevent</b></para>
    /// Legacy built RAM as <c>new RAM(0x00_0000, 0x3F_FFFF, memsize, "RAM")</c>: the object owns
    /// the whole 4 MB window while holding only <c>memsize</c> bytes, and its address filter masks
    /// the address down, so RAM repeats every <c>memsize</c> bytes across the window. That is real
    /// hardware behaviour — a compact Mac decodes only as many address lines as it has RAM fitted.
    ///
    /// <para>The NuGet port mapped RAM at <c>RAM_START..ramBytes-1</c> and left the rest unmapped,
    /// while still carrying <c>RAM_END = $3F_FFFF</c> as an unused constant. The Mac Plus has 4 MB
    /// and fills the window exactly, so it was unaffected — and because all these models run the
    /// SAME Plus ROM, the one model that could not show the bug was the one used to prove the port
    /// worked.</para>
    ///
    /// <para>The ROM sizes memory by probing for the address at which RAM wraps. With nothing
    /// mapped above 128 KB there is no wrap to find, and the 128K sat in a six-instruction loop at
    /// ROM+$1AC for ever. Measured 2026-09-06: after the fix its PC profile is identical to the
    /// Plus, and its screen animates instead of holding one frozen pattern.</para>
    ///
    /// <para>These tests poke the bus directly rather than running a ROM, so a failure names the
    /// broken address instead of "the Mac does not boot".</para>
    /// </remarks>
    [TestFixture]
    public class MacRamAliasingTests
    {
        /// <summary>
        /// Writing low RAM must be visible at every alias of it across the 4 MB window.
        /// </summary>
        /// <param name="configId">Model to check.</param>
        /// <param name="ramBytes">That model's RAM size, which is also the alias stride.</param>
        [TestCase("128", 128 * 1024u)]
        [TestCase("512", 512 * 1024u)]
        public void RamRepeatsAcrossTheWholeWindow(string configId, uint ramBytes)
        {
            MacClassicMachine machine = new MacClassicMachine(configId, MacFloppyMode.EmulatedChip);
            machine.Reset();

            const uint Offset = 0x0100;
            const byte Marker = 0xA5;

            machine.Bus.WriteMemory(Offset, Marker);

            // Every alias of that byte, up to the top of the window.
            for (uint alias = ramBytes; alias < 0x40_0000u; alias += ramBytes)
            {
                byte got = machine.Bus.ReadMemory(alias + Offset);
                Assert.That(got, Is.EqualTo(Marker),
                    "$" + (alias + Offset).ToString("X6") + " should alias $"
                    + Offset.ToString("X6") + " — RAM repeats every " + (ramBytes / 1024)
                    + " KB across $00_0000-$3F_FFFF because the machine decodes only as many "
                    + "address lines as it has RAM fitted.");
            }
        }

        /// <summary>
        /// Writing through a high alias must be visible at the low address too.
        /// </summary>
        /// <remarks>
        /// The aliases share one array, so this is the same memory seen twice, not a copy. A port
        /// that mapped separate buffers would pass the read test above and fail this one.
        /// </remarks>
        [TestCase("128", 128 * 1024u)]
        [TestCase("512", 512 * 1024u)]
        public void WritingThroughAnAliasIsVisibleAtTheLowAddress(string configId, uint ramBytes)
        {
            MacClassicMachine machine = new MacClassicMachine(configId, MacFloppyMode.EmulatedChip);
            machine.Reset();

            const uint Offset = 0x0200;
            const byte Marker = 0x5A;

            machine.Bus.WriteMemory(ramBytes * 2u + Offset, Marker);

            Assert.That(machine.Bus.ReadMemory(Offset), Is.EqualTo(Marker),
                "the aliases must share ONE array; a write through a high alias has to be the "
                + "same byte as the low address, not a copy of it.");
        }

        /// <summary>
        /// The 128K and 512K also mirror RAM at $60_0000, which the Plus and SE do not.
        /// </summary>
        /// <remarks>
        /// Legacy passes <c>enableMirrorRam: true</c> for exactly these two models and false for
        /// Plus and SE. Both mirror constants survived the port with no other reference in the
        /// package, so the region was never installed.
        /// </remarks>
        [TestCase("128", 128 * 1024u)]
        [TestCase("512", 512 * 1024u)]
        public void RamIsMirroredAt600000(string configId, uint ramBytes)
        {
            MacClassicMachine machine = new MacClassicMachine(configId, MacFloppyMode.EmulatedChip);
            machine.Reset();

            const uint Offset = 0x0300;
            const byte Marker = 0x3C;

            machine.Bus.WriteMemory(Offset, Marker);

            Assert.That(machine.Bus.ReadMemory(0x60_0000u + Offset), Is.EqualTo(Marker),
                "$60_0000 mirrors RAM on the 128K and 512K.");
            Assert.That(machine.Bus.ReadMemory(0x60_0000u + ramBytes + Offset), Is.EqualTo(Marker),
                "the mirror window repeats every " + (ramBytes / 1024) + " KB too.");
        }

        /// <summary>
        /// The Plus fills the window with real RAM, so there is nothing to alias.
        /// </summary>
        /// <remarks>
        /// Kept as the control. The Plus is why the regression went unseen, so it is worth stating
        /// what it does differently rather than leaving it implied.
        /// </remarks>
        [Test]
        public void MacPlusFillsTheWindowWithRealRam()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.PatchedRom);
            machine.Reset();

            Assert.That(machine.RamBytes, Is.GreaterThanOrEqualTo(0x40_0000u),
                "the Plus has enough RAM to cover $00_0000-$3F_FFFF outright, which is why it "
                + "never needed aliasing and never showed this fault.");

            machine.Bus.WriteMemory(0x0100u, 0x11);
            machine.Bus.WriteMemory(0x20_0100u, 0x22);

            Assert.That(machine.Bus.ReadMemory(0x0100u), Is.EqualTo((byte)0x11),
                "distinct addresses must stay distinct on a machine with real RAM there");
        }
    }
}
