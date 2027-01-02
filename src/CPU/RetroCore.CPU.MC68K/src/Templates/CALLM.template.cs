// @MNEMONIC: CALLM
// @TYPE: Direct
//
// CALLM and RTM, which only the 68020 has. Written from appendix D of the "MC68020 32-Bit Microprocessor User's Manual"
// (Motorola, 1984) and the two pages of the "M68000 Family Programmer's Reference Manual".

// @SECTION: BODY

        // The module descriptor (figure D-1) and the frame on the stack (figure D-3).
        private const uint ModuleEntry = 4;
        private const uint ModuleDataArea = 8;
        private const uint FrameOfArguments = 4;
        private const uint FrameOfDescriptor = 8;
        private const uint FrameOfProgram = 12;
        private const uint FrameOfDataArea = 16;
        private const uint FrameOfStack = 20;
        private const uint ModuleFrameBytes = 24;

        /// <summary>
        /// CALLM: calls a module. Its descriptor is at the effective address; a frame on the stack keeps what RTM gives back.
        /// </summary>
        [Opcode(Mask = 0xFFC0, Match = 0x06C0, Mnemonic = "CALLM", Cpu = CpuLevel.M68020, BaseCycles = 30,
            SourceEA = ValidEA.Control)]
        internal static void OpCALLM(ref CpuState cpu, ushort opcode)
        {
            if (!HasModules(ref cpu))
            {
                cpu.PendingTrap = TrapVector.IllegalInstruction;
                return;
            }

            uint argumentBytes = (uint)MemoryAccess.FetchWord(ref cpu) & 0xFF;
            uint descriptor = EAExecute.GetEffectiveAddress(ref cpu, EADecoder.GetMode(opcode), EADecoder.GetRegister(opcode), OperationSize.Long);
            uint control = MemoryAccess.ReadLong(ref cpu, descriptor) >> 16;
            if (!IsKnownModule(control))
            {
                cpu.PendingTrap = TrapVector.FormatError;
                return;
            }

            uint entry = MemoryAccess.ReadLong(ref cpu, descriptor + ModuleEntry);
            uint dataArea = MemoryAccess.ReadLong(ref cpu, descriptor + ModuleDataArea);
            uint back = cpu.PC;
            uint stack = RegisterAccess.ReadA(ref cpu, 7);
            uint frame = stack - ModuleFrameBytes;

            // The first word of the module names the register of its data area, as the last digit of RTM does.
            cpu.PC = entry;
            int register = MemoryAccess.FetchWord(ref cpu) >> 12;

            // The stack pointer is written for both options: the timing table has six writes for every CALLM of type $00.
            MemoryAccess.WriteLong(ref cpu, frame, (control << 16) | SRHelpers.GetCCR(ref cpu));
            MemoryAccess.WriteLong(ref cpu, frame + FrameOfArguments, argumentBytes << 16);
            MemoryAccess.WriteLong(ref cpu, frame + FrameOfDescriptor, descriptor);
            MemoryAccess.WriteLong(ref cpu, frame + FrameOfProgram, back);
            MemoryAccess.WriteLong(ref cpu, frame + FrameOfDataArea, ReadModuleRegister(ref cpu, register));
            MemoryAccess.WriteLong(ref cpu, frame + FrameOfStack, stack);

            // The stack pointer comes last, so a module that does not want its data area can name A7 (appendix D.1.1).
            WriteModuleRegister(ref cpu, register, dataArea);
            RegisterAccess.WriteA(ref cpu, 7, frame);
            cpu.FlowChangeFlag = 1;
            cpu.Cycles += 30;
        }

        /// <summary>
        /// RTM: goes back to the program that called the module, and takes the arguments off its stack.
        /// </summary>
        [Opcode(Mask = 0xFFF0, Match = 0x06C0, Mnemonic = "RTM", Cpu = CpuLevel.M68020, BaseCycles = 19)]
        internal static void OpRTM(ref CpuState cpu, ushort opcode)
        {
            if (!HasModules(ref cpu))
            {
                cpu.PendingTrap = TrapVector.IllegalInstruction;
                return;
            }

            uint frame = RegisterAccess.ReadA(ref cpu, 7);
            uint control = MemoryAccess.ReadLong(ref cpu, frame);
            if (!IsKnownModule(control >> 16))
            {
                cpu.PendingTrap = TrapVector.FormatError;
                return;
            }

            uint argumentBytes = (MemoryAccess.ReadLong(ref cpu, frame + FrameOfArguments) >> 16) & 0xFF;
            uint back = MemoryAccess.ReadLong(ref cpu, frame + FrameOfProgram);
            uint dataArea = MemoryAccess.ReadLong(ref cpu, frame + FrameOfDataArea);

            SRHelpers.SetCCR(ref cpu, (byte)control);
            WriteModuleRegister(ref cpu, opcode & 0xF, dataArea);
            RegisterAccess.WriteA(ref cpu, 7, frame + ModuleFrameBytes + argumentBytes);
            cpu.PC = back;
            cpu.FlowChangeFlag = 1;
            cpu.Cycles += 19;
        }

        // MC68030 User's Manual, section 12.1.3: that processor takes the unimplemented instruction exception, and no later
        // one has the two either.
        private static bool HasModules(ref CpuState cpu) => cpu.Is020Plus != 0 && cpu.IsAfter020 == 0;

        // The high word of the control long: the options in bits 15-13, 000 or 100, and the type in bits 12-8. Type $01 asks
        // hardware outside the processor for other access rights, in the CPU space. No machine has such hardware, and
        // without an answer it is a format error as well (appendix D.2).
        private static bool IsKnownModule(uint control) => (control & 0x7F00) == 0;

        // D0 to D7 are 0 to 7 and A0 to A7 are 8 to 15.
        private static uint ReadModuleRegister(ref CpuState cpu, int register)
        {
            return register < 8 ? RegisterAccess.ReadD(ref cpu, register) : RegisterAccess.ReadA(ref cpu, register - 8);
        }

        private static void WriteModuleRegister(ref CpuState cpu, int register, uint value)
        {
            if (register < 8) RegisterAccess.WriteD(ref cpu, register, value, OperationSize.Long);
            else RegisterAccess.WriteA(ref cpu, register - 8, value);
        }
