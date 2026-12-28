//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Apple.FDD;
using RetroCore.Chips.Apple.FDD.SWIM;
using RetroCore.SystemBus;
using NUnit.Framework;

namespace RetroCore.Chips.Apple.Tests
{
    /// <summary>
    /// Unit tests for the Apple SWIM1 IWM-mode state machine.
    /// </summary>
    /// <remarks>
    /// Register decode: reg = ((address - StartAddress) right-shift 9) AND 0xF
    /// (matches the reference SWIM1 device). Registers 0–7 manipulate stepper-phase
    /// bits; registers 8–15 manipulate bits 4–7 of m_iwm_control. Status read
    /// (control AND 0xC0 == 0x40) returns
    /// (m_iwm_status AND 0x7F) OR 0x80 — the no-drive bit is always set
    /// in stub mode.
    /// </remarks>
    [TestFixture]
    public class SWIM1ControllerTests
    {
        const uint BASE = 0x50016000;
        const uint LENGTH = 0x2000;
        const uint END = BASE + LENGTH - 1;

        // IWM register offsets (bus_offset = reg * 0x200)
        const uint REG6_PHASE = BASE + 0x0C00;   // reg 6: phase stepper (even = clear bit3)
        const uint REG8_CTRL = BASE + 0x1000;    // reg 8:  even → clears bit4 of m_iwm_control
        const uint REG12_CTRL = BASE + 0x1800;   // reg 12: even → clears bit6 of m_iwm_control
        const uint REG13_CTRL = BASE + 0x1A00;   // reg 13: odd  → sets  bit6 of m_iwm_control
        const uint REG14_CTRL = BASE + 0x1C00;   // reg 14: even → clears bit7 of m_iwm_control
        const uint REG15_CTRL = BASE + 0x1E00;   // reg 15: odd  → sets  bit7 + calls iwm_mode_w

        static SWIM1Controller CreateSWIM1()
        {
            SWIM1Controller swim = new SWIM1Controller(BASE, LENGTH, "SWIM1-Test");
            swim.Reset();
            return swim;
        }

        // IWM drive enable / select soft-switches (Inside Macintosh: mtrOff/mtrOn, intDrive/extDrive).
        const uint REG8_ENABLE_OFF = BASE + 0x1000;    // reg 8:  clear control bit4 → drive enable off
        const uint REG9_ENABLE_ON = BASE + 0x1200;     // reg 9:  set control bit4   → drive enable on
        const uint REG10_INT_DRIVE = BASE + 0x1400;    // reg 10: clear control bit5 → internal drive
        const uint REG11_EXT_DRIVE = BASE + 0x1600;    // reg 11: set control bit5   → external drive

        /// <summary>Select the internal drive and enable it — the step every .Sony register access starts with.</summary>
        static void EnableInternalDrive(SWIM1Controller swim)
        {
            swim.ReadByte(REG10_INT_DRIVE);
            swim.ReadByte(REG9_ENABLE_ON);
        }

        /// <summary>Select the external drive and enable it.</summary>
        static void EnableExternalDrive(SWIM1Controller swim)
        {
            swim.ReadByte(REG11_EXT_DRIVE);
            swim.ReadByte(REG9_ENABLE_ON);
        }

        // ── Construction / address mapping ──

        [Test]
        public void Construction_DefaultName_IsSWIM1()
        {
            SWIM1Controller swim = new SWIM1Controller();
            Assert.That(swim.Name, Is.EqualTo("SWIM1"));
        }

        [Test]
        public void Construction_CustomName_IsRespected()
        {
            SWIM1Controller swim = new SWIM1Controller(BASE, LENGTH, "SWIM-IIci");
            Assert.That(swim.Name, Is.EqualTo("SWIM-IIci"));
        }

        [Test]
        public void StartEndSize_MatchConstructorArgs()
        {
            SWIM1Controller swim = new SWIM1Controller(BASE, LENGTH);
            Assert.That(swim.StartAddress, Is.EqualTo(BASE));
            Assert.That(swim.EndAddress, Is.EqualTo(END));
            Assert.That(swim.Size, Is.EqualTo(LENGTH));
        }

        [Test]
        public void IsMappedAddress_InsideAndOutsideRange()
        {
            SWIM1Controller swim = CreateSWIM1();
            Assert.That(swim.IsMappedAddress(BASE), Is.True);
            Assert.That(swim.IsMappedAddress(END), Is.True);
            Assert.That(swim.IsMappedAddress(BASE - 1), Is.False);
            Assert.That(swim.IsMappedAddress(END + 1), Is.False);
        }

        // ── Reset state — ported from legacy Emulated.Tests/Apple/SWIM1Tests.cs ──

        [Test]
        public void Reset_WhdIs0xBF()
        {
            SWIM1Controller swim = CreateSWIM1();

            // After reset, m_iwm_control = 0 → status mode (control & 0xC0 == 0)
            // First read causes IwmControl to run; control stays 0 after any read to even reg
            // Reading reg 14 clears bit7 (already 0), then returns data mode (0xFF) since control = 0
            // To get to status mode we need bit6 set first.
            // Read reg 13 (odd) → sets bit6 → control = 0x40 → next read of even reg returns status.
            swim.ReadByte(REG13_CTRL); // sets bit6 → control = 0x40

            // Now read reg 14 (even) → clears bit7 → control stays 0x40 → returns status
            byte status = swim.ReadByte(REG14_CTRL);

            // m_iwm_status is 0 after reset. Bit 7 is the drive sense line; with no drive
            // enabled nothing drives it, so it is left out of the compare.
            Assert.That(status & 0x7F, Is.EqualTo(0x00),
                "Status after reset: m_iwm_status=0 (bit 7 = undriven sense, ignored)");
        }

        [Test]
        public void Reset_PhasesIsZero()
        {
            SWIM1Controller swim = CreateSWIM1();
            // Toggle phase bits, then reset and confirm cleared.
            swim.WriteByte(BASE + 0x0200, 0x00); // reg 1 odd → set bit 0
            swim.WriteByte(BASE + 0x0600, 0x00); // reg 3 odd → set bit 1
            Assert.That(swim.Phases, Is.EqualTo((byte)0x03));
            swim.Reset();
            Assert.That(swim.Phases, Is.EqualTo((byte)0x00));
        }

        [Test]
        public void Reset_ControlAndStatusCleared()
        {
            SWIM1Controller swim = CreateSWIM1();
            // Push some state into control + status, then reset.
            swim.ReadByte(REG13_CTRL);      // bit6
            swim.WriteByte(REG15_CTRL, 0x1F); // bit7 + iwm_mode_w(0x1F)
            swim.Reset();

            // After reset: control = 0 → first read is data mode → 0xFF.
            byte data = swim.ReadByte(BASE);
            Assert.That(data, Is.EqualTo((byte)0xFF));
        }

        // ── Register decode (large stride, 0x200) — ported from legacy ──

        [Test]
        public void RegisterDecode_UsesStride512()
        {
            SWIM1Controller swim = CreateSWIM1();

            // Access reg 13 (0x1A00) to set bit6 of control → 0x40
            swim.ReadByte(BASE + 0x1A00);

            // Access reg 14 (0x1C00) → clears bit7, control = 0x40, returns status. The status
            // bits are 0 after reset; bit 7 is the drive sense, undriven with no drive enabled,
            // so it is masked out of the compare.
            byte statusViaLarge = swim.ReadByte(BASE + 0x1C00);
            Assert.That(statusViaLarge & 0x7F, Is.EqualTo(0x00), "0x1C00 → reg14 → status");

            // Access same register via byte offset 7 (0x1C07) — still reg14 (0x1C07 >> 9 = 14)
            swim.Reset();
            swim.ReadByte(BASE + 0x1A00); // re-set bit6
            byte statusViaOdd = swim.ReadByte(BASE + 0x1C07);
            Assert.That(statusViaOdd, Is.EqualTo(statusViaLarge), "0x1C07 >> 9 = 14 → same reg14 → same status");
        }

        [Test]
        public void RegisterDecode_WrapsModulo16()
        {
            // Offsets are masked to 4 bits after the >>9 shift, so reg 16 (0x2000) wraps to reg 0.
            // Build a chip with a larger window so the bus address is still in-range.
            SWIM1Controller swim = new SWIM1Controller(0, 0x4000, "wrap-test");
            swim.Reset();
            // Touching reg "16" (0x2000 >> 9 = 16) wraps to reg 0 — does NOT set control bit4.
            // Confirm by checking control bits 7:6 are still 0 after the read (data mode = 0xFF).
            byte v = swim.ReadByte(0x2000);
            Assert.That(v, Is.EqualTo((byte)0xFF), "reg index wraps to 0 → data mode → 0xFF");
        }

        // ── ROM detect sequence (Mac IIci POST at ROM+0x9C0) — ported from legacy ──

