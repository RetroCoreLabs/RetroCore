//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using NUnit.Framework;

namespace RetroCore.CPU.IBM3705.Tests
{
    /// <summary>Program levels, masks, requests and the lagging address register (GC30-3004-6 pages 2-3 to 2-5, 5-1 to 5-3).</summary>
    [TestFixture]
    public sealed class Ibm3705LevelTests
    {
        /// <summary>No-op: branch to the next instruction.</summary>
        private const int Nop = 0xA800;

        private const int Exit = 0xB840;

        /// <summary>The store that has to be at X'0010'.</summary>
        private const int EntryStore = 0x0082;

        /// <summary>After a reset nothing runs: idle cycles count, instructions do not.</summary>
        [Test]
        public void A_reset_processor_waits()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(0);
            Assert.That(f.Cpu.ExecuteOne(), Is.EqualTo(1));
            Assert.That(f.State.Level, Is.Zero);
            Assert.That(f.Cpu.TotalInstructionsExecuted, Is.Zero);
            Assert.That(f.Cpu.TotalCycles, Is.EqualTo(1));
        }

        /// <summary>Each request enters its level at its address, in its register group, after the instruction.</summary>
        [TestCase(Ibm3705Requests.ScannerL2, 0, 2, 0x0080u, 0)]
        [TestCase(0x0080, 0, 3, 0x0100u, 8)]
        [TestCase(0x0008, 0, 3, 0x0100u, 8)]
        [TestCase(0, Ibm3705Requests.PanelL3, 3, 0x0100u, 8)]
        public void Requests_enter_their_level(int adapters, int panel, int level, uint address, int group)
        {
            Ibm3705TestFixture f = Open();
            f.Cpu.SetAdapterRequests(0, (ushort)adapters);
            if (panel != 0) f.Cpu.PressInterrupt();
            f.Cpu.Registers.FLAGS = 2;
            f.Load(address, Nop);
            f.Cpu.ExecuteOne();
            Assert.That(f.State.Level, Is.EqualTo(level));
            Assert.That(f.State.GroupBase, Is.EqualTo(group));
            Assert.That(f.Cpu.Registers.PC, Is.EqualTo(address + 2));
            Assert.That(f.State.Entered, Is.EqualTo(1 << level));
            Assert.That(f.State.General[24], Is.EqualTo(Ibm3705TestFixture.Start));
            Assert.That(f.State.Conditions[5], Is.EqualTo(2));
        }

        /// <summary>The two selected bits of Input X'77' are no request.</summary>
        [Test]
        public void The_selected_bits_request_nothing()
        {
            Ibm3705TestFixture f = Open();
            f.Cpu.SetAdapterRequests(0, 0x0006);
            f.Run(Nop);
            Assert.That(f.State.Level, Is.EqualTo(5));
        }

        /// <summary>A masked level waits for its mask to go.</summary>
        [TestCase(0x7C, 0x20, Ibm3705Requests.ScannerL2, 2)]
        [TestCase(0x7C, 0x10, 0x0080, 3)]
        public void Masks_hold_requests(int masks, int bit, int request, int level)
        {
            Ibm3705TestFixture f = Open();
            f.State.Masks = (ushort)(masks & ~Ibm3705Requests.MaskL5);
            f.Cpu.SetAdapterRequests(0, (ushort)request);
            f.Run(Nop);
            Assert.That(f.State.Level, Is.EqualTo(5));
            f.Cpu.ForceLevel(4, 0x1000);
            f.Out(0x7F, (uint)bit);
            Assert.That(f.State.Level, Is.EqualTo(level));
            Assert.That(f.State.Entered, Is.EqualTo((1 << level) | (1 << 4)));
        }

        /// <summary>A level already entered goes on when it is masked; after its EXIT it does not come back.</summary>
        [Test]
        public void An_entered_level_finishes_although_masked()
        {
            Ibm3705TestFixture f = Open();
            f.Cpu.ForceLevel(3, 0x1000);
            f.Cpu.SetAdapterRequests(0, 0x0080);
            f.Out(0x7E, Ibm3705Requests.MaskL3);
            Assert.That(f.State.Level, Is.EqualTo(3));
            f.Run(Nop);
            Assert.That(f.State.Level, Is.EqualTo(3));
            f.Run(Exit);
            Assert.That(f.State.Level, Is.EqualTo(5));
        }

