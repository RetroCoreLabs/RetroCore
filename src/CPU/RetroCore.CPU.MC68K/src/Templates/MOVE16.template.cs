// @MNEMONIC: MOVE16
// @TYPE: Direct
//
// Direct template for MOVE16 instruction (68040+)

// @SECTION: BODY

        /// <summary>
        /// MOVE16 — Move 16 Bytes (68040+).
        /// Atomically moves 16 bytes from (Ax) to (Ay) with post-increment on both.
        /// The addresses are aligned to 16-byte boundaries (low 4 bits ignored).
        ///
        /// Encoding: 1111 0110 0010 0rrr  (mask 0xFFF8, match 0xF620)
        /// Extension word: 1rrr 0000 0000 0000 (Ay in bits 15:12)
        ///
        /// No condition codes affected.
        /// Privileged: No (user mode allowed).
        /// </summary>
        [Opcode(Mask = 0xFFF8, Match = 0xF620, Mnemonic = "MOVE16", Cpu = CpuLevel.M68040, BaseCycles = 4)]
        internal static void OpMOVE16(ref CpuState cpu, ushort opcode)
        {
            int ax = opcode & 7;
            ushort ext = MemoryAccess.FetchWord(ref cpu);
            int ay = (ext >> 12) & 7;

            uint srcAddr = RegisterAccess.ReadA(ref cpu, ax) & 0xFFFFFFF0; // Align to 16-byte boundary
            uint dstAddr = RegisterAccess.ReadA(ref cpu, ay) & 0xFFFFFFF0;

            // Move 16 bytes (4 longwords)
            MemoryAccess.WriteLong(ref cpu, dstAddr, MemoryAccess.ReadLong(ref cpu, srcAddr));
            MemoryAccess.WriteLong(ref cpu, dstAddr + 4, MemoryAccess.ReadLong(ref cpu, srcAddr + 4));
            MemoryAccess.WriteLong(ref cpu, dstAddr + 8, MemoryAccess.ReadLong(ref cpu, srcAddr + 8));
            MemoryAccess.WriteLong(ref cpu, dstAddr + 12, MemoryAccess.ReadLong(ref cpu, srcAddr + 12));

            // Post-increment both: advance to next 16-byte block
            RegisterAccess.WriteA(ref cpu, ax, RegisterAccess.ReadA(ref cpu, ax) + 16);
            RegisterAccess.WriteA(ref cpu, ay, RegisterAccess.ReadA(ref cpu, ay) + 16);

#if CYCLE_ACCURATE
            cpu.Cycles += 4;
#endif
        }

        // ================================================================
        // Cache Operations (68040+) — Stubbed
        // These are supervisor-only cache management instructions.
        // In emulation, caches are not modeled, so these are no-ops.
        // ================================================================

        /// <summary>
        /// CINVL/CINVP/CINVA — Cache Invalidate (68040+).
        /// CPUSHL/CPUSHP/CPUSHA — Cache Push and Invalidate (68040+).
        ///
        /// Encoding: 1111 0100 cc oo orrr
        ///   cc = cache select (00=none, 01=data, 10=instruction, 11=both)
        ///   ooo = operation (001=line, 010=page, 011=all for CINV; 101=line, 110=page, 111=all for CPUSH)
        ///   rrr = address register (for line/page operations)
        ///
        /// Supervisor only. No condition codes affected.
        /// In emulation: no-op (no cache to invalidate/push).
        /// </summary>
        [Opcode(Mask = 0xFF20, Match = 0xF400, Mnemonic = "CINV", Cpu = CpuLevel.M68040, BaseCycles = 4)]
        internal static void OpCINV(ref CpuState cpu, ushort opcode)
        {
            if (cpu.SupervisorFlag == 0)
            {
                throw new Cpu68KTrapException(TrapVector.PrivilegeViolation, cpu.PC, cpu.PPC);
            }
            // No-op in emulation — no cache to invalidate

#if CYCLE_ACCURATE
            cpu.Cycles += 4;
#endif
        }

        [Opcode(Mask = 0xFF20, Match = 0xF420, Mnemonic = "CPUSH", Cpu = CpuLevel.M68040, BaseCycles = 4)]
        internal static void OpCPUSH(ref CpuState cpu, ushort opcode)
        {
            if (cpu.SupervisorFlag == 0)
            {
                throw new Cpu68KTrapException(TrapVector.PrivilegeViolation, cpu.PC, cpu.PPC);
            }
            // No-op in emulation — no cache to push

#if CYCLE_ACCURATE
            cpu.Cycles += 4;
#endif
        }
