//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.SystemBus;
using NUnit.Framework;

namespace RetroCore.Chips.Amd.Tests
{
    /// <summary>
    /// Functional tests for <see cref="Am9513STC"/> — reset/power-on state,
    /// register-window decode, command-driven counter arming and stepping,
    /// interrupt assert + ack + re-arm, IMemoryDevice surface and
    /// MachineBuilder integration.
    /// </summary>
    [TestFixture]
    public class Am9513STCTests
    {
        // Sun-2 OBIO address used by the legacy MachineSun2 wiring (chosen as
        // a representative base address; the chip itself is base-agnostic).
        const uint Sun2StcBase = 0x7F2000;

        // ── Command-word encoding helpers ─────────────────────────────────
        // Counters are numbered 1..5; the S-field uses bit (i-1) so counter 1
        // is mask 0x01, counter 2 is mask 0x02, ... counter 5 is mask 0x10.

        private static byte SBit(byte counterId) => (byte)(1 << (counterId - 1));

        private static ushort CmdLoadAndArm(byte counterMask) => (ushort)(0b011_00000 | counterMask);

        private static ushort CmdArm(byte counterMask) => (ushort)(0b001_00000 | counterMask);

        private static ushort CmdDisarm(byte counterMask) => (ushort)(0b110_00000 | counterMask);

        private static ushort CmdSave(byte counterMask) => (ushort)(0b101_00000 | counterMask);

        private static ushort CmdLoadDataPointer(int element, int group)
            => (ushort)(((element & 0x03) << 3) | (group & 0x07));

        // Counter N output / step commands (top 3 bits = 111).
        private static ushort CmdClearOutput(byte counterId) => (ushort)(0b11100000 | (0b00 << 3) | counterId);
        private static ushort CmdSetOutput(byte counterId) => (ushort)(0b11100000 | (0b01 << 3) | counterId);
        private static ushort CmdStep(byte counterId) => (ushort)(0b11100000 | (0b10 << 3) | counterId);

        // ── Bus access helpers (legacy emulator hi-byte first / lo-byte commit) ──

        private static void WriteCommand(Am9513STC stc, ushort cmd)
        {
            stc.Write(0x02, (byte)(cmd >> 8));     // Cmd_HI latches
            stc.Write(0x03, (byte)(cmd & 0xFF));   // Cmd_LO commits the 16-bit word
        }

        private static void WriteData(Am9513STC stc, ushort data)
        {
            stc.Write(0x00, (byte)(data >> 8));
            stc.Write(0x01, (byte)(data & 0xFF));
        }

        // A 16-bit data port read the way the 68000 bus delivers it: high byte, then low byte.
        private static ushort ReadData(Am9513STC stc)
        {
            byte hi = stc.Read(0x00);
            byte lo = stc.Read(0x01);
            return (ushort)((hi << 8) | lo);
        }

        // Write one register: point at it, then write the word.
        private static void WriteRegister(Am9513STC stc, int element, int group, ushort value)
        {
            WriteCommand(stc, CmdLoadDataPointer(element, group));
            WriteData(stc, value);
        }

        /// <summary>
        /// Every register behind the Data Pointer is shown under its name, and showing it leaves the pointer where it is.
        /// </summary>
        [Test]
        public void RegistersBehindTheDataPointer_AreShownByName_AndThePointerStays()
        {
            Am9513STC stc = new Am9513STC();
            WriteCommand(stc, 0x00EF);              // 16-bit bus
            WriteRegister(stc, 1, 2, 0x1234);       // Load register of counter 2
            WriteRegister(stc, 2, 5, 0x5678);       // Hold register of counter 5
            WriteRegister(stc, 0, 3, 0x0B25);       // Counter Mode register of counter 3
            WriteCommand(stc, CmdLoadDataPointer(1, 2));

            Assert.That(ShownByName(stc, "Load2"), Is.EqualTo(0x1234));
            Assert.That(ShownByName(stc, "Hold5"), Is.EqualTo(0x5678));
            Assert.That(ShownByName(stc, "CounterMode3"), Is.EqualTo(0x0B25));

            Assert.That(ReadData(stc), Is.EqualTo(0x1234), "the pointer still stands at the Load register of counter 2");
        }

        private static ulong ShownByName(Am9513STC stc, string register)
        {
            Assert.That(RetroCore.Abstractions.Chips.ChipRegisterInspection.TryResolveRegister(stc, register,
                out RetroCore.Abstractions.Chips.ChipRegisterDescriptor? found), Is.True, register + " is not listed");
            return RetroCore.Abstractions.Chips.ChipRegisterInspection.ReadRegister(stc, found!, 0, live: false);
        }

        // Read one register: point at it, then read the word.
        private static ushort ReadRegister(Am9513STC stc, int element, int group)
        {
            WriteCommand(stc, CmdLoadDataPointer(element, group));
            return ReadData(stc);
        }

        // SAVE the counter and read it back from its Hold register (Hold cycle code, E = 11).
        private static ushort SaveAndRead(Am9513STC stc, byte counterId)
        {
            WriteCommand(stc, CmdSave(SBit(counterId)));
            return ReadRegister(stc, 3, counterId);
        }

        // ── Power-on / reset ──────────────────────────────────────────────

        [Test]
        public void Construct_Defaults_AreCorrect()
        {
            Am9513STC stc = new Am9513STC();
            Assert.That(stc.StartAddress, Is.EqualTo(0u));
            Assert.That(stc.Size, Is.EqualTo(0x04u));
            Assert.That(stc.EndAddress, Is.EqualTo(0x03u));
            Assert.That(stc.Name, Is.EqualTo("Am9513 STC"));
            Assert.That(stc.IsEnabled, Is.True);
        }