        /// <summary>Level 5 masked: the processor waits instead of going back to it.</summary>
        [Test]
        public void Level_five_masked_waits()
        {
            Ibm3705TestFixture f = Open();
            f.Cpu.ForceLevel(4, 0x1000);
            f.Out(0x7E, Ibm3705Requests.MaskL5);
            f.Run(Exit);
            Assert.That(f.State.Level, Is.Zero);
        }

        /// <summary>A lower level does not interrupt a higher one, and a level does not interrupt itself.</summary>
        [Test]
        public void Only_higher_levels_interrupt()
        {
            Ibm3705TestFixture f = Open();
            f.Cpu.ForceLevel(3, 0x1000);
            f.Cpu.PressInterrupt();
            f.Out(0x7D, 0);
            Assert.That(f.State.Level, Is.EqualTo(3));
            Assert.That(f.Cpu.Registers.PC, Is.EqualTo(0x1002u));
            f.Cpu.SetAdapterRequests(0, Ibm3705Requests.ScannerL2);
            f.Load(0x80, Nop, Exit);
            f.Cpu.ExecuteOne();
            Assert.That(f.State.Level, Is.EqualTo(2));
            f.Cpu.SetAdapterRequests(0, 0);
            f.Cpu.ExecuteOne();
            Assert.That(f.State.Level, Is.EqualTo(3));
            Assert.That(f.Cpu.Registers.PC, Is.EqualTo(0x1002u));
        }

        /// <summary>Level 1: the store at X'0010' saves register 0, whose value is still the address of level 2.</summary>
        [Test]
        public void Level_one_entry_saves_the_address_of_level_two()
        {
            Ibm3705TestFixture f = Open();
            f.Cpu.ForceLevel(2, 0x21000);
            f.Load(0x10, EntryStore);
            f.Cpu.SetAdapterRequests(0x4000, 0);
            f.Load(0x21000, Nop);
            f.State.Masks = 0;
            f.Cpu.ExecuteOne();
            Assert.That(f.State.Level, Is.EqualTo(1));
            Assert.That(f.Half(0x0780), Is.EqualTo(2));
            Assert.That(f.Half(0x0782), Is.EqualTo(0x1000));
            Assert.That(f.Cpu.Registers.PC, Is.EqualTo(0x12u));
            Assert.That(f.State.General[0], Is.EqualTo(0x12u));
        }

        /// <summary>The manual requires that store; anything else there stops loudly.</summary>
        [Test]
        public void Level_one_without_its_store_is_not_built()
        {
            Ibm3705TestFixture f = Open();
            f.Cpu.SetAdapterRequests(0x4000, 0);
            f.Load(0x10, Nop);
            Assert.That(() => f.Cpu.ExecuteOne(), Throws.TypeOf<System.NotSupportedException>());
            Assert.That(f.Cpu.StopMode, Is.EqualTo(StopMode.CRASHED));
            Assert.That(f.Cpu.LastStopReason, Does.Contain("A800"));
        }

        /// <summary>Adapter level 1 requests can be masked, and only in test mode.</summary>
        [TestCase(true, 5)]
        [TestCase(false, 1)]
        public void The_adapter_mask_works_in_test_mode_only(bool testMode, int level)
        {
            Ibm3705TestFixture f = Open();
            f.Cpu.ForceLevel(4, 0x1000);
            f.State.TestMode = testMode;
            f.Out(0x7E, Ibm3705Requests.MaskAdapterL1);
            f.Run(Exit);
            f.Load(0x10, EntryStore);
            f.Cpu.SetAdapterRequests(0x0400, 0);
            f.Run(Nop);
            Assert.That(f.State.Level, Is.EqualTo(level));
        }

