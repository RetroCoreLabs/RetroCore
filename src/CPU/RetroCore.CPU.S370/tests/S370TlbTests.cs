//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.CPU.S370.Tests
{
    /// <summary>
    /// The translation-lookaside buffer (GA22-7000-4 pages 64-67): what clears it, what it must
    /// never hold, and that storage keys, the direct way to storage and
    /// <see cref="S370Cpu.ExecuteBatch"/> change no result.
    /// </summary>
    /// <remarks>
    /// The tables are those of <see cref="S370TranslationTests"/>: 4K pages, the segment table at
    /// real 0x1000, segment 0's page table at 0x1100; pages 0-3 map to themselves, page 5 to real
    /// page 7, page 6 is invalid.
    /// </remarks>
    [TestFixture]
    public sealed class S370TlbTests
    {
        /// <summary>EC PSW with translation on, instruction address 0x100.</summary>
        private const ulong TranslatedPsw = 0x0408000000000100ul;

        /// <summary>EC PSW without translation, instruction address 0x100.</summary>
        private const ulong RealPsw = 0x0008000000000100ul;

        /// <summary>The page-table entry of logical page 5.</summary>
        private const uint Page5 = 0x110A;

        private S370Cpu _cpu = null!;
        private byte[] _mem = null!;

        private S370Registers R => _cpu.Registers;

        [SetUp]
        public void SetUp()
        {
            (_cpu, _mem) = S370TestFixture.Create(S370Model.System370);
            R.SetControl(0, 0x00800000);
            R.SetControl(1, 0x00001000);
            Put32(0x1000, 0xF0001100);
            for (uint p = 0; p < 16; p++) Put16(0x1100 + (p * 2), 0x0008);
            for (uint p = 0; p < 4; p++) Put16(0x1100 + (p * 2), (ushort)(p << 4));
            Put16(Page5, 0x0070);
            Put32(0x5000, 0x55555555);
            Put32(0x7000, 0x77777777);
            Put32(0x9000, 0x99999999);
            R.SetGeneral(2, 0x5000);
            R.Psw = TranslatedPsw;
        }

        [Test]
        public void A_copy_is_kept_until_PTLB()
        {
            Assert.That(LoadPage5(), Is.EqualTo(0x77777777u));
            Put16(Page5, 0x0090);
            Assert.That(LoadPage5(), Is.EqualTo(0x77777777u), "the copy");
            Run(0xB2, 0x0D, 0x00, 0x00);
            Assert.That(LoadPage5(), Is.EqualTo(0x99999999u), "after PTLB");
        }

        [Test]
        public void An_entry_made_invalid_is_seen_after_PTLB()
        {
            LoadPage5();
            Put16(Page5, 0x0078);
            Run(0xB2, 0x0D, 0x00, 0x00);
            Run(0x58, 0x10, 0x20, 0x00);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.PageTranslation));
        }

        [Test]
        public void An_entry_made_valid_is_seen_at_once()
        {
            R.SetGeneral(2, 0x6000);
            Run(0x58, 0x10, 0x20, 0x00);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.PageTranslation));
            Put16(0x110C, 0x0090);
            R.Psw = TranslatedPsw;
            Assert.That(LoadPage5(), Is.EqualTo(0x99999999u));
        }

        [Test]
        public void SET_PREFIX_clears_it()
        {
            LoadPage5();
            Put16(Page5, 0x0090);
            Put32(0x200, 0);
            Run(0xB2, 0x10, 0x02, 0x00);
            Assert.That(LoadPage5(), Is.EqualTo(0x99999999u));
        }

        [Test]
        public void Prefixing_applies_to_real_addresses_used_before_SET_PREFIX()
        {
            R.Psw = RealPsw;
            Put32(0x300, 0x11111111);
            Put32(0x3300, 0x33333333);
            Run(0x58, 0x10, 0x03, 0x00);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x11111111u));
            Put32(0x200, 0x3000);
            S370TestFixture.Load(_mem, 0x3100, 0x58, 0x10, 0x03, 0x00);
            Run(0xB2, 0x10, 0x02, 0x00);
            S370TestFixture.Load(_mem, 0x3104, 0x58, 0x10, 0x03, 0x00);
            _cpu.ExecuteOne();
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x33333333u));
        }

        [Test]
        public void A_CPU_reset_clears_it()
        {
            LoadPage5();
            Put16(Page5, 0x0090);
            _cpu.CpuReset();
            R.Psw = TranslatedPsw;
            _cpu.Start();
            Assert.That(LoadPage5(), Is.EqualTo(0x99999999u));
        }

        [Test]
        public void A_new_segment_table_in_control_register_1_is_used_at_once()
        {
            LoadPage5();
            Put32(0x1400, 0xF0001500);
            for (uint p = 0; p < 4; p++) Put16(0x1500 + (p * 2), (ushort)(p << 4));
            Put16(0x150A, 0x0090);
            Put32(0x200, 0x00001400);
            Run(0xB7, 0x11, 0x02, 0x00);                  // LCTL 1,1,0x200
            Assert.That(LoadPage5(), Is.EqualTo(0x99999999u));
            Put32(0x200, 0x00001000);
            Run(0xB7, 0x11, 0x02, 0x00);
            Assert.That(LoadPage5(), Is.EqualTo(0x77777777u), "back in the first space");
        }

        [Test]
        public void A_new_page_size_in_control_register_0_is_used_at_once()
        {
            // 2K pages (CR0 bits 8-9 = 01): the same tables give entry n for 2K page n, and the
            // entry's address field is 13 bits (GA22-7000-4 page 60).
            LoadPage5();
            for (uint p = 0; p < 16; p++) Put16(0x1500 + (p * 2), (ushort)(p << 3));
            Put16(0x1514, 0x0090);                        // 2K page 10 (logical 0x5000) -> real 0x9000
            Put32(0x1000, 0xF0001500);
            Put32(0x200, 0x00400000);
            Run(0xB7, 0x00, 0x02, 0x00);                  // LCTL 0,0,0x200
            Assert.That(LoadPage5(), Is.EqualTo(0x99999999u));
        }

        [Test]
        public void Translation_switched_off_and_on_by_the_system_mask_takes_effect_at_once()
        {
            Assert.That(LoadPage5(), Is.EqualTo(0x77777777u));
            Run(0xAC, 0x00, 0x03, 0x00);                  // STNSM 0x300,0: translation off
            Assert.That(LoadPage5(), Is.EqualTo(0x55555555u));
            Run(0xAD, 0x04, 0x03, 0x00);                  // STOSM 0x300,4: translation on
            Assert.That(LoadPage5(), Is.EqualTo(0x77777777u));
        }

        [Test]
        public void The_system_mask_takes_effect_for_the_next_instruction_of_a_batch()
        {
            LoadPage5();
            S370TestFixture.Load(_mem, 0x100, 0xAC, 0x00, 0x03, 0x00, 0x58, 0x10, 0x20, 0x00, 0xAD, 0x04, 0x03, 0x00, 0x58, 0x30, 0x20, 0x00);
            R.PC = 0x100;
            Assert.That(_cpu.ExecuteBatch(4), Is.EqualTo(4));
            Assert.That((R.GetGeneral(1), R.GetGeneral(3)), Is.EqualTo((0x55555555u, 0x77777777u)));
        }

        [Test]
        public void LRA_translates_from_the_tables_not_the_buffer()
        {
            LoadPage5();
            Put16(Page5, 0x0090);
            Run(0xB1, 0x10, 0x20, 0x00);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x9000u));
        }

        [Test]
        public void Instructions_are_fetched_from_the_new_page_after_PTLB()
        {
            // Page 5 holds LA 3,7 and BCR 15,4 back to itself; its other frame holds LA 3,9.
            S370TestFixture.Load(_mem, 0x7000, 0x41, 0x30, 0x00, 0x07, 0x07, 0xF4);
            S370TestFixture.Load(_mem, 0x9000, 0x41, 0x30, 0x00, 0x09, 0x07, 0xF4);
            R.SetGeneral(4, 0x5000);
            Run(0x07, 0xF4);
            for (int n = 0; n < 3; n++) _cpu.ExecuteOne();
            Assert.That(R.GetGeneral(3), Is.EqualTo(7u));
            Put16(Page5, 0x0090);
            Run(0xB2, 0x0D, 0x00, 0x00);
            R.PC = (0x5000);
            for (int n = 0; n < 3; n++) _cpu.ExecuteOne();
            Assert.That(R.GetGeneral(3), Is.EqualTo(9u));
        }

        [Test]
        public void The_instruction_after_a_PTLB_in_the_same_page_comes_from_the_new_page()
        {
            // The PTLB is fetched through the copy of page 5's old entry; LA 3,7 follows it there,
            // LA 3,9 in the new frame.
            S370TestFixture.Load(_mem, 0x7000, 0x07, 0x00, 0x07, 0x00, 0xB2, 0x0D, 0x00, 0x00, 0x41, 0x30, 0x00, 0x07);
            S370TestFixture.Load(_mem, 0x9000, 0x07, 0x00, 0x07, 0x00, 0x07, 0x00, 0x07, 0x00, 0x41, 0x30, 0x00, 0x09);
            R.PC = 0x5000;
            _cpu.ExecuteOne();
            Put16(Page5, 0x0090);
            for (int n = 0; n < 3; n++) _cpu.ExecuteOne();
            Assert.That((R.PC, R.GetGeneral(3)), Is.EqualTo((0x500Cu, 9u)));
        }

        [Test]
        public void A_key_changed_by_SSK_protects_the_next_store()
        {
            R.Psw = TranslatedPsw | 0x0010000000000000ul;  // protection key 1, supervisor state
            for (uint a = 0; a < 0x10000; a += 2048) _cpu.StorageKeys.Set((int)(a >> 11), 0x08);
            Run(0x50, 0x10, 0x20, 0x00);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.None));
            R.SetGeneral(5, 0x20);
            R.SetGeneral(6, 0x7000);
            Run(0x08, 0x56);                              // SSK 5,6
            Run(0x50, 0x10, 0x20, 0x00);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Protection));
        }

        [Test]
        public void A_fetch_protected_key_stops_the_fetch_of_the_next_instruction()
        {
            R.Psw = TranslatedPsw | 0x0010000000000000ul;
            for (uint a = 0; a < 0x10000; a += 2048) _cpu.StorageKeys.Set((int)(a >> 11), 0x08);
            R.SetGeneral(5, 0x28);
            R.SetGeneral(6, 0);
            Run(0x08, 0x56);
            _cpu.ExecuteOne();
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Protection));
        }

        [Test]
        public void Reference_and_change_are_recorded_again_after_RRB_and_SSK()
        {
            LoadPage5();
            R.SetGeneral(6, 0x7000);
            Run(0xB2, 0x13, 0x60, 0x00);                  // RRB 0(6)
            Assert.That(_cpu.StorageKeys.Get(0x7000 >> 11) & 0x02, Is.EqualTo(0));
            LoadPage5();
            Assert.That(_cpu.StorageKeys.Get(0x7000 >> 11) & 0x03, Is.EqualTo(0x02), "fetched");
            R.SetGeneral(5, 0);
            Run(0x08, 0x56);
            Run(0x50, 0x10, 0x20, 0x00);
            Assert.That(_cpu.StorageKeys.Get(0x7000 >> 11) & 0x03, Is.EqualTo(0x03), "stored");
        }

        [Test]
        public void Less_storage_is_seen_at_once()
        {
            R.Psw = RealPsw;
            R.SetGeneral(2, 0x9000);
            Assert.That(LoadPage5(), Is.EqualTo(0x99999999u));
            _cpu.ConfigureStorage(0x8000);
            Run(0x58, 0x10, 0x20, 0x00);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Addressing));
        }

        [Test]
        public void A_watcher_of_the_bus_sees_every_access_and_the_results_stay()
        {
            Assert.That(LoadPage5(), Is.EqualTo(0x77777777u));
            int seen = 0;
            _cpu.Bus.MemoryAccessed += (address, space, value, isWrite, deviceName, accessType) =>
            {
                if (address >= 0x7000 && address < 0x7004) seen++;
            };
            Assert.That(LoadPage5(), Is.EqualTo(0x77777777u));
            Assert.That(seen, Is.GreaterThan(0));
        }

        [Test]
        public void A_move_onto_the_next_byte_spreads_it_through_the_field()
        {
            // MVC 1(255,2),0(2) (page 133: one byte at a time).
            _mem[0x7000] = 0xC1;
            Run(0xD2, 0xFE, 0x20, 0x01, 0x20, 0x00);
            for (int n = 0; n < 256; n++) Assert.That(_mem[0x7000 + n], Is.EqualTo(0xC1), n.ToString());
        }

        [Test]
        public void A_batch_runs_what_single_steps_run()
        {
            byte[] loop = { 0x5A, 0x10, 0x20, 0x00, 0x50, 0x10, 0x20, 0x04, 0x06, 0x30, 0x47, 0xF0, 0x01, 0x00 };
            S370TestFixture.Load(_mem, 0x100, loop);
            (S370Cpu other, byte[] memory) = S370TestFixture.Create(S370Model.System370);
            Array.Copy(_mem, memory, _mem.Length);
            other.Registers.SetControl(0, 0x00800000);
            other.Registers.SetControl(1, 0x00001000);
            other.Registers.SetGeneral(2, 0x5000);
            other.Registers.Psw = TranslatedPsw;
            for (int n = 0; n < 100; n++) _cpu.ExecuteOne();
            Assert.That(other.ExecuteBatch(100), Is.EqualTo(100));
            Assert.That(memory, Is.EqualTo(_mem));
            Assert.That(other.Registers.Psw, Is.EqualTo(R.Psw));
            for (int n = 0; n < 16; n++) Assert.That(other.Registers.GetGeneral(n), Is.EqualTo(R.GetGeneral(n)), n.ToString());
        }

        [Test]
        public void A_control_register_loaded_in_a_batch_counts_for_the_next_instruction()
        {
            LoadPage5();
            Put32(0x1400, 0xF0001500);
            for (uint p = 0; p < 4; p++) Put16(0x1500 + (p * 2), (ushort)(p << 4));
            Put16(0x150A, 0x0090);
            Put32(0x200, 0x00001400);
            S370TestFixture.Load(_mem, 0x100, 0xB7, 0x11, 0x02, 0x00, 0x58, 0x10, 0x20, 0x00);
            R.PC = 0x100;
            Assert.That(_cpu.ExecuteBatch(2), Is.EqualTo(2));
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x99999999u));
        }

        [Test]
        public void A_batch_ends_at_an_enabled_wait()
        {
            _cpu.Channels = new S370HotPathPerfTests.QuietChannels();
            Put32(0x200, 0x030A0000);                     // EC, I/O and external enabled, wait
            Put32(0x204, 0);
            S370TestFixture.Load(_mem, 0x100, 0x82, 0x00, 0x02, 0x00);
            int done = _cpu.ExecuteBatch(64);
            Assert.That(_cpu.TakeIdleWait(), Is.True);
            Assert.That(done, Is.EqualTo(2));
        }

        /// <summary>L 1,0(2) at 0x100.</summary>
        /// <returns>The word.</returns>
        private uint LoadPage5()
        {
            Run(0x58, 0x10, 0x20, 0x00);
            return R.GetGeneral(1);
        }

        private void Run(params byte[] code)
        {
            R.PC = (0x100);
            S370TestFixture.Load(_mem, 0x100, code);
            _cpu.ExecuteOne();
        }

        private void Put32(uint a, uint v)
        {
            Put16(a, (ushort)(v >> 16));
            Put16(a + 2, (ushort)v);
        }

        private void Put16(uint a, ushort v)
        {
            _mem[a] = (byte)(v >> 8);
            _mem[a + 1] = (byte)v;
        }
    }
}