        [Test]
        public void RomDetectSequence_ExitsAfterTwoIterations()
        {
            // Replicates the exact IWM detect loop from Mac IIci ROM+0x9C0:
            //   MOVE.B #$BE, ($0C00,A0)   ; write to reg6 (phase, no effect on control)
            //   MOVE.B #$F8, ($0C00,A0)   ; write to reg6
            //   TST.B  ($1C00,A0)         ; read reg14 (clears bit7 of control)
            //   TST.B  ($1000,A0)         ; read reg8  (clears bit4 of control)
            //   TST.B  ($1A00,A0)         ; read reg13 (sets bit6 of control) → control = 0x40
            //   MOVE.B ($1C00,A0), D2     ; read reg14 → returns status (control & 0xC0 = 0x40)
            //   BTST   #5, D2             ; CTS check
            //   BNE    retry              ; retry if bit5 set
            //   AND.B  D0, D2             ; D2 &= 0x17
            //   CMP.B  D0, D2             ; D2 == 0x17?
            //   BEQ    done               ; exit if match
            //   MOVE.B D0, ($1E00,A0)     ; write D0=0x17 to reg15 → iwm_mode_w(0x17)
            //   TST.B  ($1C00,A0)         ; read reg14
            //   BRA    retry

            SWIM1Controller swim = CreateSWIM1();
            const byte MASK = 0x17;

            int iteration = 0;
            bool exitedClean = false;

            for (int i = 0; i < 10; i++) // max 10 iterations to avoid infinite loop in test
            {
                iteration++;

                swim.WriteByte(REG6_PHASE, 0xBE); // write to reg6 phase
                swim.WriteByte(REG6_PHASE, 0xF8); // write to reg6 phase
                swim.ReadByte(REG14_CTRL);         // tst reg14 → clears bit7
                swim.ReadByte(REG8_CTRL);          // tst reg8  → clears bit4
                swim.ReadByte(REG13_CTRL);         // tst reg13 → sets bit6 → control = 0x40

                byte d2 = swim.ReadByte(REG14_CTRL); // read reg14 → returns status

                // CTS check (bit 5)
                if ((d2 & 0x20) != 0)
                    continue; // retry (shouldn't happen in stub — no drive)

                // Check for match
                byte masked = (byte)(d2 & MASK);
                if (masked == MASK)
                {
                    exitedClean = true;
                    break;
                }

                // Write MASK to reg15 → iwm_mode_w(0x17)
                swim.WriteByte(REG15_CTRL, MASK);
                swim.ReadByte(REG14_CTRL); // tst reg14
            }

            Assert.That(exitedClean, Is.True, "ROM detect loop must exit within 2 iterations");
            Assert.That(iteration, Is.EqualTo(2), "Should exit on exactly iteration 2 (after one mode write)");
        }

        // ── IwmModeW sets lower 5 bits of status — ported from legacy ──

        [Test]
        public void IwmModeW_SetsStatusBits()
        {
            SWIM1Controller swim = CreateSWIM1();

            // Bring control to 0xC0: need both bit6 and bit7 set.
            // Read reg13 (odd) → sets bit6.
            swim.ReadByte(REG13_CTRL);
            // Write reg15 (odd) → sets bit7 → control = 0xC0 → calls iwm_mode_w(data).
            swim.WriteByte(REG15_CTRL, 0x17);

            // Now read reg14 (even) → clears bit7 → control = 0x40 → returns status.
            byte status = swim.ReadByte(REG14_CTRL);

            // m_iwm_status = (0 & 0xE0) | (0x17 & 0x1F) = 0x17. Bit 7 is the drive sense line,
            // undriven with no drive enabled, so it is masked out of the compare.
            Assert.That(status & 0x7F, Is.EqualTo(0x17), "After iwm_mode_w(0x17): status low bits 0x17");
            Assert.That(status & 0x17, Is.EqualTo(0x17), "Lower 5 bits of status must be 0x17");
            Assert.That(status & 0x20, Is.EqualTo(0), "Bit 5 (CTS) must be clear for ROM detect to proceed");
        }

        // ── WHD register returns 0xBF on reset — ported from legacy ──

        [Test]
        public void WhdRegister_Returns0xBF_OnReset()
        {
            SWIM1Controller swim = CreateSWIM1();

            // To read WHD: need control & 0xC0 == 0x80.
            // Start: control = 0. Read reg12 (even, 12>>1=6) → CLEARS bit6.
            // Read reg15 (odd, 15>>1=7) → sets bit7. After: bit6=0, bit7=1 → control = 0x80 → reads return WHD.
            swim.ReadByte(REG12_CTRL); // reg12: even → clears bit6
            byte whd = swim.ReadByte(REG15_CTRL); // reg15: odd → sets bit7; returns WHD (control = 0x80)

            Assert.That(whd, Is.EqualTo((byte)0xBF), "WHD register must return 0xBF after reset (reference SWIM reset state)");
        }

        // ── Phase stepper bits (regs 0–7) ──

        [TestCase(0, 0, false)]  // reg 0: even → clears bit 0
        [TestCase(1, 0, true)]   // reg 1: odd  → sets   bit 0
        [TestCase(2, 1, false)]  // reg 2: even → clears bit 1
        [TestCase(3, 1, true)]   // reg 3: odd  → sets   bit 1
        [TestCase(4, 2, false)]
        [TestCase(5, 2, true)]
        [TestCase(6, 3, false)]
        [TestCase(7, 3, true)]
        public void Phase_OddAndEvenAccess_TogglesBit(int reg, int bit, bool set)
        {
            SWIM1Controller swim = CreateSWIM1();
            // Pre-set all phase bits so even-access clears one bit.
            swim.WriteByte(BASE + (uint)1 * 0x200, 0); // bit 0 set
            swim.WriteByte(BASE + (uint)3 * 0x200, 0); // bit 1 set
            swim.WriteByte(BASE + (uint)5 * 0x200, 0); // bit 2 set
            swim.WriteByte(BASE + (uint)7 * 0x200, 0); // bit 3 set
            Assert.That(swim.Phases, Is.EqualTo((byte)0x0F));

            swim.WriteByte(BASE + (uint)reg * 0x200, 0);
            int mask = 1 << bit;
            int expected = set ? (0x0F | mask) : (0x0F & ~mask);
            Assert.That(swim.Phases, Is.EqualTo((byte)expected));
        }

        // ── Read modes driven by m_iwm_control bits 7:6 ──

        [Test]
        public void Read_ControlMode00_ReturnsDataMode_0xFF()
        {
            SWIM1Controller swim = CreateSWIM1();
            // Control = 0 after reset; any read targeting a register that does not
            // change bits 7:6 leaves it at 0 → bits 7:6 == 00 → data mode → 0xFF.
            byte v = swim.ReadByte(BASE);
            Assert.That(v, Is.EqualTo((byte)0xFF));
        }

        [Test]
        public void Read_ControlMode40_ReturnsStatusWithNoDriveBit()
        {
            // Status mode (0x40) with the CSTIN (disk-in-place) register selected and no media:
            // bit 7 = 1 (no disk). CSTIN = CA0/CA1/CA2 all 0, SEL = 1 → register 1.
            SWIM1Controller swim = CreateSWIM1();
            swim.ReadByte(REG13_CTRL);    // sets bit6 → control = 0x40 (status mode)
            swim.ReadByte(BASE + 0x0000); // CA0 off
            swim.ReadByte(BASE + 0x0400); // CA1 off
            swim.ReadByte(BASE + 0x0800); // CA2 off
            swim.SetHeadSelect(true);     // SEL = 1 → CSTIN
            byte v = swim.ReadByte(REG14_CTRL);
            Assert.That(v, Is.EqualTo((byte)0x80), "Status mode, CSTIN selected, empty drive → no-disk bit set");
        }

        [Test]
        public void Read_ControlMode80_ReturnsWhd()
        {
            SWIM1Controller swim = CreateSWIM1();
            swim.ReadByte(REG12_CTRL); // clear bit6 (already 0)
            byte v = swim.ReadByte(REG15_CTRL); // odd → sets bit7; reg15 returns WHD when control = 0x80
            Assert.That(v, Is.EqualTo((byte)0xBF));
        }

        [Test]
        public void Read_ControlModeC0_Returns0xFF()
        {
            SWIM1Controller swim = CreateSWIM1();
            swim.ReadByte(REG13_CTRL); // sets bit6 → 0x40
            // Read reg15 (odd) → sets bit7 → control = 0xC0; in 0xC0 mode reads return 0xFF.
            byte v = swim.ReadByte(REG15_CTRL);
            Assert.That(v, Is.EqualTo((byte)0xFF));
        }

        // ── Tick is a no-op ──

        [Test]
        public void Tick_DoesNotThrow_AndDoesNotChangeState()
        {
            SWIM1Controller swim = CreateSWIM1();
            swim.WriteByte(REG6_PHASE, 0xBE);
            byte phasesBefore = swim.Phases;
            swim.Tick();
            swim.Tick();
            swim.Tick();
            Assert.That(swim.Phases, Is.EqualTo(phasesBefore));
        }

        // ── MachineBuilder integration ──

        [Test]
        public void MachineBuilder_AttachMemoryDevice_ReadsHitTheChip()
        {
            SWIM1Controller swim = new SWIM1Controller(BASE, LENGTH, "SWIM1-MB");
            swim.Reset();

            SystemBus.SystemBus bus = new MachineBuilder().Build();
            bus.AttachMemoryDevice(swim);

            // Drive the chip through the bus: read reg13 to set bit6, then reg14 returns the
            // status (0 after reset; bit 7 is the undriven drive sense and is masked out).
            // The point of this test is that the bus read reaches the chip's register logic.
            bus.ReadMemory(REG13_CTRL);
            byte status = bus.ReadMemory(REG14_CTRL);
            Assert.That(status & 0x7F, Is.EqualTo(0x00));
        }

        [Test]
        public void MachineBuilder_AttachMemoryDevice_WritesHitTheChip_NoThrow()
        {
            SWIM1Controller swim = new SWIM1Controller(BASE, LENGTH, "SWIM1-MB");
            swim.Reset();

            SystemBus.SystemBus bus = new MachineBuilder().Build();
            bus.AttachMemoryDevice(swim);

            // Walk every register slot and write — must not throw.
            for (int reg = 0; reg < 16; reg++)
            {
                bus.WriteMemory(BASE + (uint)reg * 0x200, 0xA5);
            }
            Assert.Pass();
        }

        [Test]
        public void IMemoryDevice_Surface_IsExposed()
        {
            SWIM1Controller swim = new SWIM1Controller(BASE, LENGTH);
            IMemoryDevice mem = swim;
            Assert.That(mem.StartAddress, Is.EqualTo(BASE));
            Assert.That(mem.EndAddress, Is.EqualTo(END));
            Assert.That(mem.Size, Is.EqualTo(LENGTH));
            Assert.That(mem.IsMappedAddress(BASE + 0x100), Is.True);
        }

