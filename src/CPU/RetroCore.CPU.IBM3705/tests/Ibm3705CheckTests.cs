//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base;
using NUnit.Framework;

namespace RetroCore.CPU.IBM3705.Tests
{
    /// <summary>Program checks, CCU checks and storage protection (GC30-3004-6 pages 5-3, 5-4 and 5-9 to 5-11).</summary>
    [TestFixture]
    public sealed class Ibm3705CheckTests
    {
        private const int Nop = 0xA800;

        /// <summary>An invalid code at levels 2 to 5: suppressed, level 1 requested, the lagging address kept.</summary>
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        public void Invalid_code(int level)
        {
            Ibm3705TestFixture f = Create(level);
            f.Run(Nop);
            f.Run(0x0000);
            Assert.That(f.State.Requests7E, Is.EqualTo(Ibm3705Requests.InvalidOpL1));
            Assert.That(f.State.LaggingAddress, Is.EqualTo(0x1000u));
            Assert.That(f.State.Level, Is.EqualTo(1));
            Assert.That(f.State.General[GroupOf(level)], Is.EqualTo(0x1004u));
        }

        /// <summary>IN and OUT at level 5: suppressed, In/Out check, the lagging address kept.</summary>
        [TestCase(0x730C)]
        [TestCase(0x7304)]
        public void Privileged_at_level_five(int op)
        {
            Ibm3705TestFixture f = Create(5);
            f.Set(3, 0x12345);
            f.State.CrcData = 0xAA;
            f.Run(Nop);
            f.Run(op);
            Assert.That(f.State.Requests7E, Is.EqualTo(Ibm3705Requests.InOutCheckL1));
            Assert.That(f.State.General[27], Is.EqualTo(0x12345u));
            Assert.That(f.State.LaggingAddress, Is.EqualTo(0x1000u));
            Assert.That(f.State.CrcData, Is.EqualTo(0xAA));
        }

        /// <summary>An address nobody answers: zeros and the check; the lagging address is the instruction's own.</summary>
        [TestCase(0x38)]
        [TestCase(0x20)]
        [TestCase(0x3F)]
        [TestCase(0x40)]
        [TestCase(0x52)]
        [TestCase(0x6F)]
        public void Unassigned_external_register(int external)
        {
            int e = ((external & 0x70) << 8) | ((external & 0xF) << 4);
            Ibm3705TestFixture f = Create(4);
            f.Set(3, 0x12345);
            f.Run(Nop);
            f.Run(0x030C | e);
            Assert.That(f.State.General[19], Is.Zero);
            Assert.That(f.State.Requests7E, Is.EqualTo(Ibm3705Requests.InOutCheckL1));
            Assert.That(f.State.LaggingAddress, Is.EqualTo(0x1002u));
            f = Create(4);
            f.Run(0x0304 | e);
            Assert.That(f.State.Requests7E, Is.EqualTo(Ibm3705Requests.InOutCheckL1));
        }

        /// <summary>A fetch outside storage: no-op, the address is not updated.</summary>
        [Test]
        public void Fetch_outside_storage()
        {
            Ibm3705TestFixture f = Create(Ibm3705Model.Ibm3705I, 48 * 1024, 4);
            f.Cpu.ForceLevel(4, 0xC000);
            f.State.LaggingAddress = 0x777;
            f.Cpu.ExecuteOne();
            Assert.That(f.State.Requests7E, Is.EqualTo(Ibm3705Requests.AddressExceptionL1));
            Assert.That(f.State.General[16], Is.EqualTo(0xC000u));
            Assert.That(f.State.LaggingAddress, Is.EqualTo(0x777u));
        }

