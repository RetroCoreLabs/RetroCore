//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;


namespace RetroCore.CPU.ND100.Sintran
{
    public partial class SintranLayer
    {

        /// <summary>
        /// OpenFile access code
        /// </summary>
        private static class AccessCodes
        {
            // Index == access code (0..9). Text taken from the spec snapshot.
            private static readonly string[] Descriptions =
            {
                "Sequential write.",                                                             // 0
				"Sequential read.",                                                              // 1
				"Random read or write.",                                                         // 2
				"Random read only.",                                                             // 3
				"Sequential read or write.",                                                     // 4
				"Sequential write append.",                                                      // 5
				"Random read or write common on contiguous files.",                              // 6
				"Random read common on contiguous files.",                                       // 7
				"Random read or write on contiguous files. Direct transfer for ReadFromFile, " +
                "WriteToFile and DeviceFunction in RT programs.",                                // 8
				"Random read, write append for WriteToFile."                                     // 9
			};

            /// <summary>
            /// Try to get the description for an access code.
            /// Returns true if valid (0..9); otherwise false and description is null.
            /// </summary>
            public static bool TryGetDescription(int code, out string? description)
            {
                if ((uint)code < (uint)Descriptions.Length) // unsigned bounds check
                {
                    description = Descriptions[code];
                    return true;
                }

                description = null;
                return false;
            }

            /// <summary>
            /// Get the description or throw ArgumentOutOfRangeException if invalid.
            /// </summary>
            public static string GetDescription(int code)
            {
                if (TryGetDescription(code, out var desc))
                    return desc!;

                throw new ArgumentOutOfRangeException(nameof(code),
                    $"Access code must be between 0 and {Descriptions.Length - 1}.");
            }
        }

        /// <summary>
        /// OUTBT
        /// Code 2
        /// </summary>
        /// <returns></returns>

        /// See also MBOUT and BBOUT See also related INBT M&amp;INB B8INB and BA4INW
        /// 
        /// Write one byte to a device or a tile It the device is a data link or word oriented internal device.write ane word
        ///
        /// Monitor call format:
        ///
        /// MON 50
        ///		1  File number INT I/O
        ///		2. Access code INT 
        ///		3. File name STR I
        ///		4, Default file type STR I
        /// 
        /// Input Parameters:
        ///		X = Pointer to FILENAME (string)
        ///		A = Pointer to FILETYPE (string)
        ///		T = Access code
        ///
        /// Output Parameters:
        ///		Error return: A = error number
        ///		Skip return: no error, file number in A
        /// Rules:
        ///		1 Callable from background and foreground
        ///		2 If the output buffer is full, the proagram enters the 1/0O wait state.This canhe changed by NOWT(MON 36)
        ///		3. When data is output to a mass storaqge file, the bvte pointer is incremented by one.
        internal bool OPENFILE()
        {
            return true;
        }
        internal bool OPENFILE_TRACE()
        {

            ushort FILENAME_PTR = (ushort)(_regs.generalRegisters[_regs.PIL].X);
            ushort FILETYPE_PTR = (ushort)(_regs.generalRegisters[_regs.PIL].A);  // Address of user buffer
            ushort ACCESS_CODE = (ushort)(_regs.generalRegisters[_regs.PIL].T);  // Access code




            string fname = ReadNDString(FILENAME_PTR);
            string ext = ReadNDString(FILETYPE_PTR);
            string access_description = "";
            if (!AccessCodes.TryGetDescription(ACCESS_CODE, out access_description))
            {
                access_description = $"INVALID Access code ={ACCESS_CODE}";
            }

            //string extraData = $"FILENAME_PTR=0x{FILENAME_PTR:X4} '{fname}' FILETYPE_PTR=0x{FILETYPE_PTR:X4} '{ext}' ACCESS=0x{ACCESS_CODE:X4}";
            string extraData = $"OPENFILE {fname}:{ext} ({access_description})";

            Logger.Log(extraData, Logger.LogLevel.Device);
            return true;
        }


    }
}

