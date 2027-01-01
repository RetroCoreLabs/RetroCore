//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// Locks the Model B+ shadow-screen and private-RAM paging decode in
    /// <see cref="BbcBPlusMemory"/>. These run with no ROMs — they pin the
    /// PrePC-dependent banking the B+ adds over the Model B.
    /// </summary>
    [TestFixture]
    public class BbcBPlusMemoryTests
    {
        // A PC value inside the MOS ($C000-$DFFF) — a VDU-driver screen access.
        private const ushort MosPc = 0xC100;
        // A PC value in user/BASIC space — a non-shadowed screen access.
        private const ushort UserPc = 0x1234;
        // A PC value in $A000-$AFFF: in a sideways ROM, or in the paged RAM when it is switched in.
        private const ushort FilingRomPc = 0xA500;

        private static BbcBPlusMemory NewMemory(out SidewaysRomBank sideways)
        {
            sideways = new SidewaysRomBank();
            return new BbcBPlusMemory(sideways);
        }

        [Test]
        public void BelowScreen_AlwaysMainRam_RegardlessOfShadow()
        {
            BbcBPlusMemory mem = NewMemory(out _);
            mem.ShadowDisplay = true;
            mem.CurrentInstructionAddress = MosPc;

            // $0000-$2FFF is never shadowed for the CPU, regardless of the shadow bit
            // or the executing PC (the bottom 12 KB is always main RAM).
            mem.WriteByte(0x1000, 0xAB);
            Assert.That(mem.ReadByte(0x1000), Is.EqualTo(0xAB));
            mem.CurrentInstructionAddress = UserPc;
            Assert.That(mem.ReadByte(0x1000), Is.EqualTo(0xAB), "low memory is always main RAM for the CPU");
        }

        [Test]
        public void ScreenWriteFromMos_WithShadowOn_LandsInShadowBank()
        {
            BbcBPlusMemory mem = NewMemory(out _);
            mem.ShadowDisplay = true;

            // VDU driver (executing in the MOS) writes the screen → shadow bank.
            mem.CurrentInstructionAddress = MosPc;
            mem.WriteByte(0x5800, 0x41);

            // A user-code read of the SAME address sees main RAM, which is untouched.
            mem.CurrentInstructionAddress = UserPc;
            Assert.That(mem.ReadByte(0x5800), Is.EqualTo(0x00), "user code must not see the shadow screen write");

            // The video hardware always follows the shadow-display bit.
            Assert.That(mem.ReadDisplayByte(0x5800), Is.EqualTo(0x41), "display must show the shadow screen byte");
        }

        [Test]
        public void ScreenWriteFromUser_WithShadowOn_LandsInMainRam()
        {
            BbcBPlusMemory mem = NewMemory(out _);
            mem.ShadowDisplay = true;

            // User code writes the screen region → main RAM (NOT shadow), because the
            // shadow RAM is only reached by code at $C000-$DFFF and in the paged RAM at $A000-$AFFF.
            mem.CurrentInstructionAddress = UserPc;
            mem.WriteByte(0x5800, 0x55);

            mem.CurrentInstructionAddress = MosPc;
            Assert.That(mem.ReadByte(0x5800), Is.EqualTo(0x00), "shadow bank must stay clear of the user write");
            Assert.That(mem.ReadDisplayByte(0x5800), Is.EqualTo(0x00), "display (shadow) must not show the user's main-RAM write");
        }

        [Test]
        public void ShadowOff_ScreenIsPlainMainRam()
        {
            BbcBPlusMemory mem = NewMemory(out _);
            mem.ShadowDisplay = false;

            mem.CurrentInstructionAddress = MosPc;
            mem.WriteByte(0x4000, 0x7E);

            mem.CurrentInstructionAddress = UserPc;
            Assert.That(mem.ReadByte(0x4000), Is.EqualTo(0x7E), "with shadow off the screen is shared main RAM");
            Assert.That(mem.ReadDisplayByte(0x4000), Is.EqualTo(0x7E));
        }

        [Test]
        public void FilingRomPc_ShadowsScreen_OnlyWhenPrivateRamSelected()
        {
            BbcBPlusMemory mem = NewMemory(out _);
            mem.ShadowDisplay = true;
            mem.CurrentInstructionAddress = FilingRomPc;

            // Without MemSel, an $A000-region PC does NOT shadow → main RAM.
            mem.WriteByte(0x6000, 0x11);
            Assert.That(mem.ReadDisplayByte(0x6000), Is.EqualTo(0x00), "code in a sideways ROM does not reach the shadow RAM");

            // With MemSel set, the same PC range now routes to the shadow bank.
            mem.MemSel = true;
            mem.WriteByte(0x6000, 0x22);
            Assert.That(mem.ReadDisplayByte(0x6000), Is.EqualTo(0x22), "code in the paged RAM reaches the shadow RAM");
        }

        [Test]
        public void PrivateRam_PagedInto_8000_to_AFFF_WhenMemSel()
        {
            BbcBPlusMemory mem = NewMemory(out SidewaysRomBank sideways);

            // Load a ROM image so $8000-$AFFF has a non-0xFF ROM value when NOT paged.
            byte[] rom = new byte[SidewaysRomBank.BankSize];
            for (int i = 0; i < rom.Length; i++) rom[i] = 0xC3;
            sideways.LoadBank(0, rom);
            sideways.SetActiveBank(0);

            // MemSel off → $8000 reads the sideways ROM.
            mem.MemSel = false;
            Assert.That(mem.ReadByte(0x8000), Is.EqualTo(0xC3), "ROM visible when private RAM not paged");

            // MemSel on → $8000-$AFFF is the writable private RAM.
            mem.MemSel = true;
            mem.WriteByte(0x8000, 0x99);
            Assert.That(mem.ReadByte(0x8000), Is.EqualTo(0x99), "private RAM is writable + visible when paged");

            // $B000-$BFFF is always the sideways ROM, even with MemSel on.
            Assert.That(mem.ReadByte(0xB000), Is.EqualTo(0xC3), "private RAM never extends past $AFFF");
        }
    }
}
