//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.IEC;
using NUnit.Framework;

namespace RetroCore.Buses.IEC.Tests
{
    /// <summary>
    /// Validation that <see cref="IecDecode"/> renders IEC commands, bus lines and traffic bytes
    /// from the <see cref="System.ComponentModel.DescriptionAttribute"/> metadata on the enums — the
    /// metadata that lets the CLI / UI / diagnostics decode the bus via enums rather than literals.
    /// </summary>
    [TestFixture]
    public class IecDecodeTests
    {
        [Test]
        public void Describe_Command_UsesMetadataDescription()
        {
            // The text comes from the [Description] on IECCommand, not a hard-coded literal here.
            Assert.That(IecDecode.Describe(IECCommand.Listen), Is.EqualTo("LISTEN device"));
            Assert.That(IecDecode.Describe(IECCommand.Talk), Is.EqualTo("TALK device"));
            Assert.That(IecDecode.Describe(IECCommand.Open), Is.EqualTo("OPEN channel"));
            Assert.That(IecDecode.Describe(IECCommand.Unlisten), Is.EqualTo("UNLISTEN"));
        }

        [Test]
        public void Describe_Direction_UsesMetadataDescription()
        {
            Assert.That(IecDecode.Describe(IecByteDirection.ControllerToDevice), Is.EqualTo("controller -> device"));
            Assert.That(IecDecode.Describe(IecByteDirection.DeviceToController), Is.EqualTo("device -> controller"));
        }

        [Test]
        public void Describe_Lines_DecodesAssertedLines()
        {
            Assert.That(IecDecode.Describe(IECLine.None), Is.EqualTo("idle"));
            // ATN + DATA asserted: each rendered from its [Description], "|"-joined.
            string both = IecDecode.Describe(IECLine.Atn | IECLine.Data);
            Assert.That(both, Does.Contain("ATN"));
            Assert.That(both, Does.Contain("DATA"));
            Assert.That(both, Does.Contain("|"));
        }

        [Test]
        public void Describe_CommandInfo_IncludesAddressAndRawByte()
        {
            // $28 = LISTEN device 8; $48 = TALK device 8; $5F = UNTALK (no address).
            Assert.That(IecDecode.Describe(IECCommandInfo.Decode(0x28)), Is.EqualTo("LISTEN device 8 ($28)"));
            Assert.That(IecDecode.Describe(IECCommandInfo.Decode(0x48)), Is.EqualTo("TALK device 8 ($48)"));
            Assert.That(IecDecode.Describe(IECCommandInfo.Decode(0x5F)), Is.EqualTo("UNTALK ($5F)"));
        }

        [Test]
        public void DescribeData_ShowsHexPrintableCharAndDirection()
        {
            Assert.That(IecDecode.DescribeData((byte)'T', IecByteDirection.ControllerToDevice),
                Is.EqualTo("$54 'T' controller -> device"));
            // A non-printable byte renders as '.'.
            Assert.That(IecDecode.DescribeData(0x0D, IecByteDirection.ControllerToDevice),
                Is.EqualTo("$0D '.' controller -> device"));
        }
    }
}