        [Test]
        public void Construct_WithCustomBase_AndLength_HonoursThem()
        {
            Am9513STC stc = new Am9513STC(Sun2StcBase, 0x10, "Sun-2 STC");
            Assert.That(stc.StartAddress, Is.EqualTo(Sun2StcBase));
            Assert.That(stc.Size, Is.EqualTo(0x10u));
            Assert.That(stc.EndAddress, Is.EqualTo(Sun2StcBase + 0x0Fu));
            Assert.That(stc.Name, Is.EqualTo("Sun-2 STC"));
        }

        [Test]
        public void Reset_PowerOnState_StatusShowsNoOutputs_NoArmedCounters()
        {
            Am9513STC stc = new Am9513STC();
            // Touch some state first so Reset has something to clear.
            WriteCommand(stc, CmdLoadAndArm((byte)(SBit(1) | SBit(3))));
            stc.Reset();
            // The Status register is the Byte Pointer and OUT1-OUT5 (Figure 11, page 4-53). After
            // a reset every Counter Mode is 0B00, output low impedance to ground (page 4-61), so
            // every OUT bit reads 0. (0x0B00 was asserted here: that is the Counter Mode reset
            // value, not a status.)
            Assert.That(stc.Status & 0x3E, Is.EqualTo(0));
            Assert.That(stc.ArmedBits, Is.EqualTo((byte)0));
            Assert.That(stc.OutputBits, Is.EqualTo((byte)0));
        }

        [Test]
        public void MasterReset_Command_ClearsCounters()
        {
            Am9513STC stc = new Am9513STC();
            WriteCommand(stc, CmdLoadAndArm(SBit(2)));
            Assert.That(stc.ArmedBits & (1 << 2), Is.Not.EqualTo(0));

            WriteCommand(stc, 0xFFFF); // MasterReset is 0xFF in the low byte
            Assert.That(stc.ArmedBits, Is.EqualTo((byte)0));
            Assert.That(stc.Status & 0x3E, Is.EqualTo(0), "no OUT bit is set after a Master Reset");
        }

        // ── Address decode ────────────────────────────────────────────────

        /// <summary>
        /// A data port read returns the register the Data Pointer selects, and the pointer then
        /// moves on through the Element cycle (Mode, Load, Hold of one counter, then the next
        /// counter). AMD Am9513 data sheet ("Reading From the Data Port", page 4-55; Data Pointer
        /// sequencing, page 4-51, Figure 10 on page 4-53). This used to return 0 for every read.
        /// </summary>
        [Test]
        public void Read_DataPort_ReturnsTheSelectedRegister_ThenTheNextInTheElementCycle()
        {
            Am9513STC stc = new Am9513STC();
            WriteCommand(stc, 0x00EF);                       // 16-bit data bus (MM13)
            WriteCommand(stc, CmdLoadDataPointer(0, 3));     // counter 3 Mode
            WriteData(stc, 0x1234);                          // Mode
            WriteData(stc, 0x5678);                          // Load
            WriteData(stc, 0x9ABC);                          // Hold
            WriteData(stc, 0x0B21);                          // counter 4 Mode, the Element cycle moved on

            WriteCommand(stc, CmdLoadDataPointer(0, 3));
            Assert.That(ReadData(stc), Is.EqualTo((ushort)0x1234), "counter 3 Mode");
            Assert.That(ReadData(stc), Is.EqualTo((ushort)0x5678), "counter 3 Load");
            Assert.That(ReadData(stc), Is.EqualTo((ushort)0x9ABC), "counter 3 Hold");
            Assert.That(ReadData(stc), Is.EqualTo((ushort)0x0B21), "counter 4 Mode");

            // The control port read is the Status register: bit 0 the Byte Pointer, bits 1-5
            // OUT1-OUT5 (Figure 11, page 4-53). The Byte Pointer stays set on a 16-bit bus
            // (page 4-51). It is on DB0-DB7, the low byte, offset 3 on this big-endian bus.
            WriteCommand(stc, CmdSetOutput(4));
            Assert.That(stc.Read(0x03), Is.EqualTo((byte)((1 << 4) | 1)));
        }

        [Test]
        public void Write_OutsideRegisterWindow_NoThrow()
        {
            Am9513STC stc = new Am9513STC();
            // Anything above the 4 documented offsets is decoded then ignored
            // (lower 8 bits are kept, but only 0x00..0x03 actually do work).
            stc.Write(0x04, 0xAA);
            stc.Write(0x55, 0xBB);
            stc.Write(0xFF, 0xCC);
            Assert.Pass();
        }

        // ── Command decode — arming / disarming ───────────────────────────

        [Test]
        public void ArmCommand_SetsCorrectArmedBits_PerCounter()
        {
            Am9513STC stc = new Am9513STC();
            for (byte counter = 1; counter <= 5; counter++)
            {
                stc.Reset();
                WriteCommand(stc, CmdArm(SBit(counter)));
                // Legacy uses ArmedBits |= (1 << counterId), so counter 1 lands
                // at bit 1 of the bitmap (not bit 0).
                Assert.That(stc.ArmedBits & (1 << counter), Is.Not.EqualTo(0),
                    $"counter {counter} should be armed (bit {counter})");
            }
        }

        [Test]
        public void ArmCommand_MultipleCounters_AllArmed()
        {
            Am9513STC stc = new Am9513STC();
            WriteCommand(stc, CmdArm((byte)(SBit(1) | SBit(3) | SBit(5))));
            Assert.That(stc.ArmedBits & (1 << 1), Is.Not.EqualTo(0));
            Assert.That(stc.ArmedBits & (1 << 3), Is.Not.EqualTo(0));
            Assert.That(stc.ArmedBits & (1 << 5), Is.Not.EqualTo(0));
            Assert.That(stc.ArmedBits & (1 << 2), Is.EqualTo(0));
            Assert.That(stc.ArmedBits & (1 << 4), Is.EqualTo(0));
        }

