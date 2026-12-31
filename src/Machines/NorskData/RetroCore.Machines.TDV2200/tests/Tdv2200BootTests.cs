//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Input;
using NUnit.Framework;
using RetroCore.Machines.TdvFamily;

namespace RetroCore.Machines.TDV2200.Tests
{
    /// <summary>
    /// The real TDV 2200/9 S firmware from reset, on the TDV 2200 family board with no patch: the
    /// power-on self test, the screen after boot, and the set-up menu.
    /// </summary>
    [TestFixture]
    public class Tdv2200BootTests
    {
        /// <summary>
        /// The CPI AAh at 06B6 right after LDA 5E01h: A holds the finished ROM sum there.
        /// </summary>
        private const uint SumComparePc = 0x06B6;

        /// <summary>
        /// The error branch the firmware takes when the sum is not AAh (error 19h).
        /// </summary>
        private const uint SumErrorPc = 0x06BB;

        /// <summary>
        /// The self test's common error exit (0693: MOV B,A ... STC; RET), reached with the error
        /// number in A. 06E3 (MVI A,1Ah) is not an error by itself: it runs every time, before the
        /// JNZ that decides.
        /// </summary>
        private const uint SelfTestErrorPc = 0x0693;

        /// <summary>
        /// The error number for a test table without its 80h signatures.
        /// </summary>
        private const byte SignatureError = 0x1A;

        private static readonly string s_nvramScratch =
            Path.Combine(Path.GetTempPath(), "RetroCore.TDV2200.Tests", Guid.NewGuid().ToString("N"));

        [OneTimeTearDown]
        public void RemoveScratch()
        {
            if (Directory.Exists(s_nvramScratch))
            {
                Directory.Delete(s_nvramScratch, true);
            }
        }

        [Test]
        public void PowerOnTest_RomSumIsAA_WithTheFactoryTable()
        {
            TDV2200Machine machine = NewMachine();
            bool reached = RunUntilPc(machine, SumComparePc, 5_000_000, out uint stoppedAt);
            Assert.That(reached, Is.True, $"the firmware never reached the sum compare at 06B6; PC = {stoppedAt:X4}");
            Assert.That(machine.Intel8085.Registers.A, Is.EqualTo(0xAA), "power-on ROM sum; a mismatch is the terminal's error 19h");
        }

        [Test]
        public void PowerOnTest_ABadTableSignature_IsCaught()
        {
            // The same walk with a broken signature byte must end in the firmware's error 1Ah path:
            // proves the test above can fail and that the table really is read.
            TDV2200Machine machine = NewMachine();
            machine.Earom.ProgramPackedByte(0x5F, 0x00);
            machine.Reset();
            bool sawError = false;
            for (int i = 0; i < 5_000_000 && !sawError; i++)
            {
                machine.Run(1);
                sawError = machine.Intel8085.Registers.PC == SelfTestErrorPc && machine.Intel8085.Registers.A == SignatureError;
            }
            Assert.That(sawError, Is.True, "a test table without its 80h signature was not refused with error 1Ah");
        }

        [Test]
        public void AfterBoot_NoErrorNumberIsShown_AndTheCursorLights()
        {
            TDV2200Machine machine = NewMachine();
            machine.Run(3_000_000);
            string screen = ScreenText(machine);
            TestContext.Out.WriteLine(screen);
            Assert.That(screen, Does.Not.Contain("ERROR"), screen);

            int lit = 0;
            for (int frame = 0; frame < 60 && lit == 0; frame++)
            {
                machine.Run(100_000);
                lit = CountLitPixels(machine);
            }
            Assert.That(lit, Is.GreaterThan(0), "no pixel lit after boot: the display is not drawn, or the cursor never shows");
        }

        [Test]
        public void ModeTwice_OpensTheSetupMenu_WithTheNineSHeader()
        {
            TDV2200Machine machine = NewMachine();
            machine.Run(3_000_000);

            // MODE on the 4580 is Ctrl + HJELP (G53, control code F8 in ROM 965313), on Ctrl+F11.
            PressWithCtrl(machine, HostKey.F11);
            machine.Run(300_000);
            PressWithCtrl(machine, HostKey.F11);
            machine.Run(3_000_000);

            string screen = ScreenText(machine);
            TestContext.Out.WriteLine(screen);
            string packed = screen.Replace(" ", string.Empty, StringComparison.Ordinal);
            // The header strings of U93: "TDV 2200/9 S" at 2422 and "Rev. Lev. 24  / " at 2431.
            Assert.That(packed, Does.Contain("TDV2200/9S"), screen);
            Assert.That(packed, Does.Contain("Rev.Lev.24"), screen);
        }

