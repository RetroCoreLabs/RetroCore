//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Debugger.Dap.Protocol.Enums;

namespace RetroCore.Debugger.Dap.Server.Tests.Handlers
{
    /// <summary>
    /// How the debugger reads a memory address that a client sends as text: an optional
    /// address space name, the number, and an optional <c>@</c> with a program level.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The same client program (mcp-dap-server) also talks to the C emulators, which read this
    /// text in libdap (<c>libdap/src/dap_server_cmds.c</c>, the memory reference parser). The
    /// space names and the <c>@</c> suffix are the same there.
    /// </para>
    /// <para>
    /// Most of these checks came with the Norsk Data code, where they tested that debugger's
    /// own reader. Two of the old checks asked for something this reader does not do, and the
    /// tests <see cref="NumberWithoutPrefix_IsDecimal"/> and
    /// <see cref="SpaceNameInCapitals_IsRefused"/> state what it does instead.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class MemoryReferenceTextTests
    {
        [Test]
        public void HexAddressAlone_IsVirtualSpaceAndCurrentLevel()
        {
            bool ok = DapDebugSession.TryParseMemoryReference("0x1484", out uint address, out DapDataAddressSpace space, out sbyte pil);
            Assert.That(ok, Is.True);
            Assert.That(address, Is.EqualTo(0x1484u));
            Assert.That(space, Is.EqualTo(DapDataAddressSpace.Virtual));
            Assert.That(pil, Is.EqualTo(-1), "no @PIL suffix must mean 'the level the CPU is on'");
        }

        /// <summary>
        /// A number with no <c>0x</c> in front is decimal, as in libdap. (The old Norsk Data
        /// debugger read it as hexadecimal.)
        /// </summary>
        [Test]
        public void NumberWithoutPrefix_IsDecimal()
        {
            bool ok = DapDebugSession.TryParseMemoryReference("1484", out uint address, out _, out _);
            Assert.That(ok, Is.True);
            Assert.That(address, Is.EqualTo(1484u));
        }

        [TestCase("phys:0x40", DapDataAddressSpace.Physical)]
        [TestCase("P:0x40", DapDataAddressSpace.Physical)]
        [TestCase("ispace:0x40", DapDataAddressSpace.ISpace)]
        [TestCase("I:0x40", DapDataAddressSpace.ISpace)]
        [TestCase("dspace:0x40", DapDataAddressSpace.DSpace)]
        [TestCase("D:0x40", DapDataAddressSpace.DSpace)]
        [TestCase("virt:0x40", DapDataAddressSpace.Virtual)]
        [TestCase("V:0x40", DapDataAddressSpace.Virtual)]
        public void Prefix_SelectsAddressSpace(string input, DapDataAddressSpace expected)
        {
            bool ok = DapDebugSession.TryParseMemoryReference(input, out uint address, out DapDataAddressSpace space, out _);
            Assert.That(ok, Is.True);
            Assert.That(space, Is.EqualTo(expected));
            Assert.That(address, Is.EqualTo(0x40u));
        }

        /// <summary>
        /// The space names are matched exactly as written, as in libdap. (The old Norsk Data
        /// debugger also took them in capitals.)
        /// </summary>
        [Test]
        public void SpaceNameInCapitals_IsRefused()
        {
            bool ok = DapDebugSession.TryParseMemoryReference("PHYS:0x40", out _, out _, out _);
            Assert.That(ok, Is.False);
        }

        [Test]
        public void PilSuffix_SelectsProgramLevel()
        {
            bool ok = DapDebugSession.TryParseMemoryReference("ispace:0xBA60@0", out uint address, out DapDataAddressSpace space, out sbyte pil);
            Assert.That(ok, Is.True);
            Assert.That(space, Is.EqualTo(DapDataAddressSpace.ISpace));
            Assert.That(address, Is.EqualTo(0xBA60u));
            Assert.That(pil, Is.EqualTo(0));
        }

        [Test]
        public void PilSuffix_AcceptsHighestLevel()
        {
            bool ok = DapDebugSession.TryParseMemoryReference("D:0x40@15", out _, out _, out sbyte pil);
            Assert.That(ok, Is.True);
            Assert.That(pil, Is.EqualTo(15));
        }

        [TestCase("0x40@16")]  // only 16 program levels exist (0-15)
        [TestCase("0x40@-1")]  // "current level" is the ABSENCE of a suffix, not a negative one
        [TestCase("0x40@")]    // dangling @
        [TestCase("0x40@x")]   // non-numeric level
        public void PilSuffix_OutOfRangeOrMalformed_IsRejected(string input)
        {
            bool ok = DapDebugSession.TryParseMemoryReference(input, out _, out _, out _);
            // Rejected rather than clamped: silently reading level 0 for a typo'd "@16" would be a
            // quietly wrong answer, which is worse than an error.
            Assert.That(ok, Is.False);
        }

        [TestCase("")]
        [TestCase("   ")]
        [TestCase("phys:")]
        [TestCase("zzz")]
        public void Malformed_IsRejected(string input)
        {
            bool ok = DapDebugSession.TryParseMemoryReference(input, out _, out _, out _);
            Assert.That(ok, Is.False);
        }
    }
}
