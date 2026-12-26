//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2200.Tests
{
    /// <summary>
    /// Which keyboard lamps ENQ, ACK and NAK light on the TDV 2200/9 S, and whether they are the lamps
    /// CSI n S lights and SYN puts out - measured on the real firmware for RetroTerm (BUGS.md B81, 23 December
    /// 2026), where the two are kept as two sets.
    /// </summary>
    /// <remarks>
    /// The firmware notes give 24E6 (ENQ) lamp 1, 24F7 (ACK) lamp 2, 2681 (NAK) lamp 3, validated against the
    /// TDV 2115 manual only. The lamps are read from the keyboard model (bit 0 lamp 1 .. bit 3 lamp 4).
    /// </remarks>
    [TestFixture]
    public class Tdv2200EnqAckNakLampTests
    {
        private static readonly string s_nvramScratch =
            Path.Combine(Path.GetTempPath(), "RetroCore.TDV2200.EnqAckNakLampTests", Guid.NewGuid().ToString("N"));

        [OneTimeTearDown]
        public void RemoveScratch()
        {
            Tdv2200SpecRig.RemoveFolder(s_nvramScratch);
        }

        private static byte After(Tdv2200SpecRig rig, params byte[] host)
        {
            rig.SendFromHost(host);
            rig.RunUntilQuiet();
            return rig.Machine.Keyboard.LampsOn;
        }

        [Test]
        public void EnqAckNak_LightLampsOneTwoThree_TheSameLampsAsCsiS_AndSynClearsBoth()
        {
            byte[] setup = new byte[11];
            Array.Copy(TDV2200Machine.FactoryParameters, setup, 11);
            setup[3] = Tdv2200SpecGenerator.OnlineSetupByte3;
            Tdv2200SpecRig rig = Tdv2200SpecRig.Boot(setup, s_nvramScratch);
            rig.SendFromHost(new byte[] { 0x19, 0x1B, (byte)'Q', 0x1B, (byte)'[', (byte)'6', (byte)'6', (byte)'h' });   // clear, then Extended Control on
            rig.RunUntilQuiet();
            byte start = rig.Machine.Keyboard.LampsOn;

            byte enq = After(rig, 0x05);
            byte ack = After(rig, 0x06);
            byte nak = After(rig, 0x15);
            byte syn = After(rig, 0x16);
            byte csi1 = After(rig, 0x1B, (byte)'[', (byte)'1', (byte)'S');
            byte csi1Syn = After(rig, 0x16);

            TestContext.Out.WriteLine("start " + start.ToString("X2") + ", ENQ " + enq.ToString("X2") + ", ACK " + ack.ToString("X2")
                + ", NAK " + nak.ToString("X2") + ", SYN " + syn.ToString("X2") + ", CSI 1 S " + csi1.ToString("X2")
                + ", SYN " + csi1Syn.ToString("X2"));
            // Measured 23 December 2026: start 10, ENQ 11, ACK 13, NAK 17, SYN 10, CSI 1 S 11, SYN 10.
            // ENQ, ACK and NAK set bits 0, 1 and 2 of the one lamp byte CSI n S uses, and SYN clears
            // them whichever lit them; bit 4 is not touched.
            Assert.That(enq, Is.EqualTo(start | 0x01), "ENQ lights lamp 1");
            Assert.That(ack, Is.EqualTo(start | 0x03), "ACK lights lamp 2");
            Assert.That(nak, Is.EqualTo(start | 0x07), "NAK lights lamp 3");
            Assert.That(syn, Is.EqualTo(start), "SYN puts out lamps 1 to 3");
            Assert.That(csi1, Is.EqualTo(start | 0x01), "CSI 1 S lights the same lamp 1 as ENQ");
            Assert.That(csi1Syn, Is.EqualTo(start), "SYN puts out a lamp lit by CSI 1 S too");
        }
    }
}