        /// <summary>
        /// The keypad ENTER (B54) is the key the set-up menu waits for. The key list names the PC
        /// keys that press it, keypad Enter and Alt + Enter, so the hosts pass keypad Enter on to
        /// this machine instead of turning it into the big Enter; the big Enter stays Carriage
        /// Return (C13). Ronny, 2026-12-09.
        /// </summary>
        [Test]
        public void KeyList_KeypadEnterAndAltEnter_PressTheKeypadEnter()
        {
            TDV2200Machine machine = NewMachine();
            KeyboardLayout layout = machine.GetKeyboardLayout();
            Assert.That(layout.ClaimsPcKey(HostKey.NumPadEnter), Is.True, "keypad Enter is claimed");

            KeyDefinition? enter = null;
            KeyDefinition? carriageReturn = null;
            IReadOnlyList<KeyDefinition> keys = layout.Sections[0].Keys;
            for (int i = 0; i < keys.Count; i++)
            {
                if (keys[i].Id == "B54") enter = keys[i];
                if (keys[i].Id == "C13") carriageReturn = keys[i];
            }
            Assert.That(enter, Is.Not.Null, "B54 is in the key list");
            Assert.That(carriageReturn, Is.Not.Null, "C13 is in the key list");
            Assert.That(Has(enter!, HostKey.NumPadEnter, KeyModifiers.None), Is.True, "keypad Enter presses B54");
            Assert.That(Has(enter!, HostKey.Return, KeyModifiers.Alt), Is.True, "Alt + Enter presses B54");
            Assert.That(Has(carriageReturn!, HostKey.Return, KeyModifiers.None), Is.True, "Enter presses C13");
        }

        /// <summary>
        /// Alt + Enter opens a page of the set-up menu, as the keypad ENTER does: the same walk as
        /// <see cref="MakeSwitchesPermanent_IsSavedToDisk_AndLoadedByTheNextMachine"/> to the
        /// Communication Switches page.
        /// </summary>
        [Test]
        public void AltEnter_InTheSetupMenu_OpensAPage()
        {
            TDV2200Machine machine = NewMachine();
            machine.Run(3_000_000);
            PressWithCtrl(machine, HostKey.F11);
            machine.Run(300_000);
            PressWithCtrl(machine, HostKey.F11);
            machine.Run(6_000_000);
            Press(machine, HostKey.Down);
            machine.Run(1_000_000);
            Press(machine, HostKey.Down);
            machine.Run(1_000_000);
            string menu = ScreenText(machine);
            machine.KeyDown(HostKey.LeftAlt);
            machine.KeyDown(HostKey.Return);
            machine.KeyUp(HostKey.Return);
            machine.KeyUp(HostKey.LeftAlt);
            machine.Run(6_000_000);
            string page = ScreenText(machine);
            TestContext.Out.WriteLine("== menu" + Environment.NewLine + menu + "== after Alt+Enter" + Environment.NewLine + page);
            Assert.That(page, Is.Not.EqualTo(menu), "Alt + Enter changed the screen");
            Assert.That(page.Replace(" ", string.Empty, StringComparison.Ordinal), Does.Contain("CommunicationSwitches").IgnoreCase, page);
        }

