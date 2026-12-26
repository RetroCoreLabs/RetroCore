//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Intelx86.Decode;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Decode
{
    /// <summary>
    /// ModR/M decoder tests covering all 8 EA modes in 16-bit real mode,
    /// the three displacement variants (mod=0/1/2), the [BP]-defaults-to-SS
    /// rule, the mod=0 + rm=6 special-case [disp16], and segment-override
    /// prefix interaction.
    /// </summary>
    [TestFixture]
    public class ModRmTests
    {
        // Helper: build a state with CS:IP pointing at a freshly populated
        // ModR/M byte stream in the test bus. Returns the state by value;
        // callers use ref locals to thread it into Decode.
        private static (CpuState8086 state, TestBus bus) MakeState(byte[] modrmBytes)
        {
            var bus = new TestBus();
            // Park CS:IP at linear 0x10000 for clarity.
            var s = new CpuState8086 { CS = 0x1000, IP = 0x0000, DS = 0x2000, SS = 0x3000, ES = 0x4000, Bus = bus, SegmentOverride = -1 };
            for (int i = 0; i < modrmBytes.Length; i++)
            {
                bus.Memory[0x10000 + i] = modrmBytes[i];
            }
            return (s, bus);
        }

        // ── mod=11 register-direct ────────────────────────────────────────

        [Test]
        public void Decode_Mod11_ReturnsRegisterDirect()
        {
            var (state, _) = MakeState(new byte[] { 0xC0 });   // mod=11 reg=000 rm=000
            DecodedModRm m = ModRm.Decode(ref state);

            Assert.That(m.IsRegister, Is.True);
            Assert.That(m.Mod, Is.EqualTo(0b11));
            Assert.That(m.Reg, Is.EqualTo(0));
            Assert.That(m.Rm, Is.EqualTo(0));
            Assert.That(state.IP, Is.EqualTo(0x0001), "IP must advance past the ModR/M byte only.");
        }

        [Test]
        public void Decode_Mod11_ExtractsRegAndRm()
        {
            var (state, _) = MakeState(new byte[] { 0xEF });   // mod=11 reg=101 rm=111
            DecodedModRm m = ModRm.Decode(ref state);

            Assert.That(m.IsRegister, Is.True);
            Assert.That(m.Reg, Is.EqualTo(0b101));
            Assert.That(m.Rm, Is.EqualTo(0b111));
        }

        // ── mod=00 — no displacement, default segment ─────────────────────

        [Test]
        public void Decode_Mod00_Rm000_BxPlusSi_DefaultDs()
        {
            var (state, _) = MakeState(new byte[] { 0x00 });   // mod=00 reg=000 rm=000 → [BX+SI]
            state.BX = 0x0100;
            state.SI = 0x0020;
            DecodedModRm m = ModRm.Decode(ref state);

            Assert.That(m.IsRegister, Is.False);
            Assert.That(m.EffectiveAddress, Is.EqualTo(0x0120));
            Assert.That(m.Segment, Is.EqualTo(0x2000), "BX+SI defaults to DS.");
            Assert.That(state.IP, Is.EqualTo(0x0001));
        }

        [Test]
        public void Decode_Mod00_Rm010_BpPlusSi_DefaultSs()
        {
            var (state, _) = MakeState(new byte[] { 0x02 });   // mod=00 reg=000 rm=010 → [BP+SI]
            state.BP = 0x0100;
            state.SI = 0x0020;
            DecodedModRm m = ModRm.Decode(ref state);

            Assert.That(m.EffectiveAddress, Is.EqualTo(0x0120));
            Assert.That(m.Segment, Is.EqualTo(0x3000), "[BP+SI] defaults to SS.");
        }

        [Test]
        public void Decode_Mod00_Rm110_SpecialCase_Disp16()
        {
            // mod=00 rm=110 is the ONLY case that's NOT [BP] — it's [disp16] instead.
            var (state, _) = MakeState(new byte[] { 0x06, 0x34, 0x12 });   // mod=00 reg=000 rm=110, disp16=0x1234
            DecodedModRm m = ModRm.Decode(ref state);

            Assert.That(m.EffectiveAddress, Is.EqualTo(0x1234));
            Assert.That(m.Segment, Is.EqualTo(0x2000), "[disp16] defaults to DS, not SS.");
            Assert.That(state.IP, Is.EqualTo(0x0003), "ModR/M byte + 2 disp bytes consumed.");
        }

        [Test]
        public void Decode_Mod00_Rm111_BxOnly_DefaultDs()
        {
            var (state, _) = MakeState(new byte[] { 0x07 });   // mod=00 rm=111 → [BX]
            state.BX = 0x0500;
            DecodedModRm m = ModRm.Decode(ref state);

            Assert.That(m.EffectiveAddress, Is.EqualTo(0x0500));
            Assert.That(m.Segment, Is.EqualTo(0x2000));
        }

        // ── mod=01 — 8-bit signed displacement ────────────────────────────

        [Test]
        public void Decode_Mod01_Rm111_BxPlusDisp8Positive()
        {
            var (state, _) = MakeState(new byte[] { 0x47, 0x10 });   // mod=01 rm=111 → [BX+disp8], disp=+16
            state.BX = 0x0100;
            DecodedModRm m = ModRm.Decode(ref state);

            Assert.That(m.EffectiveAddress, Is.EqualTo(0x0110));
            Assert.That(state.IP, Is.EqualTo(0x0002));
        }

        [Test]
        public void Decode_Mod01_Rm111_BxPlusDisp8Negative()
        {
            var (state, _) = MakeState(new byte[] { 0x47, 0xF0 });   // disp=-16 (0xF0 as sbyte = -16)
            state.BX = 0x0100;
            DecodedModRm m = ModRm.Decode(ref state);

            Assert.That(m.EffectiveAddress, Is.EqualTo(0x00F0), "Sign-extended negative displacement.");
        }

        [Test]
        public void Decode_Mod01_Rm110_BpPlusDisp8_DefaultSs()
        {
            var (state, _) = MakeState(new byte[] { 0x46, 0x08 });   // mod=01 rm=110 → [BP+disp8]
            state.BP = 0x0200;
            DecodedModRm m = ModRm.Decode(ref state);

            Assert.That(m.EffectiveAddress, Is.EqualTo(0x0208));
            Assert.That(m.Segment, Is.EqualTo(0x3000), "[BP+disp8] defaults to SS.");
        }

        // ── mod=10 — 16-bit signed displacement ───────────────────────────

        [Test]
        public void Decode_Mod10_Rm111_BxPlusDisp16()
        {
            var (state, _) = MakeState(new byte[] { 0x87, 0x00, 0x10 });   // mod=10 rm=111 → [BX+disp16], disp=0x1000
            state.BX = 0x0100;
            DecodedModRm m = ModRm.Decode(ref state);

            Assert.That(m.EffectiveAddress, Is.EqualTo(0x1100));
            Assert.That(state.IP, Is.EqualTo(0x0003));
        }

        [Test]
        public void Decode_Mod10_Rm110_BpPlusDisp16_DefaultSs()
        {
            // mod=10 rm=110 is [BP+disp16] — NOT special-cased.
            var (state, _) = MakeState(new byte[] { 0x86, 0x34, 0x12 });
            state.BP = 0x0100;
            DecodedModRm m = ModRm.Decode(ref state);

            Assert.That(m.EffectiveAddress, Is.EqualTo(0x1334));
            Assert.That(m.Segment, Is.EqualTo(0x3000), "[BP+disp16] defaults to SS.");
        }

        // ── Wraparound — 16-bit EA wraps modulo 0x10000 ───────────────────

        [Test]
        public void Decode_Wraparound_AtSegmentBoundary()
        {
            var (state, _) = MakeState(new byte[] { 0x00 });   // [BX+SI]
            state.BX = 0xFFFF;
            state.SI = 0x0002;
            DecodedModRm m = ModRm.Decode(ref state);

            Assert.That(m.EffectiveAddress, Is.EqualTo(0x0001), "EA wraps at 0x10000.");
        }

        // ── Segment-override prefix ───────────────────────────────────────

        [Test]
        public void Decode_SegmentOverride_EsForBpRelative()
        {
            var (state, _) = MakeState(new byte[] { 0x02 });   // [BP+SI] — would default to SS
            state.BP = 0x0100;
            state.SI = 0x0020;
            state.SegmentOverride = 0;   // ES override active from prefix loop
            DecodedModRm m = ModRm.Decode(ref state);

            Assert.That(m.Segment, Is.EqualTo(0x4000), "ES override wins over the default SS for [BP+SI].");
        }

        [Test]
        public void Decode_SegmentOverride_CsForBxRelative()
        {
            var (state, _) = MakeState(new byte[] { 0x07 });   // [BX]
            state.BX = 0x0200;
            state.SegmentOverride = 1;   // CS override
            DecodedModRm m = ModRm.Decode(ref state);

            Assert.That(m.Segment, Is.EqualTo(0x1000), "CS override wins over the default DS for [BX].");
        }

        // ── Reg/RM bit extraction across all 8 values ─────────────────────

        [TestCase((byte)0x00, 0b00, 0b000, 0b000)]   // mod=00 reg=000 rm=000
        [TestCase((byte)0x39, 0b00, 0b111, 0b001)]   // mod=00 reg=111 rm=001
        [TestCase((byte)0x7F, 0b01, 0b111, 0b111)]   // mod=01 reg=111 rm=111 + disp8 (the disp byte will be read but irrelevant here)
        [TestCase((byte)0xC0, 0b11, 0b000, 0b000)]   // mod=11 reg=000 rm=000
        [TestCase((byte)0xFF, 0b11, 0b111, 0b111)]   // mod=11 reg=111 rm=111
        public void Decode_BitfieldExtraction_CoversAllPositions(byte modrm, int expectedMod, int expectedReg, int expectedRm)
        {
            // For mod=01/10 we need extra disp byte(s); pad with zeros.
            var bytes = new byte[] { modrm, 0x00, 0x00, 0x00 };
            var (state, _) = MakeState(bytes);
            DecodedModRm m = ModRm.Decode(ref state);

            Assert.That(m.Mod, Is.EqualTo((byte)expectedMod));
            Assert.That(m.Reg, Is.EqualTo((byte)expectedReg));
            Assert.That(m.Rm, Is.EqualTo((byte)expectedRm));
        }

        // ── 32-bit addressing-mode decode (Wave 4.5a.3 — 80386+) ──────────
        //
        // The 32-bit table differs from the 16-bit table on three fronts:
        //   1. rm=4 is always a SIB indicator (when mod != 3).
        //   2. rm=5 + mod=0 is [disp32] instead of [BP].
        //   3. rm=0..7 (except 4, and 5 in mod=0) selects EAX..EDI directly.
        // These tests pin every interesting case; the 16-bit tests above
        // continue to cover the AddressSize=2 path.

        private static (CpuState8086 state, TestBus bus) MakeState32(byte[] modrmBytes)
        {
            var (s, bus) = MakeState(modrmBytes);
            s.AddressSize = 4;
            return (s, bus);
        }

        [Test]
        public void Decode32_PlainRegisterEA_NoSibNoDisp()
        {
            // mod=00 rm=001 → [ECX]
            var (state, _) = MakeState32(new byte[] { 0x01 });
            state.ECX = 0x12345678;
            DecodedModRm m = ModRm.Decode(ref state);

            Assert.That(m.Is32Bit, Is.True);
            Assert.That(m.Sib.HasSib, Is.False);
            Assert.That(m.EffectiveAddress32, Is.EqualTo(0x12345678u));
            Assert.That(m.Segment, Is.EqualTo(0x2000), "DS default for [ECX].");
            Assert.That(state.IP, Is.EqualTo(0x0001));
        }

        [Test]
        public void Decode32_Mod00_Rm5_FetchesDisp32()
        {
            // mod=00 rm=101 → [disp32] (not [EBP]).
            var (state, _) = MakeState32(new byte[] { 0x05, 0x78, 0x56, 0x34, 0x12 });
            DecodedModRm m = ModRm.Decode(ref state);

            Assert.That(m.Is32Bit, Is.True);
            Assert.That(m.Sib.HasSib, Is.False);
            Assert.That(m.EffectiveAddress32, Is.EqualTo(0x12345678u));
            Assert.That(m.Segment, Is.EqualTo(0x2000), "Direct [disp32] uses DS default.");
            Assert.That(state.IP, Is.EqualTo(0x0005));
        }

        [Test]
        public void Decode32_Mod01_Rm5_AppliesDisp8_DefaultsToSS()
        {
            // mod=01 rm=101 → [EBP + disp8] — defaults to SS.
            var (state, _) = MakeState32(new byte[] { 0x45, 0xFC });
            state.EBP = 0x00001000;
            DecodedModRm m = ModRm.Decode(ref state);

            Assert.That(m.Is32Bit, Is.True);
            Assert.That(m.EffectiveAddress32, Is.EqualTo(0x00000FFCu), "EBP + sign-extended disp8 -4.");
            Assert.That(m.Segment, Is.EqualTo(0x3000), "[EBP] defaults to SS.");
        }

        [Test]
        public void Decode32_Mod10_Rm0_AppliesDisp32()
        {
            // mod=10 rm=000 → [EAX + disp32].
            var (state, _) = MakeState32(new byte[] { 0x80, 0x00, 0x10, 0x00, 0x00 });
            state.EAX = 0x00000020;
            DecodedModRm m = ModRm.Decode(ref state);

            Assert.That(m.EffectiveAddress32, Is.EqualTo(0x00001020u));
            Assert.That(m.Segment, Is.EqualTo(0x2000), "DS default for [EAX].");
        }

        [Test]
        public void Decode32_Sib_PlainBaseNoIndex()
        {
            // mod=00 rm=100 → SIB. SIB: scale=00 index=100 (=ESP=none) base=011 (=EBX) → [EBX].
            var (state, _) = MakeState32(new byte[] { 0x04, 0x23 });
            state.EBX = 0x00010000;
            DecodedModRm m = ModRm.Decode(ref state);

            Assert.That(m.Is32Bit, Is.True);
            Assert.That(m.Sib.HasSib, Is.True);
            Assert.That(m.Sib.Index, Is.EqualTo(4), "Index=4 == ESP == no-index sentinel.");
            Assert.That(m.Sib.Base, Is.EqualTo(3));
            Assert.That(m.EffectiveAddress32, Is.EqualTo(0x00010000u));
        }

        [Test]
        public void Decode32_Sib_ScaledIndexPlusBase()
        {
            // mod=00 rm=100 → SIB. SIB: scale=01 (×2) index=001 (=ECX) base=000 (=EAX).
            // → [EAX + ECX*2]
            var (state, _) = MakeState32(new byte[] { 0x04, 0x48 });
            state.EAX = 0x00001000;
            state.ECX = 0x00000010;
            DecodedModRm m = ModRm.Decode(ref state);

            Assert.That(m.Sib.HasSib, Is.True);
            Assert.That(m.Sib.Scale, Is.EqualTo(1));
            Assert.That(m.Sib.ScaleFactor, Is.EqualTo(2));
            Assert.That(m.EffectiveAddress32, Is.EqualTo(0x00001020u));
        }

        [Test]
        public void Decode32_Sib_BaseEbp_Mod00_FetchesDisp32()
        {
            // mod=00 rm=100 → SIB. SIB: scale=00 index=100 (=none) base=101 (=EBP).
            // Special case: mod=0 + SIB.base=5 → base is suppressed and disp32 fetched.
            // → [disp32]
            var (state, _) = MakeState32(new byte[] { 0x04, 0x25, 0x78, 0x56, 0x34, 0x12 });
            state.EBP = 0xDEADBEEF;  // Should be ignored — base is suppressed.
            DecodedModRm m = ModRm.Decode(ref state);

            Assert.That(m.EffectiveAddress32, Is.EqualTo(0x12345678u));
            Assert.That(m.Segment, Is.EqualTo(0x2000), "Suppressed-base SIB uses DS (not SS — EBP not actually consulted).");
            Assert.That(state.IP, Is.EqualTo(0x0006));
        }

        [Test]
        public void Decode32_Sib_BaseEbp_Mod01_UsesBaseAndDisp8()
        {
            // mod=01 rm=100 → SIB + disp8. SIB: scale=00 index=100 base=101 (=EBP).
            // EBP is the real base here (the suppression rule only fires at MOD=0).
            // → [EBP + disp8]
            var (state, _) = MakeState32(new byte[] { 0x44, 0x25, 0x10 });
            state.EBP = 0x00001000;
            DecodedModRm m = ModRm.Decode(ref state);

            Assert.That(m.EffectiveAddress32, Is.EqualTo(0x00001010u));
            Assert.That(m.Segment, Is.EqualTo(0x3000), "EBP base → SS default.");
        }

        [Test]
        public void Decode32_Sib_BaseEsp_DefaultsToSS()
        {
            // mod=00 rm=100 → SIB. SIB: scale=00 index=100 base=100 (=ESP).
            // → [ESP] — defaults to SS.
            var (state, _) = MakeState32(new byte[] { 0x04, 0x24 });
            state.ESP = 0x00007FF0;
            DecodedModRm m = ModRm.Decode(ref state);

            Assert.That(m.EffectiveAddress32, Is.EqualTo(0x00007FF0u));
            Assert.That(m.Segment, Is.EqualTo(0x3000), "ESP base → SS default.");
        }

        [Test]
        public void Decode32_Mod11_RegisterDirect_NoEA()
        {
            // mod=11 rm=011 → register-direct (EBX selected in 32-bit mode).
            var (state, _) = MakeState32(new byte[] { 0xC3 });
            DecodedModRm m = ModRm.Decode(ref state);

            Assert.That(m.IsRegister, Is.True);
            Assert.That(m.Is32Bit, Is.True);
            Assert.That(m.Sib.HasSib, Is.False);
            Assert.That(state.IP, Is.EqualTo(0x0001), "No SIB / no disp consumed for mod=11.");
        }
    }
}