        // ── Chip browser metadata (retrocore-chip-cli-decoration) ───────────

        [Test]
        public void ChipRegisterMap_DeclaresStride0x200_With16SoftSwitches()
        {
            RetroCore.Abstractions.Chips.ChipRegisterMapAttribute? map =
                (RetroCore.Abstractions.Chips.ChipRegisterMapAttribute?)
                System.Attribute.GetCustomAttribute(typeof(SWIM1Controller),
                    typeof(RetroCore.Abstractions.Chips.ChipRegisterMapAttribute));

            Assert.That(map, Is.Not.Null, "SWIM1 must declare [ChipRegisterMap]");
            Assert.That(map!.RegisterEnum, Is.EqualTo(typeof(SwimRegister)));
            Assert.That(map.Stride, Is.EqualTo(0x200), "soft-switch stride is 0x200");

            System.Reflection.FieldInfo[] fields =
                typeof(SwimRegister).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            Assert.That(fields.Length, Is.EqualTo(16), "16 soft-switches");
            for (int i = 0; i < fields.Length; i++)
            {
                System.ComponentModel.DescriptionAttribute? d =
                    (System.ComponentModel.DescriptionAttribute?)System.Attribute.GetCustomAttribute(
                        fields[i], typeof(System.ComponentModel.DescriptionAttribute));
                Assert.That(d, Is.Not.Null, $"{fields[i].Name} must carry a [Description]");
            }
        }

        // ── ISM mode (Integrated Sander Machine) ────────────────────────────
        // The Mac IIci POST switches IWM→ISM with a 4-write "knock" to register 15
        // (data bit 0x40 pattern 1,0,1,1), then tests the ISM register file. In ISM
        // mode the decode is reg&7: reg 4 = phases. The POST writes reg4 (0x800) and
        // reads reg12 (0x1800) — both decode to ISM reg 4 — so the byte round-trips.
        // The expected echoes 0xF5/0xF6/0xF7 were captured IN SITU from the reference emulator.

        const uint REG4_ISMPHASE = BASE + 0x0800;   // ISM reg 4 (phases) — write side (0x800)
        const uint REG12_ISMALIAS = BASE + 0x1800;  // reg 12; in ISM (12 & 7 = 4) aliases phases — read side
        const uint REG6_ISMMODE = BASE + 0x0C00;    // ISM reg 6 (write side: mode-clear)
        const uint REG14_ISMSTATUS = BASE + 0x1C00; // ISM reg 14 (read side of reg 6: the mode register read back as status)
        const uint REG11_ISMPARAMREAD = BASE + 0x1600; // ISM reg 11 (read side of reg 3: parameter RAM)

        /// <summary>
        /// Performs the IWM→ISM mode-switch knock: four writes of the MODE register with bit 0x40 =
        /// 1,0,1,1. The mode register is selected by L7 = 1, L6 = 1, MotorOn = 0 (SWIM User's
        /// Reference state table), so L6 goes on first and the drive enable must be off.
        /// </summary>
        static void KnockToIsm(SWIM1Controller swim)
        {
            swim.ReadByte(REG8_CTRL);         // MotorOn off
            swim.ReadByte(REG13_CTRL);        // L6 on
            swim.WriteByte(REG15_CTRL, 0x57); // L7 on: mode write, bit6=1
            swim.WriteByte(REG15_CTRL, 0x17); // bit6=0
            swim.WriteByte(REG15_CTRL, 0x57); // bit6=1
            swim.WriteByte(REG15_CTRL, 0x57); // bit6=1 -> switch to ISM
        }

        [Test]
        public void IsmKnock_SwitchesToIsmMode()
        {
            SWIM1Controller swim = CreateSWIM1();
            KnockToIsm(swim);
            // The status register (reg 14) reads the mode register back, with the 0x40 (ISM) bit set.
            byte mode = swim.ReadByte(REG14_ISMSTATUS);
            Assert.That(mode & 0x40, Is.EqualTo(0x40), "after the knock, ISM-mode bit 0x40 must be set");
        }

        [Test]
        public void IsmKnock_RequiresExactBitPattern_NotTriggeredByPlainWrites()
        {
            SWIM1Controller swim = CreateSWIM1();
            // Four reg-15 writes that do NOT follow the 1,0,1,1 data-bit-0x40 pattern.
            swim.WriteByte(REG15_CTRL, 0x17); // bit6=0 (wrong first step)
            swim.WriteByte(REG15_CTRL, 0x17);
            swim.WriteByte(REG15_CTRL, 0x17);
            swim.WriteByte(REG15_CTRL, 0x17);
            // Still IWM mode: a reg-12 read returns the IWM whd/data path, not phases.
            // Easiest check: reg 6 read in IWM mode is a control strobe, not 0x40-mode byte.
            // Assert we did NOT switch: write reg4 then read reg12 must NOT echo.
            swim.WriteByte(REG4_ISMPHASE, 0x5A);
            Assert.That(swim.ReadByte(REG12_ISMALIAS), Is.Not.EqualTo((byte)0x5A),
                "without the correct knock pattern the chip stays in IWM mode (no phases echo)");
        }

        [Test]
        public void Ism_PhasesRegister_EchoesWrittenByte_MacIIciPostReadBack()
        {
            // The exact Mac IIci POST read-back test (ROM+0x453F0): after the knock,
            // write reg4 (0x800) then read reg12 (0x1800); both decode to ISM reg 4
            // (phases) so the byte round-trips. In-situ the reference emulator returned 0xF5/0xF6/0xF7.
            SWIM1Controller swim = CreateSWIM1();
            KnockToIsm(swim);

            byte[] pattern = { 0xF5, 0xF6, 0xF7 };
            for (int i = 0; i < pattern.Length; i++)
            {
                swim.WriteByte(REG4_ISMPHASE, pattern[i]);
                Assert.That(swim.ReadByte(REG12_ISMALIAS), Is.EqualTo(pattern[i]),
                    $"ISM phases echo: write reg4=0x{pattern[i]:X2} -> read reg12 must return 0x{pattern[i]:X2}");
            }
        }

        [Test]
        public void Ism_FullPostSequence_ReachesPassPath()
        {
            // Replays the full captured SWIM access sequence from the in-situ reference-emulator
            // trace (ROM+0x453BA..0x45422): IWM strobes, the knock, then the three
            // write-reg4 / read-reg12 echoes. All three must match → the ROM's
            // cmp/bne falls through to the pass path instead of D6=-2 fail.
            SWIM1Controller swim = CreateSWIM1();

            // IWM-mode strobes (reg 10/14/8/13 reads) preceding the knock.
            swim.ReadByte(BASE + 0x1400); // reg 10
            swim.ReadByte(BASE + 0x1C00); // reg 14
            swim.ReadByte(BASE + 0x1000); // reg 8
            swim.ReadByte(BASE + 0x1A00); // reg 13
            // The knock.
            KnockToIsm(swim);

            byte[] pattern = { 0xF5, 0xF6, 0xF7 };
            for (int i = 0; i < pattern.Length; i++)
            {
                swim.WriteByte(REG4_ISMPHASE, pattern[i]);
                Assert.That(swim.ReadByte(REG12_ISMALIAS), Is.EqualTo(pattern[i]),
                    $"full POST sequence round {i}: expected 0x{pattern[i]:X2}");
            }
        }

        [Test]
        public void Ism_ParamRegister_AutoIncrementsAndReadsBack()
        {
            // ISM reg 3 (param) is an auto-incrementing 16-entry window; writing then
            // reading back from index 0 must return the written values in order.
            SWIM1Controller swim = CreateSWIM1();
            KnockToIsm(swim);

            uint param = BASE + 0x0600; // reg 3
            swim.WriteByte(param, 0x11);
            swim.WriteByte(param, 0x22);
            swim.WriteByte(param, 0x33);
            // Reset the param index back to 0 via a mode-clear write (any access to reg 6 clears idx).
            swim.WriteByte(REG6_ISMMODE, 0x00); // mode-clear with data 0 — resets param idx, keeps ISM
            // Reads are on the A3 = 1 side: reg 11 is the parameter RAM read register.
            Assert.That(swim.ReadByte(REG11_ISMPARAMREAD), Is.EqualTo((byte)0x11));
            Assert.That(swim.ReadByte(REG11_ISMPARAMREAD), Is.EqualTo((byte)0x22));
            Assert.That(swim.ReadByte(REG11_ISMPARAMREAD), Is.EqualTo((byte)0x33));
        }

