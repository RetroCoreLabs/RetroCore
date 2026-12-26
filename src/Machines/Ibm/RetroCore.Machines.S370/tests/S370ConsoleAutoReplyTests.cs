//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Console;
using NUnit.Framework;
using RetroCore.Devices.S370.Console;

namespace RetroCore.Machines.S370.Tests
{
    /// <summary>
    /// The shared console auto-reply (<see cref="MachineBase.AutoReplies"/>) on the S/370: a
    /// program writes MVS's IEA101A prompt to the 3215 at 009 and then reads the reply, as NIP
    /// does in a TK5 IPL (boot log: a write CCW 09 with the text, then a read CCW 0A of 80
    /// bytes). A rule on <c>3215-009</c> types the reply, and the 3215 ends the read with the
    /// reply text in storage. No TK5 volume is used.
    /// </summary>
    [TestFixture]
    public class S370ConsoleAutoReplyTests
    {
        private const string Prompt = "IEA101A SPECIFY SYSTEM PARAMETERS FOR RELEASE 03.8 .VS2";

        // Where the program's read puts the typed line.
        private const int ReadArea = 0x500;

        // The read's byte count.
        private const int ReadCount = 80;

        [Test]
        public void The_rule_on_3215_009_answers_IEA101A_and_the_read_ends_with_the_reply()
        {
            System370Machine m = new System370Machine();
            m.InitializeActivity();   // what the desktop host does: the consoles become the machine's character devices
            IMachineConsole? con = m.CharacterDevices.FindDevice("3215-009");
            Assert.That(con, Is.Not.Null, "the 3215 at 009 is in console.list under that name");
            StringBuilder printed = new StringBuilder();
            // Watched the way the auto-reply watches: the observing event, which sees bursts too.
            ((IConsoleOutputActivity)con!).OnBytesEmitted += data => printed.Append(Encoding.UTF8.GetString(data));
            m.AutoReplies.Add(con!, "IEA101A", "R 00,CMD=02", always: false, 0, ConsoleAutoReplyLineEnd.CarriageReturn);

            ((IProgramLoadable)m).LoadProgram(PromptAndReadImage(), false);
            bool ended = RunAsTheHostDoes(m);

            Assert.That(ended, Is.True, "the read ended and the I/O interruption was taken");
            Assert.That(m.S370.Registers.PC, Is.EqualTo(0x123u));
            Assert.That(m.MainStorage[68], Is.EqualTo((byte)0x0C), "CSW unit status: channel end + device end, no unit exception");
            Assert.That(StorageText(m, ReadArea, "R 00,CMD=02".Length), Is.EqualTo("R 00,CMD=02"), "the reply is in storage in EBCDIC");
            Assert.That(m.MainStorage[ReadArea + "R 00,CMD=02".Length], Is.EqualTo((byte)0x00), "END sends no byte for itself");
            Assert.That(printed.ToString(), Does.Contain(Prompt + "\r\nR 00,CMD=02\r\n"), "the prompt, then the reply printed as it is typed");
            Assert.That(m.AutoReplies.Snapshot()[0].Done, Is.True);
        }

        /// <summary>
        /// TK5 through machine.start --args (2026-12-02): the host wraps the consoles first, then
        /// the arguments build the device list again, with a new 3215 object under the same name
        /// 3215-009. The port the host hands out (and the screen and the rule are attached to)
        /// must follow the new 3215: before the fix it went on listening to the discarded one, so
        /// MVS's IEA101A never reached the screen and the rule never answered it.
        /// </summary>
        [Test]
        public void After_the_device_list_is_built_again_the_3215_port_still_prints_and_the_rule_answers()
        {
            System370Machine m = new System370Machine();
            m.InitializeActivity();   // what the desktop host does: the consoles become the machine's character devices
            IMachineConsole? con = m.CharacterDevices.FindDevice("3215-009");
            Assert.That(con, Is.Not.Null);
            IMachineConsole firstRaw = m.PrimaryConsole;

            m.ConfigureFromArgs(new[] { "--device1=3215:01F" });   // a second console: the whole list is built again
            Assert.That(m.PrimaryConsole, Is.Not.SameAs(firstRaw), "the S/370 built a new 3215 object for 009");
            Assert.That(m.CharacterDevices.FindDevice("3215-009"), Is.SameAs(con), "the host's port for 009 is kept (history, transports, the screen on it)");
            Assert.That(m.PrimaryConsolePort, Is.SameAs(con), "the primary port is still that port");

            StringBuilder printed = new StringBuilder();
            ((IConsoleOutputActivity)con!).OnBytesEmitted += data => printed.Append(Encoding.UTF8.GetString(data));
            m.AutoReplies.Add(con!, "IEA101A", "R 00,CMD=02", always: false, 0, ConsoleAutoReplyLineEnd.CarriageReturn);
            ((IProgramLoadable)m).LoadProgram(PromptAndReadImage(), false);

            Assert.That(RunAsTheHostDoes(m), Is.True, "the rule answered through the kept port and the read ended");
            Assert.That(printed.ToString(), Does.Contain(Prompt + "\r\nR 00,CMD=02\r\n"), "the new 3215's output reaches the kept port");
        }