        /// <summary>The second halfword of an RA instruction outside storage.</summary>
        [Test]
        public void Second_halfword_outside_storage()
        {
            Ibm3705TestFixture f = Create(Ibm3705Model.Ibm3705I, 48 * 1024, 4);
            f.Cpu.ForceLevel(4, 0xBFFE);
            f.Load(0xBFFE, 0xBC20);
            f.State.General[20] = 5;
            f.Cpu.ExecuteOne();
            Assert.That(f.State.Requests7E, Is.EqualTo(Ibm3705Requests.AddressExceptionL1));
            Assert.That(f.State.General[20], Is.EqualTo(5u));
            Assert.That(f.State.General[16], Is.EqualTo(0xC000u));
        }

        /// <summary>Data outside storage: no register, no latch; the lagging address is the instruction.</summary>
        [TestCase(0x4301)]
        [TestCase(0x4302)]
        [TestCase(0x4B00)]
        [TestCase(0x4310)]
        public void Load_outside_storage(int op)
        {
            Ibm3705TestFixture f = Create(Ibm3705Model.Ibm3705I, 48 * 1024, 4);
            f.Set(4, 0xC000);
            f.Set(3, 0x1234);
            f.Cpu.Registers.FLAGS = 3;
            f.Run(op);
            Assert.That(f.State.Requests7E, Is.EqualTo(Ibm3705Requests.AddressExceptionL1));
            Assert.That(f.State.General[19], Is.EqualTo(0x1234u));
            Assert.That(f.State.Conditions[4], Is.EqualTo(3));
            Assert.That(f.State.LaggingAddress, Is.EqualTo(0x1000u));
        }

        /// <summary>Stores outside storage.</summary>
        [TestCase(0x4381)]
        [TestCase(0x4382)]
        [TestCase(0x4B80)]
        [TestCase(0x4330)]
        public void Store_outside_storage(int op)
        {
            Ibm3705TestFixture f = Create(Ibm3705Model.Ibm3705I, 48 * 1024, 4);
            f.Set(4, 0xC000);
            f.Run(op);
            Assert.That(f.State.Requests7E, Is.EqualTo(Ibm3705Requests.AddressExceptionL1));
        }

        /// <summary>A program check in level 1 is a CCU check: hard stop in check stop mode.</summary>
        [Test]
        public void Program_check_in_level_one_stops()
        {
            Ibm3705TestFixture f = Create(1);
            f.Run(0x0000);
            Assert.That(f.State.CheckRegister, Is.EqualTo(Ibm3705Requests.CheckProgramCheckInL1));
            Assert.That(f.Cpu.StopMode, Is.EqualTo(StopMode.STOP));
            Assert.That(f.Cpu.ExecuteOne(), Is.Zero);
        }

        /// <summary>After the program left check stop mode and the load, it is an automatic IPL; without read-only storage that stops loudly.</summary>
        [Test]
        public void Program_check_in_level_one_loads()
        {
            Ibm3705TestFixture f = Create(1);
            f.Out(0x79, 0x04C0);
            Assert.That(f.State.CheckStopMode, Is.False);
            Assert.That(f.State.Load, Is.False);
            Assert.That(() => f.Run(0x0000), Throws.TypeOf<NotSupportedException>());
            Assert.That(f.Cpu.StopMode, Is.EqualTo(StopMode.CRASHED));
        }

        /// <summary>With the check stop bypassed level 1 goes on; Input X'7D' and X'7E' show the check; Output X'77' resets both.</summary>
        [Test]
        public void Program_check_in_level_one_bypassed()
        {
            Ibm3705TestFixture f = Create(1);
            f.Out(0x79, 0x0408);
            f.Run(0x0000);
            Assert.That(f.In(0x7D), Is.EqualTo(0x1004u));
            Assert.That(f.In(0x7E) & Ibm3705Requests.InvalidOpL1, Is.EqualTo((uint)Ibm3705Requests.InvalidOpL1));
            f.Out(0x77, 0x4004);
            Assert.That(f.In(0x7D), Is.Zero);
            Assert.That(f.In(0x7E), Is.Zero);
        }