        /// <summary>
        /// The PC keypad Enter the way the hosts deliver it: the window gives keypad Enter
        /// (SDL KP_ENTER and Avalonia PhysicalKey.NumPadEnter both become HostKey.NumPadEnter),
        /// and the shared rule MachineInputHelper.MachineKeyFor decides what the machine gets.
        /// The TDV 2200 must get keypad Enter, and in set-up it opens a page. Ronny, 2026-12-09:
        /// "make sure it works".
        /// </summary>
        [Test]
        public void KeypadEnterFromTheHost_InTheSetupMenu_OpensAPage()
        {
            TDV2200Machine machine = NewMachine();
            Assert.That(RetroCore.Machines.Base.MachineInputHelper.MachineKeyFor(HostKey.NumPadEnter, machine),
                Is.EqualTo(HostKey.NumPadEnter), "the host rule passes keypad Enter on to the TDV 2200");
            Assert.That(RetroCore.Machines.Base.MachineInputHelper.MachineKeyFor(HostKey.Return, machine),
                Is.EqualTo(HostKey.Return), "big Enter stays big Enter (Carriage Return)");

            machine.Run(3_000_000);
            PressWithCtrl(machine, HostKey.F11);
            machine.Run(300_000);
            PressWithCtrl(machine, HostKey.F11);
            machine.Run(6_000_000);
            Press(machine, HostKey.Down);
            machine.Run(1_000_000);
            Press(machine, HostKey.Down);
            machine.Run(1_000_000);
            string menu = ScreenText(machine);
            HostKey delivered = RetroCore.Machines.Base.MachineInputHelper.MachineKeyFor(HostKey.NumPadEnter, machine);
            machine.KeyDown(delivered);
            machine.KeyUp(delivered);
            machine.Run(6_000_000);
            string page = ScreenText(machine);
            TestContext.Out.WriteLine("== menu" + Environment.NewLine + menu + "== after keypad Enter" + Environment.NewLine + page);
            Assert.That(page.Replace(" ", string.Empty, StringComparison.Ordinal), Does.Contain("CommunicationSwitches").IgnoreCase, page);
        }

        /// <summary>
        /// The README's Alt + letter table and the key list say the same: every row of the table is
        /// a PC key the key list gives that 4580 key, and every Alt + letter in the key list is in the
        /// table. The key list is what the hosts and the on-screen keyboard read (plan P0.4).
        /// </summary>
        [Test]
        public void ReadmeAltLetterTable_MatchesTheKeyList()
        {
            TDV2200Machine machine = NewMachine();
            IReadOnlyList<KeyDefinition> keys = machine.GetKeyboardLayout().Sections[0].Keys;
            string[] lines = File.ReadAllLines(Path.Combine(PackageFolder(), "README.md"));
            string problems = "";
            int rows = 0;
            bool inTable = false;
            for (int l = 0; l < lines.Length; l++)
            {
                string line = lines[l];
                if (line.StartsWith("| Alt + |", StringComparison.Ordinal))
                {
                    inTable = true;
                    continue;
                }
                if (!inTable || line.StartsWith("|---", StringComparison.Ordinal))
                {
                    continue;
                }
                if (!line.StartsWith("|", StringComparison.Ordinal))
                {
                    break;
                }
                string[] cells = line.Split('|');
                for (int c = 1; c + 1 < cells.Length - 1; c += 2)
                {
                    string letter = cells[c].Trim();
                    string keyText = cells[c + 1].Trim();
                    if (letter.Length == 0)
                    {
                        continue;
                    }
                    rows++;
                    string id = keyText.Split(' ')[0];
                    HostKey pc = Enum.Parse<HostKey>(letter);
                    bool found = false;
                    for (int k = 0; k < keys.Count; k++)
                    {
                        if (keys[k].Id == id && Has(keys[k], pc, KeyModifiers.Alt))
                        {
                            found = true;
                        }
                    }
                    if (!found)
                    {
                        problems += "README Alt+" + letter + " = " + id + " is not in the key list; ";
                    }
                }
            }
            int listed = 0;
            for (int k = 0; k < keys.Count; k++)
            {
                for (int p = 0; p < keys[k].PcKeys.Count; p++)
                {
                    PcKey pk = keys[k].PcKeys[p];
                    if (pk.Modifiers == KeyModifiers.Alt && pk.Key >= HostKey.A && pk.Key <= HostKey.Z)
                    {
                        listed++;
                    }
                }
            }
            Assert.That(problems, Is.Empty);
            Assert.That(rows, Is.EqualTo(listed), "Alt + letter rows in the README against Alt + letter keys in the key list");
        }

        // This file is src/Machines/NorskData/RetroCore.Machines.TDV2200/tests/Tdv2200BootTests.cs.
        private static string PackageFolder([System.Runtime.CompilerServices.CallerFilePath] string sourceFile = "")
            => Path.GetDirectoryName(Path.GetDirectoryName(sourceFile)!)!;

