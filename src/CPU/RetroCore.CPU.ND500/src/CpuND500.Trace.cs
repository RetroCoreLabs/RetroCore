//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// ND-500 CPU Trace Implementation
    /// Provides instruction-level tracing with register change tracking
    ///
    /// Tracked registers: I1-I4, FLAGS, B, L, R
    ///
    /// Format:
    /// PC         BYTES (max 6)      DISASSEMBLY                      | I1-I4 [FLAGS] B L R
    /// 0x0802D467 C3 F8 00 00 63 04  call $0xF8000063,$0x4,...        | I1[00000000] ... [zscko] B[...] L[...] R[...]
    ///            C4 08 01 D7 D8 C4  (continuation)
    ///   -> I1=12345678 [Zscko] L=00001000
    /// </summary>
    public partial class CpuND500
    {
        // Saved register values for change detection
        private uint _savedI1, _savedI2, _savedI3, _savedI4;
        private uint _savedFlags;
        private uint _savedL, _savedB, _savedR;

        // Captured trace info from BeforeExecution
        private string _capturedFirstLine;
        private List<string> _capturedContinuationLines;
        private uint _capturedPC;
        private string _capturedOpCodeName;
        private ushort _capturedOpCode;

        // Layout constants
        private const int BYTES_PER_LINE = 6;
        private const int PC_WIDTH = 10;        // "0x0802D467"
        private const int BYTES_WIDTH = 18;     // "C3 F8 00 00 63 04" (6 bytes * 3 chars)
        private const int DISASM_WIDTH = 40;    // Fixed width for disassembly

        /// <summary>
        /// Initialize trace header using the same layout constants as trace output
        /// </summary>
        private void InitializeTraceHeader()
        {
            // Match exact format: I1[xxxxxxxx] I2[xxxxxxxx] I3[xxxxxxxx] I4[xxxxxxxx] [pdzscko] B[xxxxxxxx] L[xxxxxxxx] R[xxxxxxxx]
            StringBuilder header = new StringBuilder();
            header.Append("PC".PadRight(PC_WIDTH));
            header.Append(' ');
            header.Append("BYTES".PadRight(BYTES_WIDTH));
            header.Append(' ');
            header.Append("DISASSEMBLY".PadRight(DISASM_WIDTH));
            header.Append(" | ");
            // Exact match: "I1[00000000] I2[00000000] I3[00000000] I4[00000000] [pdzscko] B[00000000] L[00000000] R[00000000]"
            header.Append("I1[--------] I2[--------] I3[--------] I4[--------] [FLAGS--] B[--------] L[--------] R[--------]");
            SetTraceHeader(header.ToString());
        }

        /// <summary>
        /// Override trace execution to show registers and track changes
        /// Called before and after each instruction execution
        /// </summary>
        // In this repository a trace line is made by a tracer object that the CPU base class calls
        // (CpuND500.Tracer.cs) and only when a tracer is attached and switched on; the base class then
        // puts the line into the log, the trace file and the trace ring. So this method is called by
        // that tracer, writes into the text it is handed, and has no "is any trace on" test of its own.
        private void TraceExecution(CpuTraceStage traceStage, StringBuilder output)
        {
            if (traceStage == CpuTraceStage.BeforeExecution)
            {
                // Save register values before execution
                _savedI1 = regs.I1;
                _savedI2 = regs.I2;
                _savedI3 = regs.I3;
                _savedI4 = regs.I4;
                _savedFlags = regs.FLAGS;
                _savedL = regs.L;
                _savedB = regs.B;
                _savedR = regs.R;

                // Capture trace info but don't output yet
                CaptureTraceInfo();
            }
            else if (traceStage == CpuTraceStage.AfterExecution)
            {
                // Output everything together with register changes
                OutputTraceWithChanges(output);
            }
        }

        /// <summary>
        /// Capture trace information before execution (don't output yet)
        /// </summary>
        private void CaptureTraceInfo()
        {
            var fi = regs.fetchedInstruction;
            if (fi == null)
            {
                _capturedFirstLine = null;
                _capturedContinuationLines = null;
                return;
            }

            // Get instruction bytes
            int totalBytes = fi.TotalLength;
            byte[] bytes = new byte[totalBytes];
            for (int i = 0; i < totalBytes; i++)
            {
                bytes[i] = (byte)FetchVirtualMemory(fi.StartAddress + (uint)i);
            }

            // Build mnemonic and operands
            string mnemonic = BuildTraceMnemonic(fi);
            string flags = regs.ST.ReadString();  // "ZSCKO" format

            // Build register state string: I1-I4 [FLAGS] B L R
            string regsStr = $"I1[{regs.I1:X8}] I2[{regs.I2:X8}] I3[{regs.I3:X8}] I4[{regs.I4:X8}] [{flags}] " +
                             $"B[{regs.B:X8}] L[{regs.L:X8}] R[{regs.R:X8}]";

            // Format first line with PC, first 6 bytes, disassembly, and registers
            StringBuilder sb = new StringBuilder();
            string pcStr = Numeric.Num2Str(fi.StartAddress);

            // First line: PC + bytes (up to 6) + disassembly + registers
            sb.Append(pcStr.PadRight(PC_WIDTH));
            sb.Append(' ');

            // Format first chunk of bytes
            int firstChunkSize = Math.Min(BYTES_PER_LINE, totalBytes);
            sb.Append(FormatBytes(bytes, 0, firstChunkSize).PadRight(BYTES_WIDTH));
            sb.Append(' ');

            // Disassembly at fixed position
            sb.Append(mnemonic.PadRight(DISASM_WIDTH));
            sb.Append(" | ");
            sb.Append(regsStr);

            _capturedFirstLine = sb.ToString();
            _capturedPC = fi.StartAddress;
            _capturedOpCodeName = fi.Instruction?.OpCodeName ?? "INVALID";
            _capturedOpCode = (ushort)fi.OpCode;

            // Build continuation lines for remaining bytes (if any)
            _capturedContinuationLines = new List<string>();
            int offset = BYTES_PER_LINE;
            while (offset < totalBytes)
            {
                int chunkSize = Math.Min(BYTES_PER_LINE, totalBytes - offset);
                string contLine = new string(' ', PC_WIDTH + 1) + FormatBytes(bytes, offset, chunkSize);
                _capturedContinuationLines.Add(contLine);
                offset += BYTES_PER_LINE;
            }
        }

        /// <summary>
        /// Output captured trace info along with register changes
        /// </summary>
        private void OutputTraceWithChanges(StringBuilder output)
        {
            if (_capturedFirstLine == null) return;

            // Output first line
            output.Append(_capturedFirstLine);

            // Output continuation lines for remaining bytes
            if (_capturedContinuationLines != null)
            {
                foreach (var contLine in _capturedContinuationLines)
                {
                    output.Append('\n').Append(contLine);
                }
            }

            // Build and output register changes line
            bool anyChanged = false;
            StringBuilder changes = new StringBuilder("  -> ");

            // I1-I4 changes
            if (regs.I1 != _savedI1) { changes.Append($"I1={regs.I1:X8} "); anyChanged = true; }
            if (regs.I2 != _savedI2) { changes.Append($"I2={regs.I2:X8} "); anyChanged = true; }
            if (regs.I3 != _savedI3) { changes.Append($"I3={regs.I3:X8} "); anyChanged = true; }
            if (regs.I4 != _savedI4) { changes.Append($"I4={regs.I4:X8} "); anyChanged = true; }

            // Flags change
            if (regs.FLAGS != _savedFlags)
            {
                changes.Append($"[{regs.ST.ReadString()}] ");
                anyChanged = true;
            }

            // B, L, R changes
            if (regs.B != _savedB) { changes.Append($"B={regs.B:X8} "); anyChanged = true; }
            if (regs.L != _savedL) { changes.Append($"L={regs.L:X8} "); anyChanged = true; }
            if (regs.R != _savedR) { changes.Append($"R={regs.R:X8} "); anyChanged = true; }

            if (anyChanged)
            {
                output.Append('\n').Append(changes.ToString().TrimEnd());
            }

            // Also add to trace buffer or file if enabled
            // (The old code built a trace record here - address, instruction name, opcode and the text
            // of the first line plus the changes line - and put it into the old base class's ring and
            // file. The CPU base class of this repository does that itself with the text written
            // above: address and opcode from the trace event, the instruction name from the
            // disassembler. One difference: the text now also holds the lines with the further
            // instruction bytes, which before went to the log only.)

            // Clear captured info
            _capturedFirstLine = null;
            _capturedContinuationLines = null;
        }

        /// <summary>
        /// Format a chunk of bytes as hex string
        /// </summary>
        private string FormatBytes(byte[] bytes, int offset, int count)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < count; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(bytes[offset + i].ToString("X2"));
            }
            return sb.ToString();
        }

        /// <summary>
        /// Build mnemonic string for trace output
        /// Uses instruction data directly rather than disassembler
        /// </summary>
        private string BuildTraceMnemonic(FetchedInstruction fi)
        {
            if (fi.Instruction == null)
                return $"??? (0x{fi.OpCode:X4})";

            StringBuilder sb = new StringBuilder();

            // Data type prefix (if any)
            string dtPrefix = GetDataTypePrefix(fi);
            if (!string.IsNullOrEmpty(dtPrefix))
            {
                if (fi.HasRegisterVariant)
                {
                    // e.g., "w1 :="
                    sb.Append(dtPrefix);
                    sb.Append(fi.TargetRegister);
                    sb.Append(' ');
                }
                else
                {
                    // e.g., "w move"
                    sb.Append(dtPrefix);
                    sb.Append(' ');
                }
            }

            // Mnemonic
            sb.Append(fi.Mnemonic);

            // Check if this is CALL (0xC3) or CALLG (0xB5)
            // For these, arguments (operand index >= 2) should show effective address values
            bool isCallOrCallg = fi.OpCode == 0x00C3 || fi.OpCode == 0x00B5;

            // Operands
            if (fi.OperandCount > 0)
            {
                sb.Append(' ');
                for (int i = 0; i < fi.OperandCount; i++)
                {
                    if (i > 0) sb.Append(',');
                    // For CALL/CALLG: arguments (index >= 2) show effective address value
                    if (isCallOrCallg && i >= 2)
                    {
                        sb.Append(FormatCallArgument(fi.Operands[i]));
                    }
                    else
                    {
                        sb.Append(FormatOperandForTrace(fi.Operands[i], fi.DataType));
                    }
                }
            }

            return sb.ToString();
        }

        /// <summary>
        /// Format CALL/CALLG argument to show effective address value
        /// Arguments are addresses that point to the actual values
        /// </summary>
        private string FormatCallArgument(DecodedOperand op)
        {
            // For arguments with computed effective address, show the value
            if (op.NeedsMemoryRead && op.EffectiveAddress != 0)
            {
                return Numeric.Num2Str(op.EffectiveAddress, len: 4, trim: true);
            }
            // Constants are shown directly
            else if (op.Mode == AddressingMode.CONSTANT || op.Mode == AddressingMode.CONSTANT_SHORT)
            {
                return Numeric.Num2Str((uint)op.ConstantValue, len: 4, trim: true);
            }
            // Non-memory operands (like B.N for local variable) show addressing mode
            else
            {
                return FormatOperandForTrace(op, DataType.W);
            }
        }

        /// <summary>
        /// Get data type prefix from instruction
        /// </summary>
        private string GetDataTypePrefix(FetchedInstruction fi)
        {
            if (fi.Instruction == null) return "";

            var prefixes = fi.Instruction.Prefixes;
            if (prefixes == InstructionPrefixes.NONE) return "";

            // Map DataType enum to string
            return fi.DataType switch
            {
                DataType.BI => "bi",
                DataType.BY => "by",
                DataType.H => "h",
                DataType.W => "w",
                DataType.F => "f",
                DataType.D => "d",
                _ => ""
            };
        }

        /// <summary>
        /// Format operand for trace output
        /// </summary>
        private string FormatOperandForTrace(DecodedOperand op, DataType dataType)
        {
            switch (op.Mode)
            {
                case AddressingMode.CONSTANT_SHORT:
                    // Short constant: 6-bit signed value (-32 to +31)
                    // Sign-extend from 6 bits: values 32-63 become -32 to -1
                    int shortVal = (int)op.ConstantValue;
                    if (shortVal >= 32)
                        shortVal -= 64;  // Two's complement sign extension
                    if (shortVal < 0)
                        return shortVal.ToString();  // "-1", "-32", etc.
                    else
                        return "$" + shortVal.ToString();  // "$0", "$31", etc.

                case AddressingMode.CONSTANT:
                    // Extended constant: check if byte-sized and display as signed if negative
                    if (op.DataSize == DataPartSize.BYTE)
                    {
                        // Byte constant: interpret as signed (-128 to +127)
                        sbyte byteVal = (sbyte)(op.ConstantValue & 0xFF);
                        if (byteVal < 0)
                            return byteVal.ToString();  // "-1", "-128", etc.
                        else
                            return "$" + ((byte)byteVal).ToString();  // "$0", "$127", etc.
                    }
                    // Halfword/Word constants remain unsigned hex
                    return "$" + Numeric.Num2Str((uint)op.ConstantValue, len: 4, trim: true);

                case AddressingMode.LOCAL_SHORT:
                case AddressingMode.LOCAL:
                    return $"B.{Numeric.Num2Str((uint)op.Displacement, len: 2, trim: true)}";

                case AddressingMode.LOCAL_PI:
                    return $"B.{Numeric.Num2Str((uint)op.Displacement, len: 2, trim: true)}(R{op.RegisterNumber})";

                case AddressingMode.LOCAL_IND:
                    return $"IND(B.{Numeric.Num2Str((uint)op.Displacement, len: 2, trim: true)})";

                case AddressingMode.LOCAL_IND_PI:
                    return $"IND(B.{Numeric.Num2Str((uint)op.Displacement, len: 2, trim: true)})(R{op.RegisterNumber})";

                case AddressingMode.RECORD_SHORT:
                case AddressingMode.RECORD:
                    return $"R.{Numeric.Num2Str((uint)op.Displacement, len: 2, trim: true)}";

                case AddressingMode.PREINDEXED:
                    return $"R{op.RegisterNumber}.{Numeric.Num2Str((uint)op.Displacement, len: 2, trim: true)}";

                case AddressingMode.ABSOLUTE:
                    return Numeric.Num2Str(op.AbsoluteAddress, len: 4, trim: false);

                case AddressingMode.ABSOLUTE_PI:
                    return $"{Numeric.Num2Str(op.AbsoluteAddress, len: 4, trim: false)}(R{op.RegisterNumber})";

                case AddressingMode.REGISTER:
                    string prefix = dataType switch
                    {
                        DataType.F => "F",
                        DataType.D => "D",
                        _ => "W"
                    };
                    return $"{prefix}{op.RegisterNumber}";

                default:
                    return $"[?{op.Mode}]";
            }
        }
    }
}
