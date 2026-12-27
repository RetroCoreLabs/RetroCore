//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// MMU Configuration System for ND-500
    /// Provides command-line and programmatic configuration of MMU/Domain features
    /// Reference: ND500_MMU_DOMAIN_MASTER_REFERENCE.md Section 8
    /// </summary>
    public class MMUConfiguration
    {
        #region Configuration Properties

        /// <summary>
        /// Enable or disable MMU virtual memory translation
        /// Default: true (MMU enabled)
        /// </summary>
        public bool MMUEnabled { get; set; } = true;

        /// <summary>
        /// MMU indexing mode for PST entries
        /// 0 = PS_AZI (Address Zero Indexed)
        /// 1 = PS_ASI (Address Segment Indexed)
        /// 2 = PS_ADI (Address Direct Indexed)
        /// Default: 0 (PS_AZI - most common)
        /// </summary>
        public byte DefaultIndexMode { get; set; } = 0; // PS_AZI

        /// <summary>
        /// Physical Segment Table (PST) base address
        /// Default: 0x20000 (128KB offset)
        /// Must be page-aligned (multiple of 4096)
        /// </summary>
        public uint PSTBaseAddress { get; set; } = 0x20000;

        /// <summary>
        /// Domain Information Table (DIT) base address
        /// Contains PCBs for all 256 domains
        /// Default: 0x10000 (64KB offset)
        /// Must be page-aligned (multiple of 4096)
        /// </summary>
        public uint DITBaseAddress { get; set; } = 0x10000;

        /// <summary>
        /// Initial domain number to start execution in
        /// Range: 0-255
        /// Default: 0 (system domain)
        /// </summary>
        public byte InitialDomain { get; set; } = 0;

        /// <summary>
        /// _private offset for ND-100/ND-500 shared memory
        /// ND-100 word address 0 maps to this byte address
        /// Default: 0x40000 (256KB offset)
        /// </summary>
        public uint PrivateOffset { get; set; } = 0x40000;

        /// <summary>
        /// Enable domain change logging
        /// Default: false
        /// </summary>
        public bool LogDomainChanges { get; set; } = false;

        /// <summary>
        /// Enable MMU translation logging (verbose)
        /// Default: false
        /// WARNING: Generates massive log output
        /// </summary>
        public bool LogMMUTranslations { get; set; } = false;

        /// <summary>
        /// Enable indirect segment call logging
        /// Default: false
        /// </summary>
        public bool LogIndirectCalls { get; set; } = false;

        /// <summary>
        /// Enable PCB access logging
        /// Default: false
        /// </summary>
        public bool LogPCBAccess { get; set; } = false;

        /// <summary>
        /// Total physical memory size in bytes
        /// Default: 16MB (0x1000000)
        /// </summary>
        public uint PhysicalMemorySize { get; set; } = 0x1000000; // 16MB

        /// <summary>
        /// Number of PST entries to allocate
        /// Default: 4096 (covers typical system configurations)
        /// </summary>
        public int PSTEntryCount { get; set; } = 4096;

        /// <summary>
        /// Segment map entries: domain -> segment -> PSN mappings
        /// Format: "domain:segment=psn"
        /// Example: "0:1=100" maps domain 0, segment 1 to PSN 100
        /// </summary>
        public List<SegmentMapping> SegmentMappings { get; set; } = new List<SegmentMapping>();

        /// <summary>
        /// Indirect segment map entries: source -> target domain/segment
        /// Format: "srcDomain:srcSeg->dstDomain:dstSeg"
        /// Example: "0:10->1:0" creates indirect call from domain 0 seg 10 to domain 1 seg 0
        /// </summary>
        public List<IndirectMapping> IndirectMappings { get; set; } = new List<IndirectMapping>();

        #endregion

        #region Nested Types

        /// <summary>
        /// Segment mapping configuration entry
        /// Maps a domain's segment to a physical segment number
        /// </summary>
        public class SegmentMapping
        {
            public byte Domain { get; set; }
            public byte Segment { get; set; }
            public ushort PSN { get; set; }
            public bool Writable { get; set; }
            public bool UserAccessible { get; set; }
            public bool Shared { get; set; }
            public byte IndexMode { get; set; }

            public override string ToString()
            {
                string flags = "";
                if (Writable) flags += "W";
                if (UserAccessible) flags += "U";
                if (Shared) flags += "S";
                return $"D{Domain}:S{Segment}->PSN{PSN} [{flags}] mode={IndexMode}";
            }
        }

        /// <summary>
        /// Indirect segment mapping configuration entry
        /// Creates cross-domain call capability
        /// </summary>
        public class IndirectMapping
        {
            public byte SourceDomain { get; set; }
            public byte SourceSegment { get; set; }
            public byte TargetDomain { get; set; }
            public byte TargetSegment { get; set; }
            public bool IsOtherMachine { get; set; }

            public override string ToString()
            {
                string omc = IsOtherMachine ? " [OMC]" : "";
                return $"D{SourceDomain}:S{SourceSegment}->D{TargetDomain}:S{TargetSegment}{omc}";
            }
        }

        #endregion

        #region Command-Line Parsing

        /// <summary>
        /// Parse command-line arguments and configure MMU settings
        /// Returns true if configuration was successfully parsed
        /// </summary>
        public bool ParseCommandLine(string[] args)
        {
            try
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string arg = args[i].ToLower();

                    switch (arg)
                    {
                        case "--mmu-enabled":
                        case "-mmu":
                            MMUEnabled = ParseBoolArg(args, ref i);
                            break;

                        case "--mmu-index-mode":
                        case "-idx":
                            DefaultIndexMode = ParseByteArg(args, ref i, 0, 2);
                            break;

                        case "--pst-address":
                        case "-pst":
                            PSTBaseAddress = ParseUIntArg(args, ref i);
                            ValidatePageAlignment(PSTBaseAddress, "PST base address");
                            break;

                        case "--ditbase":
                        case "-dit":
                            DITBaseAddress = ParseUIntArg(args, ref i);
                            ValidatePageAlignment(DITBaseAddress, "DIT base address");
                            break;

                        case "--initial-domain":
                        case "-dom":
                            InitialDomain = ParseByteArg(args, ref i, 0, 255);
                            break;

                        case "--private-offset":
                        case "-private":
                            PrivateOffset = ParseUIntArg(args, ref i);
                            break;

                        case "--log-domains":
                            LogDomainChanges = true;
                            break;

                        case "--log-mmu":
                            LogMMUTranslations = true;
                            Logger.Log("WARNING: MMU translation logging enabled - expect massive log output", Logger.LogLevel.Warning);
                            break;

                        case "--log-indirect":
                            LogIndirectCalls = true;
                            break;

                        case "--log-pcb":
                            LogPCBAccess = true;
                            break;

                        case "--physical-memory":
                        case "-mem":
                            PhysicalMemorySize = ParseMemorySizeArg(args, ref i);
                            break;

                        case "--pst-entries":
                            PSTEntryCount = (int)ParseUIntArg(args, ref i);
                            break;

                        case "--segment-map":
                        case "-seg":
                            ParseSegmentMapping(args, ref i);
                            break;

                        case "--indirect-map":
                        case "-ind":
                            ParseIndirectMapping(args, ref i);
                            break;

                        case "--mmu-help":
                            PrintMMUHelp();
                            return false;

                        default:
                            // Ignore unknown arguments (may be for other systems)
                            break;
                    }
                }

                return true;
            }
            catch (Exception ex)
            {
                Logger.Log($"MMU configuration error: {ex.Message}", Logger.LogLevel.Error);
                return false;
            }
        }

        #endregion

        #region Argument Parsing Helpers

        private bool ParseBoolArg(string[] args, ref int index)
        {
            if (index + 1 >= args.Length)
                return true; // Flag without value means true

            string value = args[index + 1].ToLower();
            if (value == "true" || value == "1" || value == "yes" || value == "on")
            {
                index++;
                return true;
            }
            else if (value == "false" || value == "0" || value == "no" || value == "off")
            {
                index++;
                return false;
            }

            return true; // Default to true for flags
        }

        private byte ParseByteArg(string[] args, ref int index, byte min, byte max)
        {
            if (index + 1 >= args.Length)
                throw new ArgumentException($"Missing value for {args[index]}");

            index++;
            uint value = (uint)Numeric.ParseIntValue(args[index]);

            if (value < min || value > max)
                throw new ArgumentException($"Value {value} out of range [{min}-{max}] for {args[index - 1]}");

            return (byte)value;
        }

        private uint ParseUIntArg(string[] args, ref int index)
        {
            if (index + 1 >= args.Length)
                throw new ArgumentException($"Missing value for {args[index]}");

            index++;
            return (uint)Numeric.ParseIntValue(args[index]);
        }

        private uint ParseMemorySizeArg(string[] args, ref int index)
        {
            if (index + 1 >= args.Length)
                throw new ArgumentException($"Missing value for {args[index]}");

            index++;
            string value = args[index].ToUpper();

            // Handle suffixes: K, M, G for KB, MB, GB
            uint multiplier = 1;
            if (value.EndsWith("G"))
            {
                multiplier = 1024 * 1024 * 1024;
                value = value.Substring(0, value.Length - 1);
            }
            else if (value.EndsWith("M"))
            {
                multiplier = 1024 * 1024;
                value = value.Substring(0, value.Length - 1);
            }
            else if (value.EndsWith("K"))
            {
                multiplier = 1024;
                value = value.Substring(0, value.Length - 1);
            }

            // Use decimal parsing for memory size (more natural for users)
            uint size = uint.Parse(value);
            return size * multiplier;
        }

        private void ParseSegmentMapping(string[] args, ref int index)
        {
            if (index + 1 >= args.Length)
                throw new ArgumentException($"Missing value for {args[index]}");

            index++;
            string mapping = args[index];

            // Format: "domain:segment=psn[,flags][,mode]"
            // Example: "0:1=100,WU,0" -> domain 0, segment 1, PSN 100, writable+user, PS_AZI
            // Example: "1:5=200" -> domain 1, segment 5, PSN 200, default flags

            string[] parts = mapping.Split('=');
            if (parts.Length != 2)
                throw new ArgumentException($"Invalid segment mapping format: {mapping}");

            // Parse domain:segment
            string[] domSeg = parts[0].Split(':');
            if (domSeg.Length != 2)
                throw new ArgumentException($"Invalid domain:segment format: {parts[0]}");

            // Use decimal parsing for domain/segment/PSN (more natural for users)
            byte domain = byte.Parse(domSeg[0]);
            byte segment = byte.Parse(domSeg[1]);

            // Parse psn[,flags][,mode]
            string[] psnParts = parts[1].Split(',');
            ushort psn = ushort.Parse(psnParts[0]);

            // Parse optional flags
            bool writable = false;
            bool userAccessible = false;
            bool shared = false;
            byte indexMode = DefaultIndexMode;

            if (psnParts.Length > 1)
            {
                string flags = psnParts[1].ToUpper();
                writable = flags.Contains("W");
                userAccessible = flags.Contains("U");
                shared = flags.Contains("S");
            }

            if (psnParts.Length > 2)
            {
                indexMode = byte.Parse(psnParts[2]);
            }

            SegmentMappings.Add(new SegmentMapping
            {
                Domain = domain,
                Segment = segment,
                PSN = psn,
                Writable = writable,
                UserAccessible = userAccessible,
                Shared = shared,
                IndexMode = indexMode
            });

            Logger.Log($"Segment mapping: D{domain}:S{segment}->PSN{psn} [{(writable ? "W" : "")}{(userAccessible ? "U" : "")}{(shared ? "S" : "")}] mode={indexMode}", Logger.LogLevel.CPU);
        }

        private void ParseIndirectMapping(string[] args, ref int index)
        {
            if (index + 1 >= args.Length)
                throw new ArgumentException($"Missing value for {args[index]}");

            index++;
            string mapping = args[index];

            // Format: "srcDomain:srcSeg->dstDomain:dstSeg[,OMC]"
            // Example: "0:10->1:0" -> indirect call from domain 0 seg 10 to domain 1 seg 0
            // Example: "0:31->1:0,OMC" -> indirect call with PC_OMC flag (ND-100 interface)

            string[] parts = mapping.Split(new string[] { "->" }, StringSplitOptions.None);
            if (parts.Length != 2)
                throw new ArgumentException($"Invalid indirect mapping format: {mapping}");

            // Parse source domain:segment
            string[] srcParts = parts[0].Split(':');
            if (srcParts.Length != 2)
                throw new ArgumentException($"Invalid source format: {parts[0]}");

            // Use decimal parsing for domain/segment (more natural for users)
            byte srcDomain = byte.Parse(srcParts[0]);
            byte srcSegment = byte.Parse(srcParts[1]);

            // Parse destination domain:segment[,OMC]
            string[] dstParts = parts[1].Split(',');
            string[] dstDomSeg = dstParts[0].Split(':');
            if (dstDomSeg.Length != 2)
                throw new ArgumentException($"Invalid destination format: {dstParts[0]}");

            byte dstDomain = byte.Parse(dstDomSeg[0]);
            byte dstSegment = byte.Parse(dstDomSeg[1]);

            // Check for OMC flag
            bool isOtherMachine = false;
            if (dstParts.Length > 1 && dstParts[1].ToUpper() == "OMC")
            {
                isOtherMachine = true;
            }

            IndirectMappings.Add(new IndirectMapping
            {
                SourceDomain = srcDomain,
                SourceSegment = srcSegment,
                TargetDomain = dstDomain,
                TargetSegment = dstSegment,
                IsOtherMachine = isOtherMachine
            });

            Logger.Log($"Indirect mapping: D{srcDomain}:S{srcSegment}->D{dstDomain}:S{dstSegment}{(isOtherMachine ? " [OMC]" : "")}", Logger.LogLevel.CPU);
        }

        private void ValidatePageAlignment(uint address, string description)
        {
            const uint PAGE_SIZE = 4096;
            if ((address % PAGE_SIZE) != 0)
            {
                Logger.Log($"WARNING: {description} 0x{address:X8} is not page-aligned (should be multiple of 0x{PAGE_SIZE:X})", Logger.LogLevel.Warning);
            }
        }

        #endregion

        #region Help and Documentation

        /// <summary>
        /// Print comprehensive MMU configuration help
        /// </summary>
        public void PrintMMUHelp()
        {
            Logger.Dbg(@"
ND-500 MMU Configuration Options
=================================

Memory Management:
  --mmu-enabled [true|false]    Enable/disable MMU (default: true)
  -mmu [true|false]             Short form

  --mmu-index-mode <0-2>        Default PST indexing mode (default: 0)
  -idx <0-2>                    0=PS_AZI, 1=PS_ASI, 2=PS_ADI

  --pst-address <addr>          PST base address (default: 0x20000)
  -pst <addr>                   Must be page-aligned (4KB boundary)

  --ditbase <addr>              DIT base address (default: 0x10000)
  -dit <addr>                   Domain Information Table

  --physical-memory <size>      Physical RAM size (default: 16M)
  -mem <size>                   Supports K, M, G suffixes (e.g., 32M, 1G)

  --pst-entries <count>         Number of PST entries (default: 4096)

Domain System:
  --initial-domain <0-255>      Starting domain number (default: 0)
  -dom <0-255>

  --private-offset <addr>       ND-100 shared memory offset (default: 0x40000)
  -private <addr>               ND-100 word 0 maps to this byte address

Segment Configuration:
  --segment-map <mapping>       Map domain segment to PSN
  -seg <mapping>                Format: domain:seg=psn[,flags][,mode]
                                Example: -seg 0:1=100,WU,0
                                Flags: W=writable, U=user, S=shared

  --indirect-map <mapping>      Create indirect segment capability
  -ind <mapping>                Format: srcD:srcS->dstD:dstS[,OMC]
                                Example: -ind 0:10->1:0
                                OMC flag for ND-100 interface (segment 31)

Logging and Debugging:
  --log-domains                 Log domain switches
  --log-mmu                     Log MMU translations (VERY VERBOSE!)
  --log-indirect                Log indirect segment calls
  --log-pcb                     Log PCB access operations

  --mmu-help                    Show this help message

Examples:
---------

# Basic configuration with custom memory
nd500 --mmu-enabled true --physical-memory 32M --initial-domain 0

# Setup segment mappings for multi-domain program
nd500 -seg 0:0=0,W,0 -seg 0:1=10,W,0 -seg 1:0=100,WU,0

# Create cross-domain call from domain 0 to domain 1
nd500 -ind 0:10->1:0

# ND-100/ND-500 communication via segment 31
nd500 -ind 0:31->1:0,OMC --private-offset 0x40000

# Enable comprehensive logging
nd500 --log-domains --log-indirect --log-pcb

Reference Documentation:
  - ND500_MMU_DOMAIN_MASTER_REFERENCE.md
  - ND500_PCB_MMU_COMPLETE_REFERENCE.md
  - ND500_domain_guide.md
");
        }

        #endregion

        #region Configuration Application

        /// <summary>
        /// Apply this configuration to a CpuND500 instance
        /// Should be called during CPU initialization
        /// </summary>
        public void ApplyToCpu(CpuND500 cpu)
        {
            Logger.Log("Applying MMU configuration to ND-500 CPU...", Logger.LogLevel.CPU);

            // Set register values
            // Mark the DIT as CONFIGURED, not merely based. `DITBASE == 0` used to double as
            // "no DIT", so applying a configuration whose DIT sits at physical 0 - which is where
            // SINTRAN puts it on the octobus lane - configured nothing and every DIT read was
            // refused. An explicit configuration must say so regardless of the address it names.
            // See Registers.DitConfigured and TestND500_DitBaseZeroIsAValidBase.
            cpu.Registers.DITBASE = DITBaseAddress;
            cpu.Registers.DitConfigured = true;
            cpu.Registers.PSTP = PSTBaseAddress;
            cpu.Registers.CAD = InitialDomain;
            cpu.Registers.CED = InitialDomain;

            // Configure ND-100 bridge
            cpu.SetND100PrivateOffset(PrivateOffset);

            // Apply segment mappings
            for (int i = 0; i < SegmentMappings.Count; i++)
            {
                SegmentMapping mapping = SegmentMappings[i];
                cpu.SetupDomainCapability(
                    mapping.Domain,
                    mapping.Segment,
                    mapping.PSN,
                    mapping.Writable,
                    isProgram: false,
                    mapping.UserAccessible,
                    mapping.Shared
                );

                Logger.Log($"  Segment mapping applied: {mapping}", Logger.LogLevel.CPU);
            }

            // Apply indirect mappings
            for (int i = 0; i < IndirectMappings.Count; i++)
            {
                IndirectMapping mapping = IndirectMappings[i];
                cpu.CreateIndirectSegment(
                    mapping.SourceDomain,
                    mapping.SourceSegment,
                    mapping.TargetDomain,
                    mapping.TargetSegment,
                    mapping.IsOtherMachine
                );

                Logger.Log($"  Indirect mapping applied: {mapping}", Logger.LogLevel.CPU);
            }

            // HONOUR THE FLAG. THIS LINE IS THE WHOLE POINT OF THE PROPERTY.
            //
            // Until 2026-08-28 `MMUEnabled` was parsed from the command line (`--mmu-enabled` /
            // `-mmu`, see ParseArgs), defaulted to TRUE, was printed as "MMU Enabled: True" by the
            // line below - and was NEVER APPLIED TO ANYTHING. That log statement was its only
            // reader in the entire solution. The CPU's real switches are programMMUEnabled and
            // dataMMUEnabled, which only DMON/DMOF/PMON/PMOF and EnableMMU() ever touched, so a
            // configuration that asked for the MMU got a CPU with translation off while being told
            // it was on.
            //
            // WHY THAT IS WORSE THAN A BROKEN INSTRUMENT: a silent instrument tells you nothing,
            // but a disconnected CONTROL tells you something false in the voice of the system
            // confirming your own configuration back to you. With translation off,
            // TranslateVirtualAddress returns the virtual address UNCHANGED (CpuND500.MMU.cs, the
            // `if (!mmuActive)` early-out), so every address appears to translate, nothing can ever
            // page-fault, and any test resting on a fault is inert while looking configured.
            // Found 2026-08-28 when a double-fault fixture asserted its own precondition - that an
            // address was unmapped - and the assertion failed. Confirmed independently by the
            // ND-500 session before this change was made.
            //
            // Deleting the property was considered and REJECTED: it is a documented user-facing
            // CLI/ini flag, and the answer to "this option does nothing" is not to remove the
            // option.
            if (MMUEnabled)
            {
                cpu.EnableMMU();
            }
            else
            {
                cpu.DisableMMU();
            }

            Logger.Log($"MMU configuration complete:", Logger.LogLevel.CPU);
            Logger.Log($"  MMU Enabled: {MMUEnabled}", Logger.LogLevel.CPU);
            Logger.Log($"  PST Base: 0x{PSTBaseAddress:X8}", Logger.LogLevel.CPU);
            Logger.Log($"  DIT Base: 0x{DITBaseAddress:X8}", Logger.LogLevel.CPU);
            Logger.Log($"  Initial Domain: {InitialDomain}", Logger.LogLevel.CPU);
            Logger.Log($"  Private Offset: 0x{PrivateOffset:X8}", Logger.LogLevel.CPU);
            Logger.Log($"  Physical Memory: {PhysicalMemorySize / (1024 * 1024)}MB", Logger.LogLevel.CPU);
            Logger.Log($"  Segment Mappings: {SegmentMappings.Count}", Logger.LogLevel.CPU);
            Logger.Log($"  Indirect Mappings: {IndirectMappings.Count}", Logger.LogLevel.CPU);
        }

        #endregion

        #region Preset Configurations

        /// <summary>
        /// Create a minimal single-domain configuration (registers and capabilities only -
        /// translation is left OFF, see remarks).
        /// </summary>
        /// <remarks>
        /// <para><b>Why MMUEnabled is false here</b></para>
        /// This preset - and <see cref="CreateMultiDomainConfig"/> - sets a segment CAPABILITY
        /// (domain 0, segment 0, PSN 0) but never populates a PST ENTRY for that PSN, and never
        /// backs it with physical pages. So with translation actually ON, even the segment this
        /// config claims to map page-faults in the second-level walk. These presets are register
        /// and capability set-ups, NOT working MMU configurations.
        /// <para>
        /// They said <c>MMUEnabled = true</c> until 2026-08-28 and it was harmless only because
        /// <c>ApplyToCpu</c> ignored the flag entirely - a disconnected control (see the note at
        /// the flag's new use site). The moment the flag was honoured, five tests that use these
        /// presets failed in <c>SetupStartAddressVector</c> and the kernel loader, all of them
        /// writing through <c>WriteVirtualMemory</c> and relying on the identity mapping a disabled
        /// MMU gives. Setting the flag false preserves exactly the behaviour those callers have
        /// always actually had, while letting the flag mean what it says.
        /// </para>
        /// <para>
        /// A caller that wants real translation should set <c>MMUEnabled = true</c> explicitly AND
        /// populate the PST - see TestND500_MmuEnabledFlagIsConnected. Making these presets
        /// genuinely MMU-capable is separate, larger work and is tracked as its own task; it is not
        /// done here because relabelling and re-engineering should not arrive in one commit.
        /// </para>
        /// </remarks>
        public static MMUConfiguration CreateMinimalConfig()
        {
            var config = new MMUConfiguration
            {
                // MMUEnabled = FALSE, AND THAT IS THE HONEST VALUE - see the note below.
                MMUEnabled = false,
                DefaultIndexMode = 0, // PS_AZI
                PSTBaseAddress = 0x20000,
                DITBaseAddress = 0x10000,
                InitialDomain = 0,
                PhysicalMemorySize = 16 * 1024 * 1024, // 16MB
                PSTEntryCount = 1024
            };

            // Map basic segments for domain 0
            config.SegmentMappings.Add(new SegmentMapping
            {
                Domain = 0,
                Segment = 0,
                PSN = 0,
                Writable = true,
                UserAccessible = false,
                Shared = false,
                IndexMode = 0
            });

            return config;
        }

        /// <summary>
        /// Create a multi-domain configuration
        /// Suitable for testing domain switching and indirect calls
        /// </summary>
        public static MMUConfiguration CreateMultiDomainConfig()
        {
            var config = new MMUConfiguration
            {
                // False for the same reason as CreateMinimalConfig: capabilities are set but no
                // PST entry is ever populated, so with translation on even a "mapped" segment
                // page-faults. See that method's remarks.
                MMUEnabled = false,
                DefaultIndexMode = 0,
                PSTBaseAddress = 0x20000,
                DITBaseAddress = 0x10000,
                InitialDomain = 0,
                PhysicalMemorySize = 32 * 1024 * 1024, // 32MB
                PSTEntryCount = 4096,
                LogDomainChanges = true,
                LogIndirectCalls = true
            };

            // Domain 0 segments (system)
            config.SegmentMappings.Add(new SegmentMapping { Domain = 0, Segment = 0, PSN = 0, Writable = true, IndexMode = 0 });
            config.SegmentMappings.Add(new SegmentMapping { Domain = 0, Segment = 1, PSN = 10, Writable = true, IndexMode = 0 });

            // Domain 1 segments (user)
            config.SegmentMappings.Add(new SegmentMapping { Domain = 1, Segment = 0, PSN = 100, Writable = true, UserAccessible = true, IndexMode = 0 });
            config.SegmentMappings.Add(new SegmentMapping { Domain = 1, Segment = 1, PSN = 110, Writable = true, UserAccessible = true, IndexMode = 0 });

            // Indirect call from domain 1 back to domain 0 (system services)
            config.IndirectMappings.Add(new IndirectMapping
            {
                SourceDomain = 1,
                SourceSegment = 10,
                TargetDomain = 0,
                TargetSegment = 0,
                IsOtherMachine = false
            });

            return config;
        }

        /// <summary>
        /// Create ND-100/ND-500 bridge configuration
        /// Suitable for testing ND-100 communication via segment 31
        /// </summary>
        public static MMUConfiguration CreateND100BridgeConfig()
        {
            var config = CreateMultiDomainConfig();

            // Add ND-100 communication segment (segment 31 with PC_OMC)
            config.IndirectMappings.Add(new IndirectMapping
            {
                SourceDomain = 0,
                SourceSegment = 31,
                TargetDomain = 0,
                TargetSegment = 0,
                IsOtherMachine = true // PC_OMC flag
            });

            config.PrivateOffset = 0x40000; // 256KB offset for ND-100 shared RAM
            config.LogIndirectCalls = true;

            return config;
        }

        #endregion
    }
}