        [Test]
        public void DisarmCommand_ClearsArmedBits()
        {
            Am9513STC stc = new Am9513STC();
            WriteCommand(stc, CmdArm((byte)(SBit(1) | SBit(2))));
            WriteCommand(stc, CmdDisarm(SBit(1)));
            Assert.That(stc.ArmedBits & (1 << 1), Is.EqualTo(0));
            Assert.That(stc.ArmedBits & (1 << 2), Is.Not.EqualTo(0));
        }

        [Test]
        public void LoadAndArm_LeavesCounterArmed()
        {
            Am9513STC stc = new Am9513STC();
            WriteCommand(stc, CmdLoadAndArm(SBit(4)));
            Assert.That(stc.ArmedBits & (1 << 4), Is.Not.EqualTo(0));
        }

        // ── Output bit set / clear ────────────────────────────────────────

        [Test]
        public void SetOutputCommand_SetsBit_ClearOutputCommand_ClearsIt()
        {
            Am9513STC stc = new Am9513STC();
            WriteCommand(stc, CmdSetOutput(3));
            Assert.That(stc.OutputBits & (1 << 3), Is.Not.EqualTo(0));
            WriteCommand(stc, CmdClearOutput(3));
            Assert.That(stc.OutputBits & (1 << 3), Is.EqualTo(0));
        }

        // ── Tick + interrupt ──────────────────────────────────────────────

        [Test]
        public void Tick_OnArmedCounter_EventuallyFiresInterrupt_AndSetsOutputBit()
        {
            Am9513STC stc = new Am9513STC();

            List<(bool state, byte timerId)> events = new List<(bool, byte)>();
            stc.OnInterruptTimer += (state, id) => events.Add((state, id));

            // Mode register defaults to 0x0B00 after reset, so the counter steps
            // (decrements, since bit 0 of mode = 0). Counter starts at 0 and
            // wraps to 0xFFFF; needs 0x10000 ticks to reach 0 again.
            WriteCommand(stc, CmdLoadAndArm(SBit(2)));

            // Tick enough times to guarantee a wrap.
            const int ticks = 0x11000;
            for (int i = 0; i < ticks; i++)
            {
                stc.Tick();
            }

            // OutputBits should have bit 2 set after the first wrap.
            Assert.That(stc.OutputBits & (1 << 2), Is.Not.EqualTo(0),
                "counter 2 output bit must be set after wraparound");

            // At least one rising-edge event must have fired for counter 2.
            bool sawCounter2Assert = false;
            for (int i = 0; i < events.Count; i++)
            {
                if (events[i].state && events[i].timerId == 2)
                {
                    sawCounter2Assert = true;
                    break;
                }
            }
            Assert.That(sawCounter2Assert, Is.True, "expected at least one OnInterruptTimer(true, 2)");
        }

        [Test]
        public void Tick_OnlyAdvances_ArmedCounters()
        {
            Am9513STC stc = new Am9513STC();
            List<(bool state, byte timerId)> events = new List<(bool, byte)>();
            stc.OnInterruptTimer += (state, id) => events.Add((state, id));

            // Don't arm any counters.
            for (int i = 0; i < 0x20000; i++) stc.Tick();

            // No counter is armed → no events should fire.
            Assert.That(events.Count, Is.EqualTo(0));
            Assert.That(stc.OutputBits, Is.EqualTo((byte)0));
        }

        [Test]
        public void InterruptAck_AfterInterruptFires_ClearsOutputBit_ViaEvent()
        {
            Am9513STC stc = new Am9513STC();
            List<(bool state, byte timerId)> events = new List<(bool, byte)>();
            stc.OnInterruptTimer += (state, id) => events.Add((state, id));

            WriteCommand(stc, CmdLoadAndArm(SBit(3)));
            for (int i = 0; i < 0x11000; i++) stc.Tick();

            // Sanity: output bit 3 set, at least one assert event present.
            Assert.That(stc.OutputBits & (1 << 3), Is.Not.EqualTo(0));

            int eventsBefore = events.Count;
            bool acked = stc.InterruptAck(3);
            Assert.That(acked, Is.True);
            // InterruptAck fires OnInterruptTimer(false, 3).
            Assert.That(events.Count, Is.EqualTo(eventsBefore + 1));
            Assert.That(events[events.Count - 1].state, Is.False);
            Assert.That(events[events.Count - 1].timerId, Is.EqualTo((byte)3));
        }

        [Test]
        public void InterruptAck_OnInactiveCounter_ReturnsFalse()
        {
            Am9513STC stc = new Am9513STC();
            Assert.That(stc.InterruptAck(1), Is.False);
            Assert.That(stc.InterruptAck(2), Is.False);
            Assert.That(stc.InterruptAck(5), Is.False);
        }

        [Test]
        public void InterruptAck_OnInterruptId0_IgnoredReturnsFalse()
        {
            Am9513STC stc = new Am9513STC();
            // Even with output bit 0 spuriously set, id=0 is rejected.
            Assert.That(stc.InterruptAck(0), Is.False);
        }

        // ── Master Mode bits via SetMM/ClearMM commands ───────────────────

        [Test]
        public void SetMM13_Then_ClearMM13_TogglesDataBusWidth()
        {
            // We can't read MasterModeRegister directly, but SetMM13/ClearMM13
            // must not throw and must round-trip without changing other state.
            Am9513STC stc = new Am9513STC();
            WriteCommand(stc, 0x00EF); // SetMM13 — enable 16-bit data bus
            WriteCommand(stc, 0x00E7); // ClearMM13 — back to 8-bit
            // Output / armed unchanged.
            Assert.That(stc.OutputBits, Is.EqualTo((byte)0));
            Assert.That(stc.ArmedBits, Is.EqualTo((byte)0));
        }

        // ── IMemoryDevice surface ─────────────────────────────────────────

