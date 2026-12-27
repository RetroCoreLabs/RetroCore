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
    /// Reference: ND-60.128.03_SINTRAN_III_Reference_Manual_February_1983
    /// </summary>
    public partial class SintranEmulation
    {
        /// <summary>
        /// WSEGN
        /// Code 416 (octal) = 270 decimal
        /// </summary>
        ///
        /// Function:
        /// Writes all modified pages of a segment back to the disk.
        ///
        /// Input Parameters:
        ///   segmentNumber - Logical segment number in domain. 0=retrieve from P register.
        ///   firstPage - First logical page in segment.
        ///   lastPage - Last logical page in segment.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in W1
        internal MonitorCallResult WSEGN(uint argCount, uint[] argAddresses)
        {
            if (argAddresses == null || argAddresses.Length < 1 || argCount < 1)
            {
                Logger.Log("MON 416B [WSEGN / SaveND500Segment]: missing LogSegmentNo", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Matches C MON_ERR_MISSING_PARAMETER.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            uint segmentNumber = ReadMemory32(argAddresses[0]);                          // 0 = all mapped segments.
            uint firstPage = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0;         // advisory
            uint lastPage = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0;          // advisory

            // "Write all modified pages of a segment back to disk." On RetroCore a logical
            // segment is backed by an open host file with write-through stores (same model as
            // MON 412B FSCNT), so save reduces to writing back the file(s) connected as this
            // segment - the same SegmentWriteBack + host flush that MON 43B CLOSE does.
            // FirstPage/LastPage are advisory; write-through leaves no partial dirty page to
            // bound. With no file connected there is nothing dirty to force -> still success.
            // Byte-behaviour-identical intent to nd500x mon_416B_SaveND500Segment.c.
            int flushed = 0;
            for (int fn = DeviceClassification.FileNumberMin; fn <= DeviceClassification.FileNumberMax; fn++)
            {
                OpenFileEntry e = _openFileTable.Get(fn);
                if (e == null || !e.InUse || !e.MappedAsSegment) continue;
                if (segmentNumber != 0 && e.MappedSegmentNo != segmentNumber) continue;

                if (_openFileTable.SegmentWriteBack != null)
                {
                    _openFileTable.SegmentWriteBack(e.MappedSegmentNo, e.HostPath);
                }
                try { e.HostFile?.Flush(); } catch { /* host flush best-effort */ }
                flushed++;
            }

            Logger.Log($"MON 416B [WSEGN / SaveND500Segment]: LogSegmentNo={segmentNumber}, FirstPage={firstPage}, LastPage={lastPage} -> flushed {flushed} mapped file(s) (write-through)", Logger.LogLevel.Debug);
            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