        /// <summary>
        /// The IIci ROM reads GCR through the SWIM set the way the SWIM User's Reference describes
        /// (pp. 19, 23, 25): clear the error register, toggle clear-FIFO, set ACTION, wait for
        /// handshake bit 7, and the first byte - read through the MARK register - is the mark the
        /// chip found after the sync field, not whatever was under the head. The next bytes are
        /// data; a mark taken through the data register sets error bit 1.
        /// </summary>
        [Test]
        public void Ism_ReadAfterAction_DeliversTheMarkAfterTheSyncField_First()
        {
            byte[] image = new byte[819200];
            for (int i = 0; i < 512; i++) image[i] = (byte)(i * 3);
            SWIM1Controller swim = CreateSWIM1();
            swim.ControllerId = "floppy0";
            swim.IsMountedCallback = (c, u) => u == 0;
            swim.BlockReadCallback = (c, u, position, count) =>
            {
                byte[] buf = new byte[count];
                for (int i = 0; i < count && position + i < image.Length; i++) buf[i] = image[position + i];
                return buf;
            };
            // As the ROM does: mode $17 first (bit 2 = no enable hold, so MotorOn can be dropped and
            // the mode register written at once), then start the motor through the IWM set, drop
            // the MotorOn latch, and switch register sets.
            swim.ReadByte(REG13_CTRL);
            swim.ReadByte(REG15_CTRL);
            swim.WriteByte(REG15_CTRL, 0x17);
            swim.ReadByte(REG14_CTRL);
            EnableInternalDrive(swim);
            StartMotor(swim);
            swim.ReadByte(REG8_CTRL);                   // MotorOn latch off: the mode register is reachable
            KnockToIsm(swim);
            Assert.That(swim.DiagInIsmMode, Is.True, "the ISM register set is selected");
            swim.WriteByte(BASE + 0x0A00, 0x44);        // setup (reg 5): GCR mode (bit 2), trans-space bypass (bit 6)
            swim.WriteByte(BASE + 0x0E00, 0x82);        // mode set (reg 7): MotorOn + drive 1
            const uint ModeClear = BASE + 0x0C00, ModeSet = BASE + 0x0E00, Handshake = BASE + 0x1E00, Mark = BASE + 0x1200, Data = BASE + 0x1000, Error = BASE + 0x1400;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                swim.ReadByte(Error);                   // clear the error register
                swim.WriteByte(ModeClear, 0x18);        // write and ACTION off
                swim.WriteByte(ModeSet, 0x01);          // toggle clear FIFO
                swim.WriteByte(ModeClear, 0x01);
                swim.WriteByte(ModeSet, 0x08);          // ACTION: go
                int t = 0;
                while ((swim.ReadByte(Handshake) & 0x80) == 0 && t++ < 2_000_000) swim.Tick();
                Assert.That(t, Is.LessThan(2_000_000), "a byte must arrive within a rotation");
                Assert.That(swim.ReadByte(Handshake) & 0x01, Is.EqualTo(0x01), "the first byte after ACTION is flagged as a mark");
                byte mark = swim.ReadByte(Mark);
                Assert.That(mark, Is.EqualTo(MacGcrCodec.Mark1), "attempt " + attempt + ": the first byte is the field's first mark byte, D5");
                // The two marks that follow, then the field, come through the data register with no error.
                byte second = ReadIsmDataByte(swim, Handshake, Data);
                byte third = ReadIsmDataByte(swim, Handshake, Data);
                Assert.That(second, Is.EqualTo(MacGcrCodec.Mark2));
                Assert.That(third == MacGcrCodec.AddressMark3 || third == MacGcrCodec.DataMark3, Is.True, "an address or a data field");
                Assert.That(swim.ReadByte(Error), Is.EqualTo(0), "no error reading marks the documented way");
            }
            // A mark taken through the DATA register is an error.
            swim.WriteByte(ModeClear, 0x18);
            swim.WriteByte(ModeSet, 0x01);
            swim.WriteByte(ModeClear, 0x01);
            swim.WriteByte(ModeSet, 0x08);
            ReadIsmDataByte(swim, Handshake, Data);
            Assert.That(swim.ReadByte(Error) & 0x02, Is.EqualTo(0x02), "error bit 1: a mark byte was read from the data register");
        }

        static byte ReadIsmDataByte(SWIM1Controller swim, uint handshake, uint data)
        {
            int t = 0;
            while ((swim.ReadByte(handshake) & 0x80) == 0 && t++ < 2_000_000) swim.Tick();
            return swim.ReadByte(data);
        }

        [Test]
        public void Ism_Mode0Write_With0x40_SwitchesBackToIwm()
        {
            // Writing the ISM mode0 register (reg 6) with bit 0x40 set clears the
            // ISM-active bit → the chip returns to IWM mode.
            SWIM1Controller swim = CreateSWIM1();
            KnockToIsm(swim);
            Assert.That(swim.ReadByte(REG14_ISMSTATUS) & 0x40, Is.EqualTo(0x40), "in ISM mode first");

            swim.WriteByte(REG6_ISMMODE, 0x40); // mode0: clear bit 0x40 -> back to IWM

            // Back in IWM mode: the phases echo no longer works (reg4/reg12 are IWM switches).
            swim.WriteByte(REG4_ISMPHASE, 0x5A);
            Assert.That(swim.ReadByte(REG12_ISMALIAS), Is.Not.EqualTo((byte)0x5A),
                "after switching back to IWM mode the ISM phases echo must stop");
        }

        [Test]
        public void Peek_DoesNotToggleSoftSwitch_ButLiveReadDoes()
        {
            SWIM1Controller swim = CreateSWIM1();

            // reg 1 = Phase0Set (odd → sets stepper phase bit 0). Byte addr = BASE + 1*0x200.
            uint phase0Set = BASE + 0x200;
            byte phasesBefore = swim.Phases;

            // Peeking must NOT toggle the phase soft-switch, repeatedly.
            swim.PeekByte(phase0Set);
            swim.PeekByte(phase0Set);
            Assert.That(swim.Phases, Is.EqualTo(phasesBefore), "PeekByte must not toggle the stepper-phase soft-switch");

            // A live read DOES toggle it (sets phase bit 0).
            swim.ReadByte(phase0Set);
            Assert.That(swim.Phases & 0x01, Is.Not.EqualTo(0), "live ReadByte must set stepper phase bit 0");
        }

        // ── Block-device storage surface (HasMedia drives the no-disk bit) ──
        // The SWIM1 is a block device on the standard storage contract, exactly
        // like SCSIFullDevice: the machine wires IsMountedCallback from the
        // MachineStorageManager keyed by (ControllerId, DeviceUnit). The status
        // "no disk" sense (bit 7, INVERTED) is driven by that mount-state — a
        // mounted image clears bit7, an empty drive sets it. With no callback
        // wired (default) the chip stays diskless (bit7 = 1), unchanged.

        /// <summary>
        /// Read the SWIM1 status with the CSTIN (disk-in-place) register selected, so bit 7
        /// is the no-disk sense. Status mode = Q6 on; register 1 = CA0/CA1/CA2 all 0 + SEL = 1.
        /// </summary>
        static byte ReadStatus(SWIM1Controller swim)
        {
            EnableInternalDrive(swim);    // only an ENABLED drive drives the sense line
            swim.ReadByte(REG13_CTRL);    // Q6 on → control = 0x40 (status mode)
            swim.ReadByte(BASE + 0x0000); // CA0 off
            swim.ReadByte(BASE + 0x0400); // CA1 off
            swim.ReadByte(BASE + 0x0800); // CA2 off
            swim.SetHeadSelect(true);     // SEL = 1 → register 1 (CSTIN)
            return swim.ReadByte(REG14_CTRL); // bit7 = CSTIN sense (1 = no disk, 0 = disk in place)
        }

        [Test]
        public void Status_NoDriveBitSet_WhenNoMountCallbackWired()
        {
            // Default: no IsMountedCallback wired → HasMedia()==false → bit7 = 1 (no disk).
            SWIM1Controller swim = CreateSWIM1();
            Assert.That(ReadStatus(swim) & 0x80, Is.EqualTo(0x80),
                "with no storage wired the no-disk bit (bit7) must be set");
        }

        [Test]
        public void Status_NoDriveBitSet_WhenCallbackReportsUnmounted()
        {
            // Callback wired but reports unmounted → bit7 = 1 (no disk).
            SWIM1Controller swim = CreateSWIM1();
            swim.ControllerId = "floppy0";
            swim.IsMountedCallback = (controllerId, unit) => false;
            Assert.That(ReadStatus(swim) & 0x80, Is.EqualTo(0x80),
                "an empty drive must set the no-disk bit (bit7)");
        }

        [Test]
        public void Status_NoDriveBitClears_WhenMediaMounted()
        {
            // Callback wired and reports mounted for (floppy0, 0) → bit7 = 0 (disk present).
            SWIM1Controller swim = CreateSWIM1();
            swim.ControllerId = "floppy0";
            swim.IsMountedCallback = (controllerId, unit) =>
                controllerId == "floppy0" && unit == 0;
            Assert.That(ReadStatus(swim) & 0x80, Is.EqualTo(0x00),
                "a mounted image must clear the no-disk bit (bit7)");
        }

        [Test]
        public void HasMedia_DrivenByWiredMountCallback()
        {
            SWIM1Controller swim = CreateSWIM1();
            Assert.That(swim.HasMedia(0), Is.False, "no callback → no media");
            Assert.That(swim.HasMedia(1), Is.False, "no callback → no media");

            // Drive 1 (external) reads storage unit 1 by default.
            swim.ControllerId = "floppy0";
            bool mounted = false;
            swim.IsMountedCallback = (controllerId, unit) => mounted && unit == 1;
            Assert.That(swim.HasMedia(1), Is.False, "callback reports unmounted");

            mounted = true;
            Assert.That(swim.HasMedia(1), Is.True, "callback reports mounted for the external drive's unit");
            Assert.That(swim.HasMedia(0), Is.False, "the internal drive's unit is still empty");
        }

        [Test]
        public void Sense_IsHigh_WhenNoDriveIsEnabled()
        {
            // With control bit 4 clear no drive drives the sense line: every register reads 1,
            // even CSTIN with a disk in the internal drive.
            SWIM1Controller swim = CreateSWIM1();
            swim.ControllerId = "floppy0";
            swim.IsMountedCallback = (c, u) => u == 0;
            swim.ReadByte(REG13_CTRL);    // status mode
            SetStateControlLines(swim, 0, 0, 0);
            swim.SetHeadSelect(true);     // CSTIN
            Assert.That(ReadSonySense(swim), Is.True, "no drive enabled → CSTIN sense floats high");
            Assert.That(swim.EnabledDrive, Is.EqualTo(-1));
        }