        [Test]
        public void IMemoryDevice_AddressRange_BoundariesAreCorrect()
        {
            IMemoryDevice stc = new Am9513STC(Sun2StcBase);
            Assert.That(stc.StartAddress, Is.EqualTo(Sun2StcBase));
            Assert.That(stc.EndAddress, Is.EqualTo(Sun2StcBase + 0x03u));
            Assert.That(stc.IsMappedAddress(Sun2StcBase), Is.True);
            Assert.That(stc.IsMappedAddress(Sun2StcBase - 1), Is.False);
            Assert.That(stc.IsMappedAddress(stc.EndAddress), Is.True);
            Assert.That(stc.IsMappedAddress(stc.EndAddress + 1), Is.False);
            Assert.That(stc.Size, Is.EqualTo(stc.EndAddress - stc.StartAddress + 1));
        }

        [Test]
        public void IMemoryDevice_MemoryType_RoundTrips()
        {
            IMemoryDevice stc = new Am9513STC(Sun2StcBase);
            stc.MemoryType = 0xABCD;
            Assert.That(stc.MemoryType, Is.EqualTo((ushort)0xABCD));
        }

        [Test]
        public void IMemoryDevice_WriteByte_TranslatesAddressToOffset_AndDrivesCommandPath()
        {
            Am9513STC stc = new Am9513STC(Sun2StcBase);
            IMemoryDevice mem = stc;

            // ArmCounter via the bus surface: Cmd_HI=0x00 (high byte of 0x0022),
            // then Cmd_LO=0x22 (ArmCounters | counter 2 mask).
            mem.WriteByte(Sun2StcBase + 0x02, 0x00);
            mem.WriteByte(Sun2StcBase + 0x03, (byte)CmdArm(SBit(2)));
            Assert.That(stc.ArmedBits & (1 << 2), Is.Not.EqualTo(0));
        }

        // ── MachineBuilder integration ────────────────────────────────────

        [Test]
        public void MachineBuilder_AttachMemoryDevice_WritesHitTheChip()
        {
            Am9513STC stc = new Am9513STC(Sun2StcBase);

            RetroCore.SystemBus.SystemBus bus = new MachineBuilder().Build();
            bus.AttachMemoryDevice(stc);

            // Issue an Arm command for counter 4 through the bus surface.
            ushort cmd = CmdArm(SBit(4));
            bus.WriteMemory(Sun2StcBase + 0x02, (byte)(cmd >> 8));
            bus.WriteMemory(Sun2StcBase + 0x03, (byte)(cmd & 0xFF));
            Assert.That(stc.ArmedBits & (1 << 4), Is.Not.EqualTo(0));
        }

        [Test]
        public void MachineBuilder_RegisterScheduledChip_SurvivesBuild()
        {
            Am9513STC stc = new Am9513STC(Sun2StcBase);

            MachineBuilder builder = new MachineBuilder();
            RetroCore.SystemBus.SystemBus bus = builder
                .Memory()
                    .Chip(stc, "Am9513").WithFrequency(1_000_000)
                .Build();

            // Wiring survived Build() — bus reads/writes still reach the chip.
            ushort cmd = CmdArm(SBit(1));
            bus.WriteMemory(Sun2StcBase + 0x02, (byte)(cmd >> 8));
            bus.WriteMemory(Sun2StcBase + 0x03, (byte)(cmd & 0xFF));
            Assert.That(stc.ArmedBits & (1 << 1), Is.Not.EqualTo(0));
        }

        // ─────────────────────────────────────────────────────────────────────
        // Targeted gap coverage (audit 2026-05-16). See:
        //   DOCS/Worklog_2026-05-15_Wave3_Chips.md
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void LoadRegister_DrivesCounterReloadValue_ObservableViaTicksToWrap()
        {
            // Write Mode/Load via the data port, then LoadAndArm to copy Load
            // into the counter. The observable effect is "how many ticks until
            // the output bit fires" — which equals the Load value. We program
            // a small Load (100) and confirm the output fires AT or AROUND tick
            // 100 (it definitely fires before the 65536-tick "wrap from 0").
            //
            // Sequence:
            //   1. LoadDataPointer to counter 2, element 0 (Mode register)
            //   2. WriteData -> Mode = 0x0B00 (decrement, no reload disable)
            //   3. ElementPointer auto-advances to 1 (Load register)
            //   4. WriteData -> Load = 100
            //   5. LoadAndArm counter 2 -> counter := Load = 100
            //   6. Tick until OutputBits bit 2 is set
            Am9513STC stc = new Am9513STC();

            // Switch the chip to 16-bit data bus so each WriteData latches a
            // full word (otherwise 8-bit mode does hi-byte/lo-byte split and
            // a single 16-bit write corrupts the register).
            WriteCommand(stc, 0x00EF); // SetMM13

            // LoadDataPointer: command bits = 000_00000 | (element<<3) | group
            // For counter 2 (group=2) element=0 (Mode): 0b000_00 | 010 = 0x02
            WriteCommand(stc, CmdLoadDataPointer(0, 2));
            WriteData(stc, 0x0B00);          // Mode = 0x0B00 (default)
            // Auto-sequence has advanced elementPointer to 1 (Load).
            WriteData(stc, 100);             // Load = 100

            WriteCommand(stc, CmdLoadAndArm(SBit(2)));

            int ticksToOutput = -1;
            for (int i = 1; i <= 200; i++)
            {
                stc.Tick();
                if ((stc.OutputBits & (1 << 2)) != 0)
                {
                    ticksToOutput = i;
                    break;
                }
            }

            Assert.That(ticksToOutput, Is.GreaterThan(0), "counter 2 must fire its output bit before 200 ticks");
            Assert.That(ticksToOutput, Is.LessThanOrEqualTo(101),
                "counter loaded with 100 must reach 0 within 101 ticks, not the 65536 wrap path");
        }

