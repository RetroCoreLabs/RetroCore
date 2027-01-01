//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/mame/apple/maciici.cpp
//   license:BSD-3-Clause, copyright-holders:R. Belmont
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

namespace RetroCore.Machines.MacIIci
{
    /// <summary>
    /// Configuration values for the Mac IIci machine. RAM is one CONTIGUOUS
    /// physical block at address 0, and defaults to 8 MB.
    /// </summary>
    /// <remarks>
    /// <para><b>Why 8 MB, and why not more</b></para>
    /// The real IIci takes up to 128 MB — MAME's own driver offers
    /// 4M/8M/16M/32M/48M/64M/128M against a 2M default (apple/maciici.cpp). This
    /// emulator was measured at every one of those sizes on 10 September 2026, by
    /// the same criterion already used to say the machine works: does it paint its
    /// dithered grey desktop.
    ///  - 2, 4 and 8 MB all paint, with an identical 153 600 lit pixels.
    ///  - 16 MB and above paint nothing at all.
    /// 8 MB is therefore the largest size that works, and is now the default.
    ///
    /// <para>The ceiling sits exactly on the 24-bit addressing limit, 2^23 bytes.
    /// Reaching 16 MB and beyond needs the 32-bit path, which is a separate piece
    /// of work and is NOT done — do not raise this past 8 MB expecting it to boot.</para>
    ///
    /// <para><b>Correcting the older note here</b></para>
    /// This file used to say 8 MB "stalls past video init" and to recommend 2 MB.
    /// That is no longer true and may never have been measured this way: 8 MB paints
    /// the desktop today. The milestone single-step diagnostic stops at the same
    /// place for 2 MB as for 8 MB, so it cannot tell the sizes apart and should not
    /// be used to judge this.
    ///
    /// <para>Sizes that are not a power of two are not supported: real IIci banks
    /// take matched SIMMs, and 3 / 5 / 6 MB are configurations the hardware cannot
    /// have. They derail the ROM's memory sizing much earlier.</para>
    /// </remarks>
    public sealed class MacIIciMachineConfig
    {
        /// <summary>
        /// RAM size in bytes. Default 8 MB, one contiguous block at physical 0.
        /// </summary>
        /// <remarks>
        /// The boot REQUIRES a single contiguous block at physical 0 — an earlier
        /// banked layout broke it. 2, 4 and 8 MB are all measured to paint the
        /// desktop; 16 MB and above paint nothing, the 24-bit addressing limit.
        /// </remarks>
        public uint RamBytes { get; init; } = 8u * 1024u * 1024u;

        /// <summary>
        /// Built-in-video monitor type — the RBV monitor-sense code that selects screen
        /// resolution and color/mono mode. Default is <see cref="MacMonitorType.Rgb13"/>
        /// (Apple Color High-Res 13" RGB, 640x480), matching MAME's IIci default.
        /// </summary>
        /// <remarks>
        /// Set this before constructing the machine to choose the built-in display, e.g.
        /// <c>new MacIIciMachineConfig { MonitorType = MacMonitorType.Portrait15Mono }</c>.
        /// See <see cref="MacMonitorType"/> for the full sense-code table and the
        /// resolution / color-depth behaviour. The raw sense byte is <c>(byte)MonitorType</c>.
        /// </remarks>
        public MacMonitorType MonitorType { get; init; } = MacMonitorType.Rgb13;

        /// <summary>
        /// CPU model-ID strap the ROM reads from VIA1 Port A during POST to identify the
        /// machine. Default is <see cref="MacModelId.MacIIci"/> (<c>0xC7</c>, stock IIci).
        /// </summary>
        /// <remarks>
        /// Set this before constructing the machine to present a different model ID, e.g.
        /// <c>new MacIIciMachineConfig { ModelId = MacModelId.MacIIfx }</c>. See
        /// <see cref="MacModelId"/> for every model's strap byte and the per-pin bit layout.
        /// The raw Port A byte the ROM reads is <c>(byte)ModelId</c>. For an arbitrary
        /// experimental strap, cast a byte: <c>ModelId = (MacModelId)0xC6</c>.
        /// (Note: there is NO "PA0 = force diagnostic" strap — that earlier folklore was
        /// not in MAME and not in the Apple guide; the boot-vs-diagnostic decision is the
        /// machine-class descriptor scan, not a Port A bit.)
        /// </remarks>
        public MacModelId ModelId { get; init; } = MacModelId.MacIIci;