        private static bool Has(KeyDefinition key, HostKey pcKey, KeyModifiers modifiers)
        {
            for (int i = 0; i < key.PcKeys.Count; i++)
            {
                if (key.PcKeys[i].Key == pcKey && key.PcKeys[i].Modifiers == modifiers)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// ESC in the set-up menu opens the exit menu, where the changes are kept or thrown away
        /// (texts from U32's word list at 1300).
        /// </summary>
        [Test]
        public void EscInTheSetupMenu_OpensTheExitMenu_WithMakeSwitchesPermanent()
        {
            TDV2200Machine machine = NewMachine();
            machine.Run(3_000_000);
            PressWithCtrl(machine, HostKey.F11);
            machine.Run(300_000);
            PressWithCtrl(machine, HostKey.F11);
            machine.Run(3_000_000);
            Press(machine, HostKey.Escape);
            machine.Run(3_000_000);
            string screen = ScreenText(machine);
            TestContext.Out.WriteLine(screen);
            string packed = screen.Replace(" ", string.Empty, StringComparison.Ordinal);
            Assert.That(packed, Does.Contain("CONFIGURATIONEXIT"), screen);
            Assert.That(screen, Does.Contain("Make Switches Permanent"), screen);
            Assert.That(screen, Does.Contain("Reset to Initial Switches"), screen);
            Assert.That(screen, Does.Contain("Make Tabulation-Rack Permanent"), screen);
        }

        /// <summary>
        /// The whole save path: a switch changed on the Communication Switches page, ESC ESC to the
        /// exit menu, ENTER on "Make Switches Permanent", the firmware programs the set-up chip, the
        /// file is written about one second of machine time later, and a new machine on that folder
        /// starts with the same set-up chip contents.
        /// </summary>
        /// <remarks>
        /// Keys as on the 4580: MODE twice opens set-up, the cursor keys move, ENTER is keypad Enter.
        /// The page walk is the one the TDV 2215 test uses (third menu item, third row, one step left).
        /// </remarks>
        [Test]
        public void MakeSwitchesPermanent_IsSavedToDisk_AndLoadedByTheNextMachine()
        {
            string folder = Path.Combine(s_nvramScratch, "save-and-load");
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
            Directory.CreateDirectory(folder);
            // No firmware bytes in the package: fail with the standard text when a ROM file is not installed.
            RetroCore.Testing.TestRoms.Require(typeof(TDV2200Machine));
            TDV2200Machine first = new TDV2200Machine();
            first.NvramDirectoryOverride = folder;
            first.Cpu.ClockSpeed = 0;
            first.ProgramFactorySetupMemory();
            first.Reset();
            first.Run(3_000_000);
            byte[] before = SetupBytes(first);
            byte[] factoryFields = SwitchFields(first);

            PressWithCtrl(first, HostKey.F11);
            first.Run(300_000);
            PressWithCtrl(first, HostKey.F11);
            first.Run(6_000_000);
            Press(first, HostKey.Down);
            first.Run(1_000_000);
            Press(first, HostKey.Down);
            first.Run(1_000_000);
            Press(first, HostKey.NumPadEnter);
            first.Run(6_000_000);
            TestContext.Out.WriteLine("== Communication Switches page" + Environment.NewLine + ScreenText(first));
            Press(first, HostKey.Down);
            first.Run(600_000);
            Press(first, HostKey.Down);
            first.Run(600_000);
            Press(first, HostKey.NumPadEnter);
            first.Run(3_000_000);
            TestContext.Out.WriteLine("== choice list open" + Environment.NewLine + ScreenText(first));
            Press(first, HostKey.Left);
            first.Run(1_000_000);
            Press(first, HostKey.NumPadEnter);
            first.Run(3_000_000);
            TestContext.Out.WriteLine("== after the choice" + Environment.NewLine + ScreenText(first));
            Press(first, HostKey.Escape);
            first.Run(3_000_000);
            Press(first, HostKey.Escape);
            first.Run(3_000_000);
            Press(first, HostKey.NumPadEnter);
            first.Run(6_000_000);
            Press(first, HostKey.Escape);
            first.Run(40_000_000);
            TestContext.Out.WriteLine("== after Make Switches Permanent and ESC" + Environment.NewLine + ScreenText(first));

            byte[] after = SetupBytes(first);
            int changedBytes = 0;
            for (int i = 0; i < after.Length; i++)
            {
                if (after[i] != before[i])
                {
                    TestContext.Out.WriteLine("set-up byte " + i.ToString("X3") + ": " + before[i].ToString("X2") + " -> " + after[i].ToString("X2"));
                    changedBytes++;
                }
            }
            Assert.That(changedBytes, Is.GreaterThan(0), "the firmware programmed the changed switch into the set-up chip");
            string[] files = Directory.GetFiles(folder);
            Assert.That(files.Length, Is.GreaterThan(0), "the set-up memory file was written");

            // No firmware bytes in the package: fail with the standard text when a ROM file is not installed.
            RetroCore.Testing.TestRoms.Require(typeof(TDV2200Machine));
            TDV2200Machine second = new TDV2200Machine();
            second.NvramDirectoryOverride = folder;
            Assert.That(second.LoadNonVolatileMemory(), Is.GreaterThan(0), "loaded from the file");
            Assert.That(SetupBytes(second), Is.EqualTo(after), "the next machine starts with the saved set-up");

            // The next terminal also RUNS with it: its firmware unpacks the set-up chip into the
            // switch fields at 5F00-5F4F at start-up. The switch the walk changes is Online (5F12,
            // set-up byte 3 bit 1: 23 -> 21). Not every field equals the first terminal's: leaving
            // set-up runs 872E-8737 (U32), which with Communication Mode V11 (5F0E) sets Modem 5F26
            // to 2 (Inhibit) in RAM only, never in the set-up chip, so a restarted terminal shows
            // the chip's Modem until set-up is left again. Measured 2026-12-09 (write at 8737).
            byte[] firstFields = SwitchFields(first);
            second.Cpu.ClockSpeed = 0;
            second.Reset();
            second.Run(3_000_000);
            Assert.That(SetupBytes(second), Is.EqualTo(after), "starting the next terminal keeps the loaded set-up chip");
            byte[] secondFields = SwitchFields(second);
            Assert.That(firstFields[0x12], Is.Not.EqualTo(factoryFields[0x12]), "the walk changed Online (5F12)");
            Assert.That(secondFields[0x12], Is.EqualTo(firstFields[0x12]), "the next terminal runs with the changed Online switch");
        }

        /// <summary>
        /// The switch fields the firmware unpacks the set-up chip into, 5F00-5F4F.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <returns>
        /// The 80 bytes.
        /// </returns>
        private static byte[] SwitchFields(TDV2200Machine machine)
        {
            byte[] fields = new byte[0x50];
            for (int i = 0; i < fields.Length; i++)
            {
                fields[i] = machine.MemoryMap.PeekByte((uint)(0x5F00 + i));
            }
            return fields;
        }

        [Test]
        public void Reset_BringsTheCpuBackToZero_AndTheFirmwareBootsAgain()
        {
            TDV2200Machine machine = NewMachine();
            machine.Run(200_000);
            Assert.That(machine.Intel8085.Registers.PC, Is.Not.EqualTo(0u));
            machine.Reset();
            Assert.That(machine.Intel8085.Registers.PC, Is.EqualTo(0u));
            Assert.That(RunUntilPc(machine, SumComparePc, 5_000_000, out _), Is.True);
        }

        /// <summary>
        /// The on-screen keyboard has LOCK and CAPS lamps, and they follow the keyboard's latches:
        /// Caps Lock lights CAPS, Scroll Lock lights LOCK, Shift puts LOCK out.
        /// </summary>
        [Test]
        public void LockAndCapsLamps_FollowTheKeyboard()
        {
            TDV2200Machine machine = NewMachine();
            RetroCore.Machines.Base.IVirtualKeyboardMachine keyboard = machine;
            KeyboardLayout layout = machine.GetKeyboardLayout();
            Assert.That(layout.Indicators.Count, Is.EqualTo(8), "the lamps above the keys");
            Assert.That(LampIn(layout, "E0"), Is.EqualTo(Tdv4580KeyboardLayout.CapsLampId), "the lamp in the CAPS key");
            Assert.That(LampIn(layout, "C0"), Is.EqualTo(Tdv4580KeyboardLayout.LockLampId), "the lamp in the LOCK key");
            Assert.That(keyboard.TryGetIndicatorState(Tdv4580KeyboardLayout.CapsLampId, out bool caps), Is.True);
            Assert.That(caps, Is.False);
            machine.Keyboard.KeyDown(HostKey.CapsLock);
            machine.Keyboard.KeyUp(HostKey.CapsLock);
            keyboard.TryGetIndicatorState(Tdv4580KeyboardLayout.CapsLampId, out caps);
            Assert.That(caps, Is.True, "CAPS lit");
            machine.Keyboard.KeyDown(HostKey.Scroll);
            machine.Keyboard.KeyUp(HostKey.Scroll);
            keyboard.TryGetIndicatorState(Tdv4580KeyboardLayout.LockLampId, out bool lockLamp);
            Assert.That(lockLamp, Is.True, "LOCK lit");
            machine.Keyboard.KeyDown(HostKey.LeftShift);
            machine.Keyboard.KeyUp(HostKey.LeftShift);
            keyboard.TryGetIndicatorState(Tdv4580KeyboardLayout.LockLampId, out lockLamp);
            Assert.That(lockLamp, Is.False, "Shift puts LOCK out");
            Assert.That(keyboard.TryGetIndicatorState("power", out _), Is.False);
        }

        private static string? LampIn(KeyboardLayout layout, string position)
        {
            IReadOnlyList<KeyDefinition> keys = layout.Sections[0].Keys;
            for (int i = 0; i < keys.Count; i++)
            {
                if (keys[i].Id == position) return keys[i].Indicator?.Id;
            }
            return null;
        }

        private static TDV2200Machine NewMachine()
        {
            // No firmware bytes in the package: fail with the standard text when a ROM file is not installed.
            RetroCore.Testing.TestRoms.Require(typeof(TDV2200Machine));
            TDV2200Machine machine = new TDV2200Machine();
            machine.NvramDirectoryOverride = s_nvramScratch;
            machine.Cpu.ClockSpeed = 0;
            machine.ProgramFactorySetupMemory();
            machine.Reset();
            return machine;
        }

        private static byte[] SetupBytes(TDV2200Machine machine)
        {
            byte[] bytes = new byte[512];
            for (int i = 0; i < bytes.Length; i++)
            {
                bytes[i] = machine.Earom.ReadPackedByte(i);
            }
            return bytes;
        }

        private static void Press(TDV2200Machine machine, HostKey key)
        {
            machine.KeyDown(key);
            machine.Run(100_000);
            machine.KeyUp(key);
        }

        private static void PressWithCtrl(TDV2200Machine machine, HostKey key)
        {
            machine.KeyDown(HostKey.LeftCtrl);
            machine.KeyDown(key);
            machine.KeyUp(key);
            machine.KeyUp(HostKey.LeftCtrl);
        }

        private static bool RunUntilPc(TDV2200Machine machine, uint pc, long maxInstructions, out uint stoppedAt)
        {
            for (long i = 0; i < maxInstructions; i++)
            {
                machine.Run(1);
                uint now = machine.Intel8085.Registers.PC;
                if (now == pc)
                {
                    stoppedAt = pc;
                    return true;
                }
                if (now == SumErrorPc || now == SelfTestErrorPc)
                {
                    stoppedAt = now;
                    return false;
                }
            }
            stoppedAt = machine.Intel8085.Registers.PC;
            return false;
        }

        private static string ScreenText(TDV2200Machine machine)
        {
            StringBuilder screen = new StringBuilder();
            for (int row = 0; row < 25; row++)
            {
                screen.Append(row.ToString("D2")).Append(": ").Append(machine.Display.GetRowText(row).TrimEnd('.')).Append('\n');
            }
            return screen.ToString();
        }

        private static int CountLitPixels(TDV2200Machine machine)
        {
            uint[]? pixels = machine.Display.GetDisplayBuffer();
            if (pixels == null)
            {
                return 0;
            }
            int lit = 0;
            for (int i = 0; i < pixels.Length; i++)
            {
                if (pixels[i] != TdvDisplay.BackgroundColour)
                {
                    lit++;
                }
            }
            return lit;
        }
    }
}