        // Peek-does-not-mutate contract for the Cli chip browser: a low-byte
        // data read steps the Data Pointer on (auto-sequence); a peek must not.
        // Read always returns 0 (legacy, see Am9513STC.Read), so the pointer is
        // observed through where the following data writes land.
        [Test]
        public void PeekByte_DataLow_DoesNotStepDataPointer_LiveReadDoes()
        {
            // Peek first: the pointer stays on Mode, so Mode then Load = 50
            // are written, and counter 3 fires within about 50 ticks.
            Am9513STC peeked = new Am9513STC();
            WriteCommand(peeked, CmdLoadDataPointer(0, 3));
            peeked.PeekByte(0x01);
            peeked.PeekByte(0x01);
            WriteData(peeked, 0x0B00); // -> Mode
            WriteData(peeked, 50);     // -> Load
            WriteCommand(peeked, CmdLoadAndArm(SBit(3)));
            Assert.That(TicksUntilOutput(peeked, 3, 100), Is.InRange(1, 51),
                "after peeks the pointer must still be on Mode, so Load = 50 took effect");

            // Live read: the pointer steps to Load, so 0x0B00 lands in Load
            // and counter 3 does not fire within 100 ticks.
            Am9513STC live = new Am9513STC();
            WriteCommand(live, CmdLoadDataPointer(0, 3));
            live.ReadByte(0x01);
            WriteData(live, 0x0B00); // -> Load (pointer already stepped)
            WriteData(live, 50);     // -> Hold
            WriteCommand(live, CmdLoadAndArm(SBit(3)));
            Assert.That(TicksUntilOutput(live, 3, 100), Is.EqualTo(-1),
                "the live read DID step the pointer, so Load got 0x0B00");
        }

        // Ticks until the counter's output bit sets, or -1 within maxTicks.
        private static int TicksUntilOutput(Am9513STC stc, int counterId, int maxTicks)
        {
            for (int i = 1; i <= maxTicks; i++)
            {
                stc.Tick();
                if ((stc.OutputBits & (1 << counterId)) != 0) return i;
            }
            return -1;
        }

        [Test]
        public void AutoSequence_AdvancesElementPointer_AcrossModeLoadHold()
        {
            // After each WriteData (other than to the Hold register at
            // elementPointer = 3), AutoSequence increments elementPointer mod 4.
            // We verify by programming three different counter elements
            // back-to-back and confirming each one took effect.
            //
            // For counter 3 (group=3):
            //   element 0: Mode  = 0x0B00 (default decrement)
            //   element 1: Load  = 50
            //   element 2: Hold  = 0xBEEF (proves elementPointer advanced)
            //
            // We can't read Hold back (Read returns 0), but we CAN prove Mode
            // and Load were written by observing counter behaviour after
            // LoadAndArm — 50 ticks should fire the output bit.
            Am9513STC stc = new Am9513STC();

            WriteCommand(stc, CmdLoadDataPointer(0, 3));
            WriteData(stc, 0x0B00); // -> Mode
            WriteData(stc, 50);     // -> Load (after auto-sequence)
            WriteData(stc, 0xBEEF); // -> Hold (after auto-sequence)

            WriteCommand(stc, CmdLoadAndArm(SBit(3)));

            int ticksToOutput = -1;
            for (int i = 1; i <= 100; i++)
            {
                stc.Tick();
                if ((stc.OutputBits & (1 << 3)) != 0)
                {
                    ticksToOutput = i;
                    break;
                }
            }

            Assert.That(ticksToOutput, Is.GreaterThan(0),
                "counter 3 output must fire — proves auto-sequence advanced Mode->Load");
            Assert.That(ticksToOutput, Is.LessThanOrEqualTo(51),
                "counter loaded with 50 must reach 0 in ~50 ticks — proves Load value took effect");
        }

        [Test]
        public void Counter_LoadAndArm_ThenDisarmAndSave_DisarmsCounter()
        {
            // DisarmAndSaveCounters does two things: it copies the running
            // counter into the Hold register, then disarms the counter. We
            // can't observe the saved Hold (Read returns 0 — see Read_Always
            // ReturnsZero_LegacyBugPreserved), but we can observe the disarm.
            Am9513STC stc = new Am9513STC();

            WriteCommand(stc, CmdLoadAndArm(SBit(4)));
            Assert.That(stc.ArmedBits & (1 << 4), Is.Not.EqualTo(0));

            // Run for a few ticks so 'counter' is non-zero / mid-count.
            for (int i = 0; i < 100; i++) stc.Tick();

            // DisarmAndSaveCounters: command = 0b100_xxxxx | S-field
            ushort disarmAndSave = (ushort)(0b100_00000 | SBit(4));
            WriteCommand(stc, disarmAndSave);

            Assert.That(stc.ArmedBits & (1 << 4), Is.EqualTo(0),
                "DisarmAndSave must clear the armed bit for counter 4");
        }

        /// <summary>
        /// Comparator 1 enabled (MM2): OUT1 is true while counter 1 equals Alarm 1 and goes false
        /// on the next count (data sheet, "Alarm Registers and Comparators", pages 4-53 and 4-54;
        /// "Comparator Enable", page 4-56). Output control 001 makes it active high.
        /// </summary>
        [Test]
        public void AlarmRegister1_Match_FiresInterrupt()
        {
            Am9513STC stc = new Am9513STC();
            List<(bool State, byte Id)> events = new List<(bool State, byte Id)>();
            stc.OnInterruptTimer += (state, id) => events.Add((state, id));
            WriteCommand(stc, 0x00EF);                        // 16-bit bus
            WriteRegister(stc, 0, 7, 50);                     // Alarm 1 = 50
            WriteRegister(stc, 2, 7, 0x2004);                 // Master Mode: 16-bit bus, comparator 1 on
            WriteRegister(stc, 0, 1, 0x0B29);                 // counter 1: F1, repeat, count up, TC pulse active high
            WriteData(stc, 0);                                // Load 0
            WriteCommand(stc, CmdLoadAndArm(SBit(1)));
            events.Clear();

            int rise = -1;
            int fall = -1;
            for (int i = 1; i <= 60; i++)
            {
                stc.Tick();
                bool out1 = (stc.OutputBits & (1 << 1)) != 0;
                if (out1 && rise < 0) rise = i;
                if (!out1 && rise > 0 && fall < 0) fall = i;
            }

            Assert.That(rise, Is.EqualTo(50), "OUT1 goes true when the count reaches the alarm value");
            Assert.That(fall, Is.EqualTo(51), "and false on the next count");
            Assert.That(events.Count, Is.EqualTo(2));
            Assert.That(events[0], Is.EqualTo((true, (byte)1)));
            Assert.That(events[1], Is.EqualTo((false, (byte)1)));
        }

