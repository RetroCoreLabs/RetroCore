//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Buses.IEC;
using RetroCore.Devices.IEC.Lle;
using NUnit.Framework;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// The table of commands and open modes with the answers of the real drives, and the code
    /// that plays one row of it on a drive: the built-in one (<see cref="BuiltInDriveCommandTests"/>)
    /// or one that runs its ROM (<see cref="DriveRomCommandTests"/>). Both go over the serial bus.
    /// </summary>
    /// <remarks>
    /// A row is a disk, steps and answers. The disk holds A (PRG, 600 bytes), B (SEQ, 300),
    /// AB (PRG, 20) and U (USR, 10). In front of the steps, <c>WP</c> means write protected,
    /// <c>LK</c> that A is locked and <c>ND</c> that there is no disk in. The steps:
    ///  - <c>c:TEXT</c> a command on channel 15;
    ///  - <c>o2:TEXT</c> OPEN on channel 2, <c>w2:TEXT</c> bytes to it, <c>x2</c> CLOSE;
    ///  - <c>r2</c> read channel 2 to its end; the answer is the length and the last byte.
    /// After every step but a read the status line is an answer. The last answer is the
    /// disk: name, ID, free blocks and the files with their blocks and lengths.
    /// </remarks>
    internal static class DriveCommandTable
    {
        private const string Files = "A.PRG 3/600 B.SEQ 2/300 AB.PRG 1/20 U.USR 1/10";
        private const string Same = "TEST DISK,T1 657: " + Files;
        private const string Same81 = "TEST DISK,T1 3153: " + Files;
        private const string Ok = "00, OK,00,00";

        /// <summary>
        /// The rows for the 1541 and the 1571. All answers measured on 2026-12-28 on the ROMs
        /// 251968-03 and 310654-05.
        /// </summary>
        /// <returns>Steps, then the answers with a bar between them.</returns>
        public static IEnumerable<TestCaseData> Rows1541()
        {
            // Scratch.
            yield return Row("c:S:A", "01, FILES SCRATCHED,01,00", "TEST DISK,T1 660: B.SEQ 2/300 AB.PRG 1/20 U.USR 1/10");
            yield return Row("c:SCRATCH0:A", "01, FILES SCRATCHED,01,00", "TEST DISK,T1 660: B.SEQ 2/300 AB.PRG 1/20 U.USR 1/10");
            yield return Row("c:S0:A,0:B", "01, FILES SCRATCHED,02,00", "TEST DISK,T1 662: AB.PRG 1/20 U.USR 1/10");
            yield return Row("c:S:AB,NONE,U", "01, FILES SCRATCHED,02,00", "TEST DISK,T1 659: A.PRG 3/600 B.SEQ 2/300");
            yield return Row("c:S:A,A", "01, FILES SCRATCHED,01,00", "TEST DISK,T1 660: B.SEQ 2/300 AB.PRG 1/20 U.USR 1/10");
            yield return Row("c:S:*", "01, FILES SCRATCHED,04,00", "TEST DISK,T1 664:");
            yield return Row("c:S:?", "01, FILES SCRATCHED,03,00", "TEST DISK,T1 663: AB.PRG 1/20");
            yield return Row("c:S:A?", "01, FILES SCRATCHED,01,00", "TEST DISK,T1 658: A.PRG 3/600 B.SEQ 2/300 U.USR 1/10");
            yield return Row("c:S:*=S", "01, FILES SCRATCHED,01,00", "TEST DISK,T1 659: A.PRG 3/600 AB.PRG 1/20 U.USR 1/10");
            yield return Row("c:S:A=S", "01, FILES SCRATCHED,00,00", Same);
            yield return Row("c:S:NONE", "01, FILES SCRATCHED,00,00", Same);
            yield return Row("c:S:", "01, FILES SCRATCHED,00,00", Same);
            yield return Row("c:S", "34,SYNTAX ERROR,00,00", Same);
            yield return Row("c:S A", "34,SYNTAX ERROR,00,00", Same);
            yield return Row("c:S1:A", "74,DRIVE NOT READY,00,00", Same);
            yield return Row("LK c:S:A", "01, FILES SCRATCHED,00,00", "TEST DISK,T1 657: A.PRG< 3/600 B.SEQ 2/300 AB.PRG 1/20 U.USR 1/10");
            yield return Row("WP c:S:A", "26, WRITE PROTECT ON,18,01", Same);
            yield return Row("WP c:S:NONE", "01, FILES SCRATCHED,00,00", Same);
            yield return Row("ND c:S:A", "74,DRIVE NOT READY,00,00", null);

            // Rename.
            yield return Row("c:R:NEW=A", Ok, "TEST DISK,T1 657: NEW.PRG 3/600 B.SEQ 2/300 AB.PRG 1/20 U.USR 1/10");
            yield return Row("c:RENAME0:NEW=0:A", Ok, "TEST DISK,T1 657: NEW.PRG 3/600 B.SEQ 2/300 AB.PRG 1/20 U.USR 1/10");
            yield return Row("c:R:NAMELONGERTHANSIXTEEN=A", Ok, "TEST DISK,T1 657: NAMELONGERTHANSI.PRG 3/600 B.SEQ 2/300 AB.PRG 1/20 U.USR 1/10");
            yield return Row("c:R:B=A", "63, FILE EXISTS,00,00", Same);
            yield return Row("c:R:A=A", "63, FILE EXISTS,00,00", Same);
            yield return Row("c:R:X=NONE", "62, FILE NOT FOUND,00,00", Same);
            yield return Row("c:R:B=NONE", "62, FILE NOT FOUND,00,00", Same);
            yield return Row("c:R:X", "30,SYNTAX ERROR,00,00", Same);
            yield return Row("c:R:X=A*", "30,SYNTAX ERROR,00,00", Same);
            yield return Row("c:R:X*=A", "30,SYNTAX ERROR,00,00", Same);
            yield return Row("c:R:X=A,B", "30,SYNTAX ERROR,00,00", Same);
            yield return Row("c:R:X,S=A", "30,SYNTAX ERROR,00,00", Same);
            yield return Row("c:R", "34,SYNTAX ERROR,00,00", Same);
            yield return Row("LK c:R:X=A", Ok, "TEST DISK,T1 657: X.PRG< 3/600 B.SEQ 2/300 AB.PRG 1/20 U.USR 1/10");
            yield return Row("WP c:R:X=A", "26, WRITE PROTECT ON,18,01", Same);
            yield return Row("WP c:R:B=A", "63, FILE EXISTS,00,00", Same);
            yield return Row("WP c:R:X=NONE", "62, FILE NOT FOUND,00,00", Same);
            yield return Row("ND c:R:X=A", "74,DRIVE NOT READY,00,00", null);

            // Copy.
            yield return Row("c:C:NEW=A", Ok, "TEST DISK,T1 654: " + Files + " NEW.PRG 3/600");
            yield return Row("c:COPY0:NEW=0:B", Ok, "TEST DISK,T1 655: " + Files + " NEW.SEQ 2/300");
            yield return Row("c:C:NEW=A,B", Ok, "TEST DISK,T1 653: " + Files + " NEW.PRG 4/900");
            yield return Row("c:C0:NEW=0:B,0:A", Ok, "TEST DISK,T1 653: " + Files + " NEW.SEQ 4/900");
            yield return Row("c:C:NEW=A,B,AB,U,A", Ok, "TEST DISK,T1 653: " + Files + " NEW.PRG 4/930");
            yield return Row("c:C:N=A=P", Ok, "TEST DISK,T1 654: " + Files + " N.PRG 3/600");
            yield return Row("c:C:B=A", "63, FILE EXISTS,00,00", Same);
            yield return Row("c:C:B=NONE", "62, FILE NOT FOUND,00,00", Same);
            yield return Row("c:C:N=A,NONE", "62, FILE NOT FOUND,00,00", Same);
            yield return Row("c:C:N=A,B*", "30,SYNTAX ERROR,00,00", Same);
            yield return Row("c:C:X?=A", "30,SYNTAX ERROR,00,00", Same);
            yield return Row("c:C:N", "30,SYNTAX ERROR,00,00", Same);
            yield return Row("c:C", "31,SYNTAX ERROR,00,00", Same);
            yield return Row("LK c:C:N=A", Ok, "TEST DISK,T1 654: A.PRG< 3/600 B.SEQ 2/300 AB.PRG 1/20 U.USR 1/10 N.PRG 3/600");
            yield return Row("WP c:C:N=A", "26, WRITE PROTECT ON,18,00", Same);
            yield return Row("WP c:C:N=NONE", "62, FILE NOT FOUND,00,00", Same);
            yield return Row("ND c:C:X=A", "74,DRIVE NOT READY,00,00", null);

            // New.
            yield return Row("c:N:FRESH", Ok, "FRESH,T1 664:");
            yield return Row("c:N0:FRESH,Z9", Ok, "FRESH,Z9 664:");
            yield return Row("c:N:FRESH,Z", Ok, "FRESH,Z 664:");
            yield return Row("c:N:FRESH,Z98", Ok, "FRESH,Z9 664:");
            yield return Row("c:NEW:A NAME LONGER THAN SIXTEEN", Ok, "A NAME LONGER TH,T1 664:");
            yield return Row("c:N0:NEW:X", Ok, "NEW:X,T1 664:");
            yield return Row("c:N", "34,SYNTAX ERROR,00,00", Same);
            yield return Row("c:N1:X", "74,DRIVE NOT READY,18,00", Same);
            yield return Row("WP c:N:FRESH", "26, WRITE PROTECT ON,18,00", Same);
            yield return Row("ND c:N:X", "21,READ ERROR,18,00", null);

            // Validate and initialize. A file still open is lost by both.
            yield return Row("c:V", Ok, Same);
            yield return Row("c:VALIDATE0", Ok, Same);
            yield return Row("o2:C,S,W / w2:HI / c:V / x2", Ok + "|" + Ok + "|" + Ok + "|" + Ok, Same);
            yield return Row("c:V1", "74,DRIVE NOT READY,18,00", Same);
            yield return Row("WP c:V", "26, WRITE PROTECT ON,18,00", Same);
            yield return Row("ND c:V", "21,READ ERROR,18,00", null);
            yield return Row("c:INITIALIZE", Ok, Same);
            yield return Row("c:I1", "74,DRIVE NOT READY,18,00", Same);
            yield return Row("ND c:I", "21,READ ERROR,18,00", null);
            yield return Row("c:X", "31,SYNTAX ERROR,00,00", Same);

            // Reading: the file type.
            yield return Row("o2:A,S,R / x2", "64, FILE TYPE MISMATCH,00,00|" + Ok, Same);
            yield return Row("o2:A*,S / x2", "64, FILE TYPE MISMATCH,00,00|" + Ok, Same);
            yield return Row("o2:U,P / x2", "64, FILE TYPE MISMATCH,00,00|" + Ok, Same);
            yield return Row("o2:B / r2 / x2", Ok + "|300 " + Last(300, 5) + "|" + Ok, Same);
            yield return Row("o2:A,PRG,READ / r2 / x2", Ok + "|600 " + Last(600, 3) + "|" + Ok, Same);
            yield return Row("o2:A,X,R / r2 / x2", Ok + "|600 " + Last(600, 3) + "|" + Ok, Same);
            yield return Row("o0:B / x0", "64, FILE TYPE MISMATCH,00,00|" + Ok, Same);
            yield return Row("o0:B,S / r0 / x0", Ok + "|300 " + Last(300, 5) + "|" + Ok, Same);
            yield return Row("o0:A,W / r0 / x0", Ok + "|600 " + Last(600, 3) + "|" + Ok, Same);
            yield return Row("c:S:A / o0:* / r0 / x0", "01, FILES SCRATCHED,01,00|" + Ok + "|20 " + Last(20, 7) + "|" + Ok, "TEST DISK,T1 660: B.SEQ 2/300 AB.PRG 1/20 U.USR 1/10");
            yield return Row("c:S:A / o0:0:* / x0", "01, FILES SCRATCHED,01,00|64, FILE TYPE MISMATCH,00,00|" + Ok, "TEST DISK,T1 660: B.SEQ 2/300 AB.PRG 1/20 U.USR 1/10");

            // Writing: the file type, and what is in the way.
            yield return Row("o2:C,W / w2:HELLO / x2", Ok + "|" + Ok + "|" + Ok, "TEST DISK,T1 656: " + Files + " C.SEQ 1/5");
            yield return Row("o2:C,U,W / w2:HELLO / x2", Ok + "|" + Ok + "|" + Ok, "TEST DISK,T1 656: " + Files + " C.USR 1/5");
            yield return Row("o2:C,W,P / w2:HELLO / x2", Ok + "|" + Ok + "|" + Ok, "TEST DISK,T1 656: " + Files + " C.PRG 1/5");
            yield return Row("o1:C / w1:HELLO / x1", Ok + "|" + Ok + "|" + Ok, "TEST DISK,T1 656: " + Files + " C.PRG 1/5");
            yield return Row("o1:C,S / w1:HELLO / x1", Ok + "|" + Ok + "|" + Ok, "TEST DISK,T1 656: " + Files + " C.SEQ 1/5");
            // Closed with nothing written: one byte on the disk. (Reading it back is not in the
            // row: the 1541 and 1571 ROMs then send four bytes, 0D 00 02 0D, the built-in drive one.)
            yield return Row("o2:C,S,W / x2", Ok + "|" + Ok, "TEST DISK,T1 656: " + Files + " C.SEQ 1/1");
            yield return Row("o1: / x1", Ok + "|" + Ok, Same);
            yield return Row("o1:A* / x1", "33,SYNTAX ERROR,00,00|" + Ok, Same);
            yield return Row("o1:C* / x1", "33,SYNTAX ERROR,00,00|" + Ok, Same);
            yield return Row("o2:A,S,W / x2", "63, FILE EXISTS,00,00|" + Ok, Same);
            yield return Row("WP o1:A / x1", "63, FILE EXISTS,00,00|" + Ok, Same);
            yield return Row("WP o1:C / x1", "26, WRITE PROTECT ON,18,01|" + Ok, Same);
            yield return Row("o1:NAMELONGERTHANSIXTEEN / w1:HI / x1 / o2:NAMELONGERTHANSIXTEEN / r2 / x2", Ok + "|" + Ok + "|" + Ok + "|" + Ok + "|2 49|" + Ok, "TEST DISK,T1 656: " + Files + " NAMELONGERTHANSI.PRG 1/2");
            yield return Row("o2:C,S,W / o3:C,S,R / x3 / w2:HI / x2", Ok + "|60, WRITE FILE OPEN,00,00|" + Ok + "|" + Ok + "|" + Ok, "TEST DISK,T1 656: " + Files + " C.SEQ 1/2");

            // Replacing.
            yield return Row("o1:@0:A / w1:HELLO / x1", Ok + "|" + Ok + "|" + Ok, "TEST DISK,T1 659: A.PRG 1/5 B.SEQ 2/300 AB.PRG 1/20 U.USR 1/10");
            yield return Row("o2:@:A,W / w2:HELLO / x2", Ok + "|" + Ok + "|" + Ok, "TEST DISK,T1 659: A.PRG 1/5 B.SEQ 2/300 AB.PRG 1/20 U.USR 1/10");
            yield return Row("o2:@:NEW,S,W / w2:HELLO / x2", Ok + "|" + Ok + "|" + Ok, "TEST DISK,T1 656: " + Files + " NEW.SEQ 1/5");
            yield return Row("o2:@A,P,W / w2:HELLO / x2", Ok + "|" + Ok + "|" + Ok, "TEST DISK,T1 656: " + Files + " @A.PRG 1/5");
            yield return Row("o2:@:A,S,W / x2", "64, FILE TYPE MISMATCH,00,00|" + Ok, Same);
            yield return Row("WP o1:@0:A / x1", "26, WRITE PROTECT ON,18,01|" + Ok, Same);

            // Adding to the end.
            yield return Row("o2:A,A / w2:HELLO / x2 / o2:A / r2 / x2", Ok + "|" + Ok + "|" + Ok + "|" + Ok + "|605 4F|" + Ok, "TEST DISK,T1 657: A.PRG 3/605 B.SEQ 2/300 AB.PRG 1/20 U.USR 1/10");
            yield return Row("o2:B,S,A / w2:HELLO / x2", Ok + "|" + Ok + "|" + Ok, "TEST DISK,T1 657: A.PRG 3/600 B.SEQ 2/305 AB.PRG 1/20 U.USR 1/10");
            yield return Row("o2:A,S,A / x2", "64, FILE TYPE MISMATCH,00,00|" + Ok, Same);
            yield return Row("o2:NONE,P,A / x2", "62, FILE NOT FOUND,00,00|" + Ok, Same);
            yield return Row("WP o2:A,P,A / x2", "26, WRITE PROTECT ON,18,01|" + Ok, Same);
        }

        /// <summary>The rows for the 1581: answers of ROM 318045-02, measured on 2026-12-28.</summary>
        /// <returns>Steps and answers.</returns>
        public static IEnumerable<TestCaseData> Rows1581()
        {
            yield return Row("c:S:A", "01, FILES SCRATCHED,01,00", "TEST DISK,T1 3156: B.SEQ 2/300 AB.PRG 1/20 U.USR 1/10");
            yield return Row("WP c:S:A", "26, WRITE PROTECT ON,40,03", Same81);
            yield return Row("c:S1:A", "31,SYNTAX ERROR,00,00", Same81);
            yield return Row("ND c:S:A", "74,DRIVE NOT READY,00,00", null);
            yield return Row("c:R:X=A", Ok, "TEST DISK,T1 3153: X.PRG 3/600 B.SEQ 2/300 AB.PRG 1/20 U.USR 1/10");
            yield return Row("c:R:B=A", "63, FILE EXISTS,00,00", Same81);
            yield return Row("WP c:R:X=A", "26, WRITE PROTECT ON,40,03", Same81);
            yield return Row("c:C:N=A,B", Ok, "TEST DISK,T1 3149: " + Files + " N.PRG 4/900");
            yield return Row("WP c:C:N=A", "26, WRITE PROTECT ON,40,03", Same81);
            yield return Row("c:N:FRESH", Ok, "FRESH,T1 3160:");
            yield return Row("WP c:N:FRESH", "26, WRITE PROTECT ON,40,00", Same81);
            yield return Row("ND c:N:X", "74,DRIVE NOT READY,40,00", null);
            yield return Row("c:V", Ok, Same81);
            yield return Row("WP c:V", "26, WRITE PROTECT ON,40,01", Same81);
            yield return Row("ND c:V", "74,DRIVE NOT READY,40,00", null);
            yield return Row("ND c:I", "74,DRIVE NOT READY,40,00", null);
            yield return Row("o0:B / x0", "64, FILE TYPE MISMATCH,00,00|" + Ok, Same81);
            yield return Row("WP o1:C / x1", "26, WRITE PROTECT ON,40,03|" + Ok, Same81);
            yield return Row("o2:A,A / w2:HELLO / x2", Ok + "|" + Ok + "|" + Ok, "TEST DISK,T1 3153: A.PRG 3/605 B.SEQ 2/300 AB.PRG 1/20 U.USR 1/10");
            yield return Row("o2:C,S,W / w2:HI / x2", Ok + "|" + Ok + "|" + Ok, "TEST DISK,T1 3152: " + Files + " C.SEQ 1/2");
        }

        /// <summary>Puts the four files of the table on an empty disk.</summary>
        /// <param name="disk">The empty disk.</param>
        /// <param name="lockA">Whether A is locked.</param>
        /// <param name="bytes">The bytes of the disk, which <paramref name="disk"/> uses as they are.</param>
        public static void Fill(CbmSectorDiskImage disk, byte[] bytes, bool lockA)
        {
            Assert.That(disk.WriteFile("A", LleDriveTestRig.Pattern(600, 3)), Is.True);
            Assert.That(disk.WriteFile("B", LleDriveTestRig.Pattern(300, 5), CbmFileType.SEQ), Is.True);
            Assert.That(disk.WriteFile("AB", LleDriveTestRig.Pattern(20, 7)), Is.True);
            Assert.That(disk.WriteFile("U", LleDriveTestRig.Pattern(10, 9), CbmFileType.USR), Is.True);
            if (lockA)
            {
                // Bit 6 of the type byte of the first entry.
                int entry = disk is D81DiskImage ? D81PhysicalDisk.LogicalOffset(40, 3) : BlankCbmDisk.Offset(18, 1);
                bytes[entry + 2] |= 0x40;
            }
        }

        /// <summary>Plays the steps of a row and gives the answers with a bar between them.</summary>
        /// <param name="host">The computer's side of the bus.</param>
        /// <param name="steps">The steps, without the letters in front.</param>
        /// <returns>The answers.</returns>
        public static string Play(IDriveCommandHost host, string steps)
        {
            StringBuilder answers = new StringBuilder();
            string[] parts = steps.Split(" / ");
            for (int i = 0; i < parts.Length; i++)
            {
                string step = parts[i];
                int colon = step.IndexOf(':');
                string text = colon < 0 ? string.Empty : step.Substring(colon + 1);
                int channel = step[0] == 'c' ? 15 : step[1] - '0';
                if (i > 0)
                {
                    answers.Append('|');
                }
                if (step[0] == 'r')
                {
                    byte[] data = host.Read(channel);
                    answers.Append(data.Length).Append(' ').Append(data[data.Length - 1].ToString("X2"));
                    continue;
                }
                switch (step[0])
                {
                    case 'c':
                    case 'w':
                        host.Write(channel, Encoding.ASCII.GetBytes(text));
                        break;
                    case 'o':
                        host.Open(channel, text);
                        break;
                    case 'x':
                        host.Close(channel);
                        break;
                    default:
                        throw new ArgumentException("unknown step: " + step, nameof(steps));
                }
                answers.Append(host.Status());
            }
            return answers.ToString();
        }

        /// <summary>The disk as the last answer of a row gives it.</summary>
        /// <param name="disk">The disk.</param>
        /// <returns>Name, ID, free blocks and the files.</returns>
        public static string Describe(CbmSectorDiskImage disk)
        {
            StringBuilder text = new StringBuilder();
            text.Append(disk.DiskName).Append(',').Append(disk.DiskId).Append(' ').Append(disk.BlocksFree).Append(':');
            IReadOnlyList<CbmFileEntry> files = disk.Directory();
            for (int i = 0; i < files.Count; i++)
            {
                text.Append(' ').Append(files[i].Name).Append('.').Append(files[i].TypeName)
                    .Append(files[i].Locked ? "<" : string.Empty).Append(files[i].Closed ? string.Empty : "*")
                    .Append(' ').Append(files[i].Blocks).Append('/').Append(disk.ReadFile(files[i].Name)!.Length);
            }
            return text.ToString();
        }

        private static TestCaseData Row(string steps, string answers, string? disk)
        {
            return new TestCaseData(steps, answers, disk).SetArgDisplayNames(steps);
        }

        private static string Last(int length, int seed)
        {
            return LleDriveTestRig.Pattern(length, seed)[length - 1].ToString("X2");
        }
    }
}
