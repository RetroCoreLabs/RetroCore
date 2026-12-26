//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;
using NUnit.Framework;

namespace RetroCore.CPU.Base.Tests
{
    /// <summary>
    /// Locks the register bit-width contract that had no coverage at all.
    ///
    /// <para><b>The defect these tests exist for:</b> <see cref="RegisterAttribute.BitWidth"/>
    /// used to default to 16 while every consumer treated 0 as "auto-detect from the property's
    /// CLR type". The auto-detect branch could therefore never run, and every register that
    /// omitted <c>BitWidth</c> was silently reported at 16 bits — an 8-bit 6502 accumulator and a
    /// 32-bit program counter alike. The debugger's DAP variables surface and the UI's hex-digit
    /// count both read that width, so both showed the wrong thing.</para>
    ///
    /// <para><c>registerSize</c> is the internal storage code, and doubles as the hex-digit count
    /// the UI prints: 1 = bool, 2 = byte (2 digits), 4 = ushort (4 digits), 8 = uint (8 digits),
    /// 0 = "not a number" (string registers, which must stay out of the GDB index).</para>
    /// </summary>
    [TestFixture]
    public class RegisterBitWidthTests
    {
        [RegisterGroup("Core", "Core", 0)]
        [RegisterGroup("Auto", "Auto-detected", 1)]
        [RegisterGroup("Explicit", "Explicitly widthed", 2)]
        private sealed class WidthRegisters : RegistersBase
        {
            [Register("PC", Group = "Core", DisplayOrder = 0, IsPC = true)]
            public override uint PC { get; set; }

            // ── No BitWidth: each must resolve from its CLR type ──
            [Register("A8", Group = "Auto", DisplayOrder = 0)]
            public byte A8 { get; set; }

            [Register("W16", Group = "Auto", DisplayOrder = 1)]
            public ushort W16 { get; set; }

            [Register("L32", Group = "Auto", DisplayOrder = 2)]
            public uint L32 { get; set; }

            [Register("FLAG", Group = "Auto", DisplayOrder = 3)]
            public bool FLAG { get; set; }

            [Register("NAME", Group = "Auto", DisplayOrder = 4)]
            public string NAME { get; set; } = "text";

            // ── Explicit BitWidth: the author's value wins over the CLR type ──
            // A 6502-style stack pointer: only 8 bits wide, but stored in a ushort.
            [Register("SP8", Group = "Explicit", DisplayOrder = 0, BitWidth = 8)]
            public ushort SP8 { get; set; }
        }

        /// <summary>The attribute default MUST stay 0 — a non-zero default disables auto-detect everywhere.</summary>
        [Test]
        public void BitWidth_DefaultsToZero_SoAutoDetectCanRun()
        {
            RegisterAttribute attr = new RegisterAttribute("X");
            Assert.That(attr.BitWidth, Is.EqualTo(0),
                "A non-zero default makes every 'if (BitWidth == 0) auto-detect' branch dead code.");
        }

        [Test]
        public void GetRegisterInfo_AutoDetectsWidth_FromPropertyType()
        {
            WidthRegisters r = new WidthRegisters();
            RegisterInfo info = r.GetRegisterInfo();

            Assert.Multiple(() =>
            {
                Assert.That(info.GetRegisterByName("A8")!.registerSize, Is.EqualTo(2), "byte -> 8-bit, 2 hex digits");
                Assert.That(info.GetRegisterByName("W16")!.registerSize, Is.EqualTo(4), "ushort -> 16-bit, 4 hex digits");
                Assert.That(info.GetRegisterByName("L32")!.registerSize, Is.EqualTo(8), "uint -> 32-bit, 8 hex digits");
                Assert.That(info.GetRegisterByName("FLAG")!.registerSize, Is.EqualTo(1), "bool -> 1 bit");
            });
        }

        /// <summary>The base class's own PC is a <c>uint</c> and carries no BitWidth — the exact case that used to report 16.</summary>
        [Test]
        public void GetRegisterInfo_BasePC_IsReported32Bit()
        {
            WidthRegisters r = new WidthRegisters { PC = 0x00123456 };
            RegisterInfo info = r.GetRegisterInfo();

            Assert.That(info.GetRegisterByName("PC")!.registerSize, Is.EqualTo(8),
                "PC is a uint with no explicit BitWidth; it must auto-detect to 32-bit.");
        }

        /// <summary>An explicit BitWidth still overrides the CLR type — a narrow register in a wider field.</summary>
        [Test]
        public void GetRegisterInfo_ExplicitBitWidth_OverridesPropertyType()
        {
            WidthRegisters r = new WidthRegisters();
            RegisterInfo info = r.GetRegisterInfo();

            Assert.That(info.GetRegisterByName("SP8")!.registerSize, Is.EqualTo(2),
                "BitWidth = 8 on a ushort property must win over the 16-bit CLR type.");
        }

        /// <summary>String registers are display-only text and must keep size 0, which keeps them off the numeric surfaces.</summary>
        [Test]
        public void GetRegisterInfo_StringRegister_KeepsSizeZero()
        {
            WidthRegisters r = new WidthRegisters();
            RegisterInfo info = r.GetRegisterInfo();

            Assert.That(info.GetRegisterByName("NAME")!.registerSize, Is.EqualTo(0),
                "A string register has no numeric width and must not be widened.");
        }

        /// <summary>
        /// The watch accessor reports the same resolved width, and that width builds the watch
        /// mask — an 8-bit register reported as 16-bit would accept a 'bit 12' condition that can
        /// never be true.
        /// </summary>
        [Test]
        public void TryBuildLiveAccessor_ReportsAutoDetectedWidth()
        {
            WidthRegisters r = new WidthRegisters { A8 = 0x42, L32 = 0xDEADBEEF };

            Assert.That(r.TryBuildLiveAccessor("A8", out RegisterReadAccessor readA, out int bitsA), Is.True);
            Assert.That(bitsA, Is.EqualTo(8), "byte register must resolve to 8 bits for the watch mask");
            Assert.That(readA(r), Is.EqualTo(0x42UL));

            Assert.That(r.TryBuildLiveAccessor("L32", out RegisterReadAccessor readL, out int bitsL), Is.True);
            Assert.That(bitsL, Is.EqualTo(32), "uint register must resolve to 32 bits for the watch mask");
            Assert.That(readL(r), Is.EqualTo(0xDEADBEEFUL));

            Assert.That(r.TryBuildLiveAccessor("SP8", out _, out int bitsSp), Is.True);
            Assert.That(bitsSp, Is.EqualTo(8), "an explicit BitWidth still wins in the accessor path");
        }
    }
}
