//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using static RetroCore.Devices.S370.Tcu2703.Tests.Tcu2703TestRig;

namespace RetroCore.Devices.S370.Tcu2703.Tests
{
    /// <summary>
    /// The 2703 seen from the channel, against IBM 2703 Transmission Control Component Description
    /// GA27-2703-2: commands, status and sense (pages 25-34.1), Telegraph Terminal Control Type II
    /// (page 44) and IBM Terminal Control Type I with a 2741 (page 39, GA24-3415-3).
    /// </summary>
    [TestFixture]
    public class Tcu2703Tests
    {
        /// <summary>Page 29: Test I/O gets Status Modifier, unconditionally.</summary>
        [Test]
        public void TestIo_StatusModifier()
        {
            Tcu2703TestRig rig = new Tcu2703TestRig(Tcu2703LineKind.Teletype);
            Assert.That(rig.Channels.TestIo(Address, false), Is.EqualTo(1));
            Assert.That(rig.CswUnit, Is.EqualTo(SM));
        }

        /// <summary>Page 29: No-Op and the 2702 Sad commands end with Channel End and Device End.</summary>
        [TestCase(Tcu2703Commands.NoOp)]
        [TestCase(Tcu2703Commands.Sadzer)]
        [TestCase(Tcu2703Commands.Sadthree)]
        public void NoOp_And_Sad_End(byte command)
        {
            Tcu2703TestRig rig = new Tcu2703TestRig(Tcu2703LineKind.Teletype);
            Assert.That(rig.Start(command), Is.EqualTo(0));
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE | DE));
        }

        /// <summary>Pages 33-34: Poll, Search and Dial (no Autocall) on a telegraph type II line: command reject at initial selection.</summary>
        [TestCase(Tcu2703Commands.Poll)]
        [TestCase(Tcu2703Commands.Search)]
        [TestCase(Tcu2703Commands.Dial)]
        [TestCase((byte)0x07)]
        public void Teletype_Rejects(byte command)
        {
            Tcu2703TestRig rig = new Tcu2703TestRig(Tcu2703LineKind.Teletype);
            Assert.That(rig.Start(command), Is.EqualTo(1));
            Assert.That(rig.CswUnit, Is.EqualTo(UC));
            Assert.That(rig.Sense(), Is.EqualTo(Tcu2703Sense.CommandReject));
        }

        /// <summary>Page 34: Write to a telegraph line that is not enabled: Unit Check, Intervention Required.</summary>
        [Test]
        public void Write_NotEnabled_InterventionRequired()
        {
            Tcu2703TestRig rig = new Tcu2703TestRig(Tcu2703LineKind.Teletype);
            Assert.That(rig.Start(Tcu2703Commands.Write), Is.EqualTo(0));
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE | DE | UC));
            Assert.That(rig.Sense(), Is.EqualTo(Tcu2703Sense.InterventionRequired));
        }

        /// <summary>
        /// Page 34: a telegraph line that has not been enabled gives Intervention Required on Write,
        /// also on a leased line, where the data set is ready without a call.
        /// </summary>
        [Test]
        public void Write_LeasedNotEnabled_InterventionRequired()
        {
            Tcu2703TestRig rig = new Tcu2703TestRig(Tcu2703LineKind.Teletype, switched: false);
            Assert.That(rig.Start(Tcu2703Commands.Write), Is.EqualTo(0));
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE | DE | UC));
            Assert.That(rig.Sense(), Is.EqualTo(Tcu2703Sense.InterventionRequired));
        }

        /// <summary>Page 28: Enable on a switched line waits for the call; it ends when the data set answers.</summary>
        [Test]
        public void Enable_WaitsForCaller()
        {
            Tcu2703TestRig rig = new Tcu2703TestRig(Tcu2703LineKind.Teletype);
            Assert.That(rig.Start(Tcu2703Commands.Enable), Is.EqualTo(0));
            Assert.That(rig.Quiet(2_000_000_000), Is.True);
            rig.Host.Connected = true;
            Assert.That(Unit(rig.Interruption(1_000_000_000)), Is.EqualTo(CE | DE));
            Assert.That(rig.Tcu.Line(0).Enabled, Is.True);
        }

        /// <summary>Page 30: Halt I/O on Enable before the call is answered: Unit Exception, the 'enable' latch reset.</summary>
        [Test]
        public void Enable_Halted_UnitException()
        {
            Tcu2703TestRig rig = new Tcu2703TestRig(Tcu2703LineKind.Teletype);
            Assert.That(rig.Start(Tcu2703Commands.Enable), Is.EqualTo(0));
            rig.Run(10_000_000);
            Assert.That(rig.Channels.HaltIo(Address, false), Is.EqualTo(1));
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE | DE | UE));
            Assert.That(rig.Tcu.Line(0).Enabled, Is.False);
        }

        /// <summary>Page 44: a Write to a Teletype: byte bits 0-7 are levels 1-8, level 1 first, 11 bits a character at 110 bits a second.</summary>
        [Test]
        public void Teletype_Write_PrintsAtLineSpeed()
        {
            Tcu2703TestRig rig = new Tcu2703TestRig(Tcu2703LineKind.Teletype);
            rig.EnableConnected();
            rig.Data(0x400, Tty('H'), Tty('I'));
            long start = rig.Now;
            Assert.That(rig.Start(Tcu2703Commands.Write, 0x400, Sli, 2), Is.EqualTo(0));

            // Two characters of 11 bits at 110 bits a second are 200 ms.
            Assert.That(rig.Quiet(190_000_000), Is.True);
            ulong csw = rig.Interruption(100_000_000);
            Assert.That(Unit(csw), Is.EqualTo(CE | DE));
            Assert.That(rig.Now - start, Is.InRange(199_000_000L, 215_000_000L));
            Assert.That(rig.Host.Printed.ToString(), Is.EqualTo("HI"));
        }

        /// <summary>Page 44: Read from a Teletype ends on X-OFF, which is transferred; Channel End and Device End.</summary>
        [Test]
        public void Teletype_Read_EndsOnXoff()
        {
            Tcu2703TestRig rig = new Tcu2703TestRig(Tcu2703LineKind.Teletype);
            rig.EnableConnected();
            Assert.That(rig.Start(Tcu2703Commands.Read, 0x400, Sli, 10), Is.EqualTo(0));
            rig.Host.Type("AB\u0013");
            ulong csw = rig.Interruption(2_000_000_000);
            Assert.That(Unit(csw), Is.EqualTo(CE | DE));
            Assert.That(Residual(csw), Is.EqualTo(7));
            Assert.That(new[] { rig.Memory[0x400], rig.Memory[0x401], rig.Memory[0x402] }, Is.EqualTo(new[] { Tty('A'), Tty('B'), (byte)0xC9 }));
        }

        /// <summary>Page 44: EOT ends a Read on a telegraph type II line with Unit Exception.</summary>
        [Test]
        public void Teletype_Read_EotUnitException()
        {
            Tcu2703TestRig rig = new Tcu2703TestRig(Tcu2703LineKind.Teletype);
            rig.EnableConnected();
            Assert.That(rig.Start(Tcu2703Commands.Read, 0x400, Sli, 10), Is.EqualTo(0));
            rig.Host.Type("X\u0004");
            Assert.That(Unit(rig.Interruption(2_000_000_000)), Is.EqualTo(CE | DE | UE));
            Assert.That(rig.Memory[0x401], Is.EqualTo((byte)0x21));
        }

        /// <summary>Page 34: Read with no character for 28 seconds: Unit Check, Timeout.</summary>
        [Test]
        public void Teletype_Read_TimesOutAfter28Seconds()
        {
            Tcu2703TestRig rig = new Tcu2703TestRig(Tcu2703LineKind.Teletype);
            rig.EnableConnected();
            long start = rig.Now;
            Assert.That(rig.Start(Tcu2703Commands.Read, 0x400, Sli, 10), Is.EqualTo(0));
            ulong csw = rig.Interruption(40_000_000_000);
            Assert.That(Unit(csw), Is.EqualTo(CE | DE | UC));
            Assert.That(rig.Now - start, Is.InRange(28_000_000_000L, 28_010_000_000L));
            Assert.That(rig.Sense(), Is.EqualTo(Tcu2703Sense.Timeout));
        }

        /// <summary>Page 27: Inhibit is Read without the idle-line timeout.</summary>
        [Test]
        public void Teletype_Inhibit_NoTimeout()
        {
            Tcu2703TestRig rig = new Tcu2703TestRig(Tcu2703LineKind.Teletype);
            rig.EnableConnected();
            Assert.That(rig.Start(Tcu2703Commands.Inhibit, 0x400, Sli, 10), Is.EqualTo(0));
            Assert.That(rig.Quiet(40_000_000_000), Is.True);
        }

        /// <summary>Page 25: Break sends one character of space per byte; the Teletype hears a break.</summary>
        [Test]
        public void Teletype_Break_OneCharacterPerByte()
        {
            Tcu2703TestRig rig = new Tcu2703TestRig(Tcu2703LineKind.Teletype);
            rig.EnableConnected();
            long start = rig.Now;
            Assert.That(rig.Start(Tcu2703Commands.Break, 0x400, Sli, 3), Is.EqualTo(0));
            Assert.That(Unit(rig.Interruption(2_000_000_000)), Is.EqualTo(CE | DE));

            // Three characters of 11 bits at 110 bits a second: 300 ms.
            Assert.That(rig.Now - start, Is.InRange(299_000_000L, 315_000_000L));
            Assert.That(rig.Host.Printed.ToString(), Is.Empty);
        }

        /// <summary>Page 28: Disable resets the 'enable' latch; the switched data set goes on-hook and the caller is hung up.</summary>
        [Test]
        public void Disable_HangsUp()
        {
            Tcu2703TestRig rig = new Tcu2703TestRig(Tcu2703LineKind.Teletype);
            rig.EnableConnected();
            Assert.That(rig.Start(Tcu2703Commands.Disable), Is.EqualTo(0));
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE | DE));
            Assert.That(rig.Host.HangUps, Is.EqualTo(1));
        }

        /// <summary>
        /// Page 39 and GA24-3415-3 page 11: a 2741 sends EOA when the call comes up; the operator
        /// types, the return key sends NL and EOT. The Read takes EOA (into text mode), the text,
        /// NL and EOT, and with the 2741 Break feature ends with Channel End and Device End.
        /// </summary>
        [Test]
        public void Ibm2741_Read_TerminalTurn()
        {
            Tcu2703TestRig rig = new Tcu2703TestRig(Tcu2703LineKind.Ibm2741Correspondence);
            rig.EnableConnected();
            Assert.That(rig.Start(Tcu2703Commands.Read, 0x400, Sli, 20), Is.EqualTo(0));
            rig.Run(100_000_000);
            rig.Host.Type("ab\r");
            ulong csw = rig.Interruption(2_000_000_000);
            Assert.That(Unit(csw), Is.EqualTo(CE | DE));
            Assert.That(Residual(csw), Is.EqualTo(15), System.BitConverter.ToString(rig.Memory, 0x400, 6));

            // EOA X0010110, a = B C 4 2 1, b = A C 8 2 1, NL = B C 8 4 1, EOT X0011111 (I/O code S B A 8 4 2 1 C).
            Assert.That(rig.Memory[0x400..0x405], Is.EqualTo(new byte[] { 0x16, 0x4F, 0x37, 0x5B, 0x1F }));
            Assert.That(rig.Tcu.Line(0).TextMode, Is.False);
        }

        /// <summary>Page 29: without the 2741 Break feature EOT ends the Read with Unit Exception.</summary>
        [Test]
        public void Ibm2741_NoBreakFeature_EotUnitException()
        {
            Tcu2703TestRig rig = new Tcu2703TestRig(Tcu2703LineKind.Ibm2741Correspondence, break2741: false);
            rig.EnableConnected();
            Assert.That(rig.Start(Tcu2703Commands.Read, 0x400, Sli, 20), Is.EqualTo(0));
            rig.Run(100_000_000);
            rig.Host.Type("a\r");
            Assert.That(Unit(rig.Interruption(2_000_000_000)), Is.EqualTo(CE | DE | UE));
        }

        /// <summary>
        /// Page 39: on a Write the 2703 sends upshift or downshift when the shift bit changes. EOA
        /// puts the 2741 in receive; 'H' (shift bit on) prints upper case after an upshift.
        /// </summary>
        [Test]
        public void Ibm2741_Write_InsertsShift()
        {
            Tcu2703TestRig rig = new Tcu2703TestRig(Tcu2703LineKind.Ibm2741Correspondence);
            rig.EnableConnected();
            Assert.That(rig.Start(Tcu2703Commands.Read, 0x400, Sli, 20), Is.EqualTo(0));
            rig.Run(100_000_000);
            rig.Host.Type("\r");
            Assert.That(Unit(rig.Interruption(2_000_000_000)), Is.EqualTo(CE | DE));

            // EOA, H (S + A 8 1), i (B 4 2), EOT.
            rig.Data(0x600, 0x16, 0xB2, 0x4C, 0x1F);
            long start = rig.Now;
            Assert.That(rig.Start(Tcu2703Commands.Write, 0x600, Sli, 4), Is.EqualTo(0));
            Assert.That(Unit(rig.Interruption(2_000_000_000)), Is.EqualTo(CE | DE));

            // Six characters (EOA, UC, h, LC, i, EOT) of 9 bits at 134.5 bits a second: 401 ms.
            Assert.That(rig.Now - start, Is.InRange(400_000_000L, 415_000_000L));
            Assert.That(rig.Host.Printed.ToString(), Is.EqualTo("\r\nHi"));
        }

        /// <summary>Pages 33-34.1: Poll and Search on a line with the 2741 Break feature: command reject.</summary>
        [TestCase(Tcu2703Commands.Poll)]
        [TestCase(Tcu2703Commands.Search)]
        public void Ibm2741Break_Rejects(byte command)
        {
            Tcu2703TestRig rig = new Tcu2703TestRig(Tcu2703LineKind.Ibm2741Correspondence);
            Assert.That(rig.Start(command), Is.EqualTo(1));
            Assert.That(rig.CswUnit, Is.EqualTo(UC));
            Assert.That(rig.Sense(), Is.EqualTo(Tcu2703Sense.CommandReject));
        }

        /// <summary>Page 31: the sense byte is reset by the next command, but not by No-Op.</summary>
        [Test]
        public void Sense_KeptOverNoOp_ResetByOtherCommands()
        {
            Tcu2703TestRig rig = new Tcu2703TestRig(Tcu2703LineKind.Teletype);
            Assert.That(rig.Start(Tcu2703Commands.Poll), Is.EqualTo(1));
            Assert.That(rig.Start(Tcu2703Commands.NoOp), Is.EqualTo(0));
            rig.Interruption();
            Assert.That(rig.Sense(), Is.EqualTo(Tcu2703Sense.CommandReject));
            Assert.That(rig.Start(Tcu2703Commands.Disable), Is.EqualTo(0));
            rig.Interruption();
            Assert.That(rig.Sense(), Is.EqualTo(0));
        }

        /// <summary>The 'enable' wait of one line does not hold another: each line is its own subchannel (page 13).</summary>
        [Test]
        public void Lines_AreIndependentSubchannels()
        {
            Tcu2703TestRig rig = new Tcu2703TestRig(Tcu2703LineKind.Teletype, lines: 2);
            Assert.That(rig.Start(Tcu2703Commands.Enable, line: 0), Is.EqualTo(0));
            Assert.That(rig.Start(Tcu2703Commands.NoOp, line: 1), Is.EqualTo(0));
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE | DE));
            Assert.That(rig.Tcu.Line(0).Busy, Is.True);
        }

        /// <summary>The channel byte of a TWX character: level 1 (the low-order bit of the character) in byte bit 0, level 8 a mark.</summary>
        private static byte Tty(char c)
        {
            int code = c | 0x80;
            int b = 0;
            for (int i = 0; i < 8; i++)
            {
                if ((code & (1 << i)) != 0) b |= 0x80 >> i;
            }

            return (byte)b;
        }
    }
}
