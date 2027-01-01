//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
using System;
using System;
using System.Globalization;
using System.Text;

namespace RetroCore.Abstractions.Diagnostics
{
    /// <summary>
    /// What a SCSI command, its answer and its trouble mean in plain words. The SCSI bus uses it, and so does
    /// the ATA channel for the packets of a CD-ROM drive, which carry the same commands.
    /// </summary>
    /// <remarks>
    /// Written from the SCSI-2 draft X3T9.2/375R revision 10L, the text approved as X3.131-1994: the operation
    /// codes of table D.2, the command blocks of tables 21 to 23, 44, 64, 122 to 124, 144, 304 and 316, the
    /// device types of table 47, the sense data of table 65, the sense keys of tables 69 and 70 and the
    /// additional sense codes of table 71.
    /// </remarks>
    public static class ScsiPlainWords
    {
        /// <summary>The type of a device that has not said what it is.</summary>
        public const int UnknownType = -1;

        /// <summary>What a device is called by its type.</summary>
        /// <param name="type">The peripheral device type of table 47, or <see cref="UnknownType"/>.</param>
        /// <returns>The name, without an article, e.g. <c>disk</c>.</returns>
        public static string DeviceKind(int type)
        {
            switch (type)
            {
                case 0x00: return "disk";
                case 0x01: return "tape drive";
                case 0x02: return "printer";
                case 0x03: return "computer";
                case 0x04: return "write-once disk";
                case 0x05: return "CD-ROM drive";
                case 0x06: return "scanner";
                case 0x07: return "optical disk";
                case 0x08: return "disc changer";
                case 0x09: return "network device";
                default: return "device";
            }
        }

        /// <summary>The place a command names and how much it moves.</summary>
        /// <param name="block">The command block.</param>
        /// <param name="first">The first block; -1 when it names none.</param>
        /// <param name="count">How many blocks; -1 when it is not about blocks.</param>
        public static void Extent(ReadOnlySpan<byte> block, out long first, out long count)
        {
            first = -1;
            count = -1;
            if (block.Length < 6) return;
            switch (block[0])
            {
                case 0x08:
                case 0x0A:
                    // Table 122: 21 bits of address, and a length of 0 is 256 blocks (7.2.4).
                    first = ((long)(block[1] & 0x1F) << 16) | ((long)block[2] << 8) | block[3];
                    count = block[4] == 0 ? 256 : block[4];
                    break;
                case 0x28:
                case 0x2A:
                case 0x2F:
                    if (block.Length < 10) return;
                    first = Big32(block, 2);
                    count = (block[7] << 8) | block[8];
                    break;
                case 0xA8:
                case 0xAA:
                    if (block.Length < 12) return;
                    first = Big32(block, 2);
                    count = Big32(block, 6);
                    break;
            }
        }

        /// <summary>The word for work of which many may be shown as one line: <c>read</c> or <c>written</c>, or empty.</summary>
        /// <param name="code">The operation code.</param>
        /// <param name="first">The first block; -1 when it names none.</param>
        /// <returns>The word.</returns>
        public static string Work(int code, long first)
        {
            if (first < 0) return string.Empty;
            switch (code)
            {
                case 0x08:
                case 0x28:
                case 0xA8: return "read";
                case 0x0A:
                case 0x2A:
                case 0xAA: return "written";
                default: return string.Empty;
            }
        }

        /// <summary>What a command asks for.</summary>
        /// <param name="code">The operation code; -1 when it is not known.</param>
        /// <param name="type">The type of the device, or <see cref="UnknownType"/>.</param>
        /// <param name="first">The first block; -1 when it names none.</param>
        /// <param name="count">How many blocks; -1 when it is not about blocks.</param>
        /// <returns>The words, e.g. <c>read 16 blocks from block 5,439</c>.</returns>
        public static string Ask(int code, int type, long first, long count)
        {
            bool tape = type == 0x01;
            switch (code)
            {
                case -1: return "work that is not known";
                case 0x00: return "say if it is ready";
                case 0x01: return tape ? "wind back to the start" : "go back to the first track";
                case 0x03: return "say what went wrong";
                case 0x04: return "make the whole disk ready for use (format)";
                case 0x05: return "say how long its blocks may be";
                case 0x07: return "take bad blocks out of use";
                case 0x08:
                case 0x28:
                case 0xA8: return tape ? "read from the tape" : "read " + Blocks(first, count);
                case 0x0A:
                case 0x2A:
                case 0xAA: return tape ? "write to the tape" : type == 0x02 ? "print" : "write " + Blocks(first, count);
                case 0x0B:
                case 0x2B: return "move to another place";
                case 0x10: return "write a file mark";
                case 0x11: return "move along the tape";
                case 0x12: return "say what it is";
                case 0x15:
                case 0x55: return "change its settings";
                case 0x16: return "keep it for this computer";
                case 0x17: return "free it for other computers";
                case 0x19: return "erase the tape";
                case 0x1A:
                case 0x5A: return "say for its settings";
                case 0x1B: return tape ? "load or unload the tape" : "start or stop its motor";
                case 0x1C: return "say for the result of its self test";
                case 0x1D: return "test itself";
                case 0x1E: return "lock or unlock its door";
                case 0x25: return "say how big it is";
                case 0x2F: return "check " + Blocks(first, count);
                case 0x35: return "put everything it holds in its memory on the disk";
                case 0x37: return "say for its list of bad places";
                case 0x3B: return "put data in its memory";
                case 0x3C: return "say what is in its memory";
                case 0x42: return "say where the disc plays";
                case 0x43: return "say for the disc's list of contents";
                default: return "command " + code.ToString("X2", CultureInfo.InvariantCulture) + "h";
            }
        }

