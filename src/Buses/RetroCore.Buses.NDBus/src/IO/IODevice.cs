//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus.IO
{

    /// <summary>
    /// Class that keeps information on IO devices like floppy, HD and papertape
    /// Used for reading and writing to device
    /// </summary>
    public class IODevice : IDisposable
    {
        const int DEFAULT_MAX_CACHESIZE = 15 * 1024 * 1024; // 15 MB

        public string? FileName;
        MemoryStream? memoryStream;
        FileStream? fileStream;
        bool cacheFileInMem = false;
        public bool read_only = false;
        int MaxCachingSize;
        Endian Endian;
        public long FileLength;
        private bool disposedValue;

        public IODevice(Endian endian, int maxCachingSize = DEFAULT_MAX_CACHESIZE)
        {
            MaxCachingSize = maxCachingSize;
            Endian = endian;
        }


        /// <summary>
        /// Attach a file (or a data object) to the driver
        /// </summary>
        /// <param name="fname"></param>
        /// <param name="cache"></param>
        /// <param name="readOnly"></param>
        /// <param name="data"></param>
        /// <returns></returns>
        public bool AttachFile(string fname, bool cache = true, bool readOnly = true, byte[]? data = null)
        {
            FileName = fname.Trim();

            // If file is to be downloaded, cache it in memory
            ////if (fname.StartsWith("http"))
            //if (true)
            //{
            //	var ms = DownloadFile(fname);
            //	if (ms == null) return false;

            //	memoryStream = ms;
            //	fileStream = null;
            //	cacheFileInMem = true;
            //	read_only = readOnly;

            //	FileLength = ms.Length;

            //	// Make ready the streams
            //	Seek(0);

            //	return true;
            //}

            if (data != null)
            {
                memoryStream = new MemoryStream();
                memoryStream.Write(data, 0, data.Length);

                fileStream = null;
                cacheFileInMem = true;
                read_only = readOnly;
                FileLength = memoryStream.Length;

                // Make ready the streams
                Seek(0);

                return true;
            }


            var fi = new FileInfo(FileName);
            if (!fi.Exists)
            {
                FileName = null;
                return false;
            }

            if (fi.Length == 0)
            {
                FileName = null;
                return false;
            }



            memoryStream = null;
            fileStream = null;
            cacheFileInMem = cache;
            read_only = readOnly;

            FileLength = fi.Length;

            if (fi.Length > MaxCachingSize) // Don't cache in memory if file is to large (for memory optimilization vs speed)
            {
                cacheFileInMem = false; ;
            }

            // Make ready the streams
            Seek(0);
            return true;
        }
        internal void CacheFile()
        {
            if (FileName == null) return;
            if (!cacheFileInMem) return;
            // Create a memorystream, and copy all data from disk into memory. This stream is now writable at the end also
            memoryStream = new MemoryStream();
            memoryStream.Write(File.ReadAllBytes(FileName));
        }


        internal void CloseDiskStream()
        {
            if (fileStream != null)
            {
                fileStream.Close();
                fileStream.Dispose();
                fileStream = null;
            }
        }

        internal void CloseMemoryStream()
        {
            if (memoryStream != null)
            {
                memoryStream.Close();
                memoryStream.Dispose();
                memoryStream = null;
            }

        }
        internal void Deattach()
        {
            CloseDiskStream();
            CloseMemoryStream();
            FileName = null;
            cacheFileInMem = false;
        }


        Stream GetActiveStream()
        {
            if (cacheFileInMem)
                return memoryStream;

            return fileStream;

        }

        /// <summary>
        /// Seek the file
        /// </summary>
        /// <param name="file_pos">File position</param>
        /// <param name="extend_file">if TRUE exend the file to the file_pos</param>
        /// <returns></returns>
        internal long Seek(long file_pos, bool extend_file = false)
        {
            try
            {

                if (FileName == null) return -1;

                if (cacheFileInMem)
                {
                    if (memoryStream == null)
                    {
                        CacheFile();
                    }

                    if (memoryStream.Length < file_pos)
                    {
                        if (extend_file)
                        {
                            memoryStream.SetLength(file_pos);
                        }
                        else
                        {
                            return -1;
                        }
                    }
                    return memoryStream.Seek(file_pos, SeekOrigin.Begin);
                }
                else
                {
                    if (fileStream == null)
                    {
                        fileStream = File.Open(FileName, FileMode.Open, FileAccess.ReadWrite);
                    }
                    if (fileStream == null) return -1;

                    if (fileStream.Length < file_pos)
                    {
                        if (extend_file)
                        {
                            fileStream.SetLength(file_pos);
                        }
                        else
                        {
                            return -1;
                        }
                    }

                    return fileStream.Seek(file_pos, SeekOrigin.Begin);
                }
            }
            catch (Exception ex)
            {
                if (Logger.IsLogEnabled(Logger.LogLevel.Device))
                    Logger.Log($"IODevice: {ex.ToString()}", Logger.LogLevel.Device);
                return -1;
            }

        }

        internal int ReadByte()
        {
            Stream s = GetActiveStream();
            if (s == null) return -1;
            return s.ReadByte();
        }


        /// <summary>
        /// Read a block of bytes.
        ///
        /// Seek need to be run before this!!
        /// </summary>
        /// <param name="blockSize">The number of bytes to read into the block</param>
        /// <returns>Returns a byte array if read was successull, if not NULL/returns>
        internal byte[]? ReadBlock(int blockSize)
        {
            try
            {

                Stream s = GetActiveStream();
                if (s == null) return null;
                byte[] buffer = new byte[blockSize];

                int readSize = s.Read(buffer, 0, blockSize);
                if (readSize != blockSize) return null;
                return buffer;

            }
            catch (Exception ex)
            {
                Logger.Log($"Exception in IODevices.WriteBlock: {ex.Message}", Logger.LogLevel.Error);
                return null;
            }
        }


        /// <summary>
        /// Write a block of bytes.
        /// 
        /// Seek need to be run before this!!
        /// </summary>
        /// <param name="block">The data to write</param>
        /// <returns></returns>
        internal bool WriteBlock(byte[] block)
        {
            try
            {
                Stream s = GetActiveStream();
                if (s == null) return false;

                s.Write(block, 0, block.Length);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Log($"Exception in IODevices.WriteBlock: {ex.Message}", Logger.LogLevel.Error);
                return false;
            }

        }




        internal int ReadWord()
        {
            Stream? s = GetActiveStream();
            if (s is null) return -1;

            try
            {
                int lo = s.ReadByte();
                if (lo < 0) return -1;
                int hi = s.ReadByte();
                if (hi < 0) return -1;

                if (Endian == Endian.LittleEndian)
                {
                    return (((hi & 0xFF) << 8) | (lo & 0xFF));
                }
                else
                {
                    // Big endian
                    return (((lo & 0xFF) << 8) | (hi & 0xFF));
                }


            }
            catch (Exception)
            {
                return -1;
            }
        }

        internal bool WriteByte(byte data)
        {
            if (read_only) return false;
            try
            {
                GetActiveStream().WriteByte(data);
            }
            catch (Exception)
            {

                return false;
            }
            return true;
        }



        internal bool WriteWord(ushort data)
        {
            if (read_only) return false;

            //			if (!cacheFileInMem) return false; // Not yet!!
            // TODO: Open a temporary copy and copy data to it

            Stream s = GetActiveStream();
            try
            {
                if (Endian == Endian.LittleEndian)
                {
                    s.WriteByte((byte)(data & 0xFF));
                    s.WriteByte((byte)((data >> 8) & 0xFF));
                }
                else
                {
                    s.WriteByte((byte)((data >> 8) & 0xFF));
                    s.WriteByte((byte)(data & 0xFF));
                }
                return true;
            }
            catch (Exception)
            {

                return false;
            }
        }

        protected virtual void Dispose(bool disposing)
        {
            if (!disposedValue)
            {
                if (disposing)
                {
                    Deattach();
                }
                disposedValue = true;
            }
        }

        // // TODO: override finalizer only if 'Dispose(bool disposing)' has code to free unmanaged resources
        // ~IODevice()
        // {
        //     // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
        //     Dispose(disposing: false);
        // }

        public void Dispose()
        {
            // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }
    }
}
