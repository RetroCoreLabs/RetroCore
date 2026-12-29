//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using System;
using System.IO;
using RetroCore.CPU.ND500.Sintran.FileSystem;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500.Sintran
{
    /// <summary>
    /// SINTRAN III Monitor Call Emulation Layer for ND-500.
    /// Reference: ND-60.128.03_SINTRAN_III_Reference_Manual_February_1983
    /// </summary>
    public partial class SintranEmulation
    {
        /// <summary>
        /// DEABF - FullFileName
        /// Code 256B (octal) = 174 decimal
        ///
        /// Returns a complete file name from an abbreviated one. The directory, the user, the file
        /// name, the file type, and the version are returned.
        ///
        /// Parameters (ND-500 CALLG form - the default-file-type param 3 exists only on the ND-100
        /// form and is IGNORED on the ND-500; NC and the linker call with 2 args):
        ///   [I] AbbrevFileName (STRING): Abbreviated file name
        ///   [O] FileName (STRING): Full file name output (apostrophe-terminated)
        ///   [I] FileType (STRING, optional/ND-100 only): Default file type
        ///
        /// Return contract (carve 006-S3FS DEABF + NC-oracle tier3): on a name that resolves to an
        /// existing file, write the expanded name and return SUCCESS with W1 = 0; on an unresolved
        /// name, set the K flag and return error 46 (056B NO SUCH FILE NAME) - the exact code NC
        /// tests to decide whether to CREATE the file. A pass-through echo that always succeeds
        /// silently breaks NC's create-if-missing.
        /// </summary>
        /// <remarks>
        /// <para>Ported from nd500x external/ndmonlib mon_256B_FullFileName.c.</para>
        /// <para>
        /// The canonical name is ALWAYS fully qualified "(DIR:USER)NAME:TYPE" - DEABF "returns the
        /// directory, the user, ..." even when the caller gave an unqualified abbreviation.
        /// CONVERT-DOM-A03 asserts on this: it scans the expanded name for the "(DIR:USER)" prefix
        /// (check at 0x080025B6..D1, EASSERT at 0x080025D3) to learn where the old domain's files
        /// live, and an unqualified reply is a hard EASSERT VIOLATION. The directory level does not
        /// exist in the host mapping, so the fixed main-directory name PACK-ONE is used - the name
        /// ND's own manuals use in examples.
        /// </para>
        /// <para>
        /// The ";VERSION" is not cosmetic either: on a name with no explicit version, SINTRAN's
        /// GFILI resolver walks the file's on-disk version chain and selects the default (highest)
        /// version, and the canonical name carries that field. Host files have no version chain, so
        /// each maps to a single version whose default is 1 - exactly what GFILI's default-version
        /// walk yields. The ND Linker relies on it: `LOAD B:NRF` resolved to a version-less "B:NRF"
        /// was rejected with (-677:52) before any object open.
        /// </para>
        /// <para>
        /// K is CLEAR on success. The linker's OPEN-DOMAIN call site tests K directly
        /// (B0000A76: `if k go $0x3` -&gt; error arm), so K=1 on success made OPEN-DOMAIN report
        /// "SINTRAN (0000:00)" even though every MON call had succeeded.
        /// </para>
        /// </remarks>
        /// <param name="argCount">Number of arguments supplied by the caller.</param>
        /// <param name="argAddresses">Addresses of the caller's argument words.</param>
        /// <returns>The monitor call result.</returns>
        internal MonitorCallResult DEABF(uint argCount, uint[] argAddresses)
        {
            // ND-500 form takes 2 args (AbbrevName, FullName). The default-file-type (arg 3) is
            // ND-100-only and ignored here; require only 2 so NC's real 2-arg CALLG is not
            // rejected - demanding 3 turned every NC name-resolve into "missing parameter".
            if (argAddresses == null || argAddresses.Length < 2 || argCount < 2)
            {
                Logger.Log($"MON 256B [DEABF / FullFileName]: Missing parameters (need 2, got {argCount})", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A, line 26232.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // On ND-500 a STR argument is a [length:4][ptr:4] descriptor, which is how the ND linker
            // passes it: for `OPEN-DOMAIN "A-TEST"` arg 0 is {len=64, ptr-> "A-TEST:DOM'"}. Reading
            // it INLINE reads the descriptor's own first byte - the high byte of the length, 0x00 -
            // as a terminator and yields an EMPTY name, so DEABF returned "no such file" and the
            // linker aborted OPEN-DOMAIN with error 41B. Read the descriptor form first; fall back
            // to inline only if that yields nothing, so an inline caller still works.
            // Buffer SIZE, not character count - the C uses char[65]. See MON_50_OPEN.cs.
            string abbrevName = ReadDescriptorString(argAddresses[0], 65);
            if (string.IsNullOrEmpty(abbrevName))
            {
                // Buffer SIZE - the C uses sizeof(abbrev_name) where abbrev_name is char[65].
                abbrevName = ReadSintranString(argAddresses[0], 65);
            }

            string fileType = "";
            if (argCount >= 3 && argAddresses.Length >= 3)
            {
                fileType = ReadDescriptorString(argAddresses[2], 5);   // char[5] in the C - 4 usable
                if (string.IsNullOrEmpty(fileType))
                {
                    // Buffer SIZE - the C uses sizeof(file_type) where file_type is char[5], so 4 usable.
                    fileType = ReadSintranString(argAddresses[2], 5);
                }
            }

            uint outputAddr = argAddresses[1];

            Logger.Log($"MON 256B [DEABF]: IN: AbbrevName='{abbrevName}', FileType='{(fileType.Length > 0 ? fileType : "(none)")}'", Logger.LogLevel.Debug);

            if (string.IsNullOrEmpty(abbrevName))
            {
                Logger.Log($"MON 256B [DEABF]: unparseable name '{abbrevName}' -> NO SUCH FILE NAME", Logger.LogLevel.Debug);
                // Decimal 46 = "No such file name" (octal 56).
                _regs.I1 = 46;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Split the abbreviated name into user/name/type so it can be resolved to a host file
            // and checked for existence. If the name carries no type, fall back to the (ND-100)
            // default file type when one was supplied.
            (string parsedUser, string name, string ext) = SintranPath.Parse(abbrevName);
            if (string.IsNullOrEmpty(name))
            {
                Logger.Log($"MON 256B [DEABF]: unparseable name '{abbrevName}' -> NO SUCH FILE NAME", Logger.LogLevel.Debug);
                _regs.I1 = 46;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            string useType = !string.IsNullOrEmpty(ext) ? ext
                           : (!string.IsNullOrEmpty(fileType) ? fileType : null);

            // Resolve for lookup: own directory first, then the SINTRAN (SYSTEM) fallback for an
            // unqualified name (verified GFILI behaviour, carve 006-S3FS). The own-directory path
            // is kept when the file is found in neither, so the not-found (create) path is
            // unchanged.
            string sintranForXlate = !string.IsNullOrEmpty(parsedUser) ? $"({parsedUser}){name}" : name;
            string hostPath = SintranPath.TranslateToHost(sintranForXlate, useType, FileBaseDirectory, CurrentUser);
            bool exists = File.Exists(hostPath);

            if (!exists && string.IsNullOrEmpty(parsedUser))
            {
                string systemPath = SintranPath.TranslateToHost($"(SYSTEM){name}", useType, FileBaseDirectory, CurrentUser);
                if (File.Exists(systemPath))
                {
                    hostPath = systemPath;
                    exists = true;
                }
            }

            if (!exists)
            {
                // Unresolved name: this is the code NC keys on to create the file.
                Logger.Log($"MON 256B [DEABF]: '{abbrevName}' (host '{hostPath}') not found -> NO SUCH FILE NAME", Logger.LogLevel.Debug);
                _regs.I1 = 46;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Report the USER the lookup actually resolved to (own dir or the SYSTEM fallback),
            // derived from the host path "<root>/<USER>/<NAME>.<TYPE>".
            string owner = null;
            try
            {
                owner = Directory.GetParent(hostPath)?.Name;
            }
            catch (IOException)
            {
                owner = null;
            }
            if (string.IsNullOrEmpty(owner))
            {
                owner = !string.IsNullOrEmpty(parsedUser) ? parsedUser : CurrentUser;
                if (string.IsNullOrEmpty(owner)) owner = "SYSTEM";
            }

            string baseName = !string.IsNullOrEmpty(useType)
                ? $"(PACK-ONE:{owner}){name}:{useType}"
                : $"(PACK-ONE:{owner}){name}";

            // No version requested -> GFILI default: highest/only version (1 for host files).
            // A caller-supplied explicit version is honoured (GFILI explicit-match path).
            string fullName = baseName.IndexOf(';') >= 0 ? baseName : $"{baseName};1";

            // On ND-500 arg 1 is also a [length:4][ptr:4] descriptor, so the bytes go to the
            // descriptor's POINTER, not to the descriptor address itself. Writing to the descriptor
            // address corrupted the descriptor; the linker then read its "full name" through a
            // garbage pointer and took a page fault. Fall back to writing inline at the arg address
            // if arg 1 is not a valid descriptor (an inline caller).
            uint outLen = ReadMemory32(outputAddr);
            uint outPtr = ReadMemory32(outputAddr + 4);
            uint writeAt = (outLen != 0 && outLen <= 10000 && outPtr != 0) ? outPtr : outputAddr;

            for (int i = 0; i < fullName.Length; i++)
            {
                WriteMemory8(writeAt + (uint)i, (byte)fullName[i]);
            }
            WriteMemory8(writeAt + (uint)fullName.Length, SintranPath.StringTerminator);

            Logger.Log($"MON 256B [DEABF]: OUT: FullName='{fullName}'", Logger.LogLevel.Machine);

            // Success return value: W1/I1 = 0. The linker's generic MON trampoline copies the
            // returned I1 into the caller's result slot and treats a NONZERO value as an error
            // code, so without this I1 keeps the trampoline's leftover call-target value
            // 0xF80000AE (0xAE = 256B octal = DEABF's own routine number) and the linker
            // re-prompts the object-file field forever instead of opening the file.
            _regs.I1 = 0;
            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
