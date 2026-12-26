//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Machines.Accp.Devices;

namespace RetroCore.Machines.Accp.Tests
{
    /// <summary>
    /// The control-store register sequences the ACCP firmware actually issues, in one place.
    /// </summary>
    /// <remarks>
    /// <para><b>Why these live here and not in each fixture</b></para>
    /// Four fixtures used to carry their own copy of "how a microword is written", and every copy
    /// was the same invention: open the <c>0x330000</c> gate, shift eight words, issue
    /// <c>0x0018</c>. Read from the ROM with Ghidra on 2026-08-31, that sequence does not exist -
    /// it is the WRITE at <c>0x73B2</c> and the READ at <c>0x741E</c> welded together. Because
    /// every fixture held its own copy, the model was fitted to the invention four times over and
    /// the tests agreed with each other while disagreeing with the firmware.
    ///
    /// <para><b>The two real sequences</b></para>
    /// <code>
    ///   0x73B2  WRITE  24 callers   address phase, shift 8 words OUT, WCS.  NO GATE.
    ///   0x741E  READ   17 callers   address phase, gate on, AMIRCK, gate off, shift 8 words IN
    /// </code>
    /// Direction proven by the caller at <c>0x8CE0</c>: it writes through <c>0x73B2</c>, reads
    /// through <c>0x741E</c>, and COMPARES what came back against its own source.
    /// </remarks>
    internal static class AccpControlStoreSequences
    {
        /// <summary>ACON 6h - WCS, write control store. The write commit.</summary>
        public const ushort AconWcs = 0x0006;

        /// <summary>ACON 15h - ARMA, ACCP reclock MAR. The address latch.</summary>
        public const ushort AconArma = 0x0015;

        /// <summary>ACON 10h - MDCLK, clocks the MISR.</summary>
        public const ushort AconMdclk = 0x0010;

        /// <summary>ACON Fh - ADCLK, clocks the ASR.</summary>
        public const ushort AconAdclk = 0x000F;

        /// <summary>MODE + ASDI + MDCLK - the bracket opened around ARMA and around WCS.</summary>
        public const ushort AconModeAsdiMdclk = 0x3010;

        /// <summary>ACON 18h - AMIRCK, reclock MIR from the addressed word. The read strobe.</summary>
        public const ushort AconAmirck = 0x0018;

        /// <summary>MODE + MDCLK - ROM 0x7762, opens the read shift-in.</summary>
        public const ushort AconReadShiftBegin = 0x2010;

        /// <summary>MODE + CAPR - ROM 0x77E8, parallel-captures each word during a read.</summary>
        public const ushort AconReadCapture = 0x2011;

        /// <summary>
        /// Replays the address phase at ROM <c>0x76E6</c>, against any transport.
        /// </summary>
        /// <param name="writeCommand">
        /// Writes a 16-bit word to the ACON command port.
        /// </param>
        /// <param name="writeData">
        /// Writes a 16-bit word to the data staging port.
        /// </param>
        /// <param name="address">
        /// The control-store address to latch.
        /// </param>
        /// <remarks>
        /// ARMA latches the address, not <c>0x3010</c>. A write issues <c>0x3010</c> twice - once
        /// here and once before WCS - so latching on it would take the last DATA word as a second
        /// address. ARMA is issued once, in this phase only.
        /// </remarks>
        public static void AddressPhase(
            Action<ushort> writeCommand, Action<ushort> writeData, ushort address)
        {
            writeData(address);
            for (int c = 0; c < 16; c++)
            {
                writeCommand(AconMdclk);
                writeCommand(AconAdclk);
            }

            writeCommand(AconModeAsdiMdclk);
            writeCommand(AconArma);
            writeCommand(AconMdclk);
        }

