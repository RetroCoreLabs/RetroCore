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

            cpu.CacheUse = Mc68040Caches.LineMove;

            // Move 16 bytes (4 longwords)
            MemoryAccess.WriteLong(ref cpu, dstAddr, MemoryAccess.ReadLong(ref cpu, srcAddr));
            MemoryAccess.WriteLong(ref cpu, dstAddr + 4, MemoryAccess.ReadLong(ref cpu, srcAddr + 4));
            MemoryAccess.WriteLong(ref cpu, dstAddr + 8, MemoryAccess.ReadLong(ref cpu, srcAddr + 8));
            MemoryAccess.WriteLong(ref cpu, dstAddr + 12, MemoryAccess.ReadLong(ref cpu, srcAddr + 12));

            // Post-increment both: advance to next 16-byte block
            RegisterAccess.WriteA(ref cpu, ax, RegisterAccess.ReadA(ref cpu, ax) + 16);
            RegisterAccess.WriteA(ref cpu, ay, RegisterAccess.ReadA(ref cpu, ay) + 16);

            cpu.Cycles += 4;
        }

        // ================================================================
        // Cache Operations (68040+), supervisor only.
        // The caches hold no data here, only the lines that are inside: see Mc68040Caches.
        // ================================================================

        /// <summary>
        /// CINVL/CINVP/CINVA — Cache Invalidate (68040+).
        /// CPUSHL/CPUSHP/CPUSHA — Cache Push and Invalidate (68040+).
        ///
        /// Encoding: 1111 0100 ccps srrr
        ///   cc = cache select (00=none, 01=data, 10=instruction, 11=both)
        ///   p = 1 for CPUSH
        ///   ss = scope (01=line, 10=page, 11=all)
        ///   rrr = address register (for line/page operations)
        ///
        /// Supervisor only. No condition codes affected.
        /// </summary>
        [Opcode(Mask = 0xFF20, Match = 0xF400, Mnemonic = "CINV", Cpu = CpuLevel.M68040, BaseCycles = 4)]
        internal static void OpCINV(ref CpuState cpu, ushort opcode)
        {
            if (cpu.SupervisorFlag == 0)
            {
                cpu.PendingTrap = TrapVector.PrivilegeViolation;
                return;
            }
            Mc68040Caches.Clear(ref cpu, opcode, isPush: false);

            cpu.Cycles += 4;
        }

        [Opcode(Mask = 0xFF20, Match = 0xF420, Mnemonic = "CPUSH", Cpu = CpuLevel.M68040, BaseCycles = 4)]
        internal static void OpCPUSH(ref CpuState cpu, ushort opcode)
        {
            if (cpu.SupervisorFlag == 0)
            {
                cpu.PendingTrap = TrapVector.PrivilegeViolation;
                return;
            }
            Mc68040Caches.Clear(ref cpu, opcode, isPush: true);

            cpu.Cycles += 4;
        }