        /// <summary>
        /// Time-of-day with both comparators on: OUT2 needs the full 32-bit compare, counter 2
        /// against Alarm 2 and counter 1 against Alarm 1 (page 4-56, "Comparator Enable").
        /// </summary>
        [Test]
        public void TimeOfDay_BothComparators_Out2NeedsTheFullCompare()
        {
            Am9513STC stc = TimeOfDayClock(0x0003, 0x5990, 0x1200);
            WriteRegister(stc, 0, 7, 0x5995);                 // Alarm 1
            WriteRegister(stc, 1, 7, 0x1201);                 // Alarm 2: counter 2 is not there yet
            WriteRegister(stc, 2, 7, 0x200F);                 // TOD /10, both comparators

            for (int i = 0; i < 5; i++) stc.Tick();           // counter 1 = 59.95, counter 2 = 12:00
            Assert.That(stc.OutputBits & (1 << 1), Is.Not.EqualTo(0), "OUT1 is the 16-bit compare");
            Assert.That(stc.OutputBits & (1 << 2), Is.EqualTo(0), "OUT2 needs counter 2 to match too");

            WriteRegister(stc, 1, 7, 0x1200);                 // now Alarm 2 matches
            Assert.That(stc.OutputBits & (1 << 2), Is.Not.EqualTo(0));
        }

        /// <summary>
        /// Time-of-day (MM1-MM0 not 00): counter 1 holds seconds, tenths and the input divider,
        /// counter 2 hours and minutes, and their decades turn over at the counts of a 24-hour
        /// clock (data sheet, "Time-of-Day", page 4-55 and 4-56, Figure 14). Divide by 10: 59.99
        /// turns over to 00.00 and carries 23:59 to 00:00.
        /// </summary>
        [Test]
        public void MasterModeRegister_TimeOfDayEnable_ChangesCounterChaining()
        {
            Am9513STC stc = TimeOfDayClock(0x0003, 0x5990, 0x2359);

            for (int i = 0; i < 9; i++) stc.Tick();
            Assert.That(SaveAndRead(stc, 1), Is.EqualTo((ushort)0x5999));
            Assert.That(SaveAndRead(stc, 2), Is.EqualTo((ushort)0x2359));

            stc.Tick();
            Assert.That(SaveAndRead(stc, 1), Is.EqualTo((ushort)0x0000), "59.99 turns over");
            Assert.That(SaveAndRead(stc, 2), Is.EqualTo((ushort)0x0000), "23:59 turns over to 00:00, not 24:00");
        }

        /// <summary>
        /// Divide by 6 (MM1-MM0 = 10, 60 Hz input): the lowest decade of counter 1 counts 0-5,
        /// so 59.95 is the last count before the turn-over (page 4-56).
        /// </summary>
        [Test]
        public void TimeOfDay_DivideBySix_TurnsOverAfterFive()
        {
            Am9513STC up = TimeOfDayClock(0x0002, 0x1095, 0x0959);
            up.Tick();
            Assert.That(SaveAndRead(up, 1), Is.EqualTo((ushort)0x1100), "x5 is the top of the divide-by-6 decade");
            Assert.That(SaveAndRead(up, 2), Is.EqualTo((ushort)0x0959), "no turn-over, so counter 2 does not count");
        }

        // Counters 1 and 2 as the data sheet sets up a time-of-day clock: BCD, repeat, counter 1
        // counting F1, counter 2 counting counter 1's TC; started at the given time, then Load
        // set to 0 so a turn-over reloads zero.
        private static Am9513STC TimeOfDayClock(ushort todBits, ushort counter1, ushort counter2)
        {
            Am9513STC stc = new Am9513STC();
            WriteCommand(stc, 0x00EF);
            WriteRegister(stc, 2, 7, (ushort)(0x2000 | todBits));
            const ushort upBit = 0x0008;
            WriteRegister(stc, 0, 1, (ushort)(0x0B31 | upBit));   // F1, repeat, BCD, TC pulse
            WriteData(stc, counter1);
            WriteRegister(stc, 0, 2, (ushort)(0x0031 | upBit));   // TC of counter 1, repeat, BCD
            WriteData(stc, counter2);
            WriteCommand(stc, CmdLoadAndArm((byte)(SBit(1) | SBit(2))));
            WriteRegister(stc, 1, 1, 0);
            WriteRegister(stc, 1, 2, 0);
            return stc;
        }

        // ── Count source select (CM11-CM8) and the frequency scaler ──────

        /// <summary>Program one counter's mode and load in 16-bit bus mode, then load and arm it.</summary>
        private static Am9513STC ProgramCounter(byte counterId, ushort mode, ushort load, ushort masterMode = 0x2000)
        {
            Am9513STC stc = new Am9513STC();
            WriteCommand(stc, 0x00EF); // SetMM13: 16-bit data bus
            WriteCommand(stc, CmdLoadDataPointer(2, 7));
            WriteData(stc, masterMode);
            WriteCommand(stc, CmdLoadDataPointer(0, counterId));
            WriteData(stc, mode);
            WriteData(stc, load);
            WriteCommand(stc, CmdLoadAndArm(SBit(counterId)));
            return stc;
        }