        /// <summary>
        /// Replays the shift-out at ROM <c>0x7776</c>: each word, then eight MDCLK/ADCLK pairs.
        /// </summary>
        /// <param name="writeCommand">
        /// Writes a 16-bit word to the ACON command port.
        /// </param>
        /// <param name="writeData">
        /// Writes a 16-bit word to the data staging port.
        /// </param>
        /// <param name="words">
        /// The words to shift out, word 0 most significant.
        /// </param>
        public static void ShiftOut(
            Action<ushort> writeCommand, Action<ushort> writeData, ushort[] words)
        {
            for (int w = 0; w < words.Length; w++)
            {
                writeData(words[w]);
                for (int c = 0; c < 8; c++)
                {
                    writeCommand(AconMdclk);
                    writeCommand(AconAdclk);
                }
            }
        }

        /// <summary>
        /// Writes one microword exactly as ROM <c>0x73B2</c> does, against any transport.
        /// </summary>
        /// <param name="writeCommand">
        /// Writes a 16-bit word to the ACON command port.
        /// </param>
        /// <param name="writeData">
        /// Writes a 16-bit word to the data staging port.
        /// </param>
        /// <param name="address">
        /// Control-store address to write.
        /// </param>
        /// <param name="words">
        /// The eight words of the microword.
        /// </param>
        /// <remarks>
        /// There is no gate in this routine. The gate belongs to the READ at <c>0x741E</c>.
        /// </remarks>
        public static void WriteOneMicroword(
            Action<ushort> writeCommand, Action<ushort> writeData, ushort address, ushort[] words)
        {
            AddressPhase(writeCommand, writeData, address);   // 0x73BE  jsr 0x76E6
            ShiftOut(writeCommand, writeData, words);         // 0x73C4  jsr 0x7776
            writeCommand(AconModeAsdiMdclk);                  // 0x73CA
            writeCommand(AconWcs);                            // 0x73D2  the commit
            writeCommand(AconMdclk);                          // 0x73DA
        }

        /// <summary>
        /// Reads one microword exactly as ROM <c>0x741E</c> does, up to the shift-in.
        /// </summary>
        /// <param name="writeCommand">
        /// Writes a 16-bit word to the ACON command port.
        /// </param>
        /// <param name="writeData">
        /// Writes a 16-bit word to the data staging port.
        /// </param>
        /// <param name="writeLatch">
        /// Writes the low byte of the <c>0x330000</c> control latch.
        /// </param>
        /// <param name="address">
        /// Control-store address to read.
        /// </param>
        /// <remarks>
        /// The gate lives HERE, on the read - the opposite of what the older fixtures assumed.
        /// Stops before <c>0x775A</c> so a caller can choose whether to shift the words back in.
        /// </remarks>
        public static void ReadOneMicroword(
            Action<ushort> writeCommand, Action<ushort> writeData, Action<byte> writeLatch,
            ushort address)
        {
            AddressPhase(writeCommand, writeData, address);        // 0x742E  jsr 0x76E6
            writeLatch(Nd5000ControlStoreLink.GateBit);            // 0x7434  gate on
            writeCommand(AconAmirck);                              // 0x7446  AMIRCK
            writeLatch(0);                                         // 0x7484  gate off
        }

        /// <summary>
        /// Writes one microword straight through a link, with no bus windows in the way.
        /// </summary>
        /// <param name="link">
        /// The link under test.
        /// </param>
        /// <param name="address">
        /// Control-store address to write.
        /// </param>
        /// <param name="words">
        /// The eight words of the microword.
        /// </param>
        public static void WriteOneMicroword(
            Nd5000ControlStoreLink link, ushort address, ushort[] words)
        {
            WriteOneMicroword(link.WriteCommand, link.WriteData, address, words);
        }

        /// <summary>
        /// Reads one microword straight through a link, with no bus windows in the way.
        /// </summary>
        /// <param name="link">
        /// The link under test.
        /// </param>
        /// <param name="address">
        /// Control-store address to read.
        /// </param>
        public static void ReadOneMicroword(Nd5000ControlStoreLink link, ushort address)
        {
            ReadOneMicroword(link.WriteCommand, link.WriteData, link.WriteLatch, address);
        }

    }
}
