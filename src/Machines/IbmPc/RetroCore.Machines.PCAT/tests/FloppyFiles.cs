//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Media.DiskFiles;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Takes files off and puts files onto a floppy image held in memory, for preparing a test
    /// disk. The FAT work is done by <see cref="DiskImageFiles"/> (package RetroCore.Media.DiskFiles,
    /// the same code as the <c>disk.*</c> commands); this class only gives it the bytes as a file.
    /// </summary>
    /// <remarks>
    /// <see cref="DiskImageFiles"/> works on an image file, so the bytes are written to a temp
    /// file, changed there, read back, and the temp file is deleted. The image the bytes came from
    /// is never written.
    /// </remarks>
    internal static class FloppyFiles
    {
        /// <summary>
        /// Deletes files from a floppy image, then writes files onto it.
        /// </summary>
        /// <param name="image">
        /// The floppy image; it is not changed.
        /// </param>
        /// <param name="delete">
        /// The files to delete, such as <c>EGA.CPI</c>. Each must be on the floppy; a missing one
        /// fails the test with <see cref="DiskImageFilesException"/>. Deleting makes room for the
        /// files that are written.
        /// </param>
        /// <param name="write">
        /// The files to write; a file already there is overwritten.
        /// </param>
        /// <returns>
        /// The changed floppy image.
        /// </returns>
        public static byte[] Change(byte[] image, string[] delete, DiskImageFileToAdd[] write)
        {
            string temp = Path.Combine(Path.GetTempPath(), "retrocore-floppy-" + Guid.NewGuid().ToString("N") + ".img");
            File.WriteAllBytes(temp, image);
            try
            {
                using (DiskImageFiles files = DiskImageFiles.Open(temp, true, null))
                {
                    for (int i = 0; i < delete.Length; i++)
                    {
                        files.DeleteFile(delete[i]);
                    }

                    for (int i = 0; i < write.Length; i++)
                    {
                        files.WriteFile(write[i].Path, write[i].Content);
                    }
                }

                // Read after the dispose: that is when the changes are written to the file.
                return File.ReadAllBytes(temp);
            }
            finally
            {
                File.Delete(temp);
            }
        }
    }
}