        [Test]
        public void DriveSelect_Bit5_PicksInternalOrExternalDrive()
        {
            // A disk in the external drive only: CSTIN is low for the external drive and high for
            // the internal one, decided by control bit 5 (intDrive / extDrive).
            SWIM1Controller swim = CreateSWIM1();
            swim.ControllerId = "floppy0";
            swim.IsMountedCallback = (c, u) => u == 1;

            EnableInternalDrive(swim);
            Assert.That(swim.EnabledDrive, Is.EqualTo(0));
            EnterSonyStatusMode(swim);
            SetStateControlLines(swim, 0, 0, 0);
            swim.SetHeadSelect(true);     // CSTIN
            Assert.That(ReadSonySense(swim), Is.True, "internal drive is empty → CSTIN high");

            EnableExternalDrive(swim);
            Assert.That(swim.EnabledDrive, Is.EqualTo(1));
            Assert.That(ReadSonySense(swim), Is.False, "external drive has a disk → CSTIN low");

            // Drive-installed answers 0 for both connectors (both carry a drive by default).
            SetStateControlLines(swim, 1, 1, 1);
            swim.SetHeadSelect(true);     // DRVIN (CA2 CA1 CA0 SEL = 1111)
            Assert.That(ReadSonySense(swim), Is.False, "external drive is installed");
            EnableInternalDrive(swim);
            Assert.That(ReadSonySense(swim), Is.False, "internal drive is installed");
        }

        [Test]
        public void DriveSelect_UninstalledExternalDrive_ReadsNoDrive()
        {
            SWIM1Controller swim = CreateSWIM1();
            swim.SetDriveInstalled(1, false);
            swim.ControllerId = "floppy0";
            swim.IsMountedCallback = (c, u) => true;
            EnableExternalDrive(swim);
            EnterSonyStatusMode(swim);
            SetStateControlLines(swim, 1, 1, 1);
            swim.SetHeadSelect(true);     // DRVIN (1111)
            Assert.That(ReadSonySense(swim), Is.True, "an empty connector pulls nothing low");
            Assert.That(swim.HasMedia(1), Is.False, "an absent drive can hold no disk");
        }

        [Test]
        public void StatusRegister_Bit5_ReportsDriveEnable()
        {
            SWIM1Controller swim = CreateSWIM1();
            swim.ReadByte(REG13_CTRL);    // status mode
            Assert.That(swim.ReadByte(REG14_CTRL) & 0x20, Is.EqualTo(0x00), "no drive enabled → status bit 5 clear");
            // Mode bit 2 set ("no motor-off delay") drops the drive the moment enable clears. The
            // mode register is at L7 = 1, L6 = 1, MotorOn = 0, so it is written before the enable.
            swim.ReadByte(REG15_CTRL);        // Q7 on → mode register selected
            swim.WriteByte(REG15_CTRL, 0x17); // mode 0x17 (bit 2 set)
            swim.ReadByte(REG14_CTRL);        // Q7 off → status mode
            EnableInternalDrive(swim);
            Assert.That(swim.ReadByte(REG14_CTRL) & 0x20, Is.EqualTo(0x20), "drive enabled → status bit 5 set");
            swim.ReadByte(REG8_ENABLE_OFF);
            Assert.That(swim.EnabledDrive, Is.EqualTo(-1), "enable off with mode bit 2 set → no drive at once");
            Assert.That(swim.ReadByte(REG14_CTRL) & 0x20, Is.EqualTo(0x00));
        }

        [Test]
        public void MotorOffDelay_KeepsDriveEnabled_UntilItRunsOut_WhenModeBit2Clear()
        {
            SWIM1Controller swim = CreateSWIM1(); // mode bits all clear after reset
            EnableInternalDrive(swim);
            swim.ReadByte(REG8_ENABLE_OFF);
            Assert.That(swim.EnabledDrive, Is.EqualTo(0), "with the 1-second delay in force the drive stays enabled");
            // The hold is 2^23 +/- 100 FCLK periods (SWIM User's Reference); one Tick is one FCLK period.
            for (int i = 0; i < (1 << 23) - 100; i++) swim.Tick();
            Assert.That(swim.EnabledDrive, Is.EqualTo(0), "just short of 2^23 FCLK the drive is still enabled");
            for (int i = 0; i < 200; i++) swim.Tick();
            Assert.That(swim.EnabledDrive, Is.EqualTo(-1), "after the delay the drive is deselected");
        }

        [Test]
        public void Eject_RaisesDiskEjected_ForTheEnabledDrive_AndClearsItsReadPath()
        {
            SWIM1Controller swim = CreateSWIM1();
            bool mounted1 = true;
            swim.ControllerId = "floppy0";
            swim.IsMountedCallback = (c, u) => u == 1 && mounted1;
            swim.BlockReadCallback = (c, u, position, count) => new byte[count];
            int ejected = -1;
            swim.DiskEjected += drive => { ejected = drive; mounted1 = false; }; // the machine unmounts

            EnableExternalDrive(swim);
            swim.SetHeadSelect(false);
            // EJECT = register 7 (CA0=1 CA1=1 CA2=1 SEL=0), latched by LSTRB.
            SetStateControlLines(swim, 1, 1, 1);
            StrobeLstrb(swim);
            Assert.That(ejected, Is.EqualTo(1), "the enabled (external) drive ejected");

            EnterSonyStatusMode(swim);
            SetStateControlLines(swim, 0, 0, 0);
            swim.SetHeadSelect(true);     // CSTIN
            Assert.That(ReadSonySense(swim), Is.True, "after the eject the drive reports no disk");
        }

        [Test]
        public void Eject_OnEmptyDrive_DoesNothing()
        {
            SWIM1Controller swim = CreateSWIM1();
            int ejected = -1;
            swim.DiskEjected += drive => ejected = drive;
            EnableInternalDrive(swim);
            swim.SetHeadSelect(false);
            SetStateControlLines(swim, 1, 1, 1);
            StrobeLstrb(swim);
            Assert.That(ejected, Is.EqualTo(-1), "nothing to eject, nothing raised");
        }

        [Test]
        public void NotifyMediaChanged_ServesTheNewDisk_NotTheOldTrack()
        {
            // Encode a track from disk A, swap in disk B on the same drive, and the served
            // stream must decode to B's sector 0 — the old track must not survive the swap.
            byte[] diskA = new byte[819200];
            byte[] diskB = new byte[819200];
            for (int i = 0; i < 512; i++) { diskA[i] = 0x11; diskB[i] = (byte)(i & 0xFF); }
            byte[] current = diskA;

            SWIM1Controller swim = CreateSWIM1();
            swim.ControllerId = "floppy0";
            swim.IsMountedCallback = (c, u) => u == 0;
            swim.BlockReadCallback = (c, u, position, count) =>
            {
                byte[] buf = new byte[count];
                for (int i = 0; i < count && position + i < current.Length; i++) buf[i] = current[position + i];
                return buf;
            };
            EnableInternalDrive(swim);
            EnterDataMode(swim);
            for (int i = 0; i < 100; i++) ReadGcrByteTimed(swim); // the track from disk A is now encoded
            Assert.That(swim.DiagEncodedTrack, Is.EqualTo(0));

            current = diskB;
            swim.NotifyMediaChanged(0);
            Assert.That(swim.DiagEncodedTrack, Is.EqualTo(-1), "the encoded track is forgotten on a disk change");

            // Disk-change latch is set by the insertion (sense register 3 reads the inverse: 0).
            EnterSonyStatusMode(swim);
            SetStateControlLines(swim, 1, 1, 0);
            swim.SetHeadSelect(false);    // reg 3 = DiskChange
            Assert.That(ReadSonySense(swim), Is.False, "disk-change latch set after the new disk went in");

            EnterDataMode(swim);
            Assert.That(StreamDecodesSector0(swim, diskB), Is.True, "the stream now carries disk B's sector 0");
        }

        /// <summary>Read the data stream until a data field decodes, and compare it with <paramref name="image"/>'s sector 0.</summary>
        static bool StreamDecodesSector0(SWIM1Controller swim, byte[] image)
        {
            // More than one full track (9,528 bytes on track 0): the head may be anywhere on the
            // track when the read starts, and sector 0 comes round once per rotation.
            const int Count = 12_000;
            byte[] stream = new byte[Count];
            for (int i = 0; i < Count; i++) stream[i] = ReadGcrByteTimed(swim);
            byte[] sector0 = new byte[512];
            Array.Copy(image, sector0, 512);
            for (int i = 0; i + 4 + MacGcrCodec.DataFieldNibbles < stream.Length; i++)
            {
                if (stream[i] == 0xD5 && stream[i + 1] == 0xAA && stream[i + 2] == 0xAD)
                {
                    ReadOnlySpan<byte> field = new ReadOnlySpan<byte>(stream, i + 4, MacGcrCodec.DataFieldNibbles);
                    byte[] outData = new byte[512];
                    byte[] outTag = new byte[12];
                    if (MacGcrCodec.DecodeDataField(field, outTag, outData))
                    {
                        // The stream may be anywhere on the track: keep scanning until the sector
                        // with the expected bytes comes round.
                        bool same = true;
                        for (int k = 0; k < 512; k++) if (outData[k] != sector0[k]) { same = false; break; }
                        if (same) return true;
                    }
                }
            }
            return false;
        }

