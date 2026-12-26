//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;

namespace RetroCore.Machines.Accp
{
    /// <summary>
    /// Bit decode for the ACCP status byte at <c>0x00660000</c> (the HIGH byte of the
    /// status word — word bits 8-15).
    /// </summary>
    /// <remarks>
    /// This byte mixes functions: it is not one coherent register. Read the per-member
    /// notes before setting anything.
    /// </remarks>
    [Flags]
    public enum AccpTransactionStatus : byte
    {
        /// <summary>Nothing asserted.</summary>
        [Description("no bits asserted")]
        None = 0,

        /// <summary>
        /// Bit 0 — control-store operation OK. <b>Must read 0 with no ND-5000
        /// present.</b>
        /// </summary>
        /// <remarks>
        /// Tested at firmware 0x744E and 0x7674. Raising it makes
        /// <c>ControlStoreWriteWithVerify</c> @0x741E report success, i.e. the
        /// microprogram selftests would print a pass that never happened.
        /// </remarks>
        [Description("bit 0 — CONTROL STORE OP OK. Leave CLEAR without an ND-5000; setting it fabricates a selftest pass.")]
        ControlStoreOk = 1 << 0,

        /// <summary>Bit 3 — tested at firmware 0x06A4; meaning not established.</summary>
        [Description("bit 3 — tested at 0x06A4, role unknown")]
        Unknown3 = 1 << 3,

        /// <summary>
        /// Bit 4 — transaction complete. Spun on WITHOUT a timeout at firmware
        /// 0x078BA (<c>HwWaitComplete_660000_bit4</c> @0x78B2); must be SET or the
        /// card hangs.
        /// </summary>
        [Description("bit 4 — TRANSACTION COMPLETE. Unbounded spin at 0x078BA; must be SET.")]
        TransactionComplete = 1 << 4,

        /// <summary>
        /// Bit 5 — tested at firmware 0x082E. <b>Must read 0.</b> Setting it steers
        /// the firmware into the drain-and-restart path.
        /// </summary>
        [Description("bit 5 — tested at 0x082E; SET sends the firmware into a restart path. Leave CLEAR.")]
        RestartRequest = 1 << 5,
    }

    /// <summary>
    /// Bit decode for the ACCP status byte at <c>0x00660001</c> (the LOW byte of the
    /// status word).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Four of the firmware's six unbounded spin loops read this one byte, for three
    /// unrelated purposes — so its value must be composed, never assigned by whichever
    /// handshake happened to be wired last.
    /// </para>
    /// <para>
    /// <b>Polarity is not uniform.</b> <see cref="AobBusy"/> is waited on with
    /// <c>bne</c> (spin while SET); the others use <c>beq</c> (spin while CLEAR).
    /// </para>
    /// </remarks>
    [Flags]
    public enum AccpHandshakeStatus : byte
    {
        /// <summary>Nothing asserted.</summary>
        [Description("no bits asserted")]
        None = 0,

        /// <summary>
        /// Bit 0 — MF-bus command done. Spun on WITHOUT a timeout at TWO sites,
        /// firmware 0x072FC and 0x07384; must be SET or the card hangs.
        /// </summary>
        [Description("bit 0 — MF-BUS COMMAND DONE. Unbounded spins at 0x072FC and 0x07384; must be SET.")]
        MfBusCommandDone = 1 << 0,

        /// <summary>
        /// Bit 1 — AOB busy. <b>Must read 0.</b> Firmware 0x0591A spins while this bit
        /// is SET (<c>bne</c>, the inverse of every other poll here).
        /// </summary>
        [Description("bit 1 — AOB BUSY. INVERTED: 0x0591A spins while SET, so this must be CLEAR.")]
        AobBusy = 1 << 1,

        /// <summary>
        /// Bit 2 — octobus receive data available at <c>0x880000</c>. Spun on at
        /// firmware 0x07874, but <b>leave CLEAR</b>.
        /// </summary>
        /// <remarks>
        /// Measured: holding this high gets the boot LESS far, because it was never
        /// the blocker — asserting it hands the firmware fabricated frames that it
        /// then tries to interpret.
        /// </remarks>
        [Description("bit 2 — OCTOBUS RX AVAILABLE. Leave CLEAR; asserting it feeds the firmware fabricated frames.")]
        OctobusRxAvailable = 1 << 2,

        /// <summary>
        /// Bit 4 — MF-bus transaction complete. Unlike the others this poll IS
        /// bounded: the firmware counts down from <c>0x001131DC</c> and prints
        /// "$MF-bus memory timeout$", so leaving it clear degrades rather than hangs.
        /// </summary>
        [Description("bit 4 — MF-BUS TRANSACTION COMPLETE. Bounded poll; clear yields a timeout message, not a hang.")]
        MfBusComplete = 1 << 4,
    }

    /// <summary>
    /// Bit decode for the octobus transmit-status byte at <c>0x00770007</c>.
    /// </summary>
    [Flags]
    public enum AccpOctobusTxStatus : byte
    {
        /// <summary>Nothing asserted.</summary>
        [Description("no bits asserted")]
        None = 0,

        /// <summary>
        /// Bit 3 — octobus transmitter ready. Spun on WITHOUT a timeout at firmware
        /// 0x0789C (<c>OctobusTransmitWord</c> @0x7890); must be SET or the card hangs
        /// before it prints its banner.
        /// </summary>
        [Description("bit 3 — OCTOBUS TX READY. Unbounded spin at 0x0789C; must be SET.")]
        TransmitReady = 1 << 3,

        /// <summary>
        /// Bit 4 — the second half of the transmit handshake, retried up to 10 times
        /// by the IRQ3 path at firmware 0x075C. Bounded, so not a hang risk.
        /// </summary>
        [Description("bit 4 — transmit handshake phase 2; retried 10 times by IRQ3, bounded.")]
        HandshakePhase2 = 1 << 4,
    }
}