        /// <summary>The same as the heading of a transfer: a question is something the device was asked.</summary>
        /// <param name="ask">What <see cref="Ask"/> gave.</param>
        /// <returns>The words, e.g. <c>asked what it is</c>.</returns>
        public static string Heading(string ask)
        {
            return ask.StartsWith("say ", StringComparison.Ordinal) ? "asked " + ask.Substring(4) : ask;
        }

        /// <summary>Why a command did not work, from the sense data.</summary>
        /// <param name="sense">The sense key in bits 16 to 19, the additional sense code in bits 8 to 15 and its qualifier in bits 0 to 7.</param>
        /// <returns>A sentence.</returns>
        public static string Cause(int sense)
        {
            int key = (sense >> 16) & 0xF;
            int code = (sense >> 8) & 0xFF;
            int qualifier = sense & 0xFF;
            string words = CauseOfCode(code, qualifier);
            if (words.Length > 0 && key != 0)
            {
                return words;
            }
            switch (key)
            {
                case 0x0: return code == 0 && qualifier == 0 ? "It has nothing to report." : words.Length > 0 ? words : "It reports no trouble" + Codes(sense) + ".";
                case 0x1: return "It worked, after the device had to try more than once" + Codes(sense) + ".";
                case 0x2: return "The device is not ready" + Codes(sense) + ".";
                case 0x3: return "The disk or tape cannot be read or written at this place" + Codes(sense) + ".";
                case 0x4: return "The device itself has a fault" + Codes(sense) + ".";
                case 0x5: return "The device does not take this command as it was given" + Codes(sense) + ".";
                case 0x6: return "The device was reset or its disc was changed" + Codes(sense) + ".";
                case 0x7: return "The disk or tape is protected against this" + Codes(sense) + ".";
                case 0x8: return "There is nothing recorded from here on" + Codes(sense) + ".";
                case 0xB: return "The device broke the command off; it may work the next time" + Codes(sense) + ".";
                case 0xD: return "The disk or tape is full" + Codes(sense) + ".";
                case 0xE: return "What was compared is not the same" + Codes(sense) + ".";
                default: return "The device reports a problem" + Codes(sense) + ".";
            }
        }

        /// <summary>
        /// Says whether the reason is no fault: nothing to report, a device that tells it was reset, a drive with
        /// nothing in it or one that is still starting, or a tape that came to a mark or its end.
        /// </summary>
        /// <param name="sense">The sense as <see cref="Cause"/> takes it.</param>
        /// <returns>True when it is no fault.</returns>
        public static bool IsNoFault(int sense)
        {
            int key = (sense >> 16) & 0xF;
            int code = (sense >> 8) & 0xFF;
            int qualifier = sense & 0xFF;
            return key == 0 || key == 1 || key == 6 || (key == 2 && (code == 0x3A || (code == 0x04 && qualifier == 1)));
        }

        /// <summary>Reads the sense from sense data.</summary>
        /// <param name="data">The data a REQUEST SENSE gave.</param>
        /// <param name="sense">The sense as <see cref="Cause"/> takes it.</param>
        /// <returns>False when the data is not in the form of table 65.</returns>
        public static bool TryReadSense(ReadOnlySpan<byte> data, out int sense)
        {
            sense = 0;
            // Bits 6 to 0 of byte 0 are the error code; 70h and 71h are the form of table 65.
            if (data.Length < 3 || (data[0] & 0x7E) != 0x70) return false;
            sense = (data[2] & 0x0F) << 16;
            // Byte 7 says how many bytes follow it; the two codes are bytes 12 and 13.
            if (data.Length > 13 && data[7] >= 6) sense |= (data[12] << 8) | data[13];
            return true;
        }

