//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using RetroCore.Abstractions;

using RetroCore.CPU.Base; using RetroCore.Debugger.Abstractions; using RetroCore.CPU.ND100.OldFramework.CPU; namespace RetroCore.Machines.ND100.OldFramework.CPU
{
    /// <summary>
    /// Concrete code analyzer that works for ALL CPU architectures via metadata.
    /// Uses InstructionFlags and ArchitectureMetadata instead of CPU-specific subclassing.
    ///
    /// Key Features:
    /// - Reachability analysis (linear sweep from entry points)
    /// - Code/data segmentation (classify memory regions)
    /// - Symbol discovery (entry points, call targets, data labels)
    /// - Control Flow Graph (CFG) construction
    /// - Cross-reference tracking (code → code, code → data)
    /// - Basic block detection
    /// - String detection in data segments
    ///
    /// Performance:
    /// - Zero-allocation design with reused collections
    /// - Span&lt;T&gt;, ArrayPool for temporary buffers
    /// - Manual for loops (no LINQ, no foreach)
    /// - AggressiveInlining for hot paths
    /// </summary>
    public class CodeAnalyzer : ICodeAnalyzer
    {
        #region Fields

        private readonly IInstructionDecoder _decoder;
        private readonly DisassemblerBase _disassembler;
        private readonly ISystemBus _systemBus;
        private readonly ArchitectureMetadataAttribute _metadata;

        // Reused collections for zero-allocation analysis
        private readonly HashSet<uint> _reachableSet = new HashSet<uint>(capacity: 1024);
        private readonly Queue<uint> _bfsQueue = new Queue<uint>(capacity: 256);
        private readonly List<ControlFlowEdge> _edgeBuffer = new List<ControlFlowEdge>(capacity: 512);
        private readonly List<uint> _targetBuffer = new List<uint>(capacity: 16);

        // String detection buffer (reused across calls)
        private byte[] _stringBuffer = null;

        #endregion

        #region Constructor

        /// <summary>
        /// Create code analyzer for specific CPU architecture.
        /// </summary>
        /// <param name="decoder">CPU-specific instruction decoder</param>
        /// <param name="systemBus">Memory bus for reading instruction bytes</param>
        /// <param name="disassembler">Disassembler for formatting instructions</param>
        public CodeAnalyzer(IInstructionDecoder decoder, ISystemBus systemBus, DisassemblerBase disassembler)
        {
            _decoder = decoder ?? throw new ArgumentNullException(nameof(decoder));
            _systemBus = systemBus ?? throw new ArgumentNullException(nameof(systemBus));
            _disassembler = disassembler ?? throw new ArgumentNullException(nameof(disassembler));

            // Extract metadata from decoder type
            _metadata = ExtractMetadata(decoder.GetType());
        }

        #endregion

        #region ICodeAnalyzer Implementation

        /// <summary>
        /// Analyze a range of memory addresses and return structured analysis results.
        /// Performs deep analysis including CFG, symbols, cross-references, and segmentation.
        /// </summary>
        public AnalysisResult Analyze(uint startAddress, uint endAddress, Dictionary<uint, SymbolInfo>? existingSymbols = null)
        {
            var result = new AnalysisResult
            {
                StartAddress = startAddress,
                EndAddress = endAddress
            };

            // Import existing symbols if provided
            if (existingSymbols != null)
            {
                foreach (var kvp in existingSymbols)
                    result.Symbols.Add(kvp.Value);
            }

            // Phase 1: Linear sweep disassembly with instruction fetching
            PerformLinearSweep(startAddress, endAddress, result);

            // Phase 2: Reachability analysis (mark reachable code)
            PerformReachabilityAnalysis(startAddress, result);

            // Phase 3: Classify memory segments (code vs data vs unused)
            ClassifyMemorySegments(result);

            // Phase 4: Discover symbols (call targets, data labels)
            DiscoverSymbols(result);

            // Phase 5: Build basic blocks
            result.BasicBlocks.AddRange(BasicBlockBuilder.Build(result));

            return result;
        }

        /// <summary>
        /// Analyze single instruction and populate analysis result.
        /// Lighter-weight than full Analyze() - useful for incremental analysis.
        /// </summary>
        public AnalyzedInstruction AnalyzeSingleInstruction(uint address, Dictionary<uint, SymbolInfo>? existingSymbols = null)
        {
            FetchedInstructionBase fetched = _decoder.FetchInstruction(address);
            if (fetched == null)
                return null;

            var analyzed = CreateAnalyzedInstruction(address, fetched);

            // Resolve symbols if available
            if (existingSymbols != null && analyzed.EffectiveAddress.HasValue)
            {
                if (existingSymbols.TryGetValue(analyzed.EffectiveAddress.Value, out SymbolInfo symbol))
                    analyzed.SymbolName = symbol.Name;
            }

            return analyzed;
        }

        /// <summary>
        /// Format analyzed instruction for display using specified formatting options.
        /// Supports octal/hex/decimal, symbol resolution, and effective address display.
        /// </summary>
        public string FormatInstruction(AnalyzedInstruction instruction, DisassemblyFormatterOptions options)
        {
            if (instruction == null)
                return string.Empty;

            StringBuilder sb = new StringBuilder(128);

            // Address field (with padding if specified)
            string addrStr = FormatAddress(instruction.Address, options.DefaultBase);
            if (options.AddressWidth > 0)
                addrStr = addrStr.PadRight(options.AddressWidth);
            sb.Append(addrStr);
            sb.Append(": ");

            // Instruction bytes (if requested)
            if (options.ShowInstructionBytes && instruction.InstructionBytes.Length > 0)
            {
                for (int i = 0; i < instruction.InstructionBytes.Length; i++)
                {
                    sb.Append(instruction.InstructionBytes[i].ToString("X2"));
                    sb.Append(' ');
                }
                sb.Append(" ");
            }

            // Disassembly (use advanced if symbols requested)
            if (options.ResolveSymbols && !string.IsNullOrEmpty(instruction.AdvancedDisassembly))
                sb.Append(instruction.AdvancedDisassembly);
            else
                sb.Append(instruction.RawDisassembly);

            // Effective address (if requested and available)
            if (options.ShowEffectiveAddress && instruction.EffectiveAddress.HasValue)
            {
                sb.Append("  ; ");
                if (!string.IsNullOrEmpty(instruction.SymbolName))
                    sb.Append(instruction.SymbolName);
                else
                    sb.Append(FormatAddress(instruction.EffectiveAddress.Value, options.DefaultBase));
            }

            // Cycle count (if requested and available)
            if (options.ShowCycles && instruction.Cycles > 0)
            {
                sb.Append("  [");
                sb.Append(instruction.Cycles);
                sb.Append(" cycles]");
            }

            return sb.ToString();
        }

        #endregion

        #region Phase 1: Linear Sweep

        /// <summary>
        /// Perform linear sweep disassembly of address range.
        /// Fetches and analyzes every instruction without considering reachability.
        /// </summary>
        private void PerformLinearSweep(uint startAddress, uint endAddress, AnalysisResult result)
        {
            uint currentAddress = startAddress;

            while (currentAddress < endAddress)
            {
                // Fetch instruction
                FetchedInstructionBase fetched = _decoder.FetchInstruction(currentAddress);
                if (fetched == null)
                {
                    currentAddress++;
                    continue;
                }

                // Get instruction size
                uint instSize = _decoder.GetInstructionSize(fetched);
                if (instSize == 0 || instSize > _metadata.MaxInstructionSize)
                {
                    currentAddress++;
                    continue;
                }

                // Create analyzed instruction (now always returns something)
                var analyzed = CreateAnalyzedInstruction(currentAddress, fetched);
                result.Instructions.Add(analyzed);

                // Extract control flow edges
                ExtractControlFlowEdges(analyzed, fetched, result.ControlFlow);

                // Extract cross-references
                ExtractCrossReferences(analyzed, fetched, result.CrossReferences);

                // Track data addresses
                for (int i = 0; i < analyzed.ReferencedData.Count; i++)
                    result.DataAddresses.Add(analyzed.ReferencedData[i]);

                currentAddress += instSize;
            }
        }

        #endregion

        #region Phase 2: Reachability Analysis

        /// <summary>
        /// Perform breadth-first reachability analysis from entry point.
        /// Marks all addresses reachable via control flow.
        /// </summary>
        private void PerformReachabilityAnalysis(uint entryPoint, AnalysisResult result)
        {
            // Clear reusable collections
            _reachableSet.Clear();
            _bfsQueue.Clear();

            // Start from entry point
            _bfsQueue.Enqueue(entryPoint);
            _reachableSet.Add(entryPoint);

            // BFS traversal
            while (_bfsQueue.Count > 0)
            {
                uint currentAddr = _bfsQueue.Dequeue();

                // Find all outgoing edges from this address
                for (int i = 0; i < result.ControlFlow.Count; i++)
                {
                    ControlFlowEdge edge = result.ControlFlow[i];
                    if (edge.From != currentAddr)
                        continue;

                    // Skip return edges (To == 0)
                    if (edge.To == 0)
                        continue;

                    // Only the range that was asked for: what lies outside it was not read
                    if (edge.To < result.StartAddress || edge.To >= result.EndAddress)
                        continue;

                    // Add target to reachable set
                    if (!_reachableSet.Contains(edge.To))
                    {
                        _reachableSet.Add(edge.To);
                        _bfsQueue.Enqueue(edge.To);
                    }
                }

                // Also consider sequential fall-through
                AnalyzedInstruction inst = result.GetInstructionAt(currentAddr);
                if (inst != null)
                {
                    // If instruction doesn't unconditionally transfer control, mark next instruction reachable
                    if (!IsUnconditionalTransfer(inst.Flags))
                    {
                        uint nextAddr = currentAddr + inst.Size;
                        if (nextAddr < result.EndAddress && !_reachableSet.Contains(nextAddr))
                        {
                            _reachableSet.Add(nextAddr);
                            _bfsQueue.Enqueue(nextAddr);
                        }
                    }
                }
            }

            // Copy to result
            result.ReachableAddresses.Clear();
            foreach (uint addr in _reachableSet)
                result.ReachableAddresses.Add(addr);
        }

        /// <summary>
        /// Check if instruction unconditionally transfers control (no fall-through).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool IsUnconditionalTransfer(InstructionFlags flags)
        {
            // Unconditional jumps and returns don't fall through
            return (flags & (InstructionFlags.IsReturnInstruction | InstructionFlags.IsControlInstruction)) != InstructionFlags.None &&
                   (flags & (InstructionFlags.IsConditionalReturn | InstructionFlags.IsConditionalBranch)) == InstructionFlags.None;
        }

        #endregion

        #region Phase 3: Memory Segmentation

        /// <summary>
        /// Classify memory regions as code, data, or unused based on reachability.
        /// </summary>
        private void ClassifyMemorySegments(AnalysisResult result)
        {
            // Simple segmentation: group consecutive addresses of same type
            uint startAddr = result.StartAddress;
            SegmentType currentType = DetermineSegmentType(startAddr, result);
            uint segmentStart = startAddr;

            for (uint addr = result.StartAddress; addr < result.EndAddress; addr++)
            {
                SegmentType addrType = DetermineSegmentType(addr, result);

                if (addrType != currentType)
                {
                    // Finish current segment
                    AddSegment(result, segmentStart, addr - 1, currentType);

                    // Start new segment
                    segmentStart = addr;
                    currentType = addrType;
                }
            }

            // Finish last segment
            AddSegment(result, segmentStart, result.EndAddress - 1, currentType);

            // Detect strings in data segments
            DetectStringsInSegments(result);
        }

        /// <summary>
        /// Determine segment type for address based on reachability and references.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private SegmentType DetermineSegmentType(uint address, AnalysisResult result)
        {
            if (result.ReachableAddresses.Contains(address))
                return SegmentType.Code;

            if (result.DataAddresses.Contains(address))
                return SegmentType.Data;

            return SegmentType.Unused;
        }

        /// <summary>
        /// Add memory segment to result.
        /// </summary>
        private void AddSegment(AnalysisResult result, uint startAddr, uint endAddr, SegmentType type)
        {
            if (startAddr > endAddr)
                return;

            var segment = new MemorySegment
            {
                StartAddress = startAddr,
                EndAddress = endAddr,
                Type = type
            };

            // Read segment data from memory
            uint segmentSize = endAddr - startAddr + 1;
            for (uint i = 0; i < segmentSize; i++)
            {
                _decoder.ReadData(startAddr + i, segment.Data);
            }

            result.Segments.Add(segment);
        }

        /// <summary>
        /// Detect ASCII strings in data segments.
        /// </summary>
        private void DetectStringsInSegments(AnalysisResult result)
        {
            // Rent buffer from pool for string scanning
            if (_stringBuffer == null || _stringBuffer.Length < 4096)
                _stringBuffer = ArrayPool<byte>.Shared.Rent(4096);

            try
            {
                for (int segIdx = 0; segIdx < result.Segments.Count; segIdx++)
                {
                    MemorySegment segment = result.Segments[segIdx];
                    if (segment.Type == SegmentType.Code)
                        continue;

                    // Only the first word of a text is referred to by an instruction, if any is, so a text
                    // goes on from a data segment into the unused one after it: everything up to the
                    // next code is searched as one piece.
                    var piece = new MemorySegment { StartAddress = segment.StartAddress, Type = SegmentType.Data };
                    int first = segIdx;
                    int last = segIdx;
                    piece.Data.AddRange(segment.Data);
                    while (last + 1 < result.Segments.Count && result.Segments[last + 1].Type != SegmentType.Code)
                    {
                        last++;
                        piece.Data.AddRange(result.Segments[last].Data);
                    }
                    piece.EndAddress = result.Segments[last].EndAddress;

                    ScanSegmentForStrings(piece);

                    // Each text belongs to the segment it starts in
                    for (int i = 0; i < piece.Strings.Count; i++)
                    {
                        int owner = first;
                        while (piece.Strings[i].Address > result.Segments[owner].EndAddress) owner++;
                        result.Segments[owner].Strings.Add(piece.Strings[i]);
                    }
                    segIdx = last;
                }
            }
            finally
            {
                // Don't return buffer - keep it for reuse
            }
        }

        /// <summary>
        /// Scan data segment for printable ASCII strings.
        /// </summary>
        private void ScanSegmentForStrings(MemorySegment segment)
        {
            Span<byte> data = segment.Data.ToArray().AsSpan();
            int stringStart = -1;

            for (int i = 0; i < data.Length; i++)
            {
                byte b = data[i];

                // (the terminator can be a printable letter itself, as ' on the ND-100)
                if (IsPrintableAscii(b) && b != (byte)_metadata.StringTerminator)
                {
                    if (stringStart == -1)
                        stringStart = i;
                }
                else if (b == (byte)_metadata.StringTerminator || b == 0)
                {
                    // Found string terminator
                    if (stringStart != -1 && (i - stringStart) >= 4) // Minimum 4 characters
                    {
                        AddDetectedString(segment, stringStart, i, data, b == 0);
                    }
                    stringStart = -1;
                }
                else
                {
                    // Non-printable, non-terminator - reset
                    stringStart = -1;
                }
            }
        }

        /// <summary>
        /// Check if byte is printable ASCII.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool IsPrintableAscii(byte b)
        {
            return b >= 0x20 && b <= 0x7E;
        }

        /// <summary>
        /// Add detected string to segment.
        /// </summary>
        private void AddDetectedString(MemorySegment segment, int startIdx, int endIdx, Span<byte> data, bool isNullTerm)
        {
            int length = endIdx - startIdx;
            StringBuilder sb = new StringBuilder(length);

            for (int i = startIdx; i < endIdx; i++)
                sb.Append((char)data[i]);

            // One address holds one byte or more
            uint bytesPerAddress = (uint)segment.Data.Count / (segment.EndAddress - segment.StartAddress + 1);
            segment.Strings.Add(new DetectedString
            {
                Address = segment.StartAddress + (uint)startIdx / bytesPerAddress,
                Length = (uint)length,
                Content = sb.ToString(),
                IsNullTerminated = isNullTerm
            });
        }

        #endregion

        #region Phase 4: Symbol Discovery

        /// <summary>
        /// Discover symbols from control flow analysis.
        /// Generates labels for call targets, jump targets, and data references.
        /// </summary>
        private void DiscoverSymbols(AnalysisResult result)
        {
            // Collect all target addresses that need symbols
            HashSet<uint> symbolAddresses = new HashSet<uint>();

            // Add entry point symbol
            if (result.Instructions.Count > 0)
                symbolAddresses.Add(result.Instructions[0].Address);

            // Add call targets and jump targets
            for (int i = 0; i < result.ControlFlow.Count; i++)
            {
                ControlFlowEdge edge = result.ControlFlow[i];
                // The step to the next instruction is no jump and needs no label
                if (edge.To != 0 && edge.FlowType != ControlFlowType.Sequential)
                    symbolAddresses.Add(edge.To);
            }

            // Add data references
            for (int i = 0; i < result.CrossReferences.Count; i++)
            {
                CrossReference xref = result.CrossReferences[i];
                symbolAddresses.Add(xref.To);
            }

            // Generate symbols for addresses that don't have them
            foreach (uint addr in symbolAddresses)
            {
                if (result.GetSymbolAt(addr) != null)
                    continue; // Already has symbol

                SymbolType symType = DetermineSymbolType(addr, result);
                string symName = GenerateSymbolName(addr, symType);

                result.Symbols.Add(new SymbolInfo
                {
                    Address = addr,
                    Name = symName,
                    Type = symType,
                    Size = 0
                });
            }
        }

        /// <summary>
        /// Determine symbol type based on usage.
        /// </summary>
        private SymbolType DetermineSymbolType(uint address, AnalysisResult result)
        {
            if (result.ReachableAddresses.Contains(address))
                return SymbolType.Code;

            if (result.DataAddresses.Contains(address))
                return SymbolType.Data;

            return SymbolType.Unknown;
        }

        /// <summary>
        /// Generate symbol name for address.
        /// </summary>
        private string GenerateSymbolName(uint address, SymbolType type)
        {
            string prefix = type switch
            {
                SymbolType.Code => "loc_",
                SymbolType.Data => "dat_",
                _ => "unk_"
            };

            return prefix + FormatAddress(address, _metadata.DefaultNumericBase);
        }

        #endregion

        #region Instruction Analysis Helpers

        /// <summary>
        /// Create AnalyzedInstruction from FetchedInstruction.
        /// </summary>
        private AnalyzedInstruction CreateAnalyzedInstruction(uint address, FetchedInstructionBase fetched)
        {
            // Handle case where instruction wasn't recognized by CPU
            if (fetched?.instruction == null)
            {
                // Create a minimal analyzed instruction for unknown/data bytes
                var unknown = new AnalyzedInstruction
                {
                    Address = address,
                    Size = _decoder.GetInstructionSize(fetched) > 0 ? _decoder.GetInstructionSize(fetched) : 1,
                    Flags = InstructionFlags.None,
                    Type = InstructionType.Unknown,
                    Cycles = 0,
                    RawDisassembly = "???",
                    AdvancedDisassembly = "???",
                    TargetAddresses = new List<uint>(),
                    ReferencedData = new List<uint>()
                };
                return unknown;
            }

            var analyzed = new AnalyzedInstruction
            {
                Address = address,
                Size = _decoder.GetInstructionSize(fetched),
                Flags = _decoder.GetFlags(fetched),
                Type = ClassifyInstruction(_decoder.GetFlags(fetched)),
                Cycles = _decoder.GetCycleCount(fetched)
            };

            // Get effective address if available
            analyzed.EffectiveAddress = _decoder.GetEffectiveAddress(fetched);

            // Get disassembly
            if (_disassembler != null)
            {
                analyzed.RawDisassembly = _disassembler.DisassembleSingleInstruction(address);
                analyzed.AdvancedDisassembly = analyzed.RawDisassembly; // Will be enhanced with symbols later
            }

            // Extract target addresses (jumps, calls)
            ExtractTargetAddresses(fetched, analyzed);

            // Extract data references (loads, stores)
            ExtractDataReferences(fetched, analyzed);

            return analyzed;
        }

        /// <summary>
        /// Classify instruction into high-level type based on flags.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private InstructionType ClassifyInstruction(InstructionFlags flags)
        {
            if ((flags & InstructionFlags.IsCallInstruction) != InstructionFlags.None)
                return InstructionType.Call;
            if ((flags & InstructionFlags.IsReturnInstruction) != InstructionFlags.None)
                return InstructionType.Return;
            if ((flags & InstructionFlags.IsConditionalBranch) != InstructionFlags.None)
                return InstructionType.ConditionalJump;
            if ((flags & InstructionFlags.IsControlInstruction) != InstructionFlags.None)
                return InstructionType.Jump;
            if ((flags & InstructionFlags.ReadsMemory) != InstructionFlags.None)
                return InstructionType.Load;
            if ((flags & InstructionFlags.WritesMemory) != InstructionFlags.None)
                return InstructionType.Store;
            if ((flags & InstructionFlags.IsStackInstruction) != InstructionFlags.None)
                return InstructionType.Stack;

            // A known instruction with no mark (work in the registers) goes on to the next one;
            // Unknown is kept for words that are no instruction, and breaks the flow.
            return InstructionType.Misc;
        }

        /// <summary>
        /// Extract target addresses for control flow instructions.
        /// Uses InstructionFlags metadata (no string matching!).
        /// </summary>
        private void ExtractTargetAddresses(FetchedInstructionBase fetched, AnalyzedInstruction analyzed)
        {
            if (fetched.instruction == null)
                return;

            // Check if instruction transfers control (includes conditional branches)
            // Get effective address as target
            // (the decoder does both: the address in the instruction is not the target of a skip)
            _decoder.AddJumpTargets(fetched, analyzed.TargetAddresses);
        }

        /// <summary>
        /// Extract data references for memory access instructions.
        /// Uses InstructionFlags metadata (no string matching!).
        /// </summary>
        private void ExtractDataReferences(FetchedInstructionBase fetched, AnalyzedInstruction analyzed)
        {
            if (fetched.instruction == null)
                return;

            InstructionFlags flags = _decoder.GetFlags(fetched);

            // Check if instruction accesses memory for data
            if ((flags & InstructionFlags.IsDataReference) == InstructionFlags.None)
                return;

            // Get effective address as data reference
            uint? dataAddr = _decoder.GetEffectiveAddress(fetched);
            if (dataAddr.HasValue)
                analyzed.ReferencedData.Add(dataAddr.Value);
        }

        /// <summary>
        /// Extract control flow edges from analyzed instruction.
        /// </summary>
        private void ExtractControlFlowEdges(AnalyzedInstruction analyzed, FetchedInstructionBase fetched, List<ControlFlowEdge> edges)
        {
            InstructionFlags flags = analyzed.Flags;

            // Return instruction
            if ((flags & InstructionFlags.IsReturnInstruction) != InstructionFlags.None)
            {
                edges.Add(new ControlFlowEdge
                {
                    From = analyzed.Address,
                    To = 0, // Unknown return target
                    FlowType = ControlFlowType.Return
                });
                return;
            }

            // Call instruction
            if ((flags & InstructionFlags.IsCallInstruction) != InstructionFlags.None)
            {
                for (int i = 0; i < analyzed.TargetAddresses.Count; i++)
                {
                    edges.Add(new ControlFlowEdge
                    {
                        From = analyzed.Address,
                        To = analyzed.TargetAddresses[i],
                        FlowType = ControlFlowType.Call
                    });
                }

                // Call also has fall-through to next instruction (unless conditional)
                if ((flags & InstructionFlags.IsConditionalCall) == InstructionFlags.None)
                {
                    edges.Add(new ControlFlowEdge
                    {
                        From = analyzed.Address,
                        To = analyzed.Address + analyzed.Size,
                        FlowType = ControlFlowType.Sequential
                    });
                }
                return;
            }

            // Conditional branch
            if ((flags & InstructionFlags.IsConditionalBranch) != InstructionFlags.None)
            {
                // Two edges: taken and not-taken
                for (int i = 0; i < analyzed.TargetAddresses.Count; i++)
                {
                    edges.Add(new ControlFlowEdge
                    {
                        From = analyzed.Address,
                        To = analyzed.TargetAddresses[i],
                        FlowType = ControlFlowType.ConditionalJump
                    });
                }

                // Fall-through if not taken
                edges.Add(new ControlFlowEdge
                {
                    From = analyzed.Address,
                    To = analyzed.Address + analyzed.Size,
                    FlowType = ControlFlowType.Sequential
                });
                return;
            }

            // Unconditional jump
            if ((flags & InstructionFlags.IsControlInstruction) != InstructionFlags.None)
            {
                for (int i = 0; i < analyzed.TargetAddresses.Count; i++)
                {
                    edges.Add(new ControlFlowEdge
                    {
                        From = analyzed.Address,
                        To = analyzed.TargetAddresses[i],
                        FlowType = (flags & InstructionFlags.UsesIndirectAddressing) != InstructionFlags.None
                            ? ControlFlowType.IndirectJump
                            : ControlFlowType.Jump
                    });
                }
                return;
            }

            // Default: sequential flow to next instruction (but not for unknown/invalid instructions)
            if (analyzed.Type != InstructionType.Unknown)
            {
                edges.Add(new ControlFlowEdge
                {
                    From = analyzed.Address,
                    To = analyzed.Address + analyzed.Size,
                    FlowType = ControlFlowType.Sequential
                });
            }
            // Unknown instructions don't generate control flow edges - they break the flow
        }

        /// <summary>
        /// Extract cross-references from analyzed instruction.
        /// </summary>
        private void ExtractCrossReferences(AnalyzedInstruction analyzed, FetchedInstructionBase fetched, List<CrossReference> xrefs)
        {
            InstructionFlags flags = analyzed.Flags;

            // Call references
            if ((flags & InstructionFlags.IsCallInstruction) != InstructionFlags.None)
            {
                for (int i = 0; i < analyzed.TargetAddresses.Count; i++)
                {
                    xrefs.Add(new CrossReference
                    {
                        From = analyzed.Address,
                        To = analyzed.TargetAddresses[i],
                        RefType = ReferenceType.Call
                    });
                }
            }

            // Branch references
            if ((flags & InstructionFlags.IsConditionalBranch) != InstructionFlags.None)
            {
                for (int i = 0; i < analyzed.TargetAddresses.Count; i++)
                {
                    xrefs.Add(new CrossReference
                    {
                        From = analyzed.Address,
                        To = analyzed.TargetAddresses[i],
                        RefType = ReferenceType.Branch
                    });
                }
            }

            // Data read references
            if ((flags & InstructionFlags.ReadsMemory) != InstructionFlags.None)
            {
                for (int i = 0; i < analyzed.ReferencedData.Count; i++)
                {
                    xrefs.Add(new CrossReference
                    {
                        From = analyzed.Address,
                        To = analyzed.ReferencedData[i],
                        RefType = ReferenceType.Read
                    });
                }
            }

            // Data write references
            if ((flags & InstructionFlags.WritesMemory) != InstructionFlags.None)
            {
                for (int i = 0; i < analyzed.ReferencedData.Count; i++)
                {
                    xrefs.Add(new CrossReference
                    {
                        From = analyzed.Address,
                        To = analyzed.ReferencedData[i],
                        RefType = ReferenceType.Write
                    });
                }
            }
        }

        #endregion

        #region Formatting Helpers

        /// <summary>
        /// Format address in specified numeric base.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private string FormatAddress(uint address, NumericBase numericBase)
        {
            return numericBase switch
            {
                NumericBase.Octal => Convert.ToString(address, 8).PadLeft(6, '0'),
                NumericBase.Decimal => address.ToString(),
                _ => address.ToString("X4")
            };
        }

        #endregion

        #region Metadata Extraction

        /// <summary>
        /// Extract ArchitectureMetadata from decoder type.
        /// </summary>
        private static ArchitectureMetadataAttribute ExtractMetadata(Type decoderType)
        {
            // Try to get attribute from decoder type
            var attrs = decoderType.GetCustomAttributes(typeof(ArchitectureMetadataAttribute), true);
            if (attrs.Length > 0)
                return (ArchitectureMetadataAttribute)attrs[0];

            // Default metadata for generic architectures
            return new ArchitectureMetadataAttribute
            {
                WordSize = 8,
                DefaultNumericBase = NumericBase.Hexadecimal,
                HasPrefixBytes = false,
                StringTerminator = '\0',
                MaxInstructionSize = 15,
                EmbeddedDataPattern = EmbeddedDataPattern.None,
                ByteOrder = Endianness.LittleEndian
            };
        }

        #endregion

        #region Runtime-Enhanced Analysis

        /// <summary>
        /// Analyze code with runtime execution to resolve indirect addressing.
        /// Combines static analysis with execution trace data from MemoryStreamer.
        /// </summary>
        /// <param name="machine">Machine to execute on</param>
        /// <param name="startAddress">Starting address for static analysis and execution</param>
        /// <param name="endAddress">Ending address for static analysis</param>
        /// <param name="executionOptions">Execution options with safety limits</param>
        /// <returns>Combined static and runtime analysis result</returns>
        public RuntimeAnalysisResult AnalyzeWithExecution(
            RetroCore.Machines.ND100.ND100Machine machine,
            uint startAddress,
            uint endAddress,
            AnalysisExecutionOptions? executionOptions = null)
        {
            // Use default options if not provided
            if (executionOptions == null)
            {
                executionOptions = new AnalysisExecutionOptions
                {
                    MaxInstructions = 100000,
                    MemoryBounds = (startAddress, endAddress)
                };
            }

            // Phase 1: Static analysis
            var staticAnalysis = Analyze(startAddress, endAddress);

            // Phase 2: Controlled execution with MemoryStreamer
            var executionAnalyzer = new ControlledExecutionAnalyzer(machine);
            var executionResult = executionAnalyzer.ExecuteForAnalysis(startAddress, executionOptions);

            // Phase 3: Process events and merge results
            var streamAnalyzer = new MemoryStreamAnalyzer();
            var runtimeResult = streamAnalyzer.ProcessEvents(staticAnalysis, executionResult);

            return runtimeResult;
        }

        #endregion
    }
}