        [Test]
        public void SensingRdData0OrRdData1_ConfiguresTheSideTheDriveReads()
        {
            // An 800K image: side 0 of track 0 is sectors 0-11, side 1 of track 0 starts at
            // sector 12 (byte 6144). Sensing RDDATA0 (CA2 CA1 CA0 SEL = 1000) puts the drive on the
            // lower head, sensing RDDATA1 (1001) on the upper head (Parker; Inside Macintosh III-35).
            byte[] image = new byte[819200];
            for (int i = 0; i < 512; i++) { image[i] = 0x11; image[12 * 512 + i] = (byte)(0x80 | (i & 0x7F)); }
            byte[] side0 = new byte[512];
            byte[] side1 = new byte[512];
            Array.Copy(image, 0, side0, 0, 512);
            Array.Copy(image, 12 * 512, side1, 0, 512);

            SWIM1Controller swim = CreateSWIM1();
            swim.ControllerId = "floppy0";
            swim.IsMountedCallback = (c, u) => u == 0;
            swim.DeviceInfoCallback = (c, u) => new RetroCore.Abstractions.Storage.DeviceInfo { Size = image.Length, IsReadOnly = true };
            swim.BlockReadCallback = (c, u, position, count) =>
            {
                byte[] buf = new byte[count];
                for (int i = 0; i < count && position + i < image.Length; i++) buf[i] = image[position + i];
                return buf;
            };
            EnterDataMode(swim);

            SenseRdData(swim, upper: false);
            Assert.That(StreamDecodesSector0(swim, side0), Is.True, "RDDATA0 sensed: the lower head, side 0");
            SenseRdData(swim, upper: true);
            Assert.That(StreamDecodesSector0(swim, side1), Is.True, "RDDATA1 sensed: the upper head, side 1");
            SenseRdData(swim, upper: false);
            Assert.That(StreamDecodesSector0(swim, side0), Is.True, "RDDATA0 sensed again: side 0");
        }

        /// <summary>Sense RDDATA0 (SEL low) or RDDATA1 (SEL high) through the status register, then return to the data register.</summary>
        static void SenseRdData(SWIM1Controller swim, bool upper)
        {
            EnterSonyStatusMode(swim);
            SetStateControlLines(swim, 0, 0, 1); // CA2 on, CA1 off, CA0 off
            swim.SetHeadSelect(upper);
            ReadSonySense(swim);
            swim.ReadByte(BASE + 0x1800); // Q6 off: back to the data register
            swim.ReadByte(BASE + 0x1C00); // Q7 off
        }

        [Test]
        public void SeBoard_Bit5IsTheExternalDrive_AndPa4PicksTheInternalBay()
        {
            SWIM1Controller swim = new SWIM1Controller(BASE, 0x2000, "SWIM1");
            swim.Reset();
            swim.DriveSelectBoard = SwimDriveSelectBoard.SePortA4;

            EnableInternalDrive(swim);                 // bit 5 clear, PA4 low: the upper internal bay, our drive 0
            Assert.That(swim.EnabledDrive, Is.EqualTo(0));

            EnableExternalDrive(swim);                 // bit 5 set: the external drive, whatever PA4 says
            Assert.That(swim.EnabledDrive, Is.EqualTo(1));
            swim.SetBoardDriveSelectLine(true);
            Assert.That(swim.EnabledDrive, Is.EqualTo(1));

            EnableInternalDrive(swim);                 // bit 5 clear, PA4 high: the lower internal bay, empty
            Assert.That(swim.EnabledDrive, Is.EqualTo(-1));

            swim.SetBoardDriveSelectLine(false);       // PA4 low again: the upper bay
            Assert.That(swim.EnabledDrive, Is.EqualTo(0));
        }

        [Test]
        public void TwoDrives_KeepSeparateHeadPositions()
        {
            SWIM1Controller swim = CreateSWIM1();
            swim.ControllerId = "floppy0";
            swim.IsMountedCallback = (c, u) => true;

            // Step the internal drive off track 0.
            EnableInternalDrive(swim);
            swim.SetHeadSelect(false);
            SetStateControlLines(swim, 0, 0, 0); StrobeLstrb(swim); // StepDirNext
            SetStateControlLines(swim, 1, 0, 0); StrobeLstrb(swim); // StepOn

            // The external drive is still at track 0.
            EnableExternalDrive(swim);
            EnterSonyStatusMode(swim);
            SetStateControlLines(swim, 0, 1, 0);
            swim.SetHeadSelect(true);     // NotTrackZero (reg 10)
            Assert.That(ReadSonySense(swim), Is.False, "external drive head is at track 0");

            EnableInternalDrive(swim);
            Assert.That(ReadSonySense(swim), Is.True, "internal drive head has moved off track 0");
        }

        // ── GCR read-data stream (Apple 3.5" 6-and-2) ───────────────────────
        // With media mounted and the controller in IWM data mode (control & 0xC0
        // == 0x00), the data register serves the current (track,side) as a
        // circular GCR nibble stream. This test proves the served stream is
        // decodable back to the mounted sector-0 data.

        /// <summary>Put the controller in IWM data mode (control bits 7:6 = 00).</summary>
        static void EnterDataMode(SWIM1Controller swim)
        {
            // The read-data register carries the ENABLED drive's flux; enable the internal
            // drive first (a test that wants the external one re-selects after this) and start
            // its motor: the enable alone does not turn the disk, the MOTORON register does.
            EnableInternalDrive(swim);
            StartMotor(swim);
            // After reset control = 0 (data mode already). Explicitly clear bit6
            // (reg 12 even) and bit7 (reg 14 even) to be sure.
            swim.ReadByte(BASE + 0x1800); // reg 12 even → clear bit6
            swim.ReadByte(BASE + 0x1C00); // reg 14 even → clear bit7
        }

        /// <summary>
        /// Read one GCR byte off the data register the way the driver does: a GCR byte shifts
        /// in by TIME (Tick), not per read, so poll the data register's high "valid" bit —
        /// ticking the shift register between polls — and consume the byte once it is valid.
        /// </summary>
        static byte ReadGcrByteTimed(SWIM1Controller swim)
        {
            for (int t = 0; t < 4000; t++)
            {
                if ((swim.PeekByte(BASE) & 0x80) != 0)
                {
                    return swim.ReadByte(BASE); // valid byte ready → consume it
                }
                swim.Tick();
            }
            return swim.ReadByte(BASE);
        }

        [Test]
        public void DataRegister_StreamsValidGcr_WhenMounted()
        {
            // Synthetic 819200-byte (800K) raw image. Sector 0 carries a known
            // pattern so we can scan the served stream, find the data-field sync
            // mark (D5 AA AD), decode, and confirm the bytes come back.
            const int ImageBytes = 819200;
            byte[] image = new byte[ImageBytes];

            // Sector 0 (byte offset 0..511) = known pattern i*7+3 mod 256.
            byte[] sector0 = new byte[512];
            for (int i = 0; i < sector0.Length; i++)
            {
                sector0[i] = (byte)((i * 7 + 3) & 0xFF);
                image[i] = sector0[i];
            }

            SWIM1Controller swim = CreateSWIM1();
            swim.ControllerId = "floppy0";
            swim.IsMountedCallback = (controllerId, unit) => controllerId == "floppy0" && unit == 0;
            swim.BlockReadCallback = (controllerId, unit, position, count) =>
            {
                byte[] buf = new byte[count];
                long n = position + count <= image.Length ? count : (image.Length - position);
                for (int i = 0; i < n; i++)
                {
                    buf[i] = image[position + i];
                }
                return buf;
            };

            EnterDataMode(swim);

            // Read a healthy window of nibbles off the data register (reg 0 / data
            // mode). One full track-0 sector address+data field is ~750 bytes;
            // read enough to capture at least one whole data field.
            const int Count = 4000;
            byte[] stream = new byte[Count];
            for (int i = 0; i < Count; i++)
            {
                stream[i] = ReadGcrByteTimed(swim); // time-paced read off reg 0 (data mode)
            }

            // Every byte must be a legal GCR value OR one of the sync / marker
            // bytes the encoder emits (D5/AA/96/AD/DE/FF).
            for (int i = 0; i < stream.Length; i++)
            {
                byte b = stream[i];
                bool legal = MacGcrCodec.Decode6(b) >= 0
                    || b == 0xD5 || b == 0xAA || b == 0x96
                    || b == 0xAD || b == 0xDE || b == 0xFF;
                Assert.That(legal, Is.True, $"served byte {i}=0x{b:X2} is neither a legal GCR nor a sync/marker byte");
            }

            // Scan for the data-field sync mark D5 AA AD, then decode the 703
            // nibbles that follow (after the 1-byte sector nibble) and confirm
            // sector 0's pattern comes back.
            bool decoded = false;
            for (int i = 0; i + 4 + MacGcrCodec.DataFieldNibbles < stream.Length; i++)
            {
                if (stream[i] == 0xD5 && stream[i + 1] == 0xAA && stream[i + 2] == 0xAD)
                {
                    // i+3 = sector nibble; data field starts at i+4.
                    ReadOnlySpan<byte> field = new ReadOnlySpan<byte>(stream, i + 4, MacGcrCodec.DataFieldNibbles);
                    byte[] outData = new byte[512];
                    byte[] outTag = new byte[12];
                    if (MacGcrCodec.DecodeDataField(field, outTag, outData))
                    {
                        Assert.That(outData, Is.EqualTo(sector0),
                            "decoded data field must equal the mounted sector-0 pattern");
                        decoded = true;
                        break;
                    }
                }
            }

            Assert.That(decoded, Is.True,
                "the served GCR stream must contain a decodable data field matching the mounted sector 0");
        }

        [Test]
        public void DataRegister_NeverCompletesAByte_WhenNoMedia()
        {
            // No mount callback → empty drive → no pulses reach the shift register, so no byte ever
            // completes: bit 7 (the "byte complete" bit) stays clear however long the driver waits.
            SWIM1Controller swim = CreateSWIM1();
            EnterDataMode(swim);
            for (int i = 0; i < 2000; i++)
            {
                Assert.That(swim.ReadByte(BASE) & 0x80, Is.EqualTo(0), "with no media no byte is ever complete");
                swim.Tick();
            }
        }

        [Test]
        public void DataRegister_Peek_DoesNotAdvanceStream()
        {
            // A peek must return the byte under the cursor without advancing it.
            byte[] image = new byte[819200];
            for (int i = 0; i < 512; i++)
            {
                image[i] = (byte)(i & 0xFF);
            }

            SWIM1Controller swim = CreateSWIM1();
            swim.ControllerId = "floppy0";
            swim.IsMountedCallback = (c, u) => u == 0;
            swim.BlockReadCallback = (c, u, position, count) =>
            {
                byte[] buf = new byte[count];
                for (int i = 0; i < count && position + i < image.Length; i++)
                {
                    buf[i] = image[position + i];
                }
                return buf;
            };
            EnterDataMode(swim);

            byte p1 = swim.PeekByte(BASE);
            byte p2 = swim.PeekByte(BASE);
            Assert.That(p2, Is.EqualTo(p1), "repeated peeks must return the same byte (no advance)");
        }

