//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using RetroCore.Abstractions.Input;

namespace RetroCore.Machines.TDV2200.Tests
{
    /// <summary>
    /// What the TDV 2200/9 S sends for each number-pad key, with and without CTRL, in Numeric and in
    /// Function mode (set-up 5F34, CSI 80 h / l) - measured on the real firmware for RetroTerm (PLAN.md Q2a,
    /// 24 December 2026), where CTRL with a number-pad key in Function mode had no source.
    /// </summary>
    [TestFixture]
    public class Tdv2200NumberPadCtrlTests
    {
        private static readonly string s_nvramScratch =
            Path.Combine(Path.GetTempPath(), "RetroCore.TDV2200.NumberPadCtrlTests", Guid.NewGuid().ToString("N"));

        private static readonly HostKey[] s_keys =
        {
            HostKey.NumPad0, HostKey.NumPad1, HostKey.NumPad2, HostKey.NumPad3, HostKey.NumPad4,
            HostKey.NumPad5, HostKey.NumPad6, HostKey.NumPad7, HostKey.NumPad8, HostKey.NumPad9,
            HostKey.Decimal, HostKey.Subtract, HostKey.NumPadEnter,
        };

        [OneTimeTearDown]
        public void RemoveScratch()
        {
            Tdv2200SpecRig.RemoveFolder(s_nvramScratch);
        }

        private static string Hex(byte[] bytes)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < bytes.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(bytes[i].ToString("X2"));
            }
            return bytes.Length == 0 ? "(nothing)" : sb.ToString();
        }

        // The control for the result below: CTRL does reach the firmware through this rig.
        [Test]
        public void CtrlWithALetterSendsTheControlCode()
        {
            byte[] setup = new byte[11];
            Array.Copy(TDV2200Machine.FactoryParameters, setup, 11);
            setup[3] = Tdv2200SpecGenerator.OnlineSetupByte3;
            Tdv2200SpecRig rig = Tdv2200SpecRig.Boot(setup, s_nvramScratch);
            rig.SendFromHost(new byte[] { 0x19, 0x1B, (byte)'[', (byte)'6', (byte)'6', (byte)'h' });
            rig.RunUntilQuiet();
            rig.TakeHostBytes();

            rig.Press(HostKey.A, true, 200_000);
            rig.RunUntilQuiet();
            byte[] got = rig.TakeHostBytes();
            TestContext.Out.WriteLine("A +CTRL: " + Hex(got));
            Assert.That(got, Is.EqualTo(new byte[] { 0x01 }));
        }

        // Measured 24 December 2026: Numeric mode 30-39, 2E, 2D, 0D; Function mode CSI 68 _ to CSI 77 _
        // for 0-9, CSI 78 _ decimal point, CSI 79 _ minus, CSI 81 _ ENTER; with CTRL every number-pad key
        // sends nothing, in both modes.
        [Test]
        public void EveryNumberPadKey_WithAndWithoutCtrl_InNumericAndFunctionMode()
        {
            byte[] setup = new byte[11];
            Array.Copy(TDV2200Machine.FactoryParameters, setup, 11);
            setup[3] = Tdv2200SpecGenerator.OnlineSetupByte3;
            Tdv2200SpecRig rig = Tdv2200SpecRig.Boot(setup, s_nvramScratch);
            rig.SendFromHost(new byte[] { 0x19, 0x1B, (byte)'[', (byte)'6', (byte)'6', (byte)'h' });   // clear, Extended Control on
            rig.RunUntilQuiet();
            rig.TakeHostBytes();

            int sent = 0;
            string[] modes = { "l", "h" };
            for (int m = 0; m < modes.Length; m++)
            {
                rig.SendFromHost(Encoding.ASCII.GetBytes("\u001b[80" + modes[m]));
                rig.RunUntilQuiet();
                rig.TakeHostBytes();
                string modeName = m == 0 ? "Numeric (CSI 80 l)" : "Function (CSI 80 h)";

                for (int k = 0; k < s_keys.Length; k++)
                {
                    for (int c = 0; c < 2; c++)
                    {
                        rig.Press(s_keys[k], c == 1, 200_000);
                        rig.RunUntilQuiet();
                        byte[] got = rig.TakeHostBytes();
                        if (got.Length > 0) sent++;
                        TestContext.Out.WriteLine(modeName + " " + s_keys[k] + (c == 1 ? " +CTRL" : "") + ": " + Hex(got));
                    }
                }
            }

            // A measurement: the table above is the result. It only has to show the keys reach the line.
            Assert.That(sent, Is.GreaterThan(0), "no number-pad key sent anything; the rig is not pressing keys");
        }
    }
}
