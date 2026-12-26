//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.CPU.Base;
using NUnit.Framework;

namespace RetroCore.CPU.S370.Tests
{
    /// <summary>
    /// Self-checking stand-alone test programs from the S370 media folder
    /// (Machines\S370\Downloads\hercules-tests, see SOURCE.txt there). Each is a raw storage
    /// image loaded at 0 and started from the PSW at 0, like an initial program load. Their
    /// expected values were written by the program authors: test material, not proof.
    /// </summary>
    /// <remarks>
    /// [Explicit] because the images live outside the repository; a missing image fails with a
    /// plain message.
    /// </remarks>
    [TestFixture]
    [Explicit("Needs the test images in the S370 media folder")]
    public class S370ReferenceProgramTests
    {
        /// <summary>Folder holding the images.</summary>
        private static readonly string Folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "OneDrive", "Documents", "RetroCore", "Machines", "S370", "Downloads", "hercules-tests");

        [Test]
        public void Float_program_ends_in_the_success_wait_with_the_expected_registers()
        {
            (S370Cpu cpu, byte[] mem) = Run("float.core");

            // The program ends with LPSW of a wait PSW whose address says how it ended:
            // 0 success, BADCC wrong condition code, BADBAD wrong result.
            Assert.That(cpu.Registers.WaitState, Is.True, "stop: " + cpu.LastStopReason);
            Assert.That(cpu.Registers.PC, Is.EqualTo(0u), "wait address 0 = success; 0BADCC / BADBAD = failure");
            Assert.That(mem[0x600] | mem[0x601], Is.EqualTo(0), "failure flags at 600");

            // Final floating-point registers listed in float.tst for the 370 run.
            Assert.That(cpu.Registers.GetFloating(0), Is.EqualTo(0x4CC0C0C181818241ul));
            Assert.That(cpu.Registers.GetFloating(2), Is.EqualTo(0xDA20000020000020ul));
            Assert.That(cpu.Registers.GetFloating(4), Is.EqualTo(0x4100123456789ABCul));
            Assert.That(cpu.Registers.GetFloating(6), Is.EqualTo(0x3F123456789ABC0Ful));
        }

        /// <summary>
        /// Every 370-mode program image in the folder that ends in a wait PSW whose address is
        /// 0 on success. Measured 2026-12-01 after storage keys were built: bc-ilc and skey370
        /// pass. fix-page stays red: it tests the Fix Page instruction (E502) of the
        /// optional MVS assists ("System/370 Assists for MVS", GA22-7079-1), which is not part of
        /// the base System/370 in GA22-7000-4 and is not built; on this CPU E502 is an
        /// operation exception and the program ends in its failure wait.
        /// </summary>
        /// <param name="name">Image file name.</param>
        /// <param name="storage">Main storage the program's .tst file asks for ("mainsize"; 64 KB when it names none).</param>
        [TestCase("bc-ilc.core", 2u * 1024 * 1024)]
        [TestCase("skey370.core", 3u * 1024 * 1024)]
        [TestCase("fix-page.core", S370TestFixture.DefaultStorage)]
        public void Program_ends_in_the_success_wait(string name, uint storage)
        {
            (S370Cpu cpu, byte[] mem) = Run(name, storage);
            Assert.That(cpu.Registers.WaitState, Is.True, "stop: " + cpu.LastStopReason);
            Assert.That(cpu.Registers.PC, Is.EqualTo(0u), "wait address 0 = success; anything else = the program's failure code");
            if (name == "bc-ilc.core")
            {
                // bc-ilc.tst: the ILC bits seen for 0, 2, 4 and 6 byte cases, and 0 at 90 (not a data-exception code).
                Assert.That(mem[0x300] | (mem[0x301] << 8) | (mem[0x302] << 16) | (mem[0x303] << 24), Is.EqualTo(0x00 | (0x40 << 8) | (0x80 << 16) | (0xC0 << 24)));
                Assert.That(mem[0x90] | mem[0x91] | mem[0x92] | mem[0x93], Is.EqualTo(0));
            }
        }

        /// <summary>Load an image at 0, take the PSW at 0, run until the CPU stops.</summary>
        /// <param name="name">Image file name.</param>
        /// <param name="storage">Main storage size in bytes.</param>
        /// <returns>The CPU and storage.</returns>
        private static (S370Cpu Cpu, byte[] Mem) Run(string name, uint storage = S370TestFixture.DefaultStorage)
        {
            string path = Path.Combine(Folder, name);
            Assert.That(File.Exists(path), Is.True, "Test image missing: " + path);
            byte[] image = File.ReadAllBytes(path);
            (S370Cpu cpu, byte[] mem) = S370TestFixture.Create(S370Model.System370, storage);
            S370TestFixture.Load(mem, 0, image);
            ulong psw = 0;
            for (int n = 0; n < 8; n++) psw = (psw << 8) | image[n];
            cpu.Registers.Psw = psw;
            for (int step = 0; step < 1_000_000 && cpu.StopMode == StopMode.NONE; step++) cpu.ExecuteOne();
            return (cpu, mem);
        }
    }
}