        // ── BIOS-observed Sony 3.5" disk-register sequences ───────────────────
        // These replicate the exact IWM register access patterns the Mac IIci .Sony
        // driver performs against the drive (reverse-engineered from the ROM routines
        // at 0x6D418 / 0x6D754 / 0x6EA96, cross-checked against the Guide to the
        // Macintosh Family Hardware IWM chapter), and assert the SWIM answers each
        // Sony disk register with the documented sense. Register N is at BASE+N*0x200.

        const uint REG0_CA0OFF = BASE + 0x0000;
        const uint REG1_CA0ON = BASE + 0x0200;
        const uint REG2_CA1OFF = BASE + 0x0400;
        const uint REG3_CA1ON = BASE + 0x0600;
        const uint REG4_CA2OFF = BASE + 0x0800;
        const uint REG5_CA2ON = BASE + 0x0A00;
        const uint REG7_LSTRBON = BASE + 0x0E00;   // reg 7: LSTRB on (rising edge latches a write)

        /// <summary>Wire a present (or absent) 800K disk to the SWIM block callbacks.</summary>
        static void MountTestDisk(SWIM1Controller swim, bool present = true)
        {
            byte[] image = new byte[819200];
            swim.ControllerId = "floppy0";
            swim.IsMountedCallback = (c, u) => present;
            // The driver selects and enables the internal drive before every register access.
            EnableInternalDrive(swim);
            swim.BlockReadCallback = (c, u, position, count) =>
            {
                byte[] buf = new byte[count];
                for (int i = 0; i < count && position + i < image.Length; i++)
                {
                    buf[i] = image[position + i];
                }
                return buf;
            };
        }

        /// <summary>Per the Guide ("Reading from the Disk Registers"): turn Q7 off, then Q6 on.</summary>
        static void EnterSonyStatusMode(SWIM1Controller swim)
        {
            swim.ReadByte(REG14_CTRL); // Q7 off (q7L)
            swim.ReadByte(REG13_CTRL); // Q6 on  (q6H) → control & 0xC0 == 0x40 = status mode
        }

        /// <summary>Drive the CA0/CA1/CA2 state-control lines to the given levels.</summary>
        static void SetStateControlLines(SWIM1Controller swim, int ca0, int ca1, int ca2)
        {
            swim.ReadByte(ca0 != 0 ? REG1_CA0ON : REG0_CA0OFF);
            swim.ReadByte(ca1 != 0 ? REG3_CA1ON : REG2_CA1OFF);
            swim.ReadByte(ca2 != 0 ? REG5_CA2ON : REG4_CA2OFF);
        }

        /// <summary>Read the addressed Sony register's sense — the high bit of the status read (q7L).</summary>
        static bool ReadSonySense(SWIM1Controller swim)
        {
            return (swim.ReadByte(REG14_CTRL) & 0x80) != 0;
        }

        /// <summary>Pulse LSTRB high then low to latch a Sony disk-register write.</summary>
        static void StrobeLstrb(SWIM1Controller swim)
        {
            swim.ReadByte(REG7_LSTRBON);   // LSTRB rising edge latches the write
            swim.ReadByte(BASE + 0x0C00);  // reg 6: LSTRB off
        }

        /// <summary>
        /// Write the MOTORON drive register (CA1 CA0 SEL = 100, value CA2 = 0 turns the motor on)
        /// of the enabled drive, the way the driver does before it reads data.
        /// </summary>
        static void StartMotor(SWIM1Controller swim)
        {
            swim.SetHeadSelect(false);
            SetStateControlLines(swim, 0, 1, 0);
            StrobeLstrb(swim);
        }

        [Test]
        public void BiosSonyRead_DiskInPlace_SenseLowWhenMounted()
        {
            // CSTIN (reg 8: CA0=0 CA1=0 CA2=0 SEL=1) reads 0 ONLY when a disk is in place.
            SWIM1Controller swim = CreateSWIM1();
            MountTestDisk(swim, present: true);
            EnterSonyStatusMode(swim);
            SetStateControlLines(swim, 0, 0, 0);
            swim.SetHeadSelect(true); // SEL = 1
            Assert.That(ReadSonySense(swim), Is.False, "CSTIN sense is low (0) with a disk in place");
        }

        [Test]
        public void BiosSonyRead_DiskInPlace_SenseHighWhenEmpty()
        {
            SWIM1Controller swim = CreateSWIM1();
            MountTestDisk(swim, present: false);
            EnterSonyStatusMode(swim);
            SetStateControlLines(swim, 0, 0, 0);
            swim.SetHeadSelect(true);
            Assert.That(ReadSonySense(swim), Is.True, "CSTIN sense is high (1) with no disk in place");
        }

        [Test]
        public void BiosSonyRead_Sides_HighForDoubleSided800K()
        {
            // DoubleSided (reg 6: CA0=0 CA1=1 CA2=1 SEL=0) = 1 on a double-sided drive.
            SWIM1Controller swim = CreateSWIM1();
            MountTestDisk(swim);
            EnterSonyStatusMode(swim);
            SetStateControlLines(swim, 0, 1, 1);
            swim.SetHeadSelect(false); // SEL = 0 → reg 6
            Assert.That(ReadSonySense(swim), Is.True, "DoubleSided sense is high (1) for a double-sided 800K drive");
        }

        [Test]
        public void BiosSonyRead_TrackZero_SenseLowAtTrack0()
        {
            // NotTrackZero (reg 10: CA0=0 CA1=1 CA2=0 SEL=1) reads 0 ONLY when the head is at track 0.
            SWIM1Controller swim = CreateSWIM1(); // resets to track 0
            MountTestDisk(swim);
            EnterSonyStatusMode(swim);
            SetStateControlLines(swim, 0, 1, 0);
            swim.SetHeadSelect(true); // SEL = 1 → reg 10
            Assert.That(ReadSonySense(swim), Is.False, "NotTrackZero sense is low (0) at track 0");
        }

        [Test]
        public void BiosSonyRead_DriveInstalled_SenseLow()
        {
            // DRVIN (CA2 CA1 CA0 SEL = 1111; Inside Macintosh III-35, Parker's $0F) reads 0 when a
            // drive is connected (active low). The Mac Plus ROM's drive search polls 1110 for the
            // same answer (measured: 82 polls waiting for 0 in the stock-ROM boot), so 1110 reads
            // 0 for a connected drive too.
            SWIM1Controller swim = CreateSWIM1();
            MountTestDisk(swim);
            EnterSonyStatusMode(swim);
            SetStateControlLines(swim, 1, 1, 1);
            swim.SetHeadSelect(true); // SEL = 1 → DRVIN
            Assert.That(ReadSonySense(swim), Is.False, "DRVIN sense is low (0) when the drive is installed");
            swim.SetHeadSelect(false); // SEL = 0 → 1110, the register the Plus ROM polls
            Assert.That(ReadSonySense(swim), Is.False, "the Plus ROM's drive-present poll at 1110 also reads 0");
        }

        [Test]
        public void SingleSided400KDrive_SidesIsZero_AndTachFollowsTheBoardsSpeedControl()
        {
            // A 400K drive has one head (SIDES = 0) and no speed control of its own: the board's
            // disk-speed pulse train sets the spindle speed, and TACH (60 pulses a rotation)
            // reports it back. Step 0 is the widest pulse (fastest); 39 steps is the ROM's slowest.
            SWIM1Controller swim = CreateSWIM1();
            swim.DriveKind = SonyDriveKind.SingleSided400K;
            MountTestDisk(swim);
            StartMotor(swim);
            EnterSonyStatusMode(swim);
            SetStateControlLines(swim, 0, 1, 1);
            swim.SetHeadSelect(false); // SIDES
            Assert.That(ReadSonySense(swim), Is.False, "SIDES is 0 on a single-sided drive");

            SetStateControlLines(swim, 1, 1, 0);
            swim.SetHeadSelect(true); // TACH
            long ticksPerSecond = (long)SWIM1Controller.ClockHz7M;
            Assert.That(CountTachChanges(swim, ticksPerSecond), Is.EqualTo(0), "no pulse train yet: the motor has no power and the tachometer stands still");

            // S = 399 - 10 x steps. Speed value 128 (the ROM's first calibration probe) is 27.1 steps
            // and gives 394 rpm: 788 level changes a second. Speed value 256 (the second probe) is
            // 14.3 steps and gives 590 rpm: 1180 changes a second.
            swim.SetSpeedControlLevel((399.0 - 128.0) / 10.0);
            Assert.That(CountTachChanges(swim, ticksPerSecond), Is.InRange(770, 806), "394 rpm = 788 tach level changes a second");
            swim.SetSpeedControlLevel((399.0 - 256.0) / 10.0);
            Assert.That(CountTachChanges(swim, ticksPerSecond), Is.InRange(1160, 1200), "590 rpm = 1180 tach level changes a second");
        }

        static int CountTachChanges(SWIM1Controller swim, long ticks)
        {
            bool last = ReadSonySense(swim);
            int changes = 0;
            for (long t = 0; t < ticks; t++)
            {
                swim.Tick();
                if ((t % 200) == 0)
                {
                    bool now = ReadSonySense(swim);
                    if (now != last) { changes++; last = now; }
                }
            }
            return changes;
        }

