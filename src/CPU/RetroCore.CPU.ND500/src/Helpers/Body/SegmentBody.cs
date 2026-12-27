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
 
The displacements and sizes shown below are the _defaults_.
Any of these sizes can be set to a different value through the SET-AREA-SIZE or SET-SEGMENT-SIZE commands in the ND Linker's service program.
Then the displacements within the file will change accordingly. See also the COMPRESS command in the Linker's service program.


  | Address    | Segment File             |
  |------------|--------------------------|
  | 00000000   | SEGMENT HEADER (2 pages) |
  |            |                          |
  | 00001000   |                          |
  |            |                          |
  | 00002000   | DEBUG INFO (4MB)         |
  |            |                          |
  | 02002000   | LINK INFO (4MB)          |
  |            |                          |
  | 04002000   | PROGRAM (4MB)            |
  |            |                          |
  | 06002000   | DATA                     |
  |            |                          |
  | EOF        |                          |

*/


namespace RetroCore.CPU.ND500.Helpers.Body
{
    public class SegmentBody
    {
        internal string? DumpBodyInfo(bool verbose = true)
        {
            StringBuilder sb = new StringBuilder();

            sb.AppendLine("═══════════════════════════════════════════════════════");
            sb.AppendLine($"SEG BODY: ");
            sb.AppendLine("═══════════════════════════════════════════════════════");

            sb.AppendLine("DUMP SegmentBody NOT IMPLEMENTED");

            return sb.ToString();
        }
    }
}
