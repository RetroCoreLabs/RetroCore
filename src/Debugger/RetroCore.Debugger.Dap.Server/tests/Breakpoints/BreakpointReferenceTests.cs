//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Server.Breakpoints;

namespace RetroCore.Debugger.Dap.Server.Tests.Breakpoints
{
    /// <summary>
    /// Reading the address of a break point: <c>[processor/][space:]address[@level][#program]</c>.
    /// </summary>
    [TestFixture]
    public sealed class BreakpointReferenceTests
    {
        [TestCase("0x1000", null, null, 0x1000u, -1, null)]
        [TestCase("virt:0x1000", null, DapDataAddressSpace.Virtual, 0x1000u, -1, null)]
        [TestCase("V:0x1000", null, DapDataAddressSpace.Virtual, 0x1000u, -1, null)]
        [TestCase("phys:0x1000", null, DapDataAddressSpace.Physical, 0x1000u, -1, null)]
        [TestCase("P:0x1000", null, DapDataAddressSpace.Physical, 0x1000u, -1, null)]
        [TestCase("ispace:0x1000@5", null, DapDataAddressSpace.ISpace, 0x1000u, 5, null)]
        [TestCase("D:0x1000", null, DapDataAddressSpace.DSpace, 0x1000u, -1, null)]
        [TestCase("z80/0x1300", "z80", null, 0x1300u, -1, null)]
        [TestCase("0x2000#3", null, null, 0x2000u, -1, "3")]
        [TestCase("0x2000#context:3", null, null, 0x2000u, -1, "context:3")]
        [TestCase("drive8/phys:0xEB00@2#ring:1", "drive8", DapDataAddressSpace.Physical, 0xEB00u, 2, "ring:1")]
        public void EveryPart_IsRead(string text, string? processor, DapDataAddressSpace? space, uint address, int level, string? program)
        {
            Assert.That(BreakpointReference.TryParse(text, allowRange: false, out BreakpointReference read), Is.True);
            Assert.That(read.Processor, Is.EqualTo(processor));
            Assert.That(read.Space, Is.EqualTo(space));
            Assert.That(read.Address, Is.EqualTo(address));
            Assert.That(read.Level, Is.EqualTo(level));
            Assert.That(read.Program, Is.EqualTo(program));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("z80/")]
        [TestCase("0x1000#")]
        [TestCase("0x1000@99")]
        [TestCase("nospace:0x1000")]
        [TestCase("#3")]
        public void WhatIsNoAddress_IsNotRead(string? text)
        {
            Assert.That(BreakpointReference.TryParse(text, allowRange: false, out _), Is.False);
        }
    }
}
