//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base;
using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.CPU.S370;

namespace RetroCore.Machines.S370.Tests
{
    /// <summary>The generic System/360 and System/370 machines: load an image, run to the wait.</summary>
    [TestFixture]
    public class S370MachineTests
    {
        /// <summary>
        /// A storage image: PSW at 0 pointing at 0x200; at 0x200 LA 1,5 / AR 1,1 / LPSW 0x210;
        /// at 0x210 a disabled wait PSW with address 0.
        /// </summary>
        /// <returns>The image.</returns>
        private static byte[] Image()
        {
            byte[] image = new byte[0x218];
            byte[] psw = { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x02, 0x00 };
            byte[] code = { 0x41, 0x10, 0x00, 0x05, 0x1A, 0x11, 0x82, 0x00, 0x02, 0x10 };
            byte[] wait = { 0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };
            psw.CopyTo(image, 0);
            code.CopyTo(image, 0x200);
            wait.CopyTo(image, 0x210);
            return image;
        }

        [Test]
        public void System370_loads_an_image_and_runs_to_the_wait()
        {
            System370Machine m = new System370Machine();
            Assert.That(((IProgramLoadable)m).LoadProgram(Image(), false), Is.True);
            Assert.That(m.S370.Registers.PC, Is.EqualTo(0x200u), "PSW taken from address 0");
            m.Run(100);
            Assert.That(m.S370.Registers.GetGeneral(1), Is.EqualTo(10u));
            Assert.That(m.S370.Registers.WaitState, Is.True);
            Assert.That((m.S370.StopMode & StopMode.WAIT) != 0, Is.True);
        }

        [Test]
        public void System360_runs_the_same_image()
        {
            System360Machine m = new System360Machine();
            Assert.That(((IProgramLoadable)m).LoadProgram(Image(), false), Is.True);
            m.Run(100);
            Assert.That(m.S370.Registers.GetGeneral(1), Is.EqualTo(10u));
            Assert.That(m.S370.Model.Model, Is.EqualTo(RetroCore.CPU.S370.S370Model.System360));
        }

        [Test]
        public void TryLoadFile_loads_a_core_image_and_refuses_other_types()
        {
            System370Machine m = new System370Machine();
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "s370-machine-test-" + System.Guid.NewGuid().ToString("N") + ".core");
            try
            {
                System.IO.File.WriteAllBytes(path, Image());
                Assert.That(m.TryLoadFile(path), Is.True);
                Assert.That(m.S370.Registers.PC, Is.EqualTo(0x200u));
                Assert.That(m.TryLoadFile(System.IO.Path.ChangeExtension(path, ".txt")), Is.False);
            }
            finally
            {
                System.IO.File.Delete(path);
            }
        }

        [Test]
        public void Too_small_an_image_is_refused()
        {
            System370Machine m = new System370Machine();
            Assert.That(((IProgramLoadable)m).LoadProgram(new byte[4], false), Is.False);
        }

        [Test]
        public void Storage_setting_limits_what_the_program_can_reach()
        {
            // 64 KB installed: L 1,X'10000' is outside storage, an addressing exception
            // (GA22-7000-4 "Addressing Exception").
            System370Machine m = new System370Machine();
            m.ConfigureFromArgs(new[] { "--storage=64" });
            Assert.That(m.S370.StorageSize, Is.EqualTo(65536u));

            // BC PSW at 0 with the instruction address 0x200; at 0x200 L 1,0(1): RX 58 11 0000.
            byte[] image = new byte[0x204];
            image[6] = 0x02;
            image[0x200] = 0x58;
            image[0x201] = 0x11;
            Assert.That(m.LoadProgram(image, false), Is.True);

            // Index register 1 = 0x10000: the operand starts just past the 64 KB installed.
            m.S370.Registers.SetGeneral(1, 0x10000);
            m.S370.ExecuteOne();
            Assert.That(m.S370.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Addressing));
        }

        [Test]
        public void Storage_setting_rejects_a_size_that_is_not_whole_blocks()
        {
            System370Machine m = new System370Machine();
            Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--storage=3" }));
        }

        [Test]
        public void Model_and_cpu_id_settings_reach_STIDP()
        {
            System370Machine m = new System370Machine();
            m.ConfigureFromArgs(new[] { "--model=3033", "--cpu-id=123456" });
            Assert.That(m.S370.Identity.ModelNumber, Is.EqualTo((ushort)0x3033));
            Assert.That(m.S370.Identity.IdentificationNumber, Is.EqualTo(123456u));
        }
    }
}