        [Test]
        public void BiosSonyRead_Tach_Gives60PulsesPerRotation_WhileTheMotorRuns()
        {
            // TACH (CA2 CA1 CA0 SEL = 0111) carries 60 pulses per rotation (Inside Macintosh III-36).
            // Track 0 holds 12 sectors of 794 bytes at 16 us a byte: one rotation is 152.4 ms, so
            // 120 level changes per rotation, one every 1.27 ms. Count the changes over one rotation.
            SWIM1Controller swim = CreateSWIM1();
            MountTestDisk(swim);
            StartMotor(swim);
            EnterSonyStatusMode(swim);
            SetStateControlLines(swim, 1, 1, 0);
            swim.SetHeadSelect(true); // TACH
            bool last = ReadSonySense(swim);
            int changes = 0;
            long ticksPerRotation = (long)(0.1524 * SWIM1Controller.ClockHz7M);
            for (long t = 0; t < ticksPerRotation; t++)
            {
                swim.Tick();
                if ((t % 1000) == 0)
                {
                    bool now = ReadSonySense(swim);
                    if (now != last) { changes++; last = now; }
                }
            }
            Assert.That(changes, Is.InRange(118, 122), "60 tach pulses = 120 level changes per rotation");
        }

        [Test]
        public void BiosSonyRead_Ready_IsLowWithTheMotorOn_AndHighWhileTheHeadSteps()
        {
            // READY (CA2 CA1 CA0 SEL = 1101) is 0 when the drive can be read: a disk in place, the
            // motor running and the head not stepping (about 12 ms after a step). No spin-up wait.
            SWIM1Controller swim = CreateSWIM1();
            MountTestDisk(swim);
            EnterSonyStatusMode(swim);
            SetStateControlLines(swim, 0, 1, 1); // CA0=0 CA1=1 CA2=1
            swim.SetHeadSelect(true); // READY
            Assert.That(ReadSonySense(swim), Is.True, "motor off: not ready");

            StartMotor(swim);
            EnterSonyStatusMode(swim);
            SetStateControlLines(swim, 0, 1, 1); // CA0=0 CA1=1 CA2=1
            swim.SetHeadSelect(true);
            Assert.That(ReadSonySense(swim), Is.False, "motor on, disk in, head still: ready at once");

            // Step the head: not ready for the 12 ms the step takes, ready again after it.
            swim.SetHeadSelect(false);
            SetStateControlLines(swim, 0, 0, 0); StrobeLstrb(swim); // direction inward
            SetStateControlLines(swim, 1, 0, 0); StrobeLstrb(swim); // step
            EnterSonyStatusMode(swim);
            SetStateControlLines(swim, 0, 1, 1); // CA0=0 CA1=1 CA2=1
            swim.SetHeadSelect(true);
            Assert.That(ReadSonySense(swim), Is.True, "stepping: not ready");
            for (int t = 0; t < 0.013 * SWIM1Controller.ClockHz7M; t++) swim.Tick();
            Assert.That(ReadSonySense(swim), Is.False, "13 ms later the head has settled: ready");
        }

        /// <summary>
        /// The disk keeps turning while a sector is written: the one behind it on the track comes next, not
        /// the first of the track. A sector that is formatted stands where the head was, so what comes next
        /// is the one behind that sector: the ROM's driver starts a track anywhere, and wants sector 0
        /// after the last one.
        /// </summary>
        /// <param name="isFormatted">Whether the sector is written with its address field.</param>
        /// <param name="written">The sector that is written.</param>
        /// <param name="next">The one behind it, in the order of a track with 12 sectors.</param>
        [TestCase(false, 5, 11)]
        [TestCase(true, 11, 0)]
        [TestCase(true, 3, 9)]
        public void AfterASectorIsWritten_TheOneBehindItComes(bool isFormatted, int written, int next)
        {
            byte[] image = new byte[819200];
            SWIM1Controller swim = CreateSWIM1();
            swim.IsMountedCallback = (c, u) => u == 0;
            swim.BlockReadCallback = (c, u, position, count) => image.AsSpan((int)position, count).ToArray();
            swim.BlockWriteCallback = (c, u, position, bytes) => bytes.CopyTo(image, (int)position);
            EnterDataMode(swim);
            while (ReadAddressField(swim) != 5) { }

            byte[] data = new byte[MacGcrCodec.SectorBytes];
            Array.Fill(data, (byte)0x5A);
            WriteToDisk(swim, SectorFields(written, data, isFormatted));

            Assert.That(image.AsSpan(written * MacGcrCodec.SectorBytes, MacGcrCodec.SectorBytes).ToArray(), Is.EqualTo(data), "the sector is on the disk");
            Assert.That(ReadAddressField(swim), Is.EqualTo(next));
        }

        // Reads up to the end of the next address field and gives its sector.
        private static int ReadAddressField(SWIM1Controller swim)
        {
            byte[] last = new byte[8];
            for (int n = 0; n < 12_000; n++)
            {
                Array.Copy(last, 1, last, 0, 7);
                last[7] = ReadGcrByteTimed(swim);
                if (last[0] == MacGcrCodec.Mark1 && last[1] == MacGcrCodec.Mark2 && last[2] == MacGcrCodec.AddressMark3
                    && MacGcrCodec.DecodeAddressField(last.AsSpan(3), out _, out int sector, out _, out _)) return sector;
            }
            Assert.Fail("no address field in more than a rotation");
            return -1;
        }

        // The bytes of a sector's data field, and of the address field in front of it when it is formatted.
        private static byte[] SectorFields(int sector, byte[] data, bool isFormatted)
        {
            const int AddressBytes = MacGcrCodec.SyncBytesBeforeMark + 3 + 5 + 2;
            byte[] bytes = new byte[(isFormatted ? AddressBytes : 0) + MacGcrCodec.SyncBytesBeforeMark + 4 + MacGcrCodec.DataFieldNibbles + 2];
            Array.Fill(bytes, MacGcrCodec.SyncByte);
            int at = MacGcrCodec.SyncBytesBeforeMark;
            if (isFormatted)
            {
                bytes[at++] = MacGcrCodec.Mark1;
                bytes[at++] = MacGcrCodec.Mark2;
                bytes[at++] = MacGcrCodec.AddressMark3;
                MacGcrCodec.EncodeAddressField(0, sector, 0, MacGcrCodec.FormatTwoSided, bytes.AsSpan(at, 5));
                at += 5;
                bytes[at++] = MacGcrCodec.BitSlip1;
                bytes[at++] = MacGcrCodec.BitSlip2;
                at += MacGcrCodec.SyncBytesBeforeMark;
            }
            bytes[at++] = MacGcrCodec.Mark1;
            bytes[at++] = MacGcrCodec.Mark2;
            bytes[at++] = MacGcrCodec.DataMark3;
            bytes[at++] = MacGcrCodec.Encode6(sector);
            MacGcrCodec.EncodeDataField(new byte[MacGcrCodec.TagBytes], data, bytes.AsSpan(at, MacGcrCodec.DataFieldNibbles));
            at += MacGcrCodec.DataFieldNibbles;
            bytes[at++] = MacGcrCodec.BitSlip1;
            bytes[at] = MacGcrCodec.BitSlip2;
            return bytes;
        }

        // Writes as the ROM's driver does: L6 and L7 on for a byte, L6 off to see whether the chip wants the
        // next (bit 7 of the handshake register).
        private static void WriteToDisk(SWIM1Controller swim, byte[] bytes)
        {
            swim.ReadByte(REG13_CTRL);
            swim.WriteByte(REG15_CTRL, bytes[0]);
            for (int i = 1; i < bytes.Length; i++)
            {
                while ((swim.ReadByte(BASE + 0x1800) & 0x80) == 0) swim.Tick();
                swim.WriteByte(REG13_CTRL, bytes[i]);
            }
            while ((swim.ReadByte(BASE + 0x1800) & 0x80) == 0) swim.Tick();
            swim.ReadByte(REG14_CTRL);
        }

        [Test]
        public void BiosSonyWrite_StepMovesHeadOffTrackZero()
        {
            // Write StepDirNext, then StepOn, then NotTrackZero must read high.
            SWIM1Controller swim = CreateSWIM1(); // track 0
            MountTestDisk(swim);
            swim.SetHeadSelect(false); // SEL = 0 for these write commands

            // StepDirNext (reg 0: CA0=0 CA1=0 CA2=0 SEL=0) — step toward the higher track.
            SetStateControlLines(swim, 0, 0, 0);
            StrobeLstrb(swim);
            // StepOn (reg 1: CA0=1 CA1=0 CA2=0 SEL=0) — step one full track in that direction.
            SetStateControlLines(swim, 1, 0, 0);
            StrobeLstrb(swim);

            EnterSonyStatusMode(swim);
            SetStateControlLines(swim, 0, 1, 0);
            swim.SetHeadSelect(true); // NotTrackZero (reg 10)
            Assert.That(ReadSonySense(swim), Is.True, "after one step the head is no longer at track 0");
        }

        [Test]
        public void BiosIwmModeWrite_ReadsBackInStatusRegister()
        {
            // ROM 0x6EA96 sets Q6 on + Q7 on (control 0xC0) and writes mode 0x17 to reg 15
            // (iwm_mode_w); the low 5 mode bits then read back via the status register — the
            // driver checks (status & 0x17) == 0x17.
            SWIM1Controller swim = CreateSWIM1();
            swim.ReadByte(REG13_CTRL);        // Q6 on
            swim.ReadByte(REG15_CTRL);        // Q7 on  → control & 0xC0 == 0xC0
            swim.WriteByte(REG15_CTRL, 0x17); // odd reg + control 0xC0 → iwm_mode_w(0x17)
            swim.ReadByte(REG14_CTRL);        // Q7 off → control 0x40 (status mode)
            byte status = swim.ReadByte(REG14_CTRL);
            Assert.That(status & 0x17, Is.EqualTo(0x17),
                "IWM mode low bits read back via status (the ROM 0x6EA96 (status & 0x17)==0x17 check)");
        }
    }
}