        /// <summary>
        /// Which Apple 342S0440-B ADB-modem implementation the machine constructs. Default is
        /// <see cref="AdbModemImplementation.PicFirmware"/> (the real PIC1654S firmware) — it is
        /// the only modem that currently completes the ROM's InitADB shift handshake.
        /// </summary>
        /// <remarks>
        /// <see cref="AdbModemImplementation.PicFirmware"/> runs the REAL PIC1654S firmware
        /// (low-level emulation) and requires <see cref="AdbPicFirmware"/> to be set to the
        /// <c>342s0440-b.bin</c> image. If PicFirmware is selected but no firmware is supplied,
        /// the machine falls back to the HLE modem (which does NOT yet drain the ADB scan, so the
        /// boot parks in InitADB at ROM+0xA8E6). Select <see cref="AdbModemImplementation.Hle"/>
        /// explicitly to force the hand-written behavioural model. The two implementations are
        /// interchangeable behind the same VIA1 wiring; comparing them (boot-diff) is done in
        /// unit tests by constructing one machine of each kind, never at live runtime.
        /// </remarks>
        public AdbModemImplementation AdbModem { get; init; } = AdbModemImplementation.PicFirmware;

        /// <summary>
        /// The raw <c>342s0440-b.bin</c> firmware image used when
        /// <see cref="AdbModem"/> is <see cref="AdbModemImplementation.PicFirmware"/>.
        /// </summary>
        /// <remarks>
        /// Required (non-null, non-empty) for the firmware-backed modem; ignored for the HLE.
        /// The image is Apple-copyright and is therefore supplied by the caller (e.g. a unit
        /// test that loads it from a local, gitignored path) rather than bundled.
        /// </remarks>
        public byte[]? AdbPicFirmware { get; init; }

        /// <summary>
        /// Scheduler tick frequency (Hz) for the ADB-PIC modem. <c>0</c> (the default) ticks it at
        /// the CPU clock (one PIC instruction per CPU cycle) — the cadence that reproduces the
        /// historical per-instruction hand-tick byte-for-byte. A value &gt; 0 overrides the rate.
        /// </summary>
        /// <remarks>
        /// The modem's ADB handshake is timing-coupled to the CPU instruction stream: the ROM
        /// InitADB shift-in wait (ROM+0xA8E6) only completes when the PIC samples the host finely
        /// enough. The CPU-clock tick (default) is finer than per-instruction and works; the real
        /// PIC rate (C7M/4 = 1.9584 MHz) — and any rate below roughly the CPU clock — STALLS InitADB.
        /// This override exists only for the ADB handshake-timing diagnostics
        /// (<c>Diag_AdbHandshake_*</c>); leave at 0 for normal operation.
        /// </remarks>
        public double AdbModemSchedulerHz { get; init; }

        /// <summary>
        /// PIC instructions to advance per ADB-modem scheduler tick. <c>0</c> (the default) uses the
        /// legacy over-tick of <c>4.0</c> (4 PIC instructions per 68030 cycle) — required for InitADB.
        /// </summary>
        /// <remarks>
        /// Running the PIC at its real 921.6 kHz silicon rate is <c>AdbPicInstrHz / AdbModemSchedulerHz</c>
        /// (≈ 0.0369 at a 25 MHz tick). That is more accurate and faster but currently BREAKS InitADB —
        /// the LLE ADB device-scan does not drain the ROM's pending-address mask at the real rate. This
        /// override exists for the LLE-ADB real-rate bring-up diagnostics; leave at 0 for normal operation.
        /// </remarks>
        public double AdbPicInstrPerHostTick { get; init; }

        /// <summary>Construct with default values.</summary>
        public MacIIciMachineConfig() { }
    }

    /// <summary>
    /// Selects which Apple 342S0440-B ADB-modem implementation a Mac IIci constructs.
    /// </summary>
    public enum AdbModemImplementation
    {
        /// <summary>
        /// Hand-written high-level behavioural model (<c>AppleADBModem</c>) — the default.
        /// </summary>
        Hle,

        /// <summary>
        /// The real PIC1654S firmware running on a CPU core (<c>AppleADBModemPic</c>), used as
        /// the firmware-accurate reference. Requires
        /// <see cref="MacIIciMachineConfig.AdbPicFirmware"/>.
        /// </summary>
        PicFirmware,
    }
}
