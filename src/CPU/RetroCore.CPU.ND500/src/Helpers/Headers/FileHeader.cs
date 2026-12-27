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

namespace RetroCore.CPU.ND500.Helpers.Headers
{

    #region Enums

    /// <summary>
    /// Domain FLAGS  (8-bit field at octal 0006)		
    /// Bits 0-2: Reserved
    /// Bit 3: TrapBlock (TB) is valid
    /// Bit 4: TRUE if :DOM file
    /// Bit 5: Root-domain (Multidomain)
    /// Bit 6: SIN-III domain
    /// Bit 7: TRUE if ND-500/5000 domain/segment
    /// </summary>
    [Flags]
    public enum DomainFlags : ushort
    {
        /// <summary>
        /// Bits 0-2: Reserved
        /// </summary>
        Reserved_Bit0 = 1 << 0,
        Reserved_Bit1 = 1 << 1,
        Reserved_Bit2 = 1 << 2,

        /// <summary>
        /// Bit 3: TrapBlock (TB) is valid
        /// </summary>
        TrapBlockValid = 1 << 3,

        /// <summary>
        /// Bit 4: TRUE if :DOM file
        /// </summary>
        IsDomainFile = 1 << 4,

        /// <summary>
        /// Bit 5: Root-domain (Multidomain system)
        /// </summary>
        IsRootDomain = 1 << 5,

        /// <summary>
        /// Bit 6: SIN-III domain
        /// </summary>
        IsSintranIII = 1 << 6,

        /// <summary>
        /// Bit 7: TRUE if ND-500/5000 domain/segment
        ///        FALSE if other CPU domaim, for the time being MC68000
        /// </summary>
        IsND500 = 1 << 7
    }

    /// <summary>
    /// Domain flags (8-bit field at octal 0007)
    /// Bits 0-3: Target machine type (0=not used, 1=ND-500(0))
    /// Bit 4: Reserved
    /// Bits 5-7: Target machine (0=Norsk Data, 1=Motorola, 2=Intel)
    /// </summary>
    [Flags]
    public enum DomainMachine : ushort
    {
        None = 0,
        MachineType_Mask = 0x00EF,


        // Bits 0-3: Target machine type

        // Target Machine 0 - Norsk Data
        ND_NotUsed = TargetMachine_NorskData | 0,
        ND_ND500 = TargetMachine_NorskData | 1,

        // Target Machine 1 - Motorola	
        Motorola_68000 = TargetMachine_Motorola | 0,
        Motorola_68010 = TargetMachine_Motorola | 1,
        Motorola_68020 = TargetMachine_Motorola | 2,
        Motorola_68030 = TargetMachine_Motorola | 3,

        // Target Machine 2 - Intel
        Intel_8086 = TargetMachine_Intel | 0,
        Intel_80186 = TargetMachine_Intel | 1,
        Intel_80286 = TargetMachine_Intel | 2,
        Intel_80386 = TargetMachine_Intel | 3,


        // Bit 4: Reserved
        Reserved4 = 1 << 4,

        // Bits 5-7: Target machine (use with MachineType enum)
        TargetMachine_Mask = 0b111 << 5,
        TargetMachine_NorskData = 0 << 5,
        TargetMachine_Motorola = 1 << 5,
        TargetMachine_Intel = 2 << 5,
    }


    /// <summary>
    /// Target machine type at octal 0006 (decimal 6), byte 1
    /// </summary>
    public enum MachineType : byte
    {
        NorskData = 0,
        Motorola = 1,
        Intel = 2
    }

    #endregion

    public class FileHeader
    {
        /// <summary>
        /// Filename 
        /// </summary>
        public String DomainName { get; set; } = "";

        // Octal 0000-0003: LINKLOCK random number (32-bit)
        // Link keys in other domains should match this lock
        // 0xFFFFFFFF or 0x0000FFFF = UNIVERSAL link lock
        public uint LinkLock { get; set; }

        /// <summary>
        /// Linker version (e.g., 0x42 = version 4.2 in hex)
        /// Offset: 0004 (octal)
        /// </summary>
        public byte Version { get; set; }

        /// <summary>
        /// Linker revision number
        /// Offset: 0005 (octal)
        /// </summary>
        public byte Revision { get; set; }