        /// <summary>An unassigned IN in level 1 is a no-op.</summary>
        [Test]
        public void Unassigned_input_in_level_one_is_a_no_op()
        {
            Ibm3705TestFixture f = Create(1);
            f.State.BypassCheckStop = true;
            f.Set(3, 0x12345);
            f.Run(0x330C);
            Assert.That(f.Reg(3), Is.EqualTo(0x12345u));
        }

        /// <summary>Stores of level 5: the keys equal, protect key 0 or storage key 7.</summary>
        [TestCase(3, 3, true)]
        [TestCase(3, 2, false)]
        [TestCase(0, 2, true)]
        [TestCase(3, 7, true)]
        [TestCase(7, 0, false)]
        public void Store_protection(int protectKey, int storageKey, bool stored)
        {
            Ibm3705TestFixture f = Protect(protectKey, storageKey);
            f.Set(4, 0x2800);
            f.Set(3, 0x1234);
            f.Run(0x4381);
            Assert.That(f.Half(0x2800), Is.EqualTo(stored ? 0x1234 : 0));
            Assert.That(f.State.Requests7E, Is.EqualTo(stored ? 0 : Ibm3705Requests.ProtectionCheckL1));
        }

        /// <summary>Every store of the instruction set is protected; loads are not.</summary>
        [TestCase(0x4381, true)]
        [TestCase(0x4382, true)]
        [TestCase(0x4B80, true)]
        [TestCase(0x4330, true)]
        [TestCase(0x4301, false)]
        [TestCase(0x4302, false)]
        [TestCase(0x4B00, false)]
        [TestCase(0x4310, false)]
        public void Which_instructions_are_protected(int op, bool check)
        {
            Ibm3705TestFixture f = Protect(3, 2);
            f.Set(4, 0x2800);
            f.Run(op);
            Assert.That(f.State.Requests7E, Is.EqualTo(check ? Ibm3705Requests.ProtectionCheckL1 : 0));
        }

        /// <summary>To execute, the keys must be equal, 7 and 0 included; the address is not updated.</summary>
        [TestCase(3, 3, true)]
        [TestCase(3, 7, false)]
        [TestCase(0, 2, false)]
        public void Fetch_protection(int protectKey, int storageKey, bool runs)
        {
            Ibm3705TestFixture f = Protect(protectKey, storageKey);
            f.Cpu.ForceLevel(5, 0x2800);
            f.Run(Nop);
            Assert.That(f.State.General[24], Is.EqualTo(runs ? 0x2802u : 0x2800u));
            Assert.That(f.State.Requests7E, Is.EqualTo(runs ? 0 : Ibm3705Requests.ProtectionCheckL1));
        }

        /// <summary>Levels 1 to 4 have key 0: they store anywhere and execute only in blocks with key 0.</summary>
        [Test]
        public void Level_four_has_key_zero()
        {
            Ibm3705TestFixture f = Protect(3, 2);
            f.Cpu.ForceLevel(4, 0x3000);
            f.Set(4, 0x2800);
            f.Set(3, 0x1234);
            f.Run(0x4381);
            Assert.That(f.Half(0x2800), Is.EqualTo(0x1234));
            f.Cpu.ForceLevel(4, 0x2800);
            f.Run(Nop);
            Assert.That(f.State.Requests7E, Is.EqualTo(Ibm3705Requests.ProtectionCheckL1));
        }

        /// <summary>Nothing is protected before the first Output X'73'.</summary>
        [Test]
        public void Protection_starts_with_the_first_key()
        {
            Ibm3705TestFixture f = Create(5);
            f.State.StorageKeys[2] = 5;
            f.Run(Nop);
            Assert.That(f.State.Requests7E, Is.Zero);
        }