        /// <summary>The maker and the name of a device from the answer to an INQUIRY (table 45, bytes 8 to 31).</summary>
        /// <param name="data">The answer.</param>
        /// <returns>The name with single spaces; empty when the answer is too short.</returns>
        public static string DeviceName(ReadOnlySpan<byte> data)
        {
            if (data.Length < 32) return string.Empty;
            StringBuilder name = new StringBuilder(24);
            AppendText(name, data.Slice(8, 8));
            AppendText(name, data.Slice(16, 16));
            return name.ToString();
        }

        private static void AppendText(StringBuilder name, ReadOnlySpan<byte> text)
        {
            int end = text.Length;
            while (end > 0 && (text[end - 1] <= 0x20 || text[end - 1] >= 0x7F)) end--;
            if (end > 0 && name.Length > 0) name.Append(' ');
            for (int i = 0; i < end; i++)
            {
                char c = text[i] >= 0x20 && text[i] < 0x7F ? (char)text[i] : ' ';
                if (c == ' ' && (name.Length == 0 || name[name.Length - 1] == ' ')) continue;
                name.Append(c);
            }
        }

        private static string Blocks(long first, long count)
        {
            if (first < 0) return "blocks";
            string number = first.ToString("N0", CultureInfo.InvariantCulture);
            if (count == 0) return "no blocks, at block " + number;
            return count == 1 ? "block " + number : count.ToString("N0", CultureInfo.InvariantCulture) + " blocks from block " + number;
        }

        private static string Codes(int sense)
        {
            return " (sense key " + ((sense >> 16) & 0xF).ToString("X", CultureInfo.InvariantCulture) + "h, code "
                + ((sense >> 8) & 0xFF).ToString("X2", CultureInfo.InvariantCulture) + "h "
                + (sense & 0xFF).ToString("X2", CultureInfo.InvariantCulture) + "h)";
        }

        // Table 71, the codes a disk, a tape or a CD-ROM drive gives.
        private static string CauseOfCode(int code, int qualifier)
        {
            switch ((code << 8) | qualifier)
            {
                case 0x0001: return "The tape came to a file mark.";
                case 0x0002: return "The tape came to its end.";
                case 0x0004: return "The tape is at its start.";
                case 0x0005: return "There is no more data on the tape.";
                case 0x0401: return "The device is starting and not ready yet.";
                case 0x0402: return "The device waits for the command to start.";
                case 0x0403: return "The device is not ready; somebody has to see to it.";
                case 0x0404: return "The device is formatting and not ready yet.";
                case 0x0C00: return "The data could not be written.";
                case 0x1100: return "The data at this place cannot be read.";
                case 0x1400: return "What was looked for is not on the disk or tape.";
                case 0x1500: return "The device did not find the place.";
                case 0x1A00: return "The list sent with the command has the wrong length.";
                case 0x2000: return "The device does not know this command.";
                case 0x2100: return "The command asks for a block beyond the end of the disk.";
                case 0x2400: return "The command has something in it that the device does not take.";
                case 0x2500: return "There is no such part in the device (logical unit).";
                case 0x2600: return "The list sent with the command has something in it that the device does not take.";
                case 0x2700: return "The disk or tape is protected against writing.";
                case 0x2800: return "The disc may have been changed.";
                case 0x2900: return "The device was just switched on or reset, and says so once.";
                case 0x2A01: return "Another computer changed the device's settings.";
                case 0x3000: return "The disc or tape is of a kind the device cannot use.";
                case 0x3001: return "The disc or tape has a form the device does not know.";
                case 0x3100: return "The disk is not formatted, or its format is damaged.";
                case 0x3900: return "The device cannot keep settings.";
                case 0x3A00: return "There is nothing in the drive.";
                case 0x3D00: return "The device does not take the way it was called (IDENTIFY message).";
                case 0x4700: return "A byte changed on its way over the bus (parity error).";
                case 0x5300: return "The disc or tape could not be loaded or ejected.";
                case 0x5302: return "The door is locked.";
                case 0x6300: return "The track on the disc ends here.";
                case 0x6400: return "This part of the disc holds another kind of data, e.g. sound.";
                default: return string.Empty;
            }
        }

        private static long Big32(ReadOnlySpan<byte> b, int at)
        {
            return ((long)b[at] << 24) | ((long)b[at + 1] << 16) | ((long)b[at + 2] << 8) | b[at + 3];
        }
    }
}
