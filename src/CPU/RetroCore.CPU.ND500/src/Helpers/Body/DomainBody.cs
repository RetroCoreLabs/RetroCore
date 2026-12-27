//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;


/*
 * 
The displacements and sizes shown below are the _defaults_.
Any of these sizes can be set to a different value through the SET-AREA-SIZE or SET-SEGMENT-SIZE commands in the ND Linker's service program.
Then the displacements within the file will change accordingly. See also the COMPRESS command in the Linker's service program.


| Address    | Domain File                              | 
|------------|------------------------------------------|
| 00000000   | DOMAIN HEADER (2 pages)                  | 
| 00001000   |                                          | 
| 00002000   | DEBUG INFO (2MB)                         | 
| 01002000   | LINK INFO (2MB)                          | 
| 02002000   | PROGRAM 1.slave segment (2MB)            | 
| 03002000   | DATA 1.slave segment (32MB)              | 
| 23002000   | PROGRAM 2.slave segment (2MB)            | 
| 24002000   | DATA 2.slave segment (32MB)              | 
| 44002000   | PROGRAM 3.slave segment (2MB)            | 
| 45002000   | DATA 3.slave segment                     | 
| EOF        |                                          | 

*/


namespace RetroCore.CPU.ND500.Helpers.Body
{
    public class DomainBody
    {
        internal string? DumpBodyInfo(bool verbose = true)
        {
            StringBuilder sb = new StringBuilder();

            sb.AppendLine("═══════════════════════════════════════════════════════");
            sb.AppendLine($"DOMAIN BODY: ");
            sb.AppendLine("═══════════════════════════════════════════════════════");

            sb.AppendLine("DUMP DomainBody NOT IMPLEMENTED");

            return sb.ToString();
        }
    }
}