        /// <summary>Output X'73' and Input X'73': block addresses of both kinds of model.</summary>
        [TestCase(Ibm3705Model.Ibm3705IIModelsEToH, 256, 0xFE1D, 127, 5)]
        [TestCase(Ibm3705Model.Ibm3705IIModelsEToH, 256, 0x0619, 3, 1)]
        [TestCase(Ibm3705Model.Ibm3705IIModelsJToL, 512, 0x1FFE, 255, 6)]
        [TestCase(Ibm3705Model.Ibm3705IIModelsJToL, 512, 0x007A, 3, 2)]
        public void Storage_keys_are_set_and_read(Ibm3705Model model, int storageK, int value, int block, int key)
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(model, (uint)storageK * 1024, 4);
            f.Out(0x73, (uint)value);
            Assert.That(f.State.ProtectionEnabled, Is.True);
            Assert.That(f.State.StorageKeys[block], Is.EqualTo(key));
            Assert.That(f.In(0x73), Is.EqualTo((uint)key));

            // The set bit off: only the address is taken.
            f.Out(0x73, (uint)(value & ~0xF));
            Assert.That(f.State.StorageKeys[block], Is.EqualTo(key));
            Assert.That(f.In(0x73), Is.EqualTo((uint)key));
        }

        /// <summary>Protect keys: user in byte 0 bits 4-6, on both kinds of model.</summary>
        [TestCase(Ibm3705Model.Ibm3705IIModelsEToH, 256)]
        [TestCase(Ibm3705Model.Ibm3705IIModelsJToL, 512)]
        public void Protect_keys_are_set_and_read(Ibm3705Model model, int storageK)
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(model, (uint)storageK * 1024, 4);
            for (int user = 0; user < 8; user++)
            {
                f.Out(0x73, (uint)((user << 9) | 8 | (7 - user)));
                Assert.That(f.State.ProtectKeys[user], Is.EqualTo(7 - user));
                Assert.That(f.In(0x73), Is.EqualTo((uint)(7 - user)));
            }
        }

        /// <summary>Cycle-steal errors go to the adapter, not to level 1.</summary>
        [Test]
        public void Cycle_steals()
        {
            Ibm3705TestFixture f = Create(Ibm3705Model.Ibm3705I, 48 * 1024, 4);
            f.State.ProtectionEnabled = true;
            f.State.ProtectKeys[1] = 3;
            f.State.StorageKeys[5] = 2;
            Assert.That(f.Cpu.CycleStealWrite(0x2800, 0x1234, 1), Is.EqualTo(Ibm3705CycleStealResult.ProtectionException));
            Assert.That(f.Cpu.CycleStealWrite(0x2801, 0x1234, -1), Is.EqualTo(Ibm3705CycleStealResult.Ok));
            Assert.That(f.Cpu.CycleStealRead(0x2800, out ushort value), Is.EqualTo(Ibm3705CycleStealResult.Ok));
            Assert.That(value, Is.EqualTo(0x1234));
            Assert.That(f.Cpu.CycleStealRead(0xC000, out value), Is.EqualTo(Ibm3705CycleStealResult.AddressException));
            Assert.That(f.Cpu.CycleStealWrite(0xC000, 1, 1), Is.EqualTo(Ibm3705CycleStealResult.AddressException));
            Assert.That(f.State.Requests7E, Is.Zero);
        }

        private static int GroupOf(int level) => level <= 2 ? 0 : (level - 2) * 8;

        private static Ibm3705TestFixture Create(int level)
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(level);
            f.Load(0x10, 0x0082);
            return f;
        }

        private static Ibm3705TestFixture Create(Ibm3705Model model, uint storage, int level) => Ibm3705TestFixture.Create(model, storage, level);

        /// <summary>At level 5 in block 2, which it may execute; block 5 (X'2800') has the storage key.</summary>
        private static Ibm3705TestFixture Protect(int protectKey, int storageKey)
        {
            Ibm3705TestFixture f = Create(5);
            f.State.ProtectionEnabled = true;
            f.State.ProtectKeys[0] = (byte)protectKey;
            f.State.StorageKeys[2] = (byte)protectKey;
            f.State.StorageKeys[5] = (byte)storageKey;
            return f;
        }
    }
}
