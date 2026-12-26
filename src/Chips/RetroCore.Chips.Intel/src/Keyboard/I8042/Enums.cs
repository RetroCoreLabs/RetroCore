//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Intel.Keyboard.I8042
{
    /// <summary>
    /// Which keyboard is plugged into the controller. The keyboards answer some commands
    /// differently, so the machine says which one it ships with.
    /// </summary>
    /// <remarks>
    /// Sources: IBM PC AT Technical Reference 6183355 (March 1986), chapter 4, "84-Key
    /// Keyboard" (pages 4-7 to 4-11) and "101/102-Key Keyboard" (pages 4-39 to 4-47); and
    /// the IBM 7531/7532 Industrial Computer Technical Reference, chapter 4.
    /// </remarks>
    public enum AtKeyboardModel
    {
        /// <summary>
        /// The keyboard as the IBM 7531/7532 Technical Reference describes it: EF, F1 and F7
        /// to FD are invalid commands answered with Resend, F2 answers ACK and the ID 83AB.
        /// This is what the controller had before the keyboard models were added.
        /// </summary>
        Ibm7531,

        /// <summary>
        /// The IBM 84-key AT keyboard. "Hex FD through F7" and "Hex F2 through EF" are
        /// no-operation commands: "the keyboard will acknowledge the command and continue in
        /// its prior scanning state. No other operation will occur." (6183355, page 4-8.) So
        /// F2 gets an ACK and no ID, and F0 selects nothing.
        /// </summary>
        IbmAt84Key,

        /// <summary>
        /// The IBM 101/102-key Enhanced keyboard. EF and F1 are invalid and answered with
        /// Resend; F0 selects scan code set 1, 2 or 3 (option 00 asks for the current one);
        /// F2 answers ACK and the ID 83AB; F7-FA set the type of all keys and FB-FD of the
        /// keys named after them (6183355, pages 4-40 to 4-44 and 4-47).
        /// </summary>
        Enhanced101Key,
    }

    /// <summary>
    /// The two host-visible 8042 ports, as offsets from the chip's base port (0x60).
    /// </summary>
    /// <remarks>
    /// Only ports 0x60 (offset 0) and 0x64 (offset 4) belong to the 8042; the controller
    /// does not decode 0x61-0x63. Reading the data port (0x60) consumes the output buffer
    /// and de-asserts IRQ1, so it is flagged <see cref="RegisterAccess.ReadHasSideEffects"/>.
    /// The data byte is a scan code, a command response or a parameter, not bit fields, so only
    /// the status port carries a bit decode.
    /// </remarks>
    public enum I8042Register
    {
        /// <summary>Data port (0x60) — read the output buffer, write data / command parameters.</summary>
        [System.ComponentModel.Description("Data port — read output buffer (clears OBF + IRQ1), write keyboard data / command parameter")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Data = 0x00,

        /// <summary>Status port (0x64, read) / command port (0x64, write).</summary>
        [System.ComponentModel.Description("Status (read) / command (write) port")]
        [ChipRegisterBits(typeof(I8042Status), Access = RegisterAccess.ReadWrite)]
        Status = 0x04,
    }

    /// <summary>
    /// 8042 status-register bits (read at port 0x64).
    /// </summary>
    [Flags]
    public enum I8042Status : byte
    {
        /// <summary>Output buffer full — a byte is waiting for the CPU to read at 0x60.</summary>
        [System.ComponentModel.Description("OBF — output buffer full (a byte is ready at 0x60)")]
        OutputBufferFull = 1 << 0,

        /// <summary>Input buffer full — the CPU wrote to 0x60/0x64 and the controller has not consumed it.</summary>
        [System.ComponentModel.Description("IBF — input buffer full (controller has not consumed the last write)")]
        InputBufferFull = 1 << 1,

        /// <summary>System flag — set after a successful self-test (mirrors command-byte bit 2).</summary>
        [System.ComponentModel.Description("SYS — system flag (set after self-test)")]
        SystemFlag = 1 << 2,

        /// <summary>Command/data — 1 if the last write was a command (0x64), 0 if data (0x60).</summary>
        [System.ComponentModel.Description("A2 — 1 = last write was a command (0x64), 0 = data (0x60)")]
        CommandData = 1 << 3,

        /// <summary>Inhibit — 1 when the keyboard is not inhibited (keyswitch unlocked).</summary>
        [System.ComponentModel.Description("INH — 1 = keyboard not inhibited (unlocked)")]
        KeyboardNotInhibited = 1 << 4,

        /// <summary>Auxiliary output buffer full — the waiting byte came from the mouse (PS/2).</summary>
        [System.ComponentModel.Description("AUXOBF — output buffer holds an auxiliary (mouse) byte")]
        AuxOutputBufferFull = 1 << 5,

        /// <summary>General timeout.</summary>
        [System.ComponentModel.Description("TO — transmit/receive timeout")]
        Timeout = 1 << 6,

        /// <summary>Parity error on the last keyboard byte.</summary>
        [System.ComponentModel.Description("PERR — parity error")]
        ParityError = 1 << 7,
    }

    /// <summary>
    /// 8042 INPUT PORT (P1) motherboard-strap bits, read by the BIOS with command 0xC0
    /// (READ INPUT PORT). These are the PC/AT board configuration straps / DIP switches —
    /// the controller wires its P1 pins to fixed motherboard signals, and the BIOS POST
    /// reads them to learn the board configuration (primary display type, keyboard lock,
    /// manufacturing jumper, planar-RAM strap).
    /// </summary>
    /// <remarks>
    /// <para><b>PC/AT (IBM 5170) P1 pin assignment</b> — from the IBM PC/AT Technical
    /// Reference (March 1986, bitsavers 6183355) and corroborated by MAME
    /// <c>at_keybc.cpp</c>. Several pins are ACTIVE LOW, so "bit set (1)" is the
    /// de-asserted / normal state for those:</para>
    ///  - bits 0-3 (P10-P13) — no connection; read as 1.
    ///  - bit 4 (P14) <c>-RAM SEL</c> — external / second-bank planar RAM enable; LOW disables. 1 = external RAM enabled.
    ///  - bit 5 (P15) — manufacturing jumper; LOW selects the manufacturing test loop. 1 = normal operation.
    ///  - bit 6 (P16) <c>SW1</c> — CRT adapter switch; LOW = colour (CGA), HIGH = monochrome (MDA). The BIOS copies this into BDA 40:12 bit 6 and rejects a colour adapter if it reads monochrome (→ "EQUIPMENT CONFIGURATION ERROR - RUN SETUP").
    ///  - bit 7 (P17) <c>+KBD INH</c> — keyboard inhibit; ACTIVE LOW. 0 = keyboard inhibited (key-switch locked), 1 = not inhibited (unlocked).
    /// <para>The power-on "all ones" value <c>0xFF</c> means: external RAM enabled, normal
    /// operation, MONOCHROME primary display, keyboard unlocked. A board with a colour
    /// adapter must therefore clear bit 6 — the colour-AT strap is <c>0xBF</c>
    /// (<see cref="ColorAtDefault"/>), which is exactly MAME's default P1 for the at_kbc.</para>
    /// </remarks>
    [Flags]
    public enum I8042InputPort : byte
    {
        /// <summary>P10-P13 — no-connection pins; read as 1 on the PC/AT.</summary>
        [System.ComponentModel.Description("P10-P13 — no connection (read as 1)")]
        NoConnectionBits = 0x0F,

        /// <summary>P14 -RAM SEL — external / second-bank planar RAM enabled (LOW disables).</summary>
        [System.ComponentModel.Description("P14 -RAM SEL — external planar RAM enabled (low disables)")]
        ExternalRamEnabled = 1 << 4,

        /// <summary>P15 — normal operation (LOW selects the manufacturing test loop).</summary>
        [System.ComponentModel.Description("P15 — normal operation (low = manufacturing test loop)")]
        NormalOperation = 1 << 5,

        /// <summary>P16 SW1 — primary display is MONOCHROME (MDA). Clear this bit for colour (CGA).</summary>
        [System.ComponentModel.Description("P16 SW1 — 1 = monochrome (MDA) primary display, 0 = colour (CGA)")]
        MonochromeDisplay = 1 << 6,

        /// <summary>P17 +KBD INH — keyboard NOT inhibited (active low: 0 = locked).</summary>
        [System.ComponentModel.Description("P17 +KBD INH — 1 = keyboard not inhibited (0 = locked)")]
        KeyboardNotInhibited = 1 << 7,

        /// <summary>
        /// Colour-AT strap = <c>0xBF</c>: NC bits high, external RAM enabled, normal
        /// operation, COLOUR primary display (bit 6 clear), keyboard unlocked. Matches the
        /// IBM 5170 colour board and MAME's default P1.
        /// </summary>
        [System.ComponentModel.Description("Colour-AT default strap (0xBF): CGA colour primary display, keyboard unlocked")]
        ColorAtDefault = NoConnectionBits | ExternalRamEnabled | NormalOperation | KeyboardNotInhibited,

        /// <summary>
        /// Monochrome-AT strap = <c>0xFF</c>: as <see cref="ColorAtDefault"/> but with the
        /// MDA primary-display bit set. Also the power-on "all ones" default.
        /// </summary>
        [System.ComponentModel.Description("Monochrome-AT strap (0xFF): MDA mono primary display, keyboard unlocked")]
        MonochromeAtDefault = ColorAtDefault | MonochromeDisplay,
    }

    /// <summary>
    /// 8042 command-byte bits (controller RAM byte 0, read via command 0x20, written via 0x60).
    /// </summary>
    [Flags]
    public enum I8042CommandByte : byte
    {
        /// <summary>Enable the keyboard output-buffer-full interrupt (IRQ1).</summary>
        [System.ComponentModel.Description("Keyboard IRQ1 enable")]
        KeyboardInterruptEnable = 1 << 0,

        /// <summary>Enable the auxiliary (mouse) output-buffer-full interrupt (IRQ12).</summary>
        [System.ComponentModel.Description("Auxiliary (mouse) IRQ12 enable")]
        AuxInterruptEnable = 1 << 1,

        /// <summary>System flag — copied into the status SYS bit.</summary>
        [System.ComponentModel.Description("System flag (→ status SYS bit)")]
        SystemFlag = 1 << 2,

        /// <summary>Inhibit override (ignore the keyboard inhibit keyswitch).</summary>
        [System.ComponentModel.Description("Inhibit override")]
        InhibitOverride = 1 << 3,

        /// <summary>Disable the keyboard clock.</summary>
        [System.ComponentModel.Description("Disable keyboard clock")]
        DisableKeyboard = 1 << 4,

        /// <summary>Disable the auxiliary (mouse) clock.</summary>
        [System.ComponentModel.Description("Disable auxiliary (mouse) clock")]
        DisableAux = 1 << 5,

        /// <summary>Enable scan-code translation (set 2 → set 1).</summary>
        [System.ComponentModel.Description("Scan-code translation enable (set 2 → set 1)")]
        Translate = 1 << 6,
    }
}
