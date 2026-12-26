//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Accp.Devices
{
    /// <summary>
    /// Supplies live bits for the ACCP status word at <c>0x660000</c>, OR-ed into the fixed
    /// handshake bits on every read.
    /// <para>
    /// The reason this is an interface with a do-nothing default rather than a nullable delegate:
    /// the status bits it carries are ones that must be EARNED by real hardware. Bit 0,
    /// "control-store operation OK", is the case in point - a stub that returns it high makes the
    /// firmware print microprogram selftest passes for an ND-5000 that is not present. Defaulting
    /// to <see cref="AccpNoStatusBits"/> keeps that honest: no device attached contributes no
    /// bits, with no null check to forget.
    /// </para>
    /// </summary>
    public interface IAccpStatusBitSource
    {
        /// <summary>Bits to OR into the high status byte at <c>0x660000</c>.</summary>
        byte HighBits { get; }
    }

    /// <summary>
    /// The "nothing attached" status source: contributes no bits at all. This is the correct
    /// model for an absent device - it does not drive the bus, so it cannot raise a bit.
    /// </summary>
    public sealed class AccpNoStatusBits : IAccpStatusBitSource
    {
        /// <summary>The shared instance. Stateless, so one is enough.</summary>
        public static readonly AccpNoStatusBits Instance = new AccpNoStatusBits();

        private AccpNoStatusBits() { }

        /// <summary>Always zero.</summary>
        public byte HighBits => 0;
    }
}
