//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using RetroCore.CPU.ND500.Helpers.Body;
using RetroCore.CPU.ND500.Helpers.Headers;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500.Helpers
{

    public enum DOMFileType
    {
        Unknown = 0,
        DomainFile = 1,
        SegmentFile = 2
    }

    /// <summary>
    /// This class represents a ND-500 Domain File (:DOM)
    /// Its a header file that describes a domain/segment in ND-500/5000 systems
    /// Then its EITHER a DOM strucure or a SEG structure depending on the DomainFlags
    /// </summary>
    public class DomFile
    {
        FileHeader? _fileHeader = null;
        SEGHeader? _segHdr = null;
        SegmentBody _segBody = null;

        DOMHeader? _domHdr = null;
        DomainBody? _domBody = null;

        DOMFileType _fileType = DOMFileType.Unknown;
        public DOMFileType FileType { get { return _fileType; } }

        public FileHeader? FileHeader { get { return _fileHeader; } }
        public SEGHeader? SEGhdr { get { return _segHdr; } }

        public SegmentBody? SEGbody { get { return _segBody; } }

        public DOMHeader? DOMhdr { get { return _domHdr; } }

        public DomainBody? DOMbody { get { return _domBody; } }



        /// <summary>
        /// Constructor that initialises the DomFile from a byte array
        ///
        /// MUST ALWAYS be callled FIRST to load headers, then access DOM or SEG structures
        /// </summary>
        /// <param name="header"></param>
        /// <exception cref="ArgumentException"></exception>
        public DomFile(byte[] header)
        {
            if (header == null || header.Length != 4096)
                throw new ArgumentException("Invalid header data. Must be 4096 bytes");

            _fileHeader = new FileHeader(header);

            if (_fileHeader.Flags.HasFlag(DomainFlags.IsDomainFile))
            {
                _domHdr = new DOMHeader(header);
                _fileType = DOMFileType.DomainFile;
            }
            else
            {
                _segHdr = new SEGHeader(header);
                _fileType = DOMFileType.SegmentFile;

            }
        }


        public bool LoadBody(Stream stream)
        {
            // Now load the BODY based on file type
            if (FileType == DOMFileType.DomainFile)
            {
                // It's a DOM file
                LoadDOMBody(stream, this);
                return true;
            }
            else if (FileType == DOMFileType.SegmentFile)
            {
                // its a SEG file
                LoadSegBody(stream, this);
                return true;
            }
            else
            {
                throw new InvalidDataException("Unknown DOM file type.");
            }
        }


        /// <summary>
        /// Load segment program and data segments from disk
        /// </summary>
        /// <param name="fs"></param>
        /// <param name="seg"></param>
        /// <returns></returns>
        int LoadSegment(Stream fs, SegmentDescriptor seg)
        {
            int progSize = 0;
            int dataSize = 0;
            long fileLength = fs.Length;

            // Use HasProgram to correctly skip LINKED segments (where ProgramSZ is a LINKKEY, not size)
            if (seg.HasProgram)
            {
                // Validate segment bounds - detect garbage/unused segment descriptors
                if (seg.ProgramSZ > fileLength || seg.ProgramLB + seg.ProgramSZ > fileLength)
                {
                    // CRITICAL: This segment descriptor contains invalid data!
                    // This likely means the segment slot is unused but contains garbage.
                    // The ND-500 DOM format has 32 segment slots, but not all are used.
                    // Unused slots may contain uninitialized/garbage data.
                    Logger.Log(
                        $"[DOM LOADER] WARNING: Segment {seg.SegmentNumber} has INVALID Program descriptor!\n" +
                        $"             ProgramLB=0x{seg.ProgramLB:X8}, ProgramSZ={seg.ProgramSZ} bytes\n" +
                        $"             Required end offset: {seg.ProgramLB + seg.ProgramSZ}, File size: {fileLength}\n" +
                        $"             This segment descriptor likely contains garbage data and will be SKIPPED.\n" +
                        $"             INVESTIGATE: Check if segment {seg.SegmentNumber} should actually be used.",
                        Logger.LogLevel.Warning);
                    // Mark segment as unused so loader won't try to allocate pages for garbage
                    seg.Type = Headers.SegmentType.Unused;
                    return 0;
                }

                uint fileOffset = seg.ProgramLB;
                fs.Seek(fileOffset, SeekOrigin.Begin);

                // Read program segment
                seg.ProgramData = new byte[seg.ProgramSZ];
                progSize = fs.Read(seg.ProgramData, 0, (int)seg.ProgramSZ);

                if (progSize <= 0) return -1; // Error
            }

            // Use HasData to correctly skip LINKED segments (where DataSZ is a LINKKEY, not size)
            if (seg.HasData)
            {
                // Validate segment bounds - detect garbage/unused segment descriptors
                if (seg.DataSZ > fileLength || seg.DataLB + seg.DataSZ > fileLength)
                {
                    // CRITICAL: This segment descriptor contains invalid data!
                    Logger.Log(
                        $"[DOM LOADER] WARNING: Segment {seg.SegmentNumber} has INVALID Data descriptor!\n" +
                        $"             DataLB=0x{seg.DataLB:X8}, DataSZ={seg.DataSZ} bytes\n" +
                        $"             Required end offset: {seg.DataLB + seg.DataSZ}, File size: {fileLength}\n" +
                        $"             This segment descriptor likely contains garbage data and will be SKIPPED.\n" +
                        $"             INVESTIGATE: Check if segment {seg.SegmentNumber} should actually be used.",
                        Logger.LogLevel.Warning);
                    // Mark segment as unused so loader won't try to allocate pages for garbage
                    seg.Type = Headers.SegmentType.Unused;
                    return 0;
                }

                uint fileOffset = seg.DataLB;
                fs.Seek(fileOffset, SeekOrigin.Begin);

                // Read data segment
                seg.DataData = new byte[seg.DataSZ];
                dataSize = fs.Read(seg.DataData, 0, (int)seg.DataSZ);

                if (dataSize <= 0) return -1; // Error
            }

            return (int)(progSize + dataSize);
        }



        private bool LoadDebugInfo(Stream fs, DomFile dfile)
        {
            // Read debug info
            if (dfile.SEGhdr.common.DEB_SZ > 0)
            {
                fs.Seek(dfile.SEGhdr.common.DEB_LB, SeekOrigin.Begin);

                // TODO
                //dfile.DebugInfo = reader.ReadBytes((int)(dfile.SEGhdr.common.DEB_SZ));
            }

            return true;

        }


        private bool LoadLinkInfo(Stream fs, DomFile dfile)
        {
            // Read LINK info
            if (dfile.SEGhdr.common.LINK_SZ > 0)
            {
                fs.Seek(dfile.SEGhdr.common.LINK_LB, SeekOrigin.Begin);

                // TODO
                //dfile.DebugInfo = reader.ReadBytes((int)(dfile.SEGhdr.common.LINK_SZ));
            }

            return true;

        }

        /// <summary>
        /// Load Segment file BODY
        /// </summary>
        /// <param name="fs"></param>
        /// <param name="dfile"></param>
        /// <returns></returns>
        private bool LoadSegBody(Stream fs, DomFile dfile)
        {

            uint programStart = dfile.SEGhdr.common.LINK_LB + dfile.SEGhdr.common.LINK_SZ;
            if (programStart <= 0) return false;

            fs.Seek(programStart, SeekOrigin.Begin);
            SegmentDescriptor seg = dfile.SEGhdr.Segment;

            int totalBytes = LoadSegment(fs, seg);

            if (totalBytes < 0) return false;

            return true;
        }

        private bool LoadDOMBody(Stream fs, DomFile dfile)
        {
            int totalBytes = 0;

            uint programStart = dfile.DOMhdr.common.LINK_LB + dfile.DOMhdr.common.LINK_SZ;
            fs.Seek(programStart, SeekOrigin.Begin);

            for (int i = 0; i < dfile.DOMhdr.SegmentDescriptors.Length; i++)
            {

                var seg = dfile.DOMhdr.SegmentDescriptors[i];

                int numBytes = LoadSegment(fs, seg);
                if (numBytes < 0) return false; // ERRROR

                totalBytes += numBytes;
            }
            return true;
        }





        public string DumpInfo(bool verbose = true)
        {
            StringBuilder sb = new StringBuilder();

            if (_fileHeader is null) return "NO FILE LOADED";

            sb.AppendLine(_fileHeader?.DumpHeaderInfo(verbose));


            if (_fileHeader.Flags.HasFlag(DomainFlags.IsDomainFile))
            {
                sb.AppendLine(_domHdr?.DumpHeaderInfo(verbose));
                //sb.AppendLine(_domBody?.DumpBodyInfo(verbose));
            }
            else
            {
                sb.AppendLine(_segHdr?.DumpHeaderInfo(verbose));
                //sb.AppendLine(_segBody?.DumpBodyInfo(verbose));
            }

            return sb.ToString();
        }
    }
}
