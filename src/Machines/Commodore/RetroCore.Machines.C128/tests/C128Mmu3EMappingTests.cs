//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// Isolates the MMU memory-configuration the C128 CP/M boot relies on. The CP/M boot sector code
    /// does <c>LDA #$3E / STA $FF00</c> then <c>JMP $FFD0</c> — so the <c>$FF00=$3E</c> configuration
    /// (mode-configuration bits 4-5 = 11 → <c>$C000-$FFFF</c> = RAM) MUST map RAM across the top of
    /// memory, or the boot jumps into the wrong bytes and never reaches the Z80 hand-off.
    /// </summary>
    [TestFixture]
    public class C128Mmu3EMappingTests
    {
        [Test]
        public void Config3E_MapsRamAtTopOfMemory_NotKernalRom()
        {
            C128Machine? c128 = C128TestSupport.BuildBootMachine();
            if (c128 == null)
            {
                Assert.Ignore("C128 ROMs not present — skipping the $3E MMU mapping test.");
                return;
            }

            // After reset the default configuration maps the KERNAL ROM at $C000-$FFFF.
            byte romByte = c128.Peek(0xFFD0);

            // The CP/M boot writes $FF00 = $3E (mode-config bits 4-5 = 11 → $C000-$FFFF = RAM).
            c128.Poke(0xFF00, 0x3E);

            // With RAM mapped at the top, a write to $FFD0 must land in RAM and read back — the boot's
            // JMP $FFD0 then executes RAM, not the KERNAL ROM's CHRIN-vector bytes.
            c128.Poke(0xFFD0, 0x5A);
            byte topAfter = c128.Peek(0xFFD0);

            // $FF00-$FF04 stay the MMU registers in EVERY config; only $FF05-$FFFF follow bits 4-5.
            Assert.That(topAfter, Is.EqualTo((byte)0x5A),
                $"$FF00=$3E must map RAM at $C000-$FFFF so the CP/M boot's JMP $FFD0 runs RAM; got " +
                $"${topAfter:X2} (KERNAL ROM byte at $FFD0 = ${romByte:X2}). If equal to the ROM byte the " +
                "MMU is wrongly keeping KERNAL ROM mapped at the top of memory.");
        }

        [Test]
        public void Config3E_MapsRamAtE000_NotKernalCode()
        {
            C128Machine? c128 = C128TestSupport.BuildBootMachine();
            if (c128 == null)
            {
                Assert.Ignore("C128 ROMs not present — skipping the $3E MMU mapping test.");
                return;
            }

            byte romByte = c128.Peek(0xE000);
            c128.Poke(0xFF00, 0x3E);
            c128.Poke(0xE000, 0xA5);
            byte after = c128.Peek(0xE000);

            Assert.That(after, Is.EqualTo((byte)0xA5),
                $"$FF00=$3E must map RAM across $C000-$FFFF (incl. $E000); got ${after:X2} (KERNAL ROM " +
                $"byte was ${romByte:X2}).");
        }
    }
}
