//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Paula
{
    /// <summary>
    /// The registers of Paula. The number of each is its offset from $DFF000.
    /// </summary>
    /// <remarks>
    /// Amiga Hardware Reference Manual, appendix A (register summary) and appendix B (registers in address order).
    /// </remarks>
    public enum PaulaRegister
    {
        /// <summary>
        /// Disk and sound control. A program sets it through ADKCON, $09E.
        /// </summary>
        [Description("Disk and sound control. A program sets it through ADKCON, $09E")]
        [ChipRegisterBits(typeof(PaulaDiskAudioBits), Access = RegisterAccess.ReadOnly)]
        ADKCONR = 0x10,

        /// <summary>
        /// Paddles in port 1; always 0, as this is not built.
        /// </summary>
        [Description("Paddles in port 1; always 0, as this is not built")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        POT0DAT = 0x12,

        /// <summary>
        /// Paddles in port 2; always 0, as this is not built.
        /// </summary>
        [Description("Paddles in port 2; always 0, as this is not built")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        POT1DAT = 0x14,

        /// <summary>
        /// Pins of the second and third buttons.
        /// </summary>
        [Description("Pins of the second and third buttons")]
        [ChipRegisterBits(typeof(PaulaPotBits), Access = RegisterAccess.ReadOnly)]
        POTGOR = 0x16,

        /// <summary>
        /// Serial port: state and the byte received (receiving is not built).
        /// </summary>
        [Description("Serial port: state and the byte received (receiving is not built)")]
        [ChipRegisterBits(typeof(PaulaSerialBits), Access = RegisterAccess.ReadOnly)]
        SERDATR = 0x18,

        /// <summary>
        /// Disk: the byte last read and its state. Reading clears bit 15.
        /// </summary>
        [Description("Disk: the byte last read and its state. Reading clears bit 15")]
        [ChipRegisterBits(typeof(PaulaDiskByteBits), Access = RegisterAccess.ReadHasSideEffects)]
        DSKBYTR = 0x1A,

        /// <summary>
        /// Interrupts allowed. A program sets them through INTENA, $09A.
        /// </summary>
        [Description("Interrupts allowed. A program sets them through INTENA, $09A")]
        [ChipRegisterBits(typeof(PaulaInterruptBits), Access = RegisterAccess.ReadOnly)]
        INTENAR = 0x1C,

        /// <summary>
        /// Interrupts waiting. A program sets or clears them through INTREQ, $09C.
        /// </summary>
        [Description("Interrupts waiting. A program sets or clears them through INTREQ, $09C")]
        [ChipRegisterBits(typeof(PaulaInterruptBits), Access = RegisterAccess.ReadOnly)]
        INTREQR = 0x1E,

        /// <summary>
        /// Disk: words left, direction, on. Write only; shows what the chip holds.
        /// </summary>
        [Description("Disk: words left, direction, on. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(PaulaDiskLengthBits), Access = RegisterAccess.WriteOnly)]
        DSKLEN = 0x24,

        /// <summary>
        /// Serial port: speed and word length. Write only; shows what the chip holds.
        /// </summary>
        [Description("Serial port: speed and word length. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(PaulaSerialPeriodBits), Access = RegisterAccess.WriteOnly)]
        SERPER = 0x32,

        /// <summary>
        /// Pins of the second and third buttons: direction and level. Write only; shows what the chip holds.
        /// </summary>
        [Description("Pins of the second and third buttons: direction and level. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(PaulaPotBits), Access = RegisterAccess.WriteOnly)]
        POTGO = 0x34,

        /// <summary>
        /// Disk: the word that marks the start of a sector. Write only; shows what the chip holds.
        /// </summary>
        [Description("Disk: the word that marks the start of a sector. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        DSKSYNC = 0x7E,

        /// <summary>
        /// The disk and sound DMA switches, as Paula has them. Write only; shows what the chip holds.
        /// </summary>
        [Description("The disk and sound DMA switches, as Paula has them. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(AmigaDmaBits), Access = RegisterAccess.WriteOnly)]
        DMACON = 0x96,

        /// <summary>
        /// Sound channel 0: length in words. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sound channel 0: length in words. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        AUD0LEN = 0xA4,

        /// <summary>
        /// Sound channel 0: colour clocks for each sample. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sound channel 0: colour clocks for each sample. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        AUD0PER = 0xA6,

        /// <summary>
        /// Sound channel 0: volume, 0 to 64. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sound channel 0: volume, 0 to 64. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(PaulaVolumeBits), Access = RegisterAccess.WriteOnly)]
        AUD0VOL = 0xA8,

        /// <summary>
        /// Sound channel 0: the two samples held. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sound channel 0: the two samples held. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        AUD0DAT = 0xAA,

        /// <summary>
        /// Sound channel 1: length in words. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sound channel 1: length in words. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        AUD1LEN = 0xB4,

        /// <summary>
        /// Sound channel 1: colour clocks for each sample. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sound channel 1: colour clocks for each sample. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        AUD1PER = 0xB6,

        /// <summary>
        /// Sound channel 1: volume, 0 to 64. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sound channel 1: volume, 0 to 64. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(PaulaVolumeBits), Access = RegisterAccess.WriteOnly)]
        AUD1VOL = 0xB8,

        /// <summary>
        /// Sound channel 1: the two samples held. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sound channel 1: the two samples held. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        AUD1DAT = 0xBA,

        /// <summary>
        /// Sound channel 2: length in words. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sound channel 2: length in words. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        AUD2LEN = 0xC4,

        /// <summary>
        /// Sound channel 2: colour clocks for each sample. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sound channel 2: colour clocks for each sample. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        AUD2PER = 0xC6,

        /// <summary>
        /// Sound channel 2: volume, 0 to 64. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sound channel 2: volume, 0 to 64. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(PaulaVolumeBits), Access = RegisterAccess.WriteOnly)]
        AUD2VOL = 0xC8,

        /// <summary>
        /// Sound channel 2: the two samples held. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sound channel 2: the two samples held. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        AUD2DAT = 0xCA,

        /// <summary>
        /// Sound channel 3: length in words. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sound channel 3: length in words. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        AUD3LEN = 0xD4,

        /// <summary>
        /// Sound channel 3: colour clocks for each sample. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sound channel 3: colour clocks for each sample. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        AUD3PER = 0xD6,

        /// <summary>
        /// Sound channel 3: volume, 0 to 64. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sound channel 3: volume, 0 to 64. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(PaulaVolumeBits), Access = RegisterAccess.WriteOnly)]
        AUD3VOL = 0xD8,

        /// <summary>
        /// Sound channel 3: the two samples held. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sound channel 3: the two samples held. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        AUD3DAT = 0xDA,
    }

    /// <summary>
    /// ADKCON and ADKCONR.
    /// </summary>
    [Flags]
    public enum PaulaDiskAudioBits : ushort
    {
        /// <summary>
        /// Channel 0 sets the volume of channel 1.
        /// </summary>
        [Description("Channel 0 sets the volume of channel 1")]
        USE0V1 = 1 << 0,

        /// <summary>
        /// Channel 1 sets the volume of channel 2.
        /// </summary>
        [Description("Channel 1 sets the volume of channel 2")]
        USE1V2 = 1 << 1,

        /// <summary>
        /// Channel 2 sets the volume of channel 3.
        /// </summary>
        [Description("Channel 2 sets the volume of channel 3")]
        USE2V3 = 1 << 2,

        /// <summary>
        /// Channel 3 is silent (volume).
        /// </summary>
        [Description("Channel 3 is silent (volume)")]
        USE3VN = 1 << 3,

        /// <summary>
        /// Channel 0 sets the pitch of channel 1.
        /// </summary>
        [Description("Channel 0 sets the pitch of channel 1")]
        USE0P1 = 1 << 4,

        /// <summary>
        /// Channel 1 sets the pitch of channel 2.
        /// </summary>
        [Description("Channel 1 sets the pitch of channel 2")]
        USE1P2 = 1 << 5,

        /// <summary>
        /// Channel 2 sets the pitch of channel 3.
        /// </summary>
        [Description("Channel 2 sets the pitch of channel 3")]
        USE2P3 = 1 << 6,

        /// <summary>
        /// Channel 3 is silent (pitch).
        /// </summary>
        [Description("Channel 3 is silent (pitch)")]
        USE3PN = 1 << 7,

        /// <summary>
        /// Disk bit of 2 microseconds (1) or 4 (0).
        /// </summary>
        [Description("Disk bit of 2 microseconds (1) or 4 (0)")]
        FAST = 1 << 8,

        /// <summary>
        /// Disk read waits for a set top bit.
        /// </summary>
        [Description("Disk read waits for a set top bit")]
        MSBSYNC = 1 << 9,

        /// <summary>
        /// Disk read waits for the word in DSKSYNC.
        /// </summary>
        [Description("Disk read waits for the word in DSKSYNC")]
        WORDSYNC = 1 << 10,

        /// <summary>
        /// Serial port sends a break.
        /// </summary>
        [Description("Serial port sends a break")]
        UARTBRK = 1 << 11,

        /// <summary>
        /// Early or late bits on writing: 1 = MFM, 0 = GCR.
        /// </summary>
        [Description("Early or late bits on writing: 1 = MFM, 0 = GCR")]
        MFMPREC = 1 << 12,

        /// <summary>
        /// How early or late: 0 none, 1 = 140 ns, 2 = 280 ns, 3 = 560 ns.
        /// </summary>
        [Description("How early or late: 0 none, 1 = 140 ns, 2 = 280 ns, 3 = 560 ns")]
        PRECOMP = 0x6000,
    }

    /// <summary>
    /// POTGO and POTGOR.
    /// </summary>
    [Flags]
    public enum PaulaPotBits : ushort
    {
        /// <summary>
        /// Written 1: start measuring the paddles.
        /// </summary>
        [Description("Written 1: start measuring the paddles")]
        START = 1 << 0,

        /// <summary>
        /// Port 1, pin 5: level.
        /// </summary>
        [Description("Port 1, pin 5: level")]
        DATLX = 1 << 8,

        /// <summary>
        /// Port 1, pin 5: is an output.
        /// </summary>
        [Description("Port 1, pin 5: is an output")]
        OUTLX = 1 << 9,

        /// <summary>
        /// Port 1, pin 9: level (0 = right mouse button down).
        /// </summary>
        [Description("Port 1, pin 9: level (0 = right mouse button down)")]
        DATLY = 1 << 10,

        /// <summary>
        /// Port 1, pin 9: is an output.
        /// </summary>
        [Description("Port 1, pin 9: is an output")]
        OUTLY = 1 << 11,

        /// <summary>
        /// Port 2, pin 5: level.
        /// </summary>
        [Description("Port 2, pin 5: level")]
        DATRX = 1 << 12,

        /// <summary>
        /// Port 2, pin 5: is an output.
        /// </summary>
        [Description("Port 2, pin 5: is an output")]
        OUTRX = 1 << 13,

        /// <summary>
        /// Port 2, pin 9: level (0 = second button down).
        /// </summary>
        [Description("Port 2, pin 9: level (0 = second button down)")]
        DATRY = 1 << 14,

        /// <summary>
        /// Port 2, pin 9: is an output.
        /// </summary>
        [Description("Port 2, pin 9: is an output")]
        OUTRY = 1 << 15,
    }

    /// <summary>
    /// SERDATR.
    /// </summary>
    [Flags]
    public enum PaulaSerialBits : ushort
    {
        /// <summary>
        /// The byte received.
        /// </summary>
        [Description("The byte received")]
        Data = 0x00FF,

        /// <summary>
        /// Bit 8, or the stop bit with 8 bits.
        /// </summary>
        [Description("Bit 8, or the stop bit with 8 bits")]
        Bit8 = 1 << 8,

        /// <summary>
        /// Stop bit.
        /// </summary>
        [Description("Stop bit")]
        Stop = 1 << 9,

        /// <summary>
        /// Level on the receive pin.
        /// </summary>
        [Description("Level on the receive pin")]
        RXD = 1 << 11,

        /// <summary>
        /// Nothing is being sent.
        /// </summary>
        [Description("Nothing is being sent")]
        TSRE = 1 << 12,

        /// <summary>
        /// Ready for the next byte to send.
        /// </summary>
        [Description("Ready for the next byte to send")]
        TBE = 1 << 13,

        /// <summary>
        /// A byte has been received.
        /// </summary>
        [Description("A byte has been received")]
        RBF = 1 << 14,

        /// <summary>
        /// A received byte was lost.
        /// </summary>
        [Description("A received byte was lost")]
        OVRUN = 1 << 15,
    }

    /// <summary>
    /// DSKBYTR.
    /// </summary>
    [Flags]
    public enum PaulaDiskByteBits : ushort
    {
        /// <summary>
        /// The byte last read.
        /// </summary>
        [Description("The byte last read")]
        Data = 0x00FF,

        /// <summary>
        /// The last 16 bits are the word in DSKSYNC.
        /// </summary>
        [Description("The last 16 bits are the word in DSKSYNC")]
        WORDEQUAL = 1 << 12,

        /// <summary>
        /// DSKLEN says write.
        /// </summary>
        [Description("DSKLEN says write")]
        DISKWRITE = 1 << 13,

        /// <summary>
        /// Disk DMA is on.
        /// </summary>
        [Description("Disk DMA is on")]
        DMAON = 1 << 14,

        /// <summary>
        /// A new byte; cleared by reading.
        /// </summary>
        [Description("A new byte; cleared by reading")]
        DSKBYT = 1 << 15,
    }

    /// <summary>
    /// INTENAR and INTREQR.
    /// </summary>
    [Flags]
    public enum PaulaInterruptBits : ushort
    {
        /// <summary>
        /// Serial port: ready for the next byte (level 1).
        /// </summary>
        [Description("Serial port: ready for the next byte (level 1)")]
        TBE = 1 << 0,

        /// <summary>
        /// Disk transfer done (level 1).
        /// </summary>
        [Description("Disk transfer done (level 1)")]
        DSKBLK = 1 << 1,

        /// <summary>
        /// Asked for by a program (level 1).
        /// </summary>
        [Description("Asked for by a program (level 1)")]
        SOFT = 1 << 2,

        /// <summary>
        /// CIA-A, and cards on line INT2 (level 2).
        /// </summary>
        [Description("CIA-A, and cards on line INT2 (level 2)")]
        PORTS = 1 << 3,

        /// <summary>
        /// Copper (level 3).
        /// </summary>
        [Description("Copper (level 3)")]
        COPER = 1 << 4,

        /// <summary>
        /// Start of the vertical blank (level 3).
        /// </summary>
        [Description("Start of the vertical blank (level 3)")]
        VERTB = 1 << 5,

        /// <summary>
        /// Blitter done (level 3).
        /// </summary>
        [Description("Blitter done (level 3)")]
        BLIT = 1 << 6,

        /// <summary>
        /// Sound channel 0 (level 4).
        /// </summary>
        [Description("Sound channel 0 (level 4)")]
        AUD0 = 1 << 7,

        /// <summary>
        /// Sound channel 1 (level 4).
        /// </summary>
        [Description("Sound channel 1 (level 4)")]
        AUD1 = 1 << 8,

        /// <summary>
        /// Sound channel 2 (level 4).
        /// </summary>
        [Description("Sound channel 2 (level 4)")]
        AUD2 = 1 << 9,

        /// <summary>
        /// Sound channel 3 (level 4).
        /// </summary>
        [Description("Sound channel 3 (level 4)")]
        AUD3 = 1 << 10,

        /// <summary>
        /// Serial port: a byte came in (level 5).
        /// </summary>
        [Description("Serial port: a byte came in (level 5)")]
        RBF = 1 << 11,

        /// <summary>
        /// Disk: the sync word was found (level 5).
        /// </summary>
        [Description("Disk: the sync word was found (level 5)")]
        DSKSYN = 1 << 12,

        /// <summary>
        /// CIA-B, and cards on line INT6 (level 6).
        /// </summary>
        [Description("CIA-B, and cards on line INT6 (level 6)")]
        EXTER = 1 << 13,

        /// <summary>
        /// Main switch; only in INTENAR.
        /// </summary>
        [Description("Main switch; only in INTENAR")]
        INTEN = 1 << 14,
    }

    /// <summary>
    /// DSKLEN.
    /// </summary>
    [Flags]
    public enum PaulaDiskLengthBits : ushort
    {
        /// <summary>
        /// Words left.
        /// </summary>
        [Description("Words left")]
        Length = 0x3FFF,

        /// <summary>
        /// 1 = write to the disk, 0 = read.
        /// </summary>
        [Description("1 = write to the disk, 0 = read")]
        WRITE = 1 << 14,

        /// <summary>
        /// Disk DMA on; must be written twice to start.
        /// </summary>
        [Description("Disk DMA on; must be written twice to start")]
        DMAEN = 1 << 15,
    }

    /// <summary>
    /// SERPER.
    /// </summary>
    [Flags]
    public enum PaulaSerialPeriodBits : ushort
    {
        /// <summary>
        /// Colour clocks for each bit, minus 1.
        /// </summary>
        [Description("Colour clocks for each bit, minus 1")]
        Rate = 0x7FFF,

        /// <summary>
        /// 9 data bits (0 = 8).
        /// </summary>
        [Description("9 data bits (0 = 8)")]
        LONG = 1 << 15,
    }

    /// <summary>
    /// AUDxVOL.
    /// </summary>
    [Flags]
    public enum PaulaVolumeBits : ushort
    {
        /// <summary>
        /// Volume, 0 to 64.
        /// </summary>
        [Description("Volume, 0 to 64")]
        Volume = 0x007F,
    }
}
