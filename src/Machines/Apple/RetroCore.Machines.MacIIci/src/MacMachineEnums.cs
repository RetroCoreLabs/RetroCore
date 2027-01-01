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
    /// The 8-bit value the ROM reads from VIA1 Port A to identify the Macintosh
    /// model and select its boot path — the "CPU model ID" strap.
    /// </summary>
    /// <remarks>
    /// <para><b>Where it comes from</b></para>
    /// <para>
    /// On the Mac II family the VIA1 Port A read returns a hardware-strapped byte. A
    /// 4-bit model ID is spread NON-contiguously across four Port A pins (Apple "Guide
    /// to Macintosh Family Hardware" 2nd Ed, Table 4-6 p.163 + Table 4-8 p.164):
    /// </para>
    /// <list type="bullet">
    ///   <item><description><c>PA1</c> (mask <c>0x02</c>) = CPU.ID0</description></item>
    ///   <item><description><c>PA2</c> (mask <c>0x04</c>) = CPU.ID1</description></item>
    ///   <item><description><c>PA4</c> (mask <c>0x10</c>) = CPU.ID2 (also the IIci <b>parity-option</b> strap)</description></item>
    ///   <item><description><c>PA6</c> (mask <c>0x40</c>) = CPU.ID3</description></item>
    /// </list>
    /// <para>
    /// The remaining Port A pins are not part of the ID: <c>PA0</c> reserved, <c>PA3</c>
    /// <c>vSync</c> (output), <c>PA5</c> <c>vHeadSel</c> (floppy head-select, output),
    /// <c>PA7</c> <c>vSCCWrReq</c> (input). Several models read those non-ID pins back as 1,
    /// which is why the bytes below are not just the four ID bits.
    /// </para>
    /// <para><b>Values</b> — verified against MAME 0.244 <c>via_in_a</c> handlers (file:line
    /// cited per member). Members that share a strap byte are exposed as aliases.</para>
    /// </remarks>
    public enum MacModelId : byte
    {
        /// <summary>
        /// Macintosh II / IIx — strap <c>0x81</c> (ID3 only). MAME apple/macii.cpp:415 (<c>via_in_a</c>).
        /// </summary>
        MacII = 0x81,

        /// <summary>
        /// Macintosh IIx — same strap as <see cref="MacII"/> (<c>0x81</c>); shares <c>via_in_a</c>.
        /// </summary>
        MacIIx = MacII,

        /// <summary>
        /// Macintosh IIcx — strap <c>0xC1</c> (ID3 + bit6). MAME apple/macii.cpp:420 (<c>iicx_via_in_a</c>, "bit 6 set for IIcx and SE/30").
        /// </summary>
        MacIIcx = 0xC1,

        /// <summary>
        /// Macintosh SE/30 — same strap as <see cref="MacIIcx"/> (<c>0xC1</c>); shares <c>iicx_via_in_a</c> (macii.cpp:1106).
        /// </summary>
        MacSE30 = MacIIcx,

        /// <summary>
        /// Macintosh IIci (stock, NON-parity) — strap <c>0xC7</c>. MAME apple/maciici.cpp:339
        /// (<c>via_in_a</c> returns <c>0xc7</c> unconditionally). This is the default for this machine.
        /// </summary>
        MacIIci = 0xC7,

        /// <summary>
        /// Macintosh IIci with the optional PARITY feature — strap <c>0xD7</c>
        /// (<see cref="MacIIci"/> with CPU.ID2/<c>PA4</c>=1). Apple Table 4-8 footnote (guide p.164).
        /// Derived value: MAME 0.244 does not model the parity IIci as a separate machine.
        /// </summary>
        MacIIciParity = 0xD7,

        /// <summary>
        /// Macintosh IIsi — strap <c>0x97</c>. MAME apple/maciici.cpp:344 (<c>via_in_a_iisi</c>, "PA4 | PA2 | PA1").
        /// </summary>
        MacIIsi = 0x97,

        /// <summary>
        /// Macintosh IIfx — strap <c>0xD3</c>. MAME apple/maciifx.cpp:259 (<c>via_in_a</c>, "PA6 | PA4 | PA1").
        /// </summary>
        MacIIfx = 0xD3,

        /// <summary>
        /// Macintosh LC / LC II / IIvx / IIvi — strap <c>0xD5</c>. MAME apple/v8.cpp:243
        /// (<c>v8_device::via_in_a</c>); IIvx via apple/vasp.cpp:219.
        /// </summary>
        MacLC = 0xD5,

        /// <summary>
        /// Macintosh LC II — same strap as <see cref="MacLC"/> (<c>0xD5</c>, shared V8 base).
        /// </summary>
        MacLCII = MacLC,

        /// <summary>
        /// Macintosh IIvx / IIvi — same strap as <see cref="MacLC"/> (<c>0xD5</c>; VASP, vasp.cpp:219).
        /// </summary>
        MacIIvx = MacLC,

        /// <summary>
        /// Macintosh Classic II — strap <c>0x93</c>. MAME apple/v8.cpp:647 (<c>eagle_device::via_in_a</c>).
        /// </summary>
        MacClassicII = 0x93,

        /// <summary>
        /// Macintosh Color Classic — strap <c>0x83</c>. MAME apple/v8.cpp:745 (<c>spice_device::via_in_a</c>).
        /// </summary>
        MacColorClassic = 0x83,

        /// <summary>
        /// Macintosh TV — strap <c>0x84</c>. MAME apple/v8.cpp:936 (<c>tinkerbell_device::via_in_a</c>).
        /// </summary>
        MacTV = 0x84,

        /// <summary>
        /// Macintosh LC III / LC III+ / LC 520 / LC 550 — strap <c>0x80</c> (ID3 only, bit0 clear).
        /// MAME apple/sonora.cpp:214 (<c>sonora_device::via_in_a</c>).
        /// </summary>
        MacLCIII = 0x80,

        /// <summary>
        /// Macintosh Quadra 700 — strap <c>0xC1</c> (same as <see cref="MacIIcx"/>). MAME apple/macquadra700.cpp:597.
        /// </summary>
        Quadra700 = MacIIcx,

        /// <summary>
        /// Macintosh Quadra 900 — strap <c>0xD1</c>. MAME apple/macquadra700.cpp:666 (<c>eclipse_state::via_in_a</c>).
        /// </summary>
        Quadra900 = 0xD1,

        /// <summary>
        /// Macintosh Quadra 950 — strap <c>0x91</c>. MAME apple/macquadra700.cpp:671 (<c>via_in_a_q950</c>).
        /// </summary>
        Quadra950 = 0x91,
    }

    /// <summary>
    /// Built-in-video monitor type for the Mac IIci RBV — the 3-bit monitor-sense code
    /// the ROM reads to choose screen resolution and color/monochrome mode.
    /// </summary>
    /// <remarks>
    /// <para><b>How it is read</b></para>
    /// <para>
    /// The IIci on-board video is the RBV ("RAM-Based Video") ASIC. Its pseudo-VIA
    /// register <c>0x10</c> ("video config") returns the monitor sense in bits 5:3:
    /// the RBV exposes <c>montype = (sense &lt;&lt; 3)</c> (MAME apple/rbv.cpp:116, read via
    /// pseudovia.cpp:202-206 / rbv.cpp:176-179). The ROM reads reg <c>0x10</c>, masks
    /// <c>0x38</c>, and shifts right 3 to recover this raw sense value.
    /// </para>
    /// <para><b>Sense-code table</b> (Apple "Guide to Macintosh Family Hardware" 2nd Ed,
    /// IIci Table 12-8 p.~411; MAME apple/rbv.cpp:23-29,117-140). Only the three codes the
    /// RBV actually enumerates are modeled; the rest are reserved / unsupported on the IIci:</para>
    /// <list type="bullet">
    ///   <item><description><c>000</c> not supported</description></item>
    ///   <item><description><c>001</c> Portrait, monochrome 640x870 — see <see cref="Portrait15Mono"/></description></item>
    ///   <item><description><c>010</c> reserved (RBV repurposes as 12" RGB) — see <see cref="Rgb12"/></description></item>
    ///   <item><description><c>011</c> Two-page mono 1152x870 (NuBus table; NOT a IIci built-in option)</description></item>
    ///   <item><description><c>100</c> / <c>101</c> reserved / not supported</description></item>
    ///   <item><description><c>110</c> Standard monochrome-or-RGB 640x480 — see <see cref="Rgb13"/> (default)</description></item>
    ///   <item><description><c>111</c> reserved / "no monitor connected"</description></item>
    /// </list>
    /// <para><b>Resolution is latched once</b> at reset from the sense code (rbv.cpp:117-140);
    /// it is not runtime-switchable. <b>Color depth IS runtime-switchable</b> by writing
    /// pseudo-VIA reg <c>0x10</c>: <c>m_video_config &amp; 7</c> selects 0=1bpp, 1=2bpp, 2=4bpp,
    /// 3=8bpp; bit 6 blanks video (rbv.cpp:181-284).</para>
    /// </remarks>
    public enum MacMonitorType : byte
    {
        /// <summary>
        /// 15" Portrait Display — sense <c>001</c> (value 1). MONOCHROME, 640x870,
        /// depths 1/2/4 bpp (no 8 bpp). MAME apple/rbv.cpp:26,119-123 (forces <c>m_monochrome=true</c>).
        /// </summary>
        Portrait15Mono = 1,

        /// <summary>
        /// 12" RGB display — sense <c>010</c> (value 2). COLOR (RGB), 512x384. Apple Table 12-8
        /// lists sense 010 as "reserved"; the RBV repurposes it for the 12" RGB. MAME apple/rbv.cpp:27,126-131.
        /// </summary>
        Rgb12 = 2,

        /// <summary>
        /// Apple Color High-Res 13" RGB — sense <c>110</c> (value 6). COLOR (RGB), 640x480,
        /// depths 1/2/4/8 bpp. The <b>default</b> built-in monitor. MAME apple/rbv.cpp:28,133-139.
        /// (Apple sense 110 = "standard-size monitor, monochrome or RGB", so a 640x480 mono
        /// monitor shares this code; mono-vs-color is then a CLUT/software choice.)
        /// </summary>
        Rgb13 = 6,
    }
}
