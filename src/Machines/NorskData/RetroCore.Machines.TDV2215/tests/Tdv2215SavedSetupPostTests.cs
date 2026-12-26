//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// The power-on test against a setup memory that a person has actually saved, rather than the
    /// factory one every other test programs.
    /// </summary>
    /// <remarks>
    /// A live terminal came up with "ERROR NO.:13" on the top line and nothing else. The firmware
    /// builds that number at ROM 0x0B63 as the failing record's setup-memory address less 0x50,
    /// so 13 is the record at byte 0x5D, and it is reached from 0x0B38 when a record whose top two
    /// bits are 01 fails its RAM test at 0x0B8E. The saved image holds 0x00 in that byte, which is
    /// a skip, so the firmware was not reading back what the setup memory contains.
    /// </remarks>
    [TestFixture]
    public class Tdv2215SavedSetupPostTests
    {
        /// <summary>
        /// The saved image's power-on test table: byte 0x50, twelve records, byte 0x5F.
        /// </summary>
        private static readonly byte[] SavedTestTable =
        {
            0x80, 0xA4, 0xA4, 0x92, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x80,
        };

        /// <summary>
        /// The saved image's parameter bytes, as read out of the file a live terminal loads.
        /// </summary>
        private static readonly byte[] SavedParameters =
        {
            0x00, 0x8B, 0x10, 0x21, 0x80, 0x00, 0x00, 0x20, 0x10, 0x00, 0x00,
        };

        private static string Screen(TDV2215Machine machine)
        {
            StringBuilder screen = new StringBuilder();
            for (int row = 0; row < 25; row++)
            {
                string text = machine.Display.GetRowText(row).TrimEnd('.');
                if (text.Length > 0) screen.Append(row.ToString("D2")).Append(": ").Append(text).Append('\n');
            }
            return screen.ToString();
        }

        [Test]
        public void SavedSetupMemory_PassesThePowerOnTest()
        {
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory();
            for (int i = 0; i < SavedParameters.Length; i++)
            {
                machine.Earom.ProgramPackedByte(i, SavedParameters[i]);
            }
            for (int i = 0; i < SavedTestTable.Length; i++)
            {
                machine.Earom.ProgramPackedByte(0x50 + i, SavedTestTable[i]);
            }
            machine.Reset();
            machine.Run(8_000_000);

            string screen = Screen(machine);
            Assert.That(screen, Does.Not.Contain("ERROR"), "the saved setup memory must pass the power-on test:\n" + screen);
        }

        /// <summary>
        /// A host does not hand the machine one long run: the engine calls <c>Run</c> once per
        /// displayed frame, so the power-on test is executed in thousands of short slices with
        /// the machine's per-call book-keeping in between. This boots the saved setup memory that
        /// way, which is how a live terminal reaches its power-on test.
        /// </summary>
        [Test]
        public void SavedSetupMemory_PassesThePowerOnTest_WhenRunInFrameSizedSlices()
        {
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory();
            for (int i = 0; i < SavedParameters.Length; i++)
            {
                machine.Earom.ProgramPackedByte(i, SavedParameters[i]);
            }
            for (int i = 0; i < SavedTestTable.Length; i++)
            {
                machine.Earom.ProgramPackedByte(0x50 + i, SavedTestTable[i]);
            }
            machine.Reset();
            // 8 million instructions at roughly a 50 Hz frame's worth each.
            for (int i = 0; i < 165; i++)
            {
                machine.Run(49_152);
            }

            string screen = Screen(machine);
            Assert.That(screen, Does.Not.Contain("ERROR"), "sliced running must not fail the power-on test:\n" + screen);
        }

        [Test]
        public void EveryTestTableByte_ReadsBackAsItWasProgrammed()
        {
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory();
            for (int i = 0; i < SavedTestTable.Length; i++)
            {
                machine.Earom.ProgramPackedByte(0x50 + i, SavedTestTable[i]);
            }

            StringBuilder wrong = new StringBuilder();
            for (int i = 0; i < SavedTestTable.Length; i++)
            {
                byte got = machine.Earom.ReadPackedByte(0x50 + i);
                if (got != SavedTestTable[i])
                {
                    wrong.Append("byte 0x").Append((0x50 + i).ToString("X2")).Append(": wrote 0x")
                        .Append(SavedTestTable[i].ToString("X2")).Append(", read 0x").Append(got.ToString("X2")).Append('\n');
                }
            }
            Assert.That(wrong.ToString(), Is.Empty, "the setup memory must read back what was written into it");
        }
    }
}
