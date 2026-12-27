//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Read-only ROOT-CAUSE diagnostic for the 8 corpus divergences: asks the functional
    /// ND-500 decoder what mnemonic/operands it decodes the divergent opcode bytes into, so the
    /// finding names the exact functional-side interpretation (not a guess). Decodes only - no
    /// execution, no state change, no edits to functional code.
    /// </summary>
    [TestFixture]
    public class FunctionalDecodeDiagTests
    {
        private const uint Program = 0x5000;

        private static CpuND500 NewCpu(out GenericMachineMemory mem)
        {
            mem = new GenericMachineMemory(1 * 1024 * 1024);
#pragma warning disable CS0618 // SystemBusAdapter deprecated - minimal bare-CPU bus
            SystemBusAdapter bus = new SystemBusAdapter(mem);
#pragma warning restore CS0618
            return new CpuND500(new RetroCore.CPU.ND500.Registers(), bus);
        }

        [Test]
        public void Divergent_Opcodes_FunctionalDecode_Reported()
        {
            // The divergent corpus forms (micro opcode + operand bytes) and, for reference, the
            // effect the microword B30 produces.
            (string micro, byte[] code)[] cases =
            {
                ("OR W1 0x33",  new byte[] { 0xA0, 0x33 }),
                ("ADD W1 +2",   new byte[] { 0x54, 0x02 }),
                ("SUB W1 -3",   new byte[] { 0x60, 0x03 }),
                ("MUL W1 *6",   new byte[] { 0x6C, 0x06 }),
                ("DIV W1 /5",   new byte[] { 0xE8, 0x05 }),
                // For contrast, two forms that AGREE, to show what a correctly-shared decode looks like.
                ("AND W1 0x0F", new byte[] { 0xE4, 0x0F }),
                ("XOR W1 R2",   new byte[] { 0xA4, 0xD1 }),
            };

            TestContext.Out.WriteLine("=== functional ND-500 decode of corpus opcodes ===");
            foreach ((string micro, byte[] code) in cases)
            {
                CpuND500 cpu = NewCpu(out GenericMachineMemory mem);
                for (uint i = 0; i < code.Length; i++)
                {
                    mem.WriteMemory(Program + i, code[i]);
                }
                mem.WriteMemory(Program + (uint)code.Length, 0x03);

                FetchedInstruction fi = cpu.FetchInstruction(Program);
                string operands = "";
                for (int i = 0; i < fi.OperandCount; i++)
                {
                    DecodedOperand op = fi.Operands[i];
                    operands += op == null ? " <null>" : $" [{op.Mode}]";
                }
                TestContext.Out.WriteLine(
                    $"{micro,-12} bytes={System.BitConverter.ToString(code),-7} -> " +
                    $"mnemonic='{fi.Mnemonic}' opcode=0x{fi.OpCode:X2} len={fi.TotalLength} " +
                    $"class={fi.InstructionClass} ops={fi.OperandCount}{operands}");
            }

            Assert.Pass("diagnostic - see output for the functional decode of each opcode");
        }
    }
}