        /// <summary>Tick until the counter's output bit rises, clear it, and return the tick counts of the first two rises.</summary>
        private static (int First, int Second) TicksToTwoTerminalCounts(Am9513STC stc, byte counterId, int limit)
        {
            int first = -1;
            for (int i = 1; i <= limit; i++)
            {
                stc.Tick();
                if ((stc.OutputBits & (1 << counterId)) == 0) continue;
                WriteCommand(stc, CmdClearOutput(counterId));
                if (first < 0)
                {
                    first = i;
                    continue;
                }

                return (first, i);
            }

            return (first, -1);
        }

        [Test]
        public void CountSourceF2_SunOsClockMode_CountsEverySixteenthF1Tick()
        {
            // The mode and load SunOS 4.0.3 writes to the Sun-2's counter 2 (read back from a
            // running guest): count F2, repeat, reload from Load, TC toggled; 6144 counts.
            Am9513STC stc = ProgramCounter(2, 0x0C22, 6144);

            (int first, int second) = TicksToTwoTerminalCounts(stc, 2, 3 * 6144 * 16);

            Assert.That(second - first, Is.EqualTo(6144 * 16), "F2 is F1/16, so 6144 F2 counts are 98304 F1 ticks");
        }

        [Test]
        public void CountSourceF3_BinaryScaler_DividesBy256()
        {
            Am9513STC stc = ProgramCounter(3, 0x0D20, 10);

            (int first, int second) = TicksToTwoTerminalCounts(stc, 3, 3 * 10 * 256);

            Assert.That(second - first, Is.EqualTo(10 * 256));
        }

        [Test]
        public void CountSourceF2_BcdScaler_DividesByTen()
        {
            // MM15 = 1 selects BCD division in the scaler: each stage divides by 10.
            Am9513STC stc = ProgramCounter(2, 0x0C20, 100, masterMode: 0xA000);

            (int first, int second) = TicksToTwoTerminalCounts(stc, 2, 3 * 100 * 10);

            Assert.That(second - first, Is.EqualTo(100 * 10));
        }

        [Test]
        public void CountSourceF1_CountsEveryTick()
        {
            Am9513STC stc = ProgramCounter(1, 0x0B20, 50);

            (int first, int second) = TicksToTwoTerminalCounts(stc, 1, 200);

            Assert.That(second - first, Is.EqualTo(50));
        }

        [Test]
        public void CountSourcePin_NeverCounts_BecauseNoPinIsWired()
        {
            // 0x01 in CM11-8 is the SRC1 pin; nothing drives it.
            Am9513STC stc = ProgramCounter(1, 0x0120, 2);

            for (int i = 0; i < 100_000; i++) stc.Tick();

            Assert.That(stc.OutputBits & (1 << 1), Is.EqualTo(0));
        }

        [Test]
        public void CountSourceTcnMinus1_CountsTheTerminalCountsOfTheCounterBelow()
        {
            Am9513STC stc = new Am9513STC();
            WriteCommand(stc, 0x00EF);
            // Counter 1: F1, TC every 10 ticks.
            WriteCommand(stc, CmdLoadDataPointer(0, 1));
            WriteData(stc, 0x0B20);
            WriteData(stc, 10);
            // Counter 2: source TCN-1 (counter 1's TC), 3 counts.
            WriteCommand(stc, CmdLoadDataPointer(0, 2));
            WriteData(stc, 0x0020);
            WriteData(stc, 3);
            WriteCommand(stc, CmdLoadAndArm((byte)(SBit(1) | SBit(2))));

            int firstRise = -1;
            for (int i = 1; i <= 100; i++)
            {
                stc.Tick();
                if ((stc.OutputBits & (1 << 2)) != 0)
                {
                    firstRise = i;
                    break;
                }
            }

            Assert.That(firstRise, Is.EqualTo(30), "three TCs of counter 1, ten ticks apart");
        }

        [Test]
        public void CountDirection_Cm3Set_CountsUp()
        {
            // CM3 = 1 counts up. From a load of 0xFFF0 the counter reaches 0 after 16 counts;
            // counting down it would take 0xFFF0.
            Am9513STC stc = ProgramCounter(1, 0x0B28, 0xFFF0);

            int rise = -1;
            for (int i = 1; i <= 100; i++)
            {
                stc.Tick();
                if ((stc.OutputBits & (1 << 1)) != 0)
                {
                    rise = i;
                    break;
                }
            }

            Assert.That(rise, Is.EqualTo(16));
        }

        /// <summary>
        /// FOUT is the source MM7-MM4 picks, divided by MM11-MM8 (0000 = 16), and off while MM12
        /// is set (data sheet, "FOUT Source", "FOUT Divider", "FOUT Gate", page 4-56, Figure 13
        /// on page 4-55). A FOUT pin change does not alter any counter: FOUT reaches a counter
        /// only through a wire to a SRC pin.
        /// </summary>
        [Test]
        public void MasterModeRegister_FoutDivider_AffectsCounterRate()
        {
            Am9513STC byThree = new Am9513STC();
            WriteCommand(byThree, 0x00EF);
            WriteRegister(byThree, 2, 7, 0x2300);              // F1, divide by 3
            for (int i = 0; i < 30; i++) byThree.Tick();
            Assert.That(byThree.FoutPulses, Is.EqualTo(10UL));

            Am9513STC f2 = new Am9513STC();
            WriteCommand(f2, 0x00EF);
            WriteRegister(f2, 2, 7, 0x20C0);                   // F2 (F1/16), divide by 16
            for (int i = 0; i < 512; i++) f2.Tick();
            Assert.That(f2.FoutPulses, Is.EqualTo(2UL), "F2 divided by 16 is one FOUT period per 256 F1 periods");

            Am9513STC gated = new Am9513STC();
            WriteCommand(gated, 0x00EF);
            WriteRegister(gated, 2, 7, 0x3100);                // F1, divide by 1, FOUT off (MM12)
            for (int i = 0; i < 30; i++) gated.Tick();
            Assert.That(gated.FoutPulses, Is.EqualTo(0UL));

            Am9513STC reset = new Am9513STC();                 // power-on: F1 divided by 16, FOUT on
            for (int i = 0; i < 32; i++) reset.Tick();
            Assert.That(reset.FoutPulses, Is.EqualTo(2UL));
        }

