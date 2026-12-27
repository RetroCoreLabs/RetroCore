//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if false
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RetroCore.CPU.ND100
{
	public partial class CpuND100
	{
		internal void SetTraceHeader()
		{
			base.SetCpuTraceHeader("__PID_  __PIL_ __STST__ |MMU|INT| __EA__ |     __PC__     OPCODE                   |  ASSEMBLY");
		}

		public void AddTextTrace(string txt)
		{
			if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
				Logger.Log($"{txt}, CPU at {Numeric.Num2Str(regs.PC)}", Logger.LogLevel.CPU);

			if (base.CpuTraceEnabled)
			{
				ExecutionTrace trace = new()
				{
					PC = regs.PC,
					Text = FormatTraceLine(regs.PC, txt)
				};
				base.CpuTrace(trace);
			}
		}


		internal string FormatTraceLine(uint PC, string text)
		{
			string mmu = "OFF";
			if (regs.PONI)
			{				
				mmu = regs.SEXI ? "ONx" : "ON ";
			}
			else
			{
				mmu = regs.SEXI ? "OFx" : "OFF"; 
			}


				string interrupt = "OFF";
			if (regs.IONI) interrupt = "ON ";


			string t1 = $"{Numeric.Num2Str(regs.PID)} {regs.PIL.ToString().PadLeft(6)} {regs.currentRegisters.STS.ReadString()} |{mmu}|{interrupt}|";
			string t2 = "       ";
			if ((regs.fetched != null) && (regs.fetched.EffectiveAddress >= 0))
				t2 = Numeric.Num2Str(regs.fetched.EffectiveAddress);

			return $"{t1} {t2}| {text}";
		}
		protected override void TraceExecution()
	{
		if (CpuRegisters.fetchedInstructionRef is FetchedInstruction fi)
			TraceExecution(fi);
	}

	internal void TraceExecution(FetchedInstruction fi)
		{
			ExecutionTrace trace = null;

			string dissasmLine = String.Empty;
			string traceLine = String.Empty;

			if (Logger.IsLogEnabled(Logger.LogLevel.Opcodes) || (base.CpuTraceEnabled))
			{
				dissasmLine = disassembler.DissasmLine((FetchedInstruction)regs.fetched, fi.StartAddress, 3);
				traceLine = FormatTraceLine((ushort)fi.StartAddress, dissasmLine);
			}

			if (Logger.IsLogEnabled(Logger.LogLevel.Opcodes))
			{
				//if (regs.PIL == 12)
				int pcr = regs.PCR[regs.PIL];
				int ring = pcr & 0b11;
				string strx = $"[L:{regs.PIL:00} R:{ring}] ";

				Logger.Log(strx + traceLine, Logger.LogLevel.Opcodes);
			}



			// Create a CPU instruction trace ?
			if (base.CpuTraceEnabled)
			{
				trace = new ExecutionTrace();
				trace.PC = (ushort)fi.StartAddress;

				if (regs.fetched.instruction == null)
				{
					trace.OpCodeName = $"INVALID OPCODE {Numeric.Num2Str(fi.OpCode)}";
				}
				else
				{
					trace.OpCodeName = regs.fetched.instruction.OpCodeName;
				}
				trace.OpCode = regs.fetched.OpCode;
#if _OLD_TRACE_
				string dissasmLine = disassembler.DissasmLine(regs.decodedOpCode, di.StartAddress, 3);
				trace.Text = FormatTraceLine((ushort)di.StartAddress, dissasmLine);
#else
				trace.Text = traceLine;
#endif

				CpuTrace(trace);
			}

		}
	}
}
#endif