        /// <summary>Input X'79' byte 1 bits 0-3: which level was interrupted; zero when level 1 follows itself.</summary>
        [TestCase(2, 0x80)]
        [TestCase(3, 0x40)]
        [TestCase(4, 0x20)]
        [TestCase(5, 0x10)]
        public void The_interrupted_level_is_kept(int level, int bit)
        {
            Ibm3705TestFixture f = Open();
            f.Cpu.ForceLevel(level, 0x1000);
            f.Load(0x10, EntryStore);
            f.Cpu.SetAdapterRequests(0x0400, 0);
            f.Cpu.ExecuteOne();
            Assert.That(f.In(0x79) & 0xF0, Is.EqualTo((uint)bit));
            f.Run(Exit);
            Assert.That(f.State.Level, Is.EqualTo(1), "still requested");
            f.Cpu.ExecuteOne();
            Assert.That(f.In(0x79) & 0xF0, Is.Zero);
        }

        /// <summary>Input X'74' shows the instruction before it.</summary>
        [Test]
        public void The_lagging_address_is_the_instruction_before()
        {
            Ibm3705TestFixture f = Open();
            f.Cpu.ForceLevel(3, 0x1000);
            f.Run(Nop);
            f.Run(Nop);
            Assert.That(f.In(0x74), Is.EqualTo(0x1002u));
        }

        /// <summary>It is frozen during level 1 and loads again with the EXIT that leaves level 1 for good.</summary>
        [Test]
        public void The_lagging_address_is_frozen_in_level_one()
        {
            Ibm3705TestFixture f = Open();
            f.Load(0x10, EntryStore);
            f.Cpu.ForceLevel(4, 0x1000);
            f.Run(Nop);
            f.Cpu.SetAdapterRequests(0x0400, 0);
            f.Cpu.ExecuteOne();
            f.Run(Nop);
            Assert.That(f.In(0x74), Is.EqualTo(0x1000u));
            f.Run(Exit);
            Assert.That(f.State.LaggingAddress, Is.EqualTo(0x1000u), "level 1 is requested again");
            f.Cpu.ExecuteOne();
            f.Cpu.SetAdapterRequests(0, 0);
            f.Run(Exit);
            Assert.That(f.State.LaggingAddress, Is.EqualTo(0x12u), "the EXIT at X'0012'");
        }

        /// <summary>The interval timer requests level 3 after 100 ms of machine time, also while waiting.</summary>
        [TestCase(Ibm3705Model.Ibm3704, 64, 166667)]
        [TestCase(Ibm3705Model.Ibm3705I, 48, 83334)]
        [TestCase(Ibm3705Model.Ibm3705IIModelsEToH, 256, 100000)]
        [TestCase(Ibm3705Model.Ibm3705IIModelsJToL, 512, 111112)]
        public void The_interval_timer(Ibm3705Model model, int storageK, int cycles)
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(model, (uint)storageK * 1024, 0);
            for (int i = 0; i < cycles - 1; i++) f.Cpu.ExecuteOne();
            Assert.That(f.State.Requests7F, Is.Zero);
            f.Cpu.ExecuteOne();
            Assert.That(f.State.Requests7F, Is.EqualTo(Ibm3705Requests.TimerL3));
            f.Cpu.ForceLevel(4, 0x1000);
            f.Out(0x77, 0x0040);
            Assert.That(f.State.Requests7F, Is.Zero);
        }

        /// <summary>The program-controlled requests: Output X'7C' and X'7D', reset by Output X'77'.</summary>
        [TestCase(0x7C, 0x0002, 0x0020, 3)]
        [TestCase(0x7D, 0x0100, 0x0002, 4)]
        public void Program_controlled_interrupts(int external, int request, int reset, int level)
        {
            Ibm3705TestFixture f = Open();
            f.Cpu.ForceLevel(4, 0x1000);
            f.State.Masks = 0;
            f.Out(external, 0);
            Assert.That(f.State.Level, Is.EqualTo(level));
            f.Cpu.ForceLevel(2, 0x1000);
            Assert.That(f.In(0x7F), Is.EqualTo((uint)request));
            f.Out(0x77, (uint)reset);
            Assert.That(f.In(0x7F), Is.Zero);
        }

        /// <summary>At level 5 with every level unmasked and the timer far away.</summary>
        private static Ibm3705TestFixture Open()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            f.State.Masks = 0;
            return f;
        }
    }
}