        [Test]
        public void Without_a_rule_the_read_waits_for_the_operator()
        {
            System370Machine m = new System370Machine();
            m.InitializeActivity();   // what the desktop host does: the consoles become the machine's character devices
            ((IProgramLoadable)m).LoadProgram(PromptAndReadImage(), false);

            bool ended = RunAsTheHostDoes(m);
            Assert.That(ended, Is.False);
            S370ConsolePrinterKeyboard cons = (S370ConsolePrinterKeyboard)m.InstalledDevices[0].Device;
            Assert.That(cons.ReadWaiting, Is.True, "nothing typed: the read is still waiting");
        }

        [Test]
        public void An_empty_reply_ends_the_read_with_no_data()
        {
            System370Machine m = new System370Machine();
            m.InitializeActivity();   // what the desktop host does: the consoles become the machine's character devices
            m.AutoReplies.Add(m.CharacterDevices.FindDevice("3215-009")!, "IEA101A", string.Empty, always: false, 0, ConsoleAutoReplyLineEnd.CarriageReturn);
            ((IProgramLoadable)m).LoadProgram(PromptAndReadImage(), false);

            Assert.That(RunAsTheHostDoes(m), Is.True);
            Assert.That(m.MainStorage[68], Is.EqualTo((byte)0x0C));
            Assert.That(m.MainStorage[ReadArea], Is.EqualTo((byte)0x00), "an empty reply puts nothing in storage");
        }

        // Runs the machine in slices with the console drain between them, as both hosts do
        // (EmulationEngine and retrocore-cli call DrainConsoleInput at the top of each slice).
        // Returns true when the program reached its wait at X'123' after the I/O interruption.
        private static bool RunAsTheHostDoes(System370Machine m)
        {
            // 300 slices of 10,000 instructions: 3,000,000 steps, 3 s of machine time at the
            // default rate; the 3215 prints the 55-character prompt and two new lines well inside that.
            for (int slice = 0; slice < 300; slice++)
            {
                m.DrainConsoleInput();
                m.Run(10_000);
                if (m.S370.Registers.PC == 0x123u) return true;
            }
            return false;
        }

        // Storage bytes as text through code page 037.
        private static string StorageText(System370Machine m, int at, int length)
        {
            StringBuilder sb = new StringBuilder(length);
            for (int i = 0; i < length; i++)
            {
                sb.Append(S370Ebcdic037.ToUnicode(m.MainStorage[at + i]));
            }
            return sb.ToString();
        }

        // IPL PSW to X'200'; SIO 009 with a write CCW (the prompt, command-chained, suppress length indication) and a read
        // CCW of 80 bytes (suppress length indication); then an enabled wait for the I/O
        // interruption, whose new PSW is a wait at X'123'. The same layout as
        // S370MachineDeviceTests.WriteImage, with the read chained on.
        private static byte[] PromptAndReadImage()
        {
            byte[] image = new byte[0x600];
            Put(image, 0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x02, 0x00);
            Put(image, 72, 0x00, 0x00, 0x03, 0x00);
            Put(image, 120, 0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x01, 0x23);
            Put(image, 0x200, 0x9C, 0x00, 0x00, 0x09, 0x82, 0x00, 0x02, 0x20);
            Put(image, 0x220, 0x80, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00);
            Put(image, 0x300, 0x09, 0x00, 0x04, 0x00, 0x60, 0x00, 0x00, (byte)Prompt.Length);
            Put(image, 0x308, 0x0A, 0x00, 0x05, 0x00, 0x20, 0x00, 0x00, (byte)ReadCount);
            for (int i = 0; i < Prompt.Length; i++)
            {
                if (!S370Ebcdic037.TryFromUnicode(Prompt[i], out byte code))
                {
                    throw new InvalidOperationException("No EBCDIC code for '" + Prompt[i] + "'.");
                }
                image[0x400 + i] = code;
            }
            return image;
        }

        private static void Put(byte[] image, int at, params byte[] bytes) => bytes.CopyTo(image, at);
    }
}
