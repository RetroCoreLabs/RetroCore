//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines.Console;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// Measures what an online terminal puts on the host line for each editing key, one key at a
    /// time, and prints the bytes.
    /// </summary>
    /// <remarks>
    /// Written for a report that Backspace behaves like the left arrow. The two keys send
    /// different codes up the keyboard's own line (0x08 and 0xB4, layout 129903), so the question
    /// is what the terminal's firmware makes of each of them, and that is what this measures
    /// rather than assumes.
    /// </remarks>
    [TestFixture]
    public class Tdv2215SpecialKeyDiagTests
    {
        private const ushort LineModeCell = 0x5DF8;
        private const int LineUpInstructions = 9_000_000;

        private static TDV2215Machine BootedOnline()
        {
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory();
            machine.Earom.ProgramPackedByte(3, 0x21);
            IMachineConsole line = ((IConsoleHost)machine).PrimaryConsole;
            machine.CharacterDevices.RegisterDevice(line);
            Assert.That(machine.CharacterDevices.Attach(line.Name, new FakeTransport(), "fake"), Is.True);
            machine.Reset();
            machine.Run(6_000_000 + LineUpInstructions);
            Assert.That(machine.MemoryMap.PeekByte(LineModeCell), Is.EqualTo(2), "precondition: online");
            return machine;
        }

        [Test]
        [Explicit("Diagnostic: prints the host-line bytes each editing key produces.")]
        public void WhatEachEditingKeySendsToTheHost()
        {
            HostKey[] keys =
            {
                HostKey.Back, HostKey.Left, HostKey.Right, HostKey.Up, HostKey.Down,
                HostKey.Home, HostKey.Delete, HostKey.Tab, HostKey.Escape,
                HostKey.Insert, HostKey.PageUp, HostKey.PageDown, HostKey.End,
            };

            TDV2215Machine machine = BootedOnline();
            IMachineConsole line = ((IConsoleHost)machine).PrimaryConsole;
            StringBuilder sent = new StringBuilder();
            line.OnByteOutput += b => sent.Append(b.ToString("X2")).Append(' ');

            StringBuilder report = new StringBuilder();
            for (int i = 0; i < keys.Length; i++)
            {
                sent.Clear();
                machine.KeyDown(keys[i]);
                machine.KeyUp(keys[i]);
                machine.Run(1_500_000);
                string bytes = sent.ToString().TrimEnd();
                report.Append(keys[i].ToString().PadRight(10)).Append(" -> ")
                    .Append(bytes.Length == 0 ? "(nothing)" : bytes).Append('\n');
            }
            TestContext.Out.WriteLine(report.ToString());
        }

        /// <summary>
        /// The keys the 129903 layout has that a PC keyboard does not, pressed by their key code,
        /// so the codes worth mapping can be told from the ones the firmware ignores.
        /// </summary>
        [Test]
        [Explicit("Diagnostic: prints the host-line bytes each named non-PC key produces.")]
        public void WhatTheKeysWithNoPcEquivalentSendToTheHost()
        {
            byte[] codes = { 0x0C, 0x17, 0x01, 0x04, 0x19, 0xCA, 0x09, 0x9A, 0xCD, 0xFA, 0xFB, 0x02, 0x03, 0x05, 0x06, 0x07 };
            string[] names =
            {
                "C47 ROLL UP", "C49 ROLL DOWN", "G11 DEL CHAR", "G47 ER LINE", "G49 ER PAGE",
                "A47 TAB LEFT", "A49 TAB RIGHT", "D13 LF", "C13 CR", "G14 LINE", "G13 CLEAR",
                "G10 (blank)", "G12 (blank)", "D49 (blank)", "D47 (blank)", "D99 (blank)",
            };

            TDV2215Machine machine = BootedOnline();
            IMachineConsole line = ((IConsoleHost)machine).PrimaryConsole;
            StringBuilder sent = new StringBuilder();
            line.OnByteOutput += b => sent.Append(b.ToString("X2")).Append(' ');

            StringBuilder report = new StringBuilder();
            for (int i = 0; i < codes.Length; i++)
            {
                sent.Clear();
                machine.Keyboard.SendKeyCode(codes[i]);
                machine.Run(1_500_000);
                string bytes = sent.ToString().TrimEnd();
                report.Append(names[i].PadRight(14)).Append(" key 0x").Append(codes[i].ToString("X2"))
                    .Append(" -> ").Append(bytes.Length == 0 ? "(nothing)" : bytes).Append('\n');
            }
            TestContext.Out.WriteLine(report.ToString());
        }

        /// <summary>
        /// The editing keys of the OTHER TDV-2215 keyboard, layout 129221 on keyboard 961292,
        /// pressed by their key codes to see whether this terminal's firmware answers them.
        /// </summary>
        /// <remarks>
        /// That keyboard has the keys layout 129903 lacks: INSCHAR, INSLINE, DELLINE, ERPAGE and
        /// ERLINE, with its own codes. If the firmware acts on them, fitting that layout is a real
        /// option for an Insert key; if it ignores them, it is not.
        /// </remarks>
        [Test]
        [Explicit("Diagnostic: does the firmware answer the 129221 keyboard's editing codes?")]
        public void WhatTheOtherKeyboardsEditingKeysSendToTheHost()
        {
            byte[] codes = { 0xB0, 0xBC, 0xBD, 0xC0, 0xF0, 0xF1, 0xC3, 0xC4, 0x99, 0xCA };
            string[] names =
            {
                "G12 INSCHAR", "G10 INSLINE", "G9 DELLINE", "G11 DELCHAR", "G49 ERPAGE",
                "G47 ERLINE", "C47 RollUp", "C49 RollDown", "A49 TABRight", "A47 TABLeft",
            };

            TDV2215Machine machine = BootedOnline();
            IMachineConsole line = ((IConsoleHost)machine).PrimaryConsole;
            StringBuilder sent = new StringBuilder();
            line.OnByteOutput += b => sent.Append(b.ToString("X2")).Append(' ');

            StringBuilder report = new StringBuilder();
            for (int i = 0; i < codes.Length; i++)
            {
                sent.Clear();
                machine.Keyboard.SendKeyCode(codes[i]);
                machine.Run(1_500_000);
                string bytes = sent.ToString().TrimEnd();
                report.Append(names[i].PadRight(14)).Append(" key 0x").Append(codes[i].ToString("X2"))
                    .Append(" -> ").Append(bytes.Length == 0 ? "(nothing)" : bytes).Append('\n');
            }
            TestContext.Out.WriteLine(report.ToString());
        }

        /// <summary>
        /// Whether the 129221 keyboard's INSCHAR key edits the screen on a local terminal, since
        /// it puts nothing on the host line.
        /// </summary>
        [Test]
        [Explicit("Diagnostic: does INSCHAR do anything locally?")]
        public void WhatInsCharDoesOnALocalTerminal()
        {
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory();
            machine.Earom.ProgramPackedByte(3, 0x23);
            machine.Reset();
            machine.Run(6_000_000);

            machine.TextInput('A');
            machine.Run(400_000);
            machine.TextInput('B');
            machine.Run(400_000);
            machine.TextInput('C');
            machine.Run(400_000);
            string before = machine.Display.GetRowText(0).TrimEnd('.');

            // Back to the B, then ask for a character to be inserted.
            machine.Keyboard.SendKeyCode(0xB4);
            machine.Run(400_000);
            machine.Keyboard.SendKeyCode(0xB4);
            machine.Run(400_000);
            machine.Keyboard.SendKeyCode(0xB0);
            machine.Run(1_500_000);
            string after = machine.Display.GetRowText(0).TrimEnd('.');

            TestContext.Out.WriteLine("before INSCHAR: [" + before + "]");
            TestContext.Out.WriteLine("after  INSCHAR: [" + after + "]");
        }

        /// <summary>
        /// Page Up and Page Down reach the host as the ROLL UP and ROLL DOWN key codes.
        /// </summary>
        /// <remarks>
        /// Reported: neither key sent anything. They were not in the layout table, because the
        /// 129903 keyboard has no Page keys; C47 ROLL UP (0x0C) and C49 ROLL DOWN (0x17) are what
        /// it has instead, and the firmware passes both straight through to the host.
        /// </remarks>
        [Test]
        public void PageUpAndPageDown_SendTheRollKeyCodes()
        {
            TDV2215Machine machine = BootedOnline();
            IMachineConsole line = ((IConsoleHost)machine).PrimaryConsole;
            StringBuilder sent = new StringBuilder();
            line.OnByteOutput += b => sent.Append(b.ToString("X2")).Append(' ');

            machine.KeyDown(HostKey.PageUp);
            machine.KeyUp(HostKey.PageUp);
            machine.Run(1_500_000);
            machine.KeyDown(HostKey.PageDown);
            machine.KeyUp(HostKey.PageDown);
            machine.Run(1_500_000);

            Assert.That(sent.ToString().TrimEnd(), Is.EqualTo("0C 17"), "ROLL UP then ROLL DOWN");
        }

        /// <summary>
        /// A PC's Backspace reaches the host as DEL (0x7F) and the left arrow as 0x08; the other
        /// arrows keep codes of their own.
        /// </summary>
        /// <remarks>
        /// 0x08 is cursor left, not backspace. The PC Backspace key is the key that sends DEL
        /// (0x7F), which is what SINTRAN erases on, the same as in every TDV emulator (decided
        /// 2026-12-11; see <c>TdvKeyboard</c>, "PC Backspace = DEL"). Until 2026-12-26 this test
        /// still expected 0x08 for Backspace, the state before that decision, and so failed.
        /// The terminal's own keyboard is another matter: its E13 key sends 0x08 and its B47 Left
        /// sends 0xB4, and the firmware puts 0x08 on the line for both. The left arrow here goes
        /// that way, which is why it arrives as 0x08.
        /// </remarks>
        [Test]
        public void BackspaceReachesTheHostAsDel_LeftArrowAs08_AndTheOtherArrowsKeepTheirOwnCodes()
        {
            TDV2215Machine machine = BootedOnline();
            IMachineConsole line = ((IConsoleHost)machine).PrimaryConsole;
            StringBuilder sent = new StringBuilder();
            line.OnByteOutput += b => sent.Append(b.ToString("X2")).Append(' ');

            HostKey[] keys = { HostKey.Back, HostKey.Left, HostKey.Right, HostKey.Up, HostKey.Down };
            for (int i = 0; i < keys.Length; i++)
            {
                machine.KeyDown(keys[i]);
                machine.KeyUp(keys[i]);
                machine.Run(1_500_000);
            }

            Assert.That(sent.ToString().TrimEnd(), Is.EqualTo("7F 08 18 1C 0B"),
                "Backspace, Left, Right, Up, Down as the host sees them");
        }

        /// <summary>
        /// An open host on the line. Bytes are not carried; the test reads them off the port.
        /// </summary>
        private sealed class FakeTransport : IConsoleTransport
        {
            public ConsoleTransportState State { get; set; } = ConsoleTransportState.Open;
            public string Name => "fake";
            public event ConsoleTransportStateChanged? OnStateChanged { add { } remove { } }
            public void Attach(IMachineConsole console) { }
            public void Detach() { State = ConsoleTransportState.Closed; }
        }
    }
}
