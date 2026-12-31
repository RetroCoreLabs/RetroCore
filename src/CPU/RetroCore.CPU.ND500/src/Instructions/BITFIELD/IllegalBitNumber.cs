namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// GETBI, PUTBI, SETBI, CLEBI and GETBF with a bit number or a field outside the operand: data status bits first, then the trap for an illegal operand value.
        /// </summary>
        /// <remarks>
        /// The operand in memory is not written. The status words of the ND-500 microprogram are 001463B (GETBI), 001470B (PUTBI), 001501B (SETBI)
        /// and 001507B (CLEBI); all go on to 005224B, which sets the trap bit. The ND-5000 does the same from 003337B, 003341B, 003344B and 003346B.
        /// GETBF: 001516B, ND-5000 003353B.
        /// </remarks>
        /// <param name="zero">
        /// The Z bit the instruction leaves. C, S and O become 0.
        /// </param>
        /// <param name="instruction">
        /// The name of the instruction, for the log.
        /// </param>
        private void IllegalBitNumber(bool zero, string instruction)
        {
            regs.ST.Z = zero;
            regs.ST.S = false;
            regs.ST.C = false;
            regs.ST.O = false;
            cpu.RaiseTrap(CpuND500.TrapCondition.IOV, regs.PC, 0, $"{instruction} illegal bit number");
        }
    }
}