        /// <summary>
        /// SAVE copies the counter into its Hold register, and the Hold register reads back
        /// through the data port with either Hold code (data sheet, SAVE command and
        /// "Data Port Registers", page 4-53; Figure 8, page 4-52). SAVE used to copy into the
        /// Load register.
        /// </summary>
        [Test]
        public void Counter_LoadAndArm_ThenSave_ReadsBackSavedValue()
        {
            Am9513STC stc = new Am9513STC();
            WriteCommand(stc, 0x00EF);
            WriteRegister(stc, 0, 4, 0x0B00);                  // F1, count down, binary
            WriteData(stc, 1000);                              // Load
            WriteCommand(stc, CmdLoadAndArm(SBit(4)));
            for (int i = 0; i < 100; i++) stc.Tick();

            WriteCommand(stc, CmdSave(SBit(4)));
            Assert.That(ReadRegister(stc, 2, 4), Is.EqualTo((ushort)900), "Hold, Element cycle code");
            Assert.That(ReadRegister(stc, 3, 4), Is.EqualTo((ushort)900), "Hold, Hold cycle code");
            Assert.That(ReadRegister(stc, 1, 4), Is.EqualTo((ushort)1000), "the Load register is untouched");
        }

        /// <summary>
        /// A chip that sleeps between its counts to zero gives the same OUT pins at the same
        /// clocks, the same counts and the same FOUT periods as one clocked every F1 period.
        /// </summary>
        [Test]
        public void Sleeping_GivesTheSameAsEveryClock([Range(1, 40)] int seed)
        {
            const int Clocks = 300_000;
            Random random = new Random(seed);
            Am9513STC every = new Am9513STC();
            Am9513STC sleeping = new Am9513STC();
            List<string> everyPins = new List<string>();
            List<string> sleepingPins = new List<string>();
            long now = 0;
            every.OnInterruptTimer += (state, id) => everyPins.Add(now + ":" + id + state);
            sleeping.OnInterruptTimer += (state, id) => sleepingPins.Add(now + ":" + id + state);
            long clocked = 0;
            sleeping.AttachWake(() => CatchUp(sleeping, now, ref clocked), 4_915_200);
            int calls = 0;

            // Master mode: both scaler divisions, any FOUT source and divider, at times a comparator.
            ushort master = (ushort)((random.Next(2) << 15) | (1 << 13) | (random.Next(16) << 8) | (random.Next(16) << 4)
                | (random.Next(4) == 0 ? random.Next(4) << 2 : 0));
            WriteBoth(every, sleeping, 2, 7, master);
            for (int id = 1; id <= 5; id++)
            {
                // Count source: TC of the counter below, or F1 to F5; up or down, now and then BCD.
                int source = random.Next(6) == 0 ? 0 : 0xB + random.Next(5);
                bool bcd = random.Next(4) == 0;
                WriteBoth(every, sleeping, 0, id, (ushort)((source << 8) | (bcd ? 0x10 : 0) | (random.Next(2) << 3) | 0x22));
                WriteBoth(every, sleeping, 1, id, (ushort)(bcd ? random.Next(10) : random.Next(3) == 0 ? random.Next(20) : random.Next(0x1_0000)));
            }

            for (now = 1; now <= Clocks; now++)
            {
                if (random.Next(5_000) == 0)
                {
                    // The guest looks or gives a command between two clocks.
                    ushort command = random.Next(4) switch
                    {
                        0 => CmdSave(0x1F),
                        1 => CmdLoadAndArm((byte)random.Next(1, 32)),
                        2 => CmdClearOutput((byte)random.Next(1, 6)),
                        _ => CmdDisarm((byte)random.Next(1, 32)),
                    };
                    now--;
                    WriteCommand(every, command);
                    WriteCommand(sleeping, command);
                    Assert.That(sleeping.FoutPulses, Is.EqualTo(every.FoutPulses), "clock " + now);
                    now++;
                }
                every.Tick();
                if (now - clocked > sleeping.ClocksUntilWork())
                {
                    sleeping.Clock(new SchedulerTick(0, 0, now - clocked));
                    clocked = now;
                    calls++;
                }
            }
            now = Clocks;
            for (byte id = 1; id <= 5; id++) Assert.That(SaveAndRead(sleeping, id), Is.EqualTo(SaveAndRead(every, id)), "counter " + id);
            Assert.That(sleepingPins, Is.EqualTo(everyPins));
            TestContext.Out.WriteLine(calls + " calls, " + everyPins.Count + " pin changes");
        }

        [Test]
        public void ACounterOnF2_IsCalledOnlyWhenItReachesZero()
        {
            Am9513STC stc = new Am9513STC();
            Assert.That(stc.ClocksUntilWork(), Is.EqualTo(IWakeableDevice.NoWorkUntilWoken), "nothing is armed");
            WriteCommand(stc, 0x00EF);
            WriteRegister(stc, 0, 1, 0x0C22);                  // F2, count down, as SunOS sets its clock
            WriteRegister(stc, 1, 1, 1000);
            WriteCommand(stc, CmdLoadAndArm(SBit(1)));
            Assert.That(stc.ClocksUntilWork(), Is.EqualTo(16 * 1000 - 1));
        }

        private static void CatchUp(Am9513STC stc, long now, ref long clocked)
        {
            if (now == clocked) return;
            stc.Clock(new SchedulerTick(0, 0, now - clocked));
            clocked = now;
        }

        private static void WriteBoth(Am9513STC a, Am9513STC b, int element, int group, ushort value)
        {
            WriteRegister(a, element, group, value);
            WriteRegister(b, element, group, value);
        }
    }
}
