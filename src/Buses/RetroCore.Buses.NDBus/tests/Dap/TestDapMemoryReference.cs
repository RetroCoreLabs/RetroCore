//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using Emulated.DAP;

namespace RetroCore.Machines.ND100.Tests.Dap
{
    /// <summary>
    /// Tests for the DAP memoryReference grammar: [prefix:]address[@pil].
    ///
    /// This grammar is how a DAP client names an ND-100 address space and program level, since DAP
    /// itself has no wire field for either. It must agree exactly with parse_memory_reference() in
    /// the C reference emulator nd100x (external/libdap/libdap/src/dap_server_cmds.c:213), because
    /// the same client (mcp-dap-server) drives both emulators.
    /// </summary>
    [TestFixture]
    public class TestDapMemoryReference
    {
        [Test]
        public void BareHexAddress_DefaultsToVirtualSpaceAndCurrentPil()
        {
            bool ok = DapMemoryReference.TryParse("0x1484", out DapMemoryReference r);

            Assert.That(ok, Is.True);
            Assert.That(r.Address, Is.EqualTo(0x1484u));
            Assert.That(r.Space, Is.EqualTo(DapAddressSpace.Virtual));
            Assert.That(r.Pil, Is.EqualTo(-1), "no @PIL suffix must mean 'the level the CPU is on'");
        }

        [Test]
        public void BareAddressWithoutPrefix_IsParsedAsHex()
        {
            // Debugger convention: a bare address is hex, not decimal. "1484" is 0x1484.
            bool ok = DapMemoryReference.TryParse("1484", out DapMemoryReference r);

            Assert.That(ok, Is.True);
            Assert.That(r.Address, Is.EqualTo(0x1484u));
        }

        [TestCase("phys:0x40", DapAddressSpace.Physical)]
        [TestCase("P:0x40", DapAddressSpace.Physical)]
        [TestCase("ispace:0x40", DapAddressSpace.ISpace)]
        [TestCase("I:0x40", DapAddressSpace.ISpace)]
        [TestCase("dspace:0x40", DapAddressSpace.DSpace)]
        [TestCase("D:0x40", DapAddressSpace.DSpace)]
        [TestCase("virt:0x40", DapAddressSpace.Virtual)]
        [TestCase("V:0x40", DapAddressSpace.Virtual)]
        public void Prefix_SelectsAddressSpace(string input, DapAddressSpace expected)
        {
            bool ok = DapMemoryReference.TryParse(input, out DapMemoryReference r);

            Assert.That(ok, Is.True);
            Assert.That(r.Space, Is.EqualTo(expected));
            Assert.That(r.Address, Is.EqualTo(0x40u));
        }

        [Test]
        public void PilSuffix_SelectsProgramLevel()
        {
            bool ok = DapMemoryReference.TryParse("ispace:0xBA60@0", out DapMemoryReference r);

            Assert.That(ok, Is.True);
            Assert.That(r.Space, Is.EqualTo(DapAddressSpace.ISpace));
            Assert.That(r.Address, Is.EqualTo(0xBA60u));
            Assert.That(r.Pil, Is.EqualTo(0));
        }

        [Test]
        public void PilSuffix_AcceptsHighestLevel()
        {
            bool ok = DapMemoryReference.TryParse("D:0x40@15", out DapMemoryReference r);

            Assert.That(ok, Is.True);
            Assert.That(r.Pil, Is.EqualTo(15));
        }

        [TestCase("0x40@16")]  // only 16 program levels exist (0-15)
        [TestCase("0x40@-1")]  // "current level" is the ABSENCE of a suffix, not a negative one
        [TestCase("0x40@")]    // dangling @
        [TestCase("0x40@x")]   // non-numeric level
        public void PilSuffix_OutOfRangeOrMalformed_IsRejected(string input)
        {
            bool ok = DapMemoryReference.TryParse(input, out _);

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
            bool ok = DapMemoryReference.TryParse(input, out _);
            Assert.That(ok, Is.False);
        }

        [Test]
        public void Parse_IsCaseInsensitiveOnPrefix()
        {
            bool ok = DapMemoryReference.TryParse("PHYS:0x40", out DapMemoryReference r);

            Assert.That(ok, Is.True);
            Assert.That(r.Space, Is.EqualTo(DapAddressSpace.Physical));
        }

        [Test]
        public void ToString_RoundTripsThroughTryParse()
        {
            // The response echoes the address back in canonical form so the client can feed it
            // straight back in. That round trip must be lossless.
            DapMemoryReference original;
            Assert.That(DapMemoryReference.TryParse("dspace:0xBA60@3", out original), Is.True);

            string canonical = original.ToString();

            DapMemoryReference reparsed;
            Assert.That(DapMemoryReference.TryParse(canonical, out reparsed), Is.True);

            Assert.That(reparsed.Space, Is.EqualTo(original.Space));
            Assert.That(reparsed.Pil, Is.EqualTo(original.Pil));
            Assert.That(reparsed.Address, Is.EqualTo(original.Address));
        }

        [Test]
        public void ToString_OmitsPrefixAndPil_WhenVirtualAndCurrentLevel()
        {
            DapMemoryReference r;
            Assert.That(DapMemoryReference.TryParse("0x1484", out r), Is.True);

            Assert.That(r.ToString(), Is.EqualTo("0x1484"));
        }
    }
}