        /// <summary>
        /// Domain flags 
        /// </summary>
        public DomainFlags Flags { get; set; }

        /// <summary>
        /// Domain Machine type
        /// </summary>
        public DomainMachine Machine { get; set; }

        /// <summary>
        /// Operating system:
        ///		* 0-9   ND-OS/SINTRAN
        ///		* 10-19 UNIX
        ///		* 20-29 MS-DOS
        /// </summary>
        public byte OSId { get; set; }

        /// <summary>
        /// Reserved
        /// 
        /// </summary>
        public byte reserved;

        /// <summary>
        /// Subsystem Key 6 BYTES
        /// Octal 012-017: 
        /// </summary>
        public byte[] SubsystemKey = new byte[6];




        /// <summary>
        /// Constructor that initialises the FileHeader from a byte array
        /// </summary>
        /// <param name="header"></param>
        public FileHeader(byte[] header)
        {
            if (header == null || header.Length < 16)
                throw new ArgumentException("Invalid header data. Must be minimum 16 bytes");
            LinkLock = BitConverter.ToUInt32(header, 0);
            Version = header[4];
            Revision = header[5];
            Flags = (DomainFlags)header[6];
            Machine = (DomainMachine)header[7];
            OSId = header[8];
            reserved = header[9];
            Array.Copy(header, 10, SubsystemKey, 0, 6);
        }



        /// <summary>
        /// Get target machine type from FLAGS field (bits 5-7)
        /// </summary>
        public MachineType GetTargetMachineType()
        {
            DomainMachine masked = Machine & DomainMachine.TargetMachine_Mask;
            return (MachineType)((ushort)masked >> 5);
        }

        /// <summary>
        /// Get human-readable "Target Machine" name
        /// </summary>
        public string GetMachineName()
        {
            return GetTargetMachineType() switch
            {
                MachineType.NorskData => "Norsk Data",
                MachineType.Motorola => "Motorola",
                MachineType.Intel => "Intel",
                _ => $"Unknown ({(byte)GetTargetMachineType()})"
            };
        }

        /// <summary>
        /// Get human-readable "Target Machine type""
        /// </summary>
        public string GetMachineType()
        {
            DomainMachine masked = Machine & DomainMachine.MachineType_Mask;

            return masked.ToString();
        }


        /// <summary>
        /// Get formatted version.revision string 
        /// </summary>
        public string GetVersionString()
        {
            return $"{Version}.{Revision}";
        }

        /// <summary>
        /// Get human-readable OS type from OSId field
        /// Range 0-9: ND-OS (SINTRAN-III)
        /// Range 10-19: UNIX
        /// Range 20-29: MS-DOS
        /// </summary>
        public string GetOSTypeName()
        {
            return OSId switch
            {
                >= 0 and <= 9 => $"ND-OS (SINTRAN-III) [{OSId}]",
                >= 10 and <= 19 => $"UNIX [{OSId}]",
                >= 20 and <= 29 => $"MS-DOS [{OSId}]",
                _ => $"Unknown OS [{OSId}]"
            };
        }

        public string GetSubSystemKey()
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < 6; i++)
            {
                sb.Append($"{SubsystemKey[i]:X2} ");
            }
            return sb.ToString();
        }

        public string DumpHeaderInfo(bool verbose = true)
        {
            StringBuilder sb = new StringBuilder();
            // Dump header information
            sb.AppendLine("═══════════════════════════════════════════════════════");
            sb.AppendLine($"File HEADER: {DomainName}");
            sb.AppendLine("═══════════════════════════════════════════════════════");

            sb.AppendLine($"LinkLock        : 0x{LinkLock:X8}");
            sb.AppendLine($"Version         : {GetVersionString()}");

            sb.AppendLine($"FLAGS           : 0x{(byte)Flags:X2} [{Flags}]");
            sb.AppendLine($"MACHINE         : 0x{(byte)Machine:X2} [{Machine}]");


            sb.AppendLine($"Machine         : {GetMachineName()}");
            sb.AppendLine($"OS:             : {GetOSTypeName()}");
            sb.AppendLine($"Subsystem key   : {GetSubSystemKey()}");
            sb.AppendLine("");

            return sb.ToString();
        }
    }
}
