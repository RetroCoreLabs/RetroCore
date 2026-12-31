//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.CPU.IBM3705;
using static RetroCore.Devices.S370.Comm3705.Tests.Comm3705TestRig;

namespace RetroCore.Devices.S370.Comm3705.Tests
{
    /// <summary>The type 2 channel adapter through the real channel (GC30-3004-6 chapter 10 and pages B-26 to B-35).</summary>
    [TestFixture]
    public sealed class Type2ChannelAdapterTests
    {
        private const byte Write = 0x01;
        private const byte Read = 0x02;
        private const byte NoOp = 0x03;
        private const byte Sense = 0x04;
        private const byte WriteBreak = 0x09;

        // ------------------------------------------------------------------ initial status

        [Test]
        public void No_op_is_channel_end_and_device_end_at_once()
        {
            Comm3705TestRig rig = Parked();
            Assert.That(rig.Start(NoOp), Is.EqualTo(1));
            Assert.That(rig.CswUnit, Is.EqualTo(CE | DE));
            Assert.That(rig.Level3, Is.False);
            rig.Request();
            Assert.That(rig.Input(0x5C), Is.EqualTo(0x1000));
        }

        [TestCase(Write, 0x1000)]
        [TestCase(WriteBreak, 0x1000)]
        [TestCase(Read, 0x2000)]
        public void Data_command_without_its_valid_latch_is_unit_exception(int command, int otherValid)
        {
            Comm3705TestRig rig = Parked();
            rig.Request();
            rig.Output(0x55, otherValid);
            rig.ResetLevel3();
            Assert.That(rig.Start((byte)command), Is.EqualTo(1));
            Assert.That(rig.CswUnit, Is.EqualTo(UE));
            Assert.That(rig.Adapter.Active, Is.False);
        }

        [Test]
        public void Nonstandard_command_is_rejected_unless_enabled()
        {
            Comm3705TestRig rig = Parked();
            Assert.That(rig.Start(0x31), Is.EqualTo(1));
            Assert.That(rig.CswUnit, Is.EqualTo(UC));
            Assert.That(rig.Start(Sense, 0x400), Is.Zero);
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE | DE));
            Assert.That(rig.Memory[0x400], Is.EqualTo(0x80));

