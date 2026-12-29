//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using RetroCore.CPU.Base; using RetroCore.Debugger.Abstractions; namespace RetroCore.CPU.ND100.OldFramework.CPU
{
    /// <summary>
    /// Represents a basic block in a control flow graph.
    /// A basic block is a straight-line sequence of instructions with:
    /// - Single entry point (first instruction)
    /// - Single exit point (last instruction)
    /// - No jumps inside the block
    /// </summary>
    public class BasicBlock
    {
        /// <summary>Address of first instruction in block</summary>
        public uint Start { get; set; }

        /// <summary>Address of last instruction in block</summary>
        public uint End { get; set; }

        /// <summary>All instructions in this block (sequential execution)</summary>
        public List<AnalyzedInstruction> Instructions { get; } = new List<AnalyzedInstruction>();

        /// <summary>Addresses of blocks that this block can jump/call to</summary>
        public List<uint> Successors { get; } = new List<uint>();
    }

    /// <summary>
    /// Builds basic blocks from analyzed instructions using classic algorithm:
    /// 1. Identify leaders (block start addresses)
    /// 2. Group instructions between leaders
    /// 3. Map successors via control flow edges
    /// </summary>
    public static class BasicBlockBuilder
    {
        /// <summary>
        /// Build basic blocks from analysis result using leader-based algorithm.
        /// </summary>
        /// <param name="analysis">Analyzed code with control flow graph</param>
        /// <returns>List of basic blocks in address order</returns>
        public static List<BasicBlock> Build(AnalysisResult analysis)
        {
            if (analysis.Instructions.Count == 0)
                return new List<BasicBlock>();

            HashSet<uint> leaders = new HashSet<uint>();

            // Rule 1: First instruction is always a leader
            leaders.Add(analysis.Instructions[0].Address);

            // Rule 2: Targets of control-flow edges are leaders
            for (int i = 0; i < analysis.ControlFlow.Count; i++)
            {
                uint target = analysis.ControlFlow[i].To;
                // An edge to the next instruction starts no block: every instruction has one.
                if (analysis.ControlFlow[i].FlowType == ControlFlowType.Sequential) continue;
                if (target != 0) // Skip return edges
                    leaders.Add(target);
            }

            // Rule 3: Instruction following a control flow change is a leader
            // (a jump to a place that is not known has no edge, so the marks are asked too)
            for (int i = 0; i + 1 < analysis.Instructions.Count; i++)
            {
                if ((analysis.Instructions[i].Flags & (InstructionFlags.IsControlInstruction | InstructionFlags.IsReturnInstruction | InstructionFlags.IsCallInstruction)) != InstructionFlags.None)
                    leaders.Add(analysis.Instructions[i + 1].Address);
            }
            for (int i = 0; i < analysis.ControlFlow.Count; i++)
            {
                ControlFlowEdge edge = analysis.ControlFlow[i];
                if (edge.FlowType == ControlFlowType.Sequential) continue;

                // Find the instruction at edge.From
                AnalyzedInstruction sourceInst = null;
                for (int j = 0; j < analysis.Instructions.Count; j++)
                {
                    if (analysis.Instructions[j].Address == edge.From)
                    {
                        sourceInst = analysis.Instructions[j];
                        break;
                    }
                }

                if (sourceInst != null)
                {
                    uint nextAddr = sourceInst.Address + sourceInst.Size;

                    // Add follower as leader unless this is a return (no follower)
                    if (edge.FlowType != ControlFlowType.Return)
                    {
                        // Check if nextAddr is within analyzed range
                        bool inRange = false;
                        for (int k = 0; k < analysis.Instructions.Count; k++)
                        {
                            if (analysis.Instructions[k].Address == nextAddr)
                            {
                                inRange = true;
                                break;
                            }
                        }
                        if (inRange)
                            leaders.Add(nextAddr);
                    }
                }
            }

            // Build blocks by grouping instructions between leaders
            List<BasicBlock> blocks = new List<BasicBlock>();
            BasicBlock currentBlock = null;

            for (int i = 0; i < analysis.Instructions.Count; i++)
            {
                AnalyzedInstruction inst = analysis.Instructions[i];

                if (leaders.Contains(inst.Address))
                {
                    // Start new block
                    if (currentBlock != null && currentBlock.Instructions.Count > 0)
                    {
                        currentBlock.End = currentBlock.Instructions[currentBlock.Instructions.Count - 1].Address;
                        blocks.Add(currentBlock);
                    }
                    currentBlock = new BasicBlock { Start = inst.Address };
                }

                if (currentBlock != null)
                    currentBlock.Instructions.Add(inst);
            }

            // Finalize last block
            if (currentBlock != null && currentBlock.Instructions.Count > 0)
            {
                currentBlock.End = currentBlock.Instructions[currentBlock.Instructions.Count - 1].Address;
                blocks.Add(currentBlock);
            }

            // Map successors from control flow edges
            for (int i = 0; i < blocks.Count; i++)
            {
                BasicBlock block = blocks[i];

                for (int j = 0; j < analysis.ControlFlow.Count; j++)
                {
                    ControlFlowEdge edge = analysis.ControlFlow[j];

                    // If edge originates from within this block, add target as successor
                    if (edge.From >= block.Start && edge.From <= block.End)
                    {
                        // A step from one instruction of the block to the next leads nowhere else
                        bool stepInside = edge.FlowType == ControlFlowType.Sequential && edge.To > block.Start && edge.To <= block.End;
                        if (edge.To != 0 && !stepInside) // Skip return edges
                        {
                            bool alreadyAdded = false;
                            for (int k = 0; k < block.Successors.Count; k++)
                            {
                                if (block.Successors[k] == edge.To)
                                {
                                    alreadyAdded = true;
                                    break;
                                }
                            }
                            if (!alreadyAdded)
                                block.Successors.Add(edge.To);
                        }
                    }
                }
            }

            return blocks;
        }
    }
}
