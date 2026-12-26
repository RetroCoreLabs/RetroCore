//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Accp
{
    /// <summary>
    /// Construction-time options for <see cref="AccpMachine"/>.
    /// </summary>
    public sealed class AccpMachineConfig
    {
        /// <summary>
        /// Absolute path to an alternative 128 KB ACCP EPROM image, or
        /// <see langword="null"/> (the default) to use the <c>octo.bin</c> the ROM
        /// lookup finds in the machine's ROMs folder.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>Leave this null unless you are testing a different dump.</b> The
        /// EPROM is not in the code: it is the file <c>octo.bin</c> in the
        /// machine's ROMs folder (131072 bytes, SHA256
        /// 0EA81716AD81984B64675E9A8CCEB6C1909AB299BE0048857C58F85C3479C5F1),
        /// found through the machine's <see cref="AccpMachine.RomSlot"/> ROM slot.
        /// With that file missing the EPROM is empty and the slot is reported
        /// missing.
        /// </para>
        /// <para>
        /// A non-null path that does not exist throws rather than falling back to
        /// the file in the ROMs folder — silently booting different firmware than
        /// the one asked for would make any resulting behaviour impossible to trust.
        /// </para>
        /// </remarks>
        public string? RomPath { get; set; }

        /// <summary>
        /// Value every logging stub returns for reads. Defaults to 0.
        /// </summary>
        /// <remarks>
        /// <b>Leave this at 0 unless you know exactly what you are doing.</b> Status
        /// bits reading high drive the firmware down one of three restart paths that
        /// re-enter init after the RAM walk-test — see
        /// <see cref="Devices.AccpLoggingStub"/>.
        /// </remarks>
        public byte StubReadValue { get; set; } = 0x00;

        /// <summary>
        /// Identity / variant word seeded into <c>0x001131F8</c> after reset, or
        /// <see langword="null"/> to leave it as the firmware initialises it.
        /// </summary>
        /// <remarks>
        /// The firmware compares this word against <c>0x5400</c> and <c>0x5500</c> and
        /// changes control-latch bit 0 accordingly, and it prints the value on the
        /// console. What those two values actually denote is NOT established, so the
        /// default is to leave the word alone rather than invent a value.
        /// </remarks>
        public ushort? IdentityWord { get; set; }

        /// <summary>
        /// When true (the default), holds the octobus transmit-ready bit
        /// (<c>0x770007</c> bit 3) permanently high.
        /// </summary>
        /// <remarks>
        /// <b>Turning this off will hang the card.</b> <c>OctobusTransmitWord</c>
        /// @0x7890 polls that bit in a bare <c>beq.b -10</c> loop with no timeout and
        /// no escape — the same is true of <c>OctobusReceiveWord</c> @0x786C on
        /// <c>0x660001</c> bit 2. That is faithful to the real card with a dead
        /// octobus, so the option exists to reproduce the hang deliberately; it is not
        /// something to enable casually.
        /// </remarks>
        public bool HoldOctobusTransmitReady { get; set; } = true;

        /// <summary>
        /// When true, also holds the octobus receive-available bit
        /// (<c>0x660001</c> bit 2) high, so <c>OctobusReceiveWord</c> @0x786C returns
        /// immediately instead of spinning forever.
        /// </summary>
        /// <remarks>
        /// Default is <see langword="false"/>, which is the honest model: with no
        /// ND-5000 attached nothing ever arrives, and the firmware waits forever —
        /// exactly as the real card does. Turning this on makes the receive
        /// primitive return whatever the <c>0x880000</c> stub yields (normally 0),
        /// which is <b>fabricated data, not a real reply</b>. Use it only to explore
        /// how far the boot gets; never treat what follows as faithful behaviour.
        /// <para>
        /// Measured 2026-07-28: turning this on gets the boot <i>less</i> far, not
        /// further. With it off the firmware completes its whole selftest suite and
        /// prints the BUS / MIR / Control-Store results; with it on the console stops
        /// after "ACCP local ram test OK", because the fabricated zero replies send it
        /// down a different path. Another reason to leave it alone.
        /// </para>
        /// </remarks>
        public bool HoldOctobusReceiveAvailable { get; set; }

        /// <summary>
        /// When true (the default), holds the transaction-complete bit
        /// (<c>0x660000</c> bit 4) high so <c>HwWaitComplete_660000_bit4</c> @0x78B2
        /// returns instead of spinning forever.
        /// </summary>
        /// <remarks>
        /// <para>
        /// A third unbounded poll, alongside the two octobus ones. Without it the boot
        /// stops at <c>PC = 0x78C2</c> partway through "Start/stop microprogram test"
        /// and never reaches the command prompt.
        /// </para>
        /// <para>
        /// Only bit 4 is forced. Bit 0 of the same byte is "control-store operation
        /// OK" and is left LOW on purpose: raising it would make the microprogram
        /// selftests print success without an ND-5000, which would be a fabricated
        /// pass. Bit 5 is also left low — it steers the firmware into a restart path.
        /// </para>
        /// </remarks>
        public bool HoldTransactionComplete { get; set; } = true;

        /// <summary>
        /// When true (the default), holds <c>0x660001</c> bit 0 high — "MF-bus command done".
        /// </summary>
        /// <remarks>
        /// Polled at TWO unbounded sites, firmware 0x72FC and 0x7384. Without it the boot stops at
        /// <c>PC = 0x738C</c> after the microprogram test.
        /// </remarks>
        public bool HoldMfBusCommandDone { get; set; } = true;

        /// <summary>
        /// When true (the default), holds <c>0x660001</c> bit 4 high — "MF-bus
        /// transaction complete".
        /// </summary>
        /// <remarks>
        /// Unlike the other three, this poll IS bounded: the firmware uses a software
        /// countdown loaded from <c>0x001131DC</c> and prints
        /// "$MF-bus memory timeout$" when it expires. Leaving this false therefore
        /// degrades gracefully rather than hanging — useful if you want to see that
        /// path.
        /// </remarks>
        public bool HoldMfBusComplete { get; set; } = true;

        /// <summary>
        /// Value the ND-5000 DATA registers (<c>0x440000</c> / <c>0x550000</c>) return
        /// when no ND-5000 is attached. Defaults to <c>0xFF</c>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>This is not cosmetic — 0x00 here makes the firmware report tests as
        /// PASSED that never ran.</b>
        /// </para>
        /// <para>
        /// Several selftests do not compare a pattern; they ask the ND-5000 for an
        /// <i>error count</i> and treat zero as success. <c>Selftest_Registers</c>
        /// (0xE738) calls the 32-bit read at 0x7374, which returns the
        /// <c>0x550000</c>/<c>0x440000</c> pair, then does <c>tst.l</c> / <c>beq</c> —
        /// zero means "no errors", and it prints <c>completed OK</c>. The same is true
        /// of the TSB and cache tests. With the data pair stubbed to 0x00 the card
        /// cheerfully reports four passes for hardware that is not present.
        /// </para>
        /// <para>
        /// An absent device does not drive the bus, so reading all-ones is the more
        /// physically defensible model, and it makes those tests fail — which is the
        /// truthful answer. The pattern-comparing tests fail either way; they just
        /// print a different <c>Result:</c>.
        /// </para>
        /// <para>
        /// Set this to 0x00 to reproduce the false-pass behaviour deliberately.
        /// Neither value is "what the real card reads" — with no ND-5000 there is no
        /// defined answer at all. This picks the one that does not lie.
        /// </para>
        /// </remarks>
        public byte AbsentDeviceDataValue { get; set; } = 0xFF;

        /// <summary>
        /// This card's own OCTObus station number, read by the firmware from
        /// <c>0x900001</c> (low 5 bits) at 0x122E, before the MFbus scan.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>Must not be 0.</b> Station 0 is illegal as an OCTObus address
        /// (ND-14001-1-EN ch.4: stations are 1-17B on the global bus, 20B-76B on the
        /// local MFbus backwiring; 0 and 77B are illegal). A stub returning 0 hands
        /// the firmware an invalid identity before it has said anything on the bus.
        /// </para>
        /// <para>
        /// <b>The ACCP has no thumbwheel.</b> A full sweep of the <c>0x90xxxx</c> select
        /// finds only <c>0x900001</c> and <c>0x900007</c> touched by code, and the board
        /// documentation records <c>Switches: None</c> with only five ECO-level straps.
        /// ND-14001 section 4.8.1 explains why: thumbwheels are for <b>global</b>
        /// OCTObus nodes, while <b>local</b> nodes - which the ACCP is, sitting on the
        /// MFbus backwiring - are initialised by the MFbus controller writing their
        /// on-board WOI register (STANO field, 5 bits).
        /// </para>
        /// <para>
        /// So this property stands in for <b>a CPU-side/controller-side setup write
        /// that has already happened</b> before the card boots. It is genuinely machine
        /// configuration, not something to read out of the firmware.
        /// </para>
        /// <para><b>Why the default is 0x10 and not 1</b></para>
        /// <para>
        /// Local nodes are numbered 77 octal downwards to 20 octal, but the firmware
        /// masks this byte with <c>0x1F</c> at 0x1260, so only <b>20 octal through 37
        /// octal</b> are expressible. The default is <b>20 octal = 0x10 = 16
        /// decimal</b>, the lowest legal local-node number.
        /// </para>
        /// <para>
        /// The previous default of <c>1</c> was wrong on two counts: station 1 is the
        /// ND-120 CPU slot, and it is a global-range number handed to a local node. The
        /// card announced that identity in its very first octobus transmission.
        /// </para>
        /// <para>
        /// It also stays outside the 2-7 range the card scans for an MFbus controller,
        /// so it cannot collide with a peer model.
        /// </para>
        /// </remarks>
        public byte StationNumber { get; set; } = 0x10;

        /// <summary>
        /// The sixteen words <c>0x220000</c> returns while the firmware builds its
        /// signature matrix, or null to leave the command port unmodelled.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The routine at <c>0x7D26</c> reads <c>0x220000</c> sixteen times and
        /// transposes the bits into the matrix at <c>0x00114550</c>. That matrix is what
        /// selects the CPU model CLASS, which in turn decides which models the firmware
        /// will accept from the MFbus controller.
        /// </para>
        /// <para>
        /// This is the second half of "a CPU has already written the setup": the ND-5000
        /// datapath is what presents these words on real hardware, so supplying them is
        /// how the machine stands in for a CPU that has been configured and started.
        /// </para>
        /// <para>
        /// <b>Default null, which preserves the historical behaviour.</b> An unmodelled
        /// command port returns a constant, the matrix transposes to all zeros, the
        /// firmware derives class 3, and only ND-5800 and ND-5900 are accepted. That is
        /// correct firmware behaviour for a machine with no datapath, not a defect - so
        /// it stays the default rather than being quietly changed.
        /// </para>
        /// <para>
        /// Build a sequence with
        /// <see cref="Devices.AccpSignatureMatrix.ReadsForCpuClass"/> for a whole class,
        /// or <see cref="Devices.AccpSignatureMatrix.ReadsForMatrix"/> for exact control.
        /// Do NOT try to write <c>0x114550</c> directly - the firmware clears it and
        /// rebuilds it on every call.
        /// </para>
        /// <para><b>Two firmware stages are inverted, not one</b></para>
        /// <para>
        /// The builder runs a transpose and THEN a second pass from <c>0x7DD0</c> that
        /// rewrites the matrix in place before the class chain at <c>0x110A</c> reads it.
        /// <see cref="Devices.AccpSignatureMatrix.ReadsForCpuClass"/> inverts both. A
        /// sequence built from the transpose alone lands in class 3 with matrix word 3
        /// reading <c>0x7A59</c> instead of <c>0x7F55</c> - that was a real bug, not a
        /// hypothetical.
        /// </para>
        /// </remarks>
        public ushort[]? SignatureMatrixReads { get; set; }

        /// <summary>
        /// The ND-5000 control store to attach behind the card's ND-5000 windows. Leave null -
        /// the default - for a card with no ND-5000 present.
        /// </summary>
        /// <remarks>
        /// <para>
        /// This is what turns <c>LOAD-CONTROL-STORE</c> from a logged stub access into a real
        /// microword write. With it set, <c>0x220000</c>, <c>0x330000</c>, <c>0x440000</c> and
        /// <c>0x550000</c> are served by <see cref="Devices.Nd5000LinkWindow"/> instead of
        /// <see cref="Devices.AccpLoggingStub"/>, and <c>0x660000</c> bit 0 - "control-store
        /// operation OK" - is driven by whether a full 128-bit microword actually landed.
        /// </para>
        /// <para>
        /// <b>Leaving this null is a meaningful configuration, not an oversight.</b> An absent
        /// ND-5000 does not drive the bus, so the stubs read <see cref="AbsentDeviceDataValue"/>
        /// and the operation-OK bit stays low - which makes the firmware report control-store
        /// errors instead of printing microprogram selftest passes for hardware that is not
        /// there. See <see cref="AbsentDeviceDataValue"/> for the same reasoning on the data pair.
        /// </para>
        /// <para>
        /// NOTE: this and <see cref="SignatureMatrixReads"/> both claim the <c>0x220000</c>
        /// window. When both are set the control-store link wins, because a real ND-5000 makes
        /// that window a live port rather than a canned discovery source.
        /// </para>
        /// </remarks>
        public Devices.IControlStoreSink? ControlStoreSink { get; set; }
    }
}