            rig.Request();
            rig.Output(0x56, 0x0001);
            rig.ResetLevel3();
            Assert.That(rig.Start(0x31), Is.EqualTo(1));
            Assert.That(rig.CswUnit, Is.EqualTo(CE));
            Assert.That(rig.Level3, Is.True);
            Assert.That(rig.Adapter.Active, Is.True);
            Assert.That(rig.Input(0x5C), Is.EqualTo(0x0008));
            Assert.That(rig.Input(0x5A) >> 8, Is.EqualTo(0x31));
            Assert.That(rig.Input(0x53) >> 8, Is.Zero, "an accepted command resets the sense byte");
            rig.Output(0x54, 0x0400);
            rig.ResetLevel3();
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(DE));
            Assert.That(rig.Adapter.Active, Is.False);
            rig.Request();
            Assert.That(rig.Input(0x5C), Is.Zero, "the reset of level 3 resets the nonstandard command bit");

            rig.Output(0x56, 0x0002);
            rig.ResetLevel3();
            Assert.That(rig.Start(0x31), Is.EqualTo(1));
            Assert.That(rig.CswUnit, Is.EqualTo(UC));
        }

        [Test]
        public void Not_initialized_refuses_data_commands_and_shows_in_sense()
        {
            Comm3705TestRig rig = new Comm3705TestRig(Image(0x10, 0x0082, 0xA803));
            rig.Tick(1_000_000);
            Assert.That(rig.Controller.Cpu.IplPhase, Is.EqualTo(3));
            Assert.That(rig.Start(Write), Is.EqualTo(1));
            Assert.That(rig.CswUnit, Is.EqualTo(UC | UE));
            Assert.That(rig.Start(Sense, 0x400), Is.Zero);
            rig.Interruption();
            Assert.That(rig.Memory[0x400], Is.EqualTo(0x02));
            Assert.That(rig.Start(NoOp), Is.EqualTo(1));
            Assert.That(rig.CswUnit, Is.EqualTo(CE | DE));
        }

        [Test]
        public void A_level_three_request_makes_it_busy_and_owes_device_end()
        {
            Comm3705TestRig rig = Parked();
            rig.Request();
            Assert.That(rig.Start(NoOp), Is.EqualTo(1));
            Assert.That(rig.CswUnit, Is.EqualTo(0x10));
            Assert.That(rig.NoInterruption(), Is.True);
            rig.ResetLevel3();
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(DE));
            Assert.That(rig.Start(NoOp), Is.EqualTo(1));
            Assert.That(rig.CswUnit, Is.EqualTo(CE | DE));
        }

        // ------------------------------------------------------------------ data

        [TestCase(0x2000, 6, new byte[] { 1, 2, 3, 4, 5, 6 })]
        [TestCase(0x2001, 4, new byte[] { 0xEE, 1, 2, 3, 4, 0xEE })]
        [TestCase(0x2000, 5, new byte[] { 1, 2, 3, 4, 5, 0xEE })]
        public void Write_moves_bytes_to_the_control_words_address(int address, int count, byte[] expected)
        {
            Comm3705TestRig rig = Parked();
            rig.Controller.Storage.AsSpan(0x2000, 8).Fill(0xEE);
            for (int i = 0; i < count; i++) rig.Memory[0x400 + i] = (byte)(i + 1);
            rig.SetControlWords(true, Word(2, false, false, count, (uint)address));
            Assert.That(rig.Start(Write, 0x400, 0, (ushort)count), Is.Zero);
            Assert.That(rig.Adapter.Active, Is.True);
            ulong csw = rig.Interruption();
            Assert.That(Unit(csw), Is.EqualTo(CE), "device end is the program's");
            Assert.That(Residual(csw), Is.Zero);
            Assert.That(rig.Level3, Is.True);
            Assert.That(rig.Controller.Storage.AsSpan(0x2000, expected.Length).ToArray(), Is.EqualTo(expected));
            Assert.That(rig.Input(0x55) & 0x3F7F, Is.EqualTo(0x0101), "active, CA-1, no valid latch");
            Assert.That(rig.Input(0x52), Is.Zero);
            Assert.That(rig.Input(0x59), Is.EqualTo(address + count));
            Assert.That(rig.Input(0x50), Is.EqualTo(0x804));
            Assert.That(rig.Input(0x5C), Is.EqualTo(0x4020));
            Assert.That(rig.NoInterruption(), Is.True);
            rig.Output(0x54, 0x0400);
            Assert.That(rig.NoInterruption(), Is.True, "not before level 3 is reset");
            rig.ResetLevel3();
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(DE));
            Assert.That(rig.Adapter.Active, Is.False);
            Assert.That(rig.Level3, Is.False);
        }

        [TestCase(0x2000u, 5)]
        [TestCase(0x2001u, 4)]
        public void Read_moves_bytes_from_the_control_words_address(uint address, int count)
        {
            Comm3705TestRig rig = Parked();
            for (int i = 0; i < 8; i++) rig.Controller.Storage[0x2000 + i] = (byte)(0x10 + i);
            rig.SetControlWords(false, Word(0, false, false, count, address));
            Assert.That(rig.Start(Read, 0x400, 0, (ushort)count), Is.Zero);
            Assert.That(rig.Adapter.Active, Is.True);
            ulong csw = rig.Interruption();
            Assert.That(Unit(csw), Is.EqualTo(CE));
            for (int i = 0; i < count; i++) Assert.That(rig.Memory[0x400 + i], Is.EqualTo(0x10 + (address & 1) + i));
            Assert.That(rig.Memory[0x400 + count], Is.Zero);
            Assert.That(rig.Input(0x55) & 0x0004, Is.EqualTo(0x0004), "read remember");
            rig.Output(0x54, 0x0500);
            rig.ResetLevel3();
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(DE | UE));
            rig.Request();
            Assert.That(rig.Input(0x55) & 0x0004, Is.Zero);
        }

        [Test]
        public void A_halfword_takes_the_channels_time()
        {
            Comm3705TestRig rig = Parked();
            rig.SetControlWords(false, Word(0, false, false, 200, 0x2000));
            rig.Start(Read, 0x400, 0, 200);
            long start = rig.Now;
            rig.Interruption();

            // The control word and 99 halfwords, 7246 ns each, before the hundredth.
            Assert.That(rig.Now - start, Is.InRange(100 * 7246L, (100 * 7246L) + 30_000));
        }

        [Test]
        public void Control_words_chain_and_transfer_in_channel()
        {
            Comm3705TestRig rig = Parked();
            rig.Controller.Storage[0x2000] = 0xA1;
            rig.Controller.Storage[0x2101] = 0xA2;
            rig.Controller.Storage[0x2200] = 0xA3;
            Put(rig.Controller.Storage, 0x900, 0x1004, 0x2101);
            uint last = Word(0, false, false, 1, 0x2200);
            Put(rig.Controller.Storage, 0x904, (int)(last >> 16), (int)(last & 0xFFFF));
            rig.SetControlWords(false, Word(0, false, true, 1, 0x2000), Word(3, true, true, 77, 0x900));
            Assert.That(rig.Start(Read, 0x400, 0, 3), Is.Zero);
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE));
            Assert.That(rig.Memory.AsSpan(0x400, 3).ToArray(), Is.EqualTo(new byte[] { 0xA1, 0xA2, 0xA3 }));
            Assert.That(rig.Input(0x51), Is.EqualTo(0x908));
            Assert.That(rig.Input(0x55) & 0x1000, Is.Zero);
        }

        [Test]
        public void Out_stop_with_chain_ends_with_device_end_and_no_level_three()
        {
            Comm3705TestRig rig = Parked();
            rig.SetControlWords(false, Word(1, false, true, 2, 0x2000), Word(1, false, false, 2, 0x2002));
            Assert.That(rig.Start(Read, 0x400, Sli, 2), Is.Zero);
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE | DE));
            Assert.That(rig.Level3, Is.False);
            Assert.That(rig.Adapter.Active, Is.False);

            // The register is still valid; the second one has no chain flag: channel end, level 3.
            Assert.That(rig.Start(Read, 0x400, Sli, 2), Is.Zero);
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE));
            Assert.That(rig.Level3, Is.True);
        }

        [Test]
        public void Out_stop_lets_a_command_chain_go_on()
        {
            Comm3705TestRig rig = Parked();
            rig.Controller.Storage[0x2000] = 0xB1;
            rig.Controller.Storage[0x2002] = 0xB2;
            rig.SetControlWords(false, Word(1, false, true, 2, 0x2000), Word(1, false, true, 2, 0x2002));
            rig.Ccw(0x100, Read, 0x400, ChainCommand, 2);
            rig.Ccw(0x108, Read, 0x402, 0, 2);
            Assert.That(rig.Sio(), Is.Zero);

            // The program's level 3 waits while a chain goes on.
            rig.Output(0x57, 0x0088);
            for (int i = 0; i < 50 && rig.Memory[0x402] == 0; i++)
            {
                rig.Tick(500);
                if (rig.Memory[0x402] == 0) Assert.That(rig.Level3, Is.False);
            }

            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE | DE));
            Assert.That(rig.Memory[0x400], Is.EqualTo(0xB1));
            Assert.That(rig.Memory[0x402], Is.EqualTo(0xB2));
            Assert.That(rig.Level3, Is.True);
        }

        [Test]
        public void A_command_chain_waits_for_the_programs_device_end()
        {
            Comm3705TestRig rig = Parked();
            rig.Memory[0x400] = 0x77;
            rig.SetControlWords(true, Word(2, false, false, 1, 0x2000), Word(2, false, false, 1, 0x2002));
            rig.Ccw(0x100, WriteBreak, 0x400, ChainCommand, 1);
            rig.Ccw(0x108, Write, 0x401, 0, 1);
            Assert.That(rig.Sio(), Is.Zero);
            rig.Ticks(20);

            Assert.That(rig.Level3, Is.True);
            Assert.That(rig.Controller.Storage[0x2000], Is.EqualTo(0x77));
            Assert.That(rig.Input(0x55) & 0x00E0, Is.EqualTo(0x00C0), "chaining, write break remember");
            rig.Output(0x55, 0x2000);
            rig.Output(0x54, 0x0400);
            rig.ResetLevel3();
            rig.Output(0x57, 0x0088);
            rig.Tick();
            Assert.That(rig.Level3, Is.False, "the program's level 3 waits while a chain goes on");
            rig.Ticks(20);
            Assert.That(rig.Level3, Is.True, "the second command's channel end");
            Assert.That(rig.Input(0x5C) & 0xFF00, Is.EqualTo(0x4000));
            Assert.That(rig.Input(0x55) & 0x0040, Is.Zero);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Zero_count_override_holds_the_transfer_until_level_three_is_reset(bool chain)
        {
            Comm3705TestRig rig = Parked();
            rig.Controller.Storage[0x2000] = 0xC1;
            rig.Controller.Storage[0x2100] = 0xC2;
            rig.SetControlWords(false, Word(0, true, chain, 1, 0x2000), Word(0, false, false, 1, 0x2100));
            Assert.That(rig.Start(Read, 0x400, 0, 2), Is.Zero);
            rig.Ticks(20);
            Assert.That(rig.Level3, Is.True);
            Assert.That(rig.Channels.TryTakeInterruption(0xFFFFFFFFu, out _, out _), Is.False, "no status");
            Assert.That(rig.Input(0x55) & 0x5000, Is.EqualTo(chain ? 0x5000 : 0x4000));
            Assert.That(rig.Memory[0x401], Is.Zero);
            if (!chain) rig.Output(0x55, 0x1000);
            rig.ResetLevel3();
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE));
            Assert.That(rig.Memory[0x400], Is.EqualTo(0xC1));
            Assert.That(rig.Memory[0x401], Is.EqualTo(0xC2));
            Assert.That(rig.Input(0x55) & 0x4000, Is.Zero, "channel end resets the latch");
        }

        [Test]
        public void Channel_stop_ends_a_read_with_channel_end()
        {
            Comm3705TestRig rig = Parked();
            rig.SetControlWords(false, Word(0, false, false, 100, 0x2000));
            Assert.That(rig.Start(Read, 0x400, Sli, 3), Is.Zero);
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE));
            Assert.That(rig.Input(0x55) & 0x0020, Is.EqualTo(0x0020));
            Assert.That(rig.Input(0x52), Is.EqualTo(97));
            rig.Output(0x54, 0x0400);
            rig.ResetLevel3();
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(DE));
            rig.Tick();
            Assert.That(rig.Level3, Is.True, "the cause was not reset");
            rig.ResetLevel3(0x0002);
            rig.Tick();
            Assert.That(rig.Level3, Is.False);
        }

        [Test]
        public void Halt_ends_the_transfer_with_channel_end()
        {
            Comm3705TestRig rig = Parked();
            rig.SetControlWords(false, Word(0, true, false, 2, 0x2000));
            Assert.That(rig.Start(Read, 0x400, Sli, 10), Is.Zero);
            rig.Ticks(10);
            rig.ResetLevel3();
            rig.Ticks(10);
            rig.Channels.HaltIo(Address, false);
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE));
            Assert.That(rig.Level3, Is.True);
            Assert.That(rig.Input(0x55) & 0x0020, Is.EqualTo(0x0020));
        }

        [Test]
        public void Halt_of_a_free_adapter_asks_for_level_three()
        {
            Comm3705TestRig rig = Parked();
            rig.Channels.HaltIo(Address, false);
            Assert.That(rig.Level3, Is.True);
            Assert.That(rig.Input(0x55) & 0x0020, Is.EqualTo(0x0020));
        }

        // ------------------------------------------------------------------ errors

        [TestCase(0x80080900u, 0x4000, Description = "In under a Read")]
        [TestCase(0x00002000u, 0x4000, Description = "count zero")]
        [TestCase(0xD0010000u, 0x8000, Description = "TIC above 64K")]
        [TestCase(0x000BFFF0u, 0x2000, Description = "data outside storage")]
        public void Errors_give_level_one_and_unit_check(uint word, int check)
        {
            Comm3705TestRig rig = Parked();
            rig.SetControlWords(false, word);
            Assert.That(rig.Start(Read, 0x400, Sli, 10), Is.Zero);
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE | DE | UC));
            Assert.That(rig.Level1, Is.True);
            Assert.That(rig.Level3, Is.False);
            Assert.That(rig.Input(0x56), Is.EqualTo(check));
            rig.Output(0x57, 0x0028);
            Assert.That(rig.Level1, Is.False);
            Assert.That(rig.Start(Sense, 0x400), Is.Zero);
            rig.Interruption();
            Assert.That(rig.Memory[0x400], Is.EqualTo(0x40));
            rig.Request();
            Assert.That(rig.Input(0x56), Is.Zero);
        }

        [Test]
        public void Chaining_past_64K_is_an_invalid_address()
        {
            Comm3705TestRig rig = Parked();
            Put(rig.Controller.Storage, 0xFFFC, 0x1004, 0x2000);
            rig.Request();
            rig.Output(0x51, 0xFFFC);
            rig.Output(0x55, 0x1000);
            rig.ResetLevel3();
            Assert.That(rig.Start(Read, 0x400, Sli, 10), Is.Zero);
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE | DE | UC));
            Assert.That(rig.Input(0x56), Is.EqualTo(0x8000));
        }

        [Test]
        public void A_protected_address_is_a_cycle_steal_check()
        {
            Comm3705TestRig rig = Parked();
            rig.SetControlWords(true, Word(2, false, false, 2, 0x2000));
            rig.Controller.Cpu.Registers.State.ProtectionEnabled = true;
            rig.Controller.Cpu.Registers.State.ProtectKeys[1] = 3;
            rig.Controller.Cpu.Registers.State.StorageKeys[4] = 2;
            Assert.That(rig.Start(Write, 0x400, Sli, 2), Is.Zero);
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE | DE | UC));
            Assert.That(rig.Input(0x56), Is.EqualTo(0x2000));
        }

        [Test]
        public void Program_abort_ends_with_the_abort_sense_bit_and_then_level_three()
        {
            Comm3705TestRig rig = Parked();
            rig.SetControlWords(false, Word(0, false, false, 100, 0x2000));
            Assert.That(rig.Start(Read, 0x400, Sli, 100), Is.Zero);
            rig.Ticks(3);
            rig.Output(0x57, 0x0048);
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE | DE | UC));
            Assert.That(rig.Level3, Is.True);
            Assert.That(rig.Input(0x55) & 0x0400, Is.EqualTo(0x0400));
            rig.ResetLevel3();
            Assert.That(rig.Start(Sense, 0x400), Is.Zero);
            rig.Interruption();
            Assert.That(rig.Memory[0x400], Is.EqualTo(0x01));
        }

        [Test]
        public void A_tic_without_chain_stops_the_controller_loudly()
        {
            Comm3705TestRig rig = Parked();
            rig.SetControlWords(false, Word(3, false, false, 0, 0x900));
            Assert.That(rig.Start(Read, 0x400, Sli, 10), Is.Zero);
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE | DE | UC), "hard stop during a transfer");
            Assert.That(rig.Controller.LastProblem, Does.Contain("TIC"));
            Assert.That(rig.Start(NoOp), Is.EqualTo(3), "off the interface");
        }

        // ------------------------------------------------------------------ registers

        [Test]
        public void Registers_are_not_recognized_without_a_request()
        {
            Comm3705TestRig rig = Parked();
            Assert.That(rig.Adapter.TryInput(0x55, out _), Is.False);
            Assert.That(rig.Adapter.TryOutput(0x50, 0x1234), Is.True, "selected: ignored");
            rig.Request();
            Assert.That(rig.Input(0x50), Is.Zero);
            rig.Output(0x50, 0x1234);
            Assert.That(rig.Input(0x50), Is.EqualTo(0x1234));
            Assert.That(rig.Input(0x57), Is.Zero);
            Assert.That(rig.Input(0x58), Is.EqualTo(0x0008));
            rig.Output(0x57, 0x0000);
            Assert.That(rig.Adapter.TryInput(0x55, out _), Is.False, "CA-2 is not installed");
            Assert.That(rig.Adapter.TryOutput(0x50, 1), Is.False);
            Assert.That(rig.Adapter.TryInput(0x60, out _), Is.False);
        }

        /// <summary>
        /// A look needs no request, does not stop the machine in diagnosis, and gives what the program's Input gives.
        /// </summary>
        [Test]
        public void A_look_works_without_a_request_and_in_diagnosis()
        {
            Comm3705TestRig rig = Parked();
            Assert.That(rig.Adapter.TryInput(0x55, out _), Is.False);
            Assert.That(rig.Adapter.PeekIndirectRegister16(0, 0x55) & 1, Is.EqualTo(1), "adapter 1 is there");
            rig.Output(0x57, 0x0009);
            for (int register = 0x50; register <= 0x5C; register++) rig.Adapter.PeekIndirectRegister16(0, register);
            Assert.That(rig.Controller.LastProblem, Is.Empty);
            for (int register = 0x50; register <= 0x5C; register++)
            {
                if (register is 0x58 or 0x5B) continue;
                Assert.That(rig.Adapter.PeekIndirectRegister16(0, register), Is.EqualTo(rig.Input(register)), "X'" + register.ToString("X") + "'");
            }
        }

        [Test]
        public void Program_attention_is_presented_when_level_three_is_reset()
        {
            Comm3705TestRig rig = Parked();
            rig.Request();
            rig.Output(0x55, 0x0200);
            Assert.That(rig.NoInterruption(), Is.True);
            Assert.That(rig.Input(0x55) & 0x0200, Is.EqualTo(0x0200));
            rig.ResetLevel3();
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(0x80));
            rig.Request();
            Assert.That(rig.Input(0x55) & 0x0200, Is.Zero);
        }

        [Test]
        public void Output_57_presents_an_asynchronous_device_end()
        {
            Comm3705TestRig rig = Parked();
            rig.Output(0x57, 0x1808);
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(DE), "unit check only in phase 3");
        }

        [Test]
        public void Sense_unit_exception_latch()
        {
            Comm3705TestRig rig = Parked();
            rig.Output(0x57, 0x8008);
            Assert.That(rig.Start(Sense, 0x400), Is.Zero);
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE | DE | UE));
        }

        [Test]
        public void Status_and_sense_outputs_are_ignored_when_inactive()
        {
            Comm3705TestRig rig = Parked();
            rig.Request();
            rig.Output(0x54, 0xFF00);
            rig.Output(0x53, 0xFF00);
            Assert.That(rig.Input(0x54), Is.Zero);
            Assert.That(rig.Input(0x53), Is.Zero);
        }

        [Test]
        public void Command_reject_by_the_program_gives_unit_check_with_device_end()
        {
            Comm3705TestRig rig = Parked();
            rig.Request();
            rig.Output(0x56, 0x0001);
            rig.ResetLevel3();
            rig.Start(0x51);
            rig.Output(0x53, 0x8000);
            Assert.That(rig.Input(0x54), Is.EqualTo(0x0200));
            rig.Output(0x54, 0x0400);
            rig.ResetLevel3();
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(DE | UC));
        }

        [Test]
        public void System_reset_drops_the_command_and_asks_for_level_three()
        {
            Comm3705TestRig rig = Parked();
            rig.SetControlWords(false, Word(0, false, false, 100, 0x2000));
            Assert.That(rig.Start(Read, 0x400, Sli, 100), Is.Zero);
            rig.Ticks(3);
            rig.Channels.IoSystemReset();
            Assert.That(rig.Adapter.Active, Is.False);
            Assert.That(rig.Level3, Is.True);
            Assert.That(rig.Input(0x55) & 0x0110, Is.EqualTo(0x0010));
            rig.ResetLevel3(0x0004);
            Assert.That(rig.Level3, Is.False);
            Assert.That(rig.NoInterruption(), Is.True);
        }

        [Test]
        public void Wrap_mode_takes_it_off_the_interface()
        {
            Comm3705TestRig rig = Parked();
            rig.Output(0x57, 0x0009);
            Assert.That(rig.Start(NoOp), Is.EqualTo(3));
            Assert.That(rig.Input(0x55) & 0x8000, Is.EqualTo(0x8000));
            rig.Output(0x57, 0x0008);
            Assert.That(rig.Start(NoOp), Is.EqualTo(1));
            Assert.That(rig.Adapter.NotInitialized, Is.True);
            rig.Adapter.ResetNotInitialized();
            Assert.That(rig.Adapter.NotInitialized, Is.False);
        }

        [Test]
        public void Wrap_tags_are_loud()
        {
            Comm3705TestRig rig = Parked();
            rig.Output(0x57, 0x0009);
            Assert.That(() => rig.Output(0x5B, 0x8000), Throws.TypeOf<NotSupportedException>());
            Assert.That(() => rig.Input(0x5B), Throws.TypeOf<NotSupportedException>());
            Assert.That(() => rig.Input(0x58), Throws.TypeOf<NotSupportedException>());
        }

        [Test]
        public void Models_J_to_L_have_long_control_words_and_addresses()
        {
            Comm3705TestRig rig = Parked(Ibm3705Model.Ibm3705IIModelsJToL, 512 * 1024);
            rig.Controller.Storage[0x5A000] = 0xD1;
            rig.SetControlWords(false, 0x0205A000u);
            Assert.That(rig.Start(Read, 0x400, 0, 2), Is.Zero);
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE));
            Assert.That(rig.Memory[0x400], Is.EqualTo(0xD1));
            Assert.That(rig.Input(0x53) & 0xFF, Is.EqualTo(5));
            Assert.That(rig.Input(0x59), Is.EqualTo(0xA002));
            Assert.That(rig.Input(0x58), Is.EqualTo(0x0008));
        }
    }
}
