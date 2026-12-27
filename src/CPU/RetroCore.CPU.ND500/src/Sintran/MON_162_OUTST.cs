//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using RetroCore.CPU.ND500.Sintran.FileSystem;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500.Sintran
{
    /// <summary>
    /// SINTRAN III Monitor Call Emulation Layer for ND-500.
    /// Reference: SINTRAN III Monitor Calls (ND-860228.2 EN)
    /// </summary>
    public partial class SintranEmulation
    {
        private const int MAX_OUTSTRING_LENGTH = 2048;

        /// <summary>0x27 (apostrophe) - the SINTRAN string terminator.</summary>
        private const byte StringTerminatorByte = 0x27;

        /// <summary>0x24 - a dollar emits itself and then a line feed (carve 41043-41052).</summary>
        private const byte DollarByte = 0x24;

        /// <summary>
        /// OUTST - OutString
        /// Code 162B (octal) = 114 decimal
        ///
        /// Writes a string of characters to a peripheral file, e.g., a terminal or a printer.
        ///
        /// Note: Cannot use for mass-storage files. Use OutputString (504B) for ND-500.
        ///
        /// Parameters:
        ///   [I] DeviceNo (INTEGER2) - Logical device number. Cannot use 1 for own terminal.
        ///       Use ExecutionInfo to get its logical device number. File numbers are illegal.
        ///   [I] TextWrite (STRING) - Character string to be output (max 2048 bytes).
        ///   [I] NoOfBytes (INTEGER2) - Number of characters to write.
        ///   [O] ReturnStatus (INTEGER2) - Return status (output).
        ///
        /// Returns:
        ///   K flag set on error, error code in W1
        /// </summary>
        internal MonitorCallResult OUTST(uint argCount, uint[] argAddresses)
        {
            // Defensive check for argument count (mon_162B_OutString.c:49-53). Without it a short
            // call took the device number and the buffer address from ADDRESS 0 and wrote from
            // there, so a caller with its arguments wrong produced output instead of an error.
            if (argCount < 2 || argAddresses == null || argAddresses.Length < 2)
            {
                Logger.Log($"MON 162B [OUTST / OutString]: Missing parameters (need 2, got {argCount})", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Read device number
            uint deviceNo = ReadMemory32(argAddresses[0]);

            // Read buffer address
            uint textAddr = argAddresses[1];

            // NoOfBytes is OPTIONAL - it only exists in the 3-argument form.
            //
            // This used to default the count to ZERO for a 2-argument call, so the call wrote
            // nothing and reported success. That is why the ND-500 LINKER produced no banner: it
            // uses the 2-argument form, made three OUTST calls, and every one of them was a
            // no-op that said "ok".
            uint limit = MAX_OUTSTRING_LENGTH;
            if (argCount > 2 && argAddresses.Length > 2)
            {
                uint n = ReadMemory32(argAddresses[2]);
                if (n < limit) limit = n;
            }

            // File numbers are illegal for this call
            if (DeviceClassification.IsMassStorageFile(deviceNo))
            {
                Logger.Log($"MON 162B [OUTST / OutString]: DeviceNo={deviceNo}, limit={limit} -> Error: File numbers not allowed", Logger.LogLevel.Warning);
                // Decimal 124 = "Illegal parameter" (octal 174). Monitor Calls.md Appendix A, line 26245.
                // A mass-storage file number given to a device-only call is an illegal parameter
                // value (not a "bad file number"): matches the C reference mon_162B_OutString.c
                // (is_mass_storage_file -> MON_ERR_ILLEGAL_PARAMETER).
                _regs.I1 = 124;

                // Write error status to output parameter
                if (argCount >= 4)
                {
                    WriteMemory32(argAddresses[3], 2);
                }

                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Where the characters actually are depends on the argument form:
            //
            //   2 arguments (the LINKER): arg1 is the address of an ND-500 STRING DESCRIPTOR
            //       {element_count @ +0, base_address @ +4}, big-endian words - the same layout
            //       SCOMP and SCOPA use. The bytes AT arg1 are the descriptor, not text.
            //   3+ arguments: arg1 is the raw character address, bounded by NoOfBytes.
            //
            // The C records the linker's own values as verification: arg1 0xB0056B34 holds
            // {count=0xC8, base=0xB0056A6C} (mon_162B_OutString.c:100-111). Reading arg1 as text in
            // that form prints the descriptor's bytes, not the message.
            uint srcAddr = textAddr;
            if (argCount == 2)
            {
                uint count = ReadMemory32(textAddr);
                uint baseAddr = ReadMemory32(textAddr + 4);
                srcAddr = baseAddr;
                if (count < limit) limit = count;

                Logger.Log($"MON 162B [OUTST]: descriptor count={count} base=0x{baseAddr:X8}", Logger.LogLevel.Debug);
            }

            // Output the string, honouring both special bytes.
            uint written = 0;
            for (uint i = 0; i < limit; i++)
            {
                byte b = ReadMemory8(srcAddr + i);

                // 0x27 (apostrophe) is the SINTRAN string terminator.
                if (b == StringTerminatorByte)
                {
                    break;
                }

                // '$' emits itself and then a line feed (carve 41043-41052).
                if (b == DollarByte)
                {
                    WriteCharToDevice(deviceNo, DollarByte);
                    WriteCharToDevice(deviceNo, 0x0A);
                    written += 2;
                    continue;
                }

                WriteCharToDevice(deviceNo, b);
                written++;
            }

            // Write success status to output parameter
            if (argCount >= 4)
            {
                WriteMemory32(argAddresses[3], 0);  // 0 = success
            }

            // Return status in W1
            _regs.I1 = 0;

            Logger.Log($"MON 162B [OUTST / OutString]: DeviceNo={deviceNo}, args={argCount} -> Wrote {written} bytes", Logger.LogLevel.Device);

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
