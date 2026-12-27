//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using RetroCore.CPU.ND500.Helpers.Body;

namespace RetroCore.CPU.ND500.Helpers
{
    public static class DOMLoaders
    {

        public static DomFile? LoadDomFile(string filePath)
        {
            if (!File.Exists(filePath))
                throw new FileNotFoundException($"DOM file not found: {filePath}");

            DomFile? df;

            using (FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.Read))
            {

                df = LoadDomFile(fs);
                if ((df is not null) && (df.FileHeader is not null))
                {
                    df.FileHeader.DomainName = Path.GetFileNameWithoutExtension(filePath).ToUpper();
                }
            }

            return df;
        }

        // 

        internal static DomFile? LoadDomFile(Stream fs)
        {
            DomFile dfile;

            fs.Seek(0, SeekOrigin.Begin);

            using (BinaryReader reader = new BinaryReader(fs))
            {
                // Detect file type: DOM or SEG
                byte[] headerBytes = reader.ReadBytes(4096);  // HEADER_SIZE


                // Load and initialize all HEADER info
                dfile = new DomFile(headerBytes);

                if (dfile is null) return null;


                dfile.LoadBody(fs);

            }

            return dfile;
        }







    }
}
