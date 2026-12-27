using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100.Utilities.FileSystem.Common;
using RetroCore.Machines.ND100.Utilities.FileSystem.FSElement;
using System;
using System.IO;
using System.Text;

namespace RetroCore.Machines.ND100.Utilities.FileSystem
{


    public class NordFileSystem : IDisposable
    {
        //NDFSDirectory dir;
        internal Stream _fileSystemStream;
        private bool disposedValue;

        public NDFSDirectory? Dir { get; internal set; }

        public bool InitializeFromStream(Stream fs)
        {
            _fileSystemStream = fs;

            Dir = new NDFSDirectory();

            try
            {
                return Dir.Initialize(fs);
            }
            catch (Exception ex)
            {
                Logger.Dbg($"Unexpected error {ex.ToString()}");
                return false;
            }
        }

        public bool InitializeFromFile(string imageFileName)
        {
            if (!File.Exists(imageFileName))
            {
                Logger.Dbg($"Cannot open {imageFileName}");
                return false;
            }

            _fileSystemStream = new FileStream(imageFileName, FileMode.Open, FileAccess.ReadWrite);
            if (!InitializeFromStream(_fileSystemStream))
            {
                if (_fileSystemStream != null)
                {
                    _fileSystemStream.Dispose();
                    _fileSystemStream = null;
                }

                return false;
            }
            return true;
        }


        /// <summary>
        /// Open Directory, Initialize, Export file as MemoryStream
        /// </summary>
        /// <param name="imageFileName"></param>
        /// <param name="fileName"></param>
        /// <returns></returns>
        public Stream ReadNordFile(string imageFileName, string fileName)
        {
            if (!File.Exists(imageFileName))
            {
                Logger.Dbg($"Cannot open {fileName}");
                return null;
            }

            using (FileStream fs = new FileStream(imageFileName, FileMode.Open))
            {
                if (InitializeFromStream(fs))
                {

                    if (Dir.MasterBlock.ObjectFile.objectFiles.Count <= 0) return null;

                    foreach (ObjectEntry fe in Dir.MasterBlock.ObjectFile.objectFiles.Values)
                    {

                        if (fileName == fe.ObjectName)
                        {
                            return fe.GetFileBytes();
                        }
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// Read information about filesystem, and send them to Logger (ie out to console)
        /// Can ONLY be called after InitializeFromFile() or InitializeFromStream() has been called
        /// </summary>
        public string DumpContents()
        {

            StringBuilder sb = new StringBuilder();
            BlockPointer pt;
            sb.AppendLine($"Directory name            : {Dir.MasterBlock.DirectoryName}");
            if (Dir.MasterBlock.ImageSize > 0)
            {
                sb.AppendLine($"Filesystem image size     : {Numeric.Num2Str(Dir.MasterBlock.ImageSize)}pages");
            }

            pt = Dir.MasterBlock.ObjectFile.IndexPointer;
            if (pt is null)
            {
                sb.AppendLine($"Object file index pointer : INVALID");
            }
            else
            {
                sb.AppendLine($"Object file index pointer : {Numeric.Num2Str(pt.BlockID, 4, Numeric.NumericPresentation.Decimal, true)} ({pt.Type})");
            }
                

            pt = Dir.MasterBlock.UserFile.IndexPointer;
            if (pt is null)
            {
                sb.AppendLine($"User file index pointer   : INVALID");
            }
            else
            {
                sb.AppendLine($"User file index pointer   : {Numeric.Num2Str(pt.BlockID, 4, Numeric.NumericPresentation.Decimal, true)} ({pt.Type})");
            }

            pt = Dir.MasterBlock.BitFile.IndexPointer;
            if (pt is null)
            {
                sb.AppendLine($"Bit file index pointer    : INVALID");
            }
            else
            {
                sb.AppendLine($"Bit file pointer          : {Numeric.Num2Str(pt.BlockID, 4, Numeric.NumericPresentation.Decimal, true)} ({pt.Type})");
                sb.AppendLine($"No. of unreserved pages   : {Numeric.Num2Str(Dir.MasterBlock.UnreservedPages)}");
            }

            if (Dir.MasterBlock.UserFile.userEntries.Count > 0)
            {
                sb.AppendLine("");
                sb.AppendLine("Users:");
                foreach (UserEntry ue in Dir.MasterBlock.UserFile.userEntries.Values)
                {
                    sb.AppendLine($"[{ue.UserIndex:D3}] {ue.UserName.PadRight(16)}  - {ue.PagesUsed} pages used, {ue.PagesReserved} pages reserved");
                }
                sb.AppendLine("");
            }
            else
            {
                sb.AppendLine("NO USERS");
                sb.AppendLine("");
            }


            if (Dir.MasterBlock.ObjectFile.objectFiles.Count > 0)
            {
                sb.AppendLine("Files:");

                foreach (ObjectEntry fe in Dir.MasterBlock.ObjectFile.objectFiles.Values)
                {
                    string fileSize = $"{Numeric.Num2Str(fe.PagesInFile)}pages ({fe.BytesInFile} bytes)";
                    string fileName = $"({fe.UserName}){fe.ObjectName}:{fe.Type}".PadRight(40); // (16)16:4
                    sb.AppendLine($"[{fe.ObjectIndexOfThisObjectEntry:D3}] {fileName} Type: {fe.FileTypeAsText} {fileSize}");
                }

                sb.AppendLine("");
            }



            sb.AppendLine($"Directory size            : {Numeric.Num2Str(Dir.MasterBlock.DirectorySize)} pages");
            sb.AppendLine($"Bit file size             : {Numeric.Num2Str(Dir.MasterBlock.BitFile.BitBlocks)} pages");
            sb.AppendLine($"Bitfile reports used pages: {Numeric.Num2Str(Dir.MasterBlock.BitFile.CalcUsedPages())}");

            return sb.ToString();
        }

        protected virtual void Dispose(bool disposing)
        {
            if (!disposedValue)
            {
                if (disposing)
                {
                    if (_fileSystemStream != null)
                    {
                        _fileSystemStream.Close();
                        _fileSystemStream.Dispose();
                        _fileSystemStream = null;
                    }
                }

            }

            // TODO: free unmanaged resources (unmanaged objects) and override finalizer
            // TODO: set large fields to null
            disposedValue = true;
        }


        // // TODO: override finalizer only if 'Dispose(bool disposing)' has code to free unmanaged resources
        // ~NordFileSystem()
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
