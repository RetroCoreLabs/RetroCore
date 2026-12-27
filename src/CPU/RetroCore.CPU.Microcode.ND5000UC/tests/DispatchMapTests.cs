//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Validates the generated IMAP dispatch table against the ND-05.022.1 chapter-12
    /// ground-truth anchors and the LABE-verified low opcodes.
    /// </summary>
    [TestFixture]
    public class DispatchMapTests
    {
        /// <summary>
        /// Chapter-12 anchors: two-byte opcodes are the full 16-bit value (0o177460 =
        /// 65328), entries are CS addresses (0o1721 = 977, 0o1650 = 936).
        /// </summary>
        [Test]
        public void Chapter12Anchors_Resolve()
        {
            Assert.That(DispatchMapB30.Lookup(65328), Is.EqualTo(977), "177460 -> 1721 (BY EXT stub)");
            Assert.That(DispatchMapB30.Lookup(65311), Is.EqualTo(936), "177437 -> 1650 (CLREAD timer read)");
        }

        /// <summary>
        /// LABE-verified single-byte opcodes and the unmapped fallback.
        /// </summary>
        [Test]
        public void SingleByteOpcodes_AndUnmapped()
        {
            Assert.That(DispatchMapB30.Lookup(2), Is.EqualTo(129), "BP entry (octal 201)");
            Assert.That(DispatchMapB30.Lookup(3), Is.EqualTo(130), "NOOP entry (octal 202)");
            Assert.That(DispatchMapB30.Lookup(0x7FFF0000), Is.EqualTo(-1), "unmapped opcode -> -1 (ILLEG)");
        }

        /// <summary>
        /// Regression guard for the swapper bring-up blocker (2026-07-22): INIT (opcode 0o334 =
        /// 220) is a type-less control instruction, so the reconstructed mnemonic "INIT" carries
        /// no TYP prefix and the generator would default DataType to -1. Its INIT_1/INIT_3
        /// microwords (CS 003720 READ, 003732-003734 WRITE) use TYP,DR (ICA-controlled), which
        /// resolves through the current instruction's DataType. With DataType = -1 that resolves
        /// to 7 and AccessWidth throws "Data type 7 memory access not implemented" - exactly where
        /// the real ND-5000 swapper stopped. The explicit dataType=0 (WORD) override in
        /// dispatch-map-b30.json fixes it: INIT's stack-frame accesses are 32-bit words.
        /// If this ever reads -1 again, the swapper's first instruction will throw again.
        /// </summary>
        [Test]
        public void Init_HasWordDataType_ForTypDrStackAccess()
        {
            Assert.That(DispatchMapB30.TryLookup(220, out DispatchEntry init), Is.True, "INIT (0o334) must be mapped");
            Assert.That(init.Entry, Is.EqualTo(428), "INIT entry = 0o654 = 428");
            Assert.That(init.DataType, Is.EqualTo(0),
                "INIT must carry WORD data type (0) so its TYP,DR virtual accesses do not resolve to 7 and throw");
        }

        /// <summary>
        /// Regression guard for the swapper operand-stream desync (2026-07-22): INIT
        /// (0o334 = 220) operand 0 is a bare 4-byte inline address (no address-code byte),
        /// read by its microcode via the OCA/AA,DISP path. The microword decoder must know
        /// this or it misreads the address as a 1-byte const:S and retires INIT after 4 of
        /// its 13 bytes, desyncing the whole operand stream.
        ///
        /// IMPORTANT boundary: the branch/GO and LOOP families ALSO carry the functional
        /// CpuND500's DirectOperandMask, but the microword CPU already consumes their
        /// displacement through the datatype-width read in their own microcode - marking them
        /// here double-consumes the offset and breaks them. So the direct-operand metadata is
        /// deliberately restricted to the stack-setup ops; branches must stay unmarked.
        /// </summary>
        [Test]
        public void DirectOperandMetadata_MarksInitOnly()
        {
            Assert.That(DispatchMapB30.TryLookup(220, out DispatchEntry init), Is.True);
            Assert.That(init.DirectMask, Is.EqualTo(0x01), "INIT operand 0 is a bare inline literal");
            Assert.That(init.DirectSizes & 0xFF, Is.EqualTo(4u), "INIT operand 0 is a 4-byte address");

            // ENT-family (ENTF/ENTFN/ENTM) share INIT's shape: operand 0 is a bare 4-byte
            // inline address (O_DIR / AddressingModes.NONE) actualized by the entry microword
            // via AD_ARTI=1 + EAxSAVE + ADACT (AA=2) then a G,OPS advance - the same OCA path
            // as INIT@000654->000655. Verified against MICRO-5800-B30.md entries
            // ENTF@000665, ENTFN@000671, ENTM@000656.
            Assert.That(DispatchMapB30.TryLookup(221, out DispatchEntry entf), Is.True);
            Assert.That(entf.DirectMask, Is.EqualTo(0x01), "ENTF operand 0 is a bare inline literal");
            Assert.That(entf.DirectSizes & 0xFF, Is.EqualTo(4u), "ENTF operand 0 is a 4-byte address");
            Assert.That(DispatchMapB30.TryLookup(222, out DispatchEntry entfn), Is.True);
            Assert.That(entfn.DirectMask, Is.EqualTo(0x01), "ENTFN operand 0 is a bare inline literal");
            Assert.That(entfn.DirectSizes & 0xFF, Is.EqualTo(4u), "ENTFN operand 0 is a 4-byte address");
            Assert.That(DispatchMapB30.TryLookup(223, out DispatchEntry entm), Is.True);
            Assert.That(entm.DirectMask, Is.EqualTo(0x01), "ENTM operand 0 is a bare inline literal");
            Assert.That(entm.DirectSizes & 0xFF, Is.EqualTo(4u), "ENTM operand 0 is a 4-byte address");

            // Branches are handled by their own microcode - they must NOT be marked direct,
            // or the eager decode double-consumes their displacement byte(s).
            Assert.That(DispatchMapB30.TryLookup(206, out DispatchEntry ifle), Is.True);
            Assert.That(ifle.DirectMask, Is.EqualTo(0), "IF<=GO:B must stay unmarked (microcode reads its offset)");
            Assert.That(DispatchMapB30.TryLookup(194, out DispatchEntry gow), Is.True);
            Assert.That(gow.DirectMask, Is.EqualTo(0), "GO:W must stay unmarked (microcode reads its offset)");

            Assert.That(DispatchMapB30.TryLookup(3, out DispatchEntry noop), Is.True);
            Assert.That(noop.DirectMask, Is.EqualTo(0), "NOOP has no inline operands");
        }
    }
}
