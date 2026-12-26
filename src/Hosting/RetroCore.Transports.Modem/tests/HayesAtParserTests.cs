//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using NUnit.Framework;

namespace RetroCore.Transports.Modem.Tests
{
    /// <summary>
    /// Table-driven tests for <see cref="HayesAtParser.ParseLine"/>.
    /// </summary>
    [TestFixture]
    public sealed class HayesAtParserTests
    {
        private static AtCommand Parse(string s)
        {
            HayesAtParser parser = new HayesAtParser();
            return parser.ParseLine(Encoding.ASCII.GetBytes(s));
        }

        [Test]
        public void BareAt_ReturnsNullCommand()
        {
            AtCommand cmd = Parse("AT");
            Assert.That(cmd.Command, Is.EqualTo('\0'));
            Assert.That(cmd.Parameter, Is.EqualTo(string.Empty));
            Assert.That(cmd.Extension, Is.EqualTo(string.Empty));
        }

        [Test]
        public void EmptyLine_ReturnsNullCommand()
        {
            AtCommand cmd = Parse(string.Empty);
            Assert.That(cmd.Command, Is.EqualTo('\0'));
        }

        [Test]
        public void Z_ParsesAsResetCommand()
        {
            AtCommand cmd = Parse("Z");
            Assert.That(cmd.Command, Is.EqualTo('Z'));
            Assert.That(cmd.Parameter, Is.EqualTo(string.Empty));
        }

        [Test]
        public void AtZ_ParsesAsResetCommand()
        {
            AtCommand cmd = Parse("ATZ");
            Assert.That(cmd.Command, Is.EqualTo('Z'));
        }

        [Test]
        public void LowercaseAtZ_UpperCasesCommandLetter()
        {
            AtCommand cmd = Parse("atz");
            Assert.That(cmd.Command, Is.EqualTo('Z'));
        }

        [Test]
        public void E0_ParsesAsEchoOff()
        {
            AtCommand cmd = Parse("ATE0");
            Assert.That(cmd.Command, Is.EqualTo('E'));
            Assert.That(cmd.Parameter, Is.EqualTo("0"));
        }

        [Test]
        public void E1_ParsesAsEchoOn()
        {
            AtCommand cmd = Parse("ATE1");
            Assert.That(cmd.Command, Is.EqualTo('E'));
            Assert.That(cmd.Parameter, Is.EqualTo("1"));
        }

        [Test]
        public void H_ParsesAsHangUp()
        {
            AtCommand cmd = Parse("ATH");
            Assert.That(cmd.Command, Is.EqualTo('H'));
            Assert.That(cmd.Parameter, Is.EqualTo(string.Empty));
        }

        [Test]
        public void DT_ParsesDialToneWithHostPortDestination()
        {
            AtCommand cmd = Parse("ATDTbbs.example:23");
            Assert.That(cmd.Command, Is.EqualTo('D'));
            Assert.That(cmd.Parameter, Is.EqualTo("Tbbs.example:23"));
        }

        [Test]
        public void DT_PreservesParameterCase()
        {
            AtCommand cmd = Parse("ATDTMixedCaseHost:2323");
            Assert.That(cmd.Command, Is.EqualTo('D'));
            Assert.That(cmd.Parameter, Is.EqualTo("TMixedCaseHost:2323"));
        }

        [Test]
        public void TrailingCrLf_StrippedFromParameter()
        {
            AtCommand cmd = Parse("ATE0\r\n");
            Assert.That(cmd.Command, Is.EqualTo('E'));
            Assert.That(cmd.Parameter, Is.EqualTo("0"));
        }

        [Test]
        public void LeadingWhitespace_Skipped()
        {
            AtCommand cmd = Parse("  ATZ");
            Assert.That(cmd.Command, Is.EqualTo('Z'));
        }

        [Test]
        public void ExtensionServer_ParsesWithOnParameter()
        {
            AtCommand cmd = Parse("AT+SERVER=on");
            Assert.That(cmd.Command, Is.EqualTo('+'));
            Assert.That(cmd.Extension, Is.EqualTo("SERVER"));
            Assert.That(cmd.Parameter, Is.EqualTo("on"));
        }

        [Test]
        public void ExtensionIpQuery_ParsesWithEmptyParameter()
        {
            AtCommand cmd = Parse("AT+IP?");
            Assert.That(cmd.Command, Is.EqualTo('+'));
            Assert.That(cmd.Extension, Is.EqualTo("IP?"));
            Assert.That(cmd.Parameter, Is.EqualTo(string.Empty));
        }

        [Test]
        public void ExtensionStatusQuery_ParsesWithEmptyParameter()
        {
            AtCommand cmd = Parse("AT+STATUS?");
            Assert.That(cmd.Command, Is.EqualTo('+'));
            Assert.That(cmd.Extension, Is.EqualTo("STATUS?"));
            Assert.That(cmd.Parameter, Is.EqualTo(string.Empty));
        }

        [Test]
        public void ExtensionPort_ParsesNumericParameter()
        {
            AtCommand cmd = Parse("AT+PORT=8023");
            Assert.That(cmd.Command, Is.EqualTo('+'));
            Assert.That(cmd.Extension, Is.EqualTo("PORT"));
            Assert.That(cmd.Parameter, Is.EqualTo("8023"));
        }

        [Test]
        public void ExtensionTelnet_ParsesBooleanParameter()
        {
            AtCommand cmd = Parse("AT+TELNET=1");
            Assert.That(cmd.Command, Is.EqualTo('+'));
            Assert.That(cmd.Extension, Is.EqualTo("TELNET"));
            Assert.That(cmd.Parameter, Is.EqualTo("1"));
        }

        [Test]
        public void I_NoParameter_ReturnsBareCommand()
        {
            AtCommand cmd = Parse("ATI");
            Assert.That(cmd.Command, Is.EqualTo('I'));
            Assert.That(cmd.Parameter, Is.EqualTo(string.Empty));
        }

        [Test]
        public void I3_ParsesInformationLevel3()
        {
            AtCommand cmd = Parse("ATI3");
            Assert.That(cmd.Command, Is.EqualTo('I'));
            Assert.That(cmd.Parameter, Is.EqualTo("3"));
        }
    }
}
