//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Outcome of servicing one BDIO request.
    /// </summary>
    public enum BdioResult
    {
        /// <summary>
        /// Transfer completed; DSSTS was written (0,0) = OK.
        /// </summary>
        Ok = 0,

        /// <summary>
        /// The MPM window is not attached yet.
        /// </summary>
        NotConfigured,

        /// <summary>
        /// The resolved memory range does not fit inside the MPM window (or the
        /// page count was zero / implausibly large).
        /// </summary>
        MemoryOutOfWindow,

        /// <summary>
        /// The DSCMD function is not one this engine services.
        /// </summary>
        UnsupportedFunction,

        /// <summary>
        /// The backing store read/write failed.
        /// </summary>
        DiskError
    }

    /// <summary>
    /// Executes one decoded BDIO request: moves pages between the backing disk
    /// image and the shared MPM window, then writes the REBDIO completion status.
    /// </summary>
    /// <remarks>
    /// Composes the shared <see cref="MpmWindow"/> (memory side) and the existing
    /// <see cref="BlockReadDelegate"/> /
    /// <see cref="BlockWriteDelegate"/> storage contract
    /// (disk side) that the Hawk/Winchester/SCSI ND-100 controllers already use -
    /// no new block abstraction is introduced.
    ///
    /// Address model, both axes byte-verified (NDInsight
    /// domino-nucleus-io/QUDF-ABPA2-PRODUCER-CARVE-2026-07-23.md +
    /// BDIO-ADDRESS-MODEL-FINDINGS-2026-07-23.md):
    ///  - memory: DMYAD is window-relative once bit 31 is stripped (ADRZERO
    ///    cancels), so mpmByte = mpm.Start + (DMYAD and 0x7FFFFFFF).
    ///  - disk: DSTBL is a LOGICAL 2KB-page index copied verbatim (no scaling),
    ///    so disk byte offset = DSTBL * 2048, transfer length = DNRPG * 2048.
    ///
    /// The completion contract (DSSTS = (0,0) on success) is byte-verified from
    /// REBDIO (BDIO-DOMINO-DRIVER-CARVE.md). Error-status VALUES the real DIOC
    /// writes on failure are NOT carved yet, so on failure this engine returns a
    /// result code and does NOT fabricate a SINTRAN status word - the SINTRAN-mode
    /// error path is future work (SCSI plan S5).
    ///
    /// This engine is transport-agnostic: it never touches the octobus. The
    /// station calls <see cref="Service"/> on its kick-1 doorbell and, on
    /// <see cref="BdioResult.Ok"/>, sends the completion kick back to station 1.
    /// </remarks>
    public sealed class BdioEngine
    {
        // Memory side (window) and disk side (existing storage delegates).
        private readonly MpmWindow _mpm;
        private readonly BlockReadDelegate _blockRead;
        private readonly BlockWriteDelegate _blockWrite;
        private readonly string _controllerId;
        private readonly int _unit;

        /// <summary>
        /// Bytes per ND page / DOMINO block: 1024 words = 2048 bytes. [V]
        /// </summary>
        public const int PageBytes = 2048;

        /// <summary>
        /// Create a BDIO engine bound to one MPM window and one backing device.
        /// </summary>
        /// <param name="mpm">
        /// The shared MPM window the record and the memory buffer live in.
        /// </param>
        /// <param name="controllerId">
        /// Controller id passed to the storage delegates.
        /// </param>
        /// <param name="unit">
        /// Device unit number passed to the storage delegates.
        /// </param>
        /// <param name="blockRead">
        /// Backing-store block read (disk to buffer).
        /// </param>
        /// <param name="blockWrite">
        /// Backing-store block write (buffer to disk).
        /// </param>
        public BdioEngine(
            MpmWindow mpm,
            string controllerId,
            int unit,
            BlockReadDelegate blockRead,
            BlockWriteDelegate blockWrite)
        {
            _mpm = mpm;
            _controllerId = controllerId;
            _unit = unit;
            _blockRead = blockRead;
            _blockWrite = blockWrite;
        }

        /// <summary>
        /// Service one BDIO request whose record starts (at DSVER) at
        /// <paramref name="recordByteBase"/> in the MPM window.
        /// </summary>
        /// <param name="recordByteBase">
        /// Window byte address of the record's word 0 (DSVER).
        /// </param>
        /// <returns>
        /// The outcome; DSSTS is written (0,0) only on <see cref="BdioResult.Ok"/>.
        /// </returns>
        public BdioResult Service(uint recordByteBase)
        {
            if (!_mpm.IsConfigured)
                return BdioResult.NotConfigured;

            // Pull the verified header words out of MPM and decode.
            Span<ushort> words = stackalloc ushort[BdioRecord.MinWords];
            _mpm.ReadWords(recordByteBase, words);
            BdioRecord record = BdioRecord.Decode(words);

            // Memory side: strip bit 31 -> window-relative byte offset (ADRZERO
            // cancels), then anchor at the window base.
            uint memByte = _mpm.Start + (record.MemoryByteAddress & 0x7FFFFFFF);

            // Disk side: DSTBL is a 2KB-page index (verbatim, no scaling).
            long transferLong = (long)record.PageCount * PageBytes;
            long diskPos = (long)record.DiskBlockAddress * PageBytes;

            // Reject a zero, oversized, or out-of-window transfer before touching
            // storage (the station has no DMA fallback - out-of-window is fatal).
            if (record.PageCount == 0 || transferLong > int.MaxValue
                || !_mpm.ContainsRange(memByte, (uint)transferLong))
            {
                Log($"BDIO {record.Function}: memory range 0x{memByte:X8}+0x{transferLong:X} rejected (out of window / zero / oversize)");
                return BdioResult.MemoryOutOfWindow;
            }
            int transfer = (int)transferLong;

            try
            {
                switch (record.Function)
                {
                    case BdioFunction.Read:
                    {
                        // Media -> DOMINO memory: read the pages and DMA into MPM.
                        byte[] fromDisk = _blockRead(_controllerId, _unit, diskPos, transfer);
                        if (fromDisk == null)
                            return BdioResult.DiskError;
                        int n = fromDisk.Length < transfer ? fromDisk.Length : transfer;
                        _mpm.WriteBytes(memByte, fromDisk.AsSpan(0, n));
                        break;
                    }

                    case BdioFunction.Write:
                    {
                        // DOMINO memory -> media: DMA the pages out of MPM and write.
                        byte[] toDisk = new byte[transfer];
                        _mpm.ReadBytes(memByte, toDisk);
                        _blockWrite(_controllerId, _unit, diskPos, toDisk);
                        break;
                    }

                    default:
                        // Compare (213B) and any other code: the DSSTS mismatch
                        // status the DIOC returns is not carved yet - do not guess.
                        Log($"BDIO function {Numeric.Num2Str((ushort)record.Function)} not serviced (S3 handles read/write only)");
                        return BdioResult.UnsupportedFunction;
                }
            }
            catch (Exception ex)
            {
                Log($"BDIO {record.Function} backing-store failure: {ex.Message}");
                return BdioResult.DiskError;
            }

            WriteCompletionOk(recordByteBase);
            return BdioResult.Ok;
        }

        // Write the byte-verified success completion: DSSTS = (0,0) [V REBDIO].
        private void WriteCompletionOk(uint recordByteBase)
            => _mpm.WriteDouble(recordByteBase + (uint)(BdioRecord.WordDsSts * 2), 0);

        private void Log(string message)
        {
            Logger.Log($"BdioEngine[{_controllerId}:{_unit}]: {message}", Logger.LogLevel.Device);
        }
    }
}
