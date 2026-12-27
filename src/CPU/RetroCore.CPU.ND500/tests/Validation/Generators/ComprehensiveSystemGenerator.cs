//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.CPU.ND500.Tests.Validation.Generators
{
    /// <summary>
    /// Comprehensive test generator for SYSTEM instruction class
    /// SYSTEM instructions are supervisor-level operations:
    /// - laddr - Load address
    /// - paddr - Physical address
    /// - ptb - Page table base
    /// - Various interrupt and trap handling
    /// - Memory management operations
    /// </summary>
    public class ComprehensiveSystemGenerator : VariantDrivenGenerator
    {
        public override string InstructionClass => "SYSTEM";

        private const int SIZE_SYSTEM = 2;

        protected override List<ComprehensiveTestScenario> GenerateForVariant(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            string mnemonic = variant.Mnemonic.ToLowerInvariant();

            switch (mnemonic)
            {
                case "laddr":
                    scenarios.AddRange(GenerateLaddrScenarios(variant, dataType));
                    break;
                case "paddr":
                    scenarios.AddRange(GeneratePaddrScenarios(variant, dataType));
                    break;
                case "ptb":
                    scenarios.AddRange(GeneratePtbScenarios(variant, dataType));
                    break;
                case "getb":
                    scenarios.AddRange(GenerateGetbScenarios(variant, dataType));
                    break;
                case "freeb":
                    scenarios.AddRange(GenerateFreebScenarios(variant, dataType));
                    break;
                default:
                    scenarios.Add(CreateGenericSystemScenario(variant, dataType, mnemonic));
                    break;
            }

            return scenarios;
        }

        #region LADDR Scenarios

        private List<ComprehensiveTestScenario> GenerateLaddrScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Load address with various addresses
            uint[] addresses = { 0x1000, 0x2000, 0x8000 };

            for (int i = 0; i < addresses.Length; i++)
            {
                scenarios.Add(CreateLaddrScenario(variant, addresses[i]));
            }

            return scenarios;
        }

        private ComprehensiveTestScenario CreateLaddrScenario(InstructionSpec variant, uint address)
        {
            // LADDR requires type prefix: W1 LADDR <operand> loads address into I1
            // Use direct memory addressing @address (not immediate $address - constants have no address)
            string assembly = $"W1 laddr @{address}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Laddr_{address:X}",
                Category = "Laddr",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "laddr",
                InstructionClass = "SYSTEM",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_SYSTEM;
            scenario.ExpectedRegisters["i1"] = address;

            scenario.Tags.Add("system");
            scenario.Tags.Add("address");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region PADDR Scenarios

        private List<ComprehensiveTestScenario> GeneratePaddrScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            scenarios.Add(CreateGenericSystemScenario(variant, dataType, "paddr"));

            return scenarios;
        }

        #endregion

        #region PTB Scenarios

        private List<ComprehensiveTestScenario> GeneratePtbScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            scenarios.Add(CreateGenericSystemScenario(variant, dataType, "ptb"));

            return scenarios;
        }

        #endregion

        #region GETB Scenarios (Buddy System Heap Allocation)

        // Heap structure constants (offsets from TOS)
        private const uint HEAP_MAXL_OFFSET = 0;      // Max log size allowed
        private const uint HEAP_STAH_OFFSET = 4;      // Start of heap address
        private const uint HEAP_ENDH_OFFSET = 8;      // End of heap address
        private const uint HEAP_FLOG_BASE_OFFSET = 12; // FLOG[0] starts here
        private const uint HEAP_FLOG_ENTRY_SIZE = 4;  // Each FLOG entry is 4 bytes

        // Test addresses
        private const uint HEAP_VARS_BASE = 0x2000;   // TOS points here
        private const uint HEAP_START = 0x8000;       // Heap data starts here
        private const uint HEAP_END = 0x10000;        // Heap data ends here

        private List<ComprehensiveTestScenario> GenerateGetbScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // 1. Basic allocation - exact size available in freelist
            scenarios.Add(CreateGetbBasicAllocationScenario(variant, 1, 3, 0x8000));  // W1 GETB $3, block at 0x8000
            scenarios.Add(CreateGetbBasicAllocationScenario(variant, 1, 0, 0x8000));  // W1 GETB $0, 1-word block
            scenarios.Add(CreateGetbBasicAllocationScenario(variant, 1, 1, 0x8000));  // W1 GETB $1, 2-word block
            scenarios.Add(CreateGetbBasicAllocationScenario(variant, 1, 4, 0x8000));  // W1 GETB $4, 16-word block

            // 2. Register variants (W1-W4)
            scenarios.Add(CreateGetbRegisterVariantScenario(variant, 1, 3));  // W1 GETB $3 -> R1
            scenarios.Add(CreateGetbRegisterVariantScenario(variant, 2, 3));  // W2 GETB $3 -> R2
            scenarios.Add(CreateGetbRegisterVariantScenario(variant, 3, 3));  // W3 GETB $3 -> R3
            scenarios.Add(CreateGetbRegisterVariantScenario(variant, 4, 3));  // W4 GETB $3 -> R4

            // 3. Block splitting - need to split larger block
            scenarios.Add(CreateGetbSplitScenario(variant, 3, 4));  // Request size 3, have size 4 -> split once
            scenarios.Add(CreateGetbSplitScenario(variant, 3, 5));  // Request size 3, have size 5 -> split twice

            // 4. Freelist chain - multiple blocks on freelist
            scenarios.Add(CreateGetbFreelistChainScenario(variant, 3));

            // 5. Error: log_size > MAXL (STO trap)
            scenarios.Add(CreateGetbExceedsMaxlScenario(variant));

            // 6. Error: No blocks available (STO trap)
            scenarios.Add(CreateGetbNoBlocksAvailableScenario(variant));

            return scenarios;
        }

        /// <summary>
        /// Create basic GETB scenario where exact size block is available.
        /// Validates registers AND memory state after GETB execution.
        /// </summary>
        private ComprehensiveTestScenario CreateGetbBasicAllocationScenario(InstructionSpec variant, int targetReg, byte logSize, uint blockAddress)
        {
            string assembly = $"W{targetReg} getb ${logSize}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Getb_Basic_LogSize{logSize}",
                Category = "Getb_Basic",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "getb",
                InstructionClass = "SYSTEM",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,  // Flags unaffected per manual
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            // Initial registers
            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;
            scenario.InitialRegisters["tos"] = HEAP_VARS_BASE;

            // Setup heap structure in memory (big-endian format)
            SetupHeapVariables(scenario, 8);  // MAXL = 8

            // Setup block on freelist with next=0 (single block)
            SetupFreelistBlock(scenario, logSize, blockAddress, 0);

            // === EXPECTED REGISTERS after GETB ===
            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_SYSTEM;
            scenario.ExpectedRegisters[$"i{targetReg}"] = blockAddress;  // Block address in target register
            scenario.ExpectedRegisters["st"] = 0;  // Flags unaffected
            scenario.ExpectedRegisters["tos"] = HEAP_VARS_BASE;  // TOS unchanged

            // === EXPECTED MEMORY after GETB ===
            // FLOG[logSize] should now be 0 (empty after allocation - block was unlinked)
            uint flogOffset = HEAP_VARS_BASE + HEAP_FLOG_BASE_OFFSET + (uint)(logSize * HEAP_FLOG_ENTRY_SIZE);
            SetupExpectedMemoryWord(scenario, flogOffset, 0);

            // Heap variables should be unchanged
            SetupExpectedMemoryWord(scenario, HEAP_VARS_BASE + HEAP_MAXL_OFFSET, 8);
            SetupExpectedMemoryWord(scenario, HEAP_VARS_BASE + HEAP_STAH_OFFSET, HEAP_START);
            SetupExpectedMemoryWord(scenario, HEAP_VARS_BASE + HEAP_ENDH_OFFSET, HEAP_END);

            scenario.Tags.Add("system");
            scenario.Tags.Add("buddy");
            scenario.Tags.Add("heap");
            scenario.Tags.Add("getb");

            scenario.GenerateId();
            return scenario;
        }

        /// <summary>
        /// Create GETB scenario testing different register variants (W1-W4).
        /// Validates registers AND memory state after GETB execution.
        /// </summary>
        private ComprehensiveTestScenario CreateGetbRegisterVariantScenario(InstructionSpec variant, int targetReg, byte logSize)
        {
            string assembly = $"W{targetReg} getb ${logSize}";
            uint blockAddress = 0x8000 + (uint)(targetReg * 0x100);  // Different block for each register

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Getb_Register_W{targetReg}",
                Category = "Getb_RegisterVariant",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "getb",
                InstructionClass = "SYSTEM",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;
            scenario.InitialRegisters["tos"] = HEAP_VARS_BASE;

            SetupHeapVariables(scenario, 8);
            SetupFreelistBlock(scenario, logSize, blockAddress, 0);

            // === EXPECTED REGISTERS after GETB ===
            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_SYSTEM;
            scenario.ExpectedRegisters[$"i{targetReg}"] = blockAddress;
            scenario.ExpectedRegisters["st"] = 0;
            scenario.ExpectedRegisters["tos"] = HEAP_VARS_BASE;

            // === EXPECTED MEMORY after GETB ===
            uint flogOffset = HEAP_VARS_BASE + HEAP_FLOG_BASE_OFFSET + (uint)(logSize * HEAP_FLOG_ENTRY_SIZE);
            SetupExpectedMemoryWord(scenario, flogOffset, 0);  // Freelist now empty

            scenario.Tags.Add("system");
            scenario.Tags.Add("buddy");
            scenario.Tags.Add("getb");
            scenario.Tags.Add("register");

            scenario.GenerateId();
            return scenario;
        }

        /// <summary>
        /// Create GETB scenario requiring block splitting.
        /// Validates registers AND memory state including buddy block placement.
        /// </summary>
        private ComprehensiveTestScenario CreateGetbSplitScenario(InstructionSpec variant, byte requestedLogSize, byte availableLogSize)
        {
            string assembly = $"W1 getb ${requestedLogSize}";
            uint blockAddress = 0x8000;

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Getb_Split_{availableLogSize}to{requestedLogSize}",
                Category = "Getb_Split",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "getb",
                InstructionClass = "SYSTEM",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;
            scenario.InitialRegisters["tos"] = HEAP_VARS_BASE;

            SetupHeapVariables(scenario, 8);

            // Clear the exact size freelist (it should be empty)
            uint exactFlogOffset = HEAP_VARS_BASE + HEAP_FLOG_BASE_OFFSET + (uint)(requestedLogSize * HEAP_FLOG_ENTRY_SIZE);
            SetupInitialMemoryWord(scenario, exactFlogOffset, 0);

            // Put block on larger freelist
            SetupFreelistBlock(scenario, availableLogSize, blockAddress, 0);

            // === EXPECTED REGISTERS after GETB ===
            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_SYSTEM;
            scenario.ExpectedRegisters["i1"] = blockAddress;  // First half is returned
            scenario.ExpectedRegisters["st"] = 0;
            scenario.ExpectedRegisters["tos"] = HEAP_VARS_BASE;

            // === EXPECTED MEMORY after GETB with splitting ===
            // After splitting, buddy blocks go to their respective freelists
            // The splitting process creates buddies at each level from availableLogSize-1 down to requestedLogSize

            // Calculate all buddy positions and expected freelist states
            uint currentBuddyNext = 0;  // Track chaining
            for (byte splitLevel = (byte)(availableLogSize - 1); splitLevel >= requestedLogSize; splitLevel--)
            {
                uint buddySizeWords = (uint)(1 << splitLevel);
                uint buddySizeBytes = buddySizeWords * 4;
                uint buddyAddress = blockAddress + buddySizeBytes;

                // Each buddy becomes head of FLOG[splitLevel]
                uint flogOffset = HEAP_VARS_BASE + HEAP_FLOG_BASE_OFFSET + (uint)(splitLevel * HEAP_FLOG_ENTRY_SIZE);
                SetupExpectedMemoryWord(scenario, flogOffset, buddyAddress);

                // Buddy's next pointer should be 0 (was empty before)
                SetupExpectedMemoryWord(scenario, buddyAddress, 0);
            }

            // Larger freelist should now be empty
            uint largerFlogOffset = HEAP_VARS_BASE + HEAP_FLOG_BASE_OFFSET + (uint)(availableLogSize * HEAP_FLOG_ENTRY_SIZE);
            SetupExpectedMemoryWord(scenario, largerFlogOffset, 0);

            scenario.Tags.Add("system");
            scenario.Tags.Add("buddy");
            scenario.Tags.Add("getb");
            scenario.Tags.Add("split");

            scenario.GenerateId();
            return scenario;
        }

        /// <summary>
        /// Create GETB scenario with freelist chain (multiple blocks).
        /// Validates registers AND memory state including freelist pointer update.
        /// </summary>
        private ComprehensiveTestScenario CreateGetbFreelistChainScenario(InstructionSpec variant, byte logSize)
        {
            string assembly = $"W1 getb ${logSize}";
            uint block1 = 0x8000;
            uint block2 = 0x8100;

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Getb_FreelistChain",
                Category = "Getb_Chain",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "getb",
                InstructionClass = "SYSTEM",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;
            scenario.InitialRegisters["tos"] = HEAP_VARS_BASE;

            SetupHeapVariables(scenario, 8);

            // Setup chain: FLOG[logSize] -> block1 -> block2 -> 0
            uint flogOffset = HEAP_VARS_BASE + HEAP_FLOG_BASE_OFFSET + (uint)(logSize * HEAP_FLOG_ENTRY_SIZE);
            SetupInitialMemoryWord(scenario, flogOffset, block1);
            SetupInitialMemoryWord(scenario, block1, block2);  // block1.next = block2
            SetupInitialMemoryWord(scenario, block2, 0);       // block2.next = 0

            // === EXPECTED REGISTERS after GETB ===
            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_SYSTEM;
            scenario.ExpectedRegisters["i1"] = block1;  // First block returned
            scenario.ExpectedRegisters["st"] = 0;
            scenario.ExpectedRegisters["tos"] = HEAP_VARS_BASE;

            // === EXPECTED MEMORY after GETB ===
            // FLOG[logSize] should now point to block2 (block1 was unlinked)
            SetupExpectedMemoryWord(scenario, flogOffset, block2);
            // block2's next pointer remains 0
            SetupExpectedMemoryWord(scenario, block2, 0);

            scenario.Tags.Add("system");
            scenario.Tags.Add("buddy");
            scenario.Tags.Add("getb");
            scenario.Tags.Add("chain");

            scenario.GenerateId();
            return scenario;
        }

        /// <summary>
        /// Create GETB scenario where log_size exceeds MAXL (STO trap)
        /// </summary>
        private ComprehensiveTestScenario CreateGetbExceedsMaxlScenario(InstructionSpec variant)
        {
            byte maxl = 4;
            byte requestedLogSize = 5;  // Exceeds MAXL
            string assembly = $"W1 getb ${requestedLogSize}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Getb_ExceedsMaxl",
                Category = "Getb_Trap",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "getb",
                InstructionClass = "SYSTEM",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.StackOverflow,  // STO trap
                ValidateNoTrap = false,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;
            scenario.InitialRegisters["tos"] = HEAP_VARS_BASE;

            SetupHeapVariables(scenario, maxl);

            // PC should not advance on trap
            scenario.ExpectedRegisters["pc"] = DefaultPC;

            scenario.Tags.Add("system");
            scenario.Tags.Add("buddy");
            scenario.Tags.Add("getb");
            scenario.Tags.Add("trap");
            scenario.Tags.Add("sto");

            scenario.GenerateId();
            return scenario;
        }

        /// <summary>
        /// Create GETB scenario where no blocks are available (STO trap)
        /// </summary>
        private ComprehensiveTestScenario CreateGetbNoBlocksAvailableScenario(InstructionSpec variant)
        {
            byte logSize = 3;
            string assembly = $"W1 getb ${logSize}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Getb_NoBlocksAvailable",
                Category = "Getb_Trap",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "getb",
                InstructionClass = "SYSTEM",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.StackOverflow,  // STO trap
                ValidateNoTrap = false,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;
            scenario.InitialRegisters["tos"] = HEAP_VARS_BASE;

            // Setup heap with all freelists empty
            SetupHeapVariablesAllEmpty(scenario, 8);

            // PC should not advance on trap
            scenario.ExpectedRegisters["pc"] = DefaultPC;

            scenario.Tags.Add("system");
            scenario.Tags.Add("buddy");
            scenario.Tags.Add("getb");
            scenario.Tags.Add("trap");
            scenario.Tags.Add("sto");

            scenario.GenerateId();
            return scenario;
        }

        #region GETB Heap Setup Helpers

        /// <summary>
        /// Setup heap variables structure in memory (big-endian)
        /// </summary>
        private void SetupHeapVariables(ComprehensiveTestScenario scenario, byte maxl)
        {
            // MAXL at TOS+0
            SetupInitialMemoryWord(scenario, HEAP_VARS_BASE + HEAP_MAXL_OFFSET, maxl);

            // STAH at TOS+4
            SetupInitialMemoryWord(scenario, HEAP_VARS_BASE + HEAP_STAH_OFFSET, HEAP_START);

            // ENDH at TOS+8
            SetupInitialMemoryWord(scenario, HEAP_VARS_BASE + HEAP_ENDH_OFFSET, HEAP_END);

            // Initialize all FLOG entries to 0 (empty)
            for (int i = 0; i <= maxl; i++)
            {
                uint flogOffset = HEAP_VARS_BASE + HEAP_FLOG_BASE_OFFSET + (uint)(i * HEAP_FLOG_ENTRY_SIZE);
                SetupInitialMemoryWord(scenario, flogOffset, 0);
            }
        }

        /// <summary>
        /// Setup heap variables with all freelists empty
        /// </summary>
        private void SetupHeapVariablesAllEmpty(ComprehensiveTestScenario scenario, byte maxl)
        {
            SetupHeapVariables(scenario, maxl);
            // All FLOG entries already set to 0 by SetupHeapVariables
        }

        /// <summary>
        /// Setup a block on a freelist
        /// </summary>
        private void SetupFreelistBlock(ComprehensiveTestScenario scenario, byte logSize, uint blockAddress, uint nextBlock)
        {
            // Set FLOG[logSize] to point to block
            uint flogOffset = HEAP_VARS_BASE + HEAP_FLOG_BASE_OFFSET + (uint)(logSize * HEAP_FLOG_ENTRY_SIZE);
            SetupInitialMemoryWord(scenario, flogOffset, blockAddress);

            // Set block's next pointer
            SetupInitialMemoryWord(scenario, blockAddress, nextBlock);
        }

        /// <summary>
        /// Setup initial memory with a 32-bit word value (big-endian)
        /// </summary>
        private void SetupInitialMemoryWord(ComprehensiveTestScenario scenario, uint address, uint value)
        {
            // Big-endian: high byte first
            scenario.InitialMemory[address + 0] = (value >> 24) & 0xFF;
            scenario.InitialMemory[address + 1] = (value >> 16) & 0xFF;
            scenario.InitialMemory[address + 2] = (value >> 8) & 0xFF;
            scenario.InitialMemory[address + 3] = value & 0xFF;
        }

        /// <summary>
        /// Setup expected memory with a 32-bit word value (big-endian)
        /// </summary>
        private void SetupExpectedMemoryWord(ComprehensiveTestScenario scenario, uint address, uint value)
        {
            // Big-endian: high byte first
            scenario.ExpectedMemory[address + 0] = (value >> 24) & 0xFF;
            scenario.ExpectedMemory[address + 1] = (value >> 16) & 0xFF;
            scenario.ExpectedMemory[address + 2] = (value >> 8) & 0xFF;
            scenario.ExpectedMemory[address + 3] = value & 0xFF;
        }

        #endregion

        #endregion

        #region FREEB Scenarios (Buddy System Heap Deallocation)

        private const int SIZE_FREEB = 4;  // FREEB instruction size with operands

        private List<ComprehensiveTestScenario> GenerateFreebScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // 1. Basic free - return block to empty freelist
            scenarios.Add(CreateFreebBasicScenario(variant, 3, 0x8000));  // FREEB $3, block at 0x8000
            scenarios.Add(CreateFreebBasicScenario(variant, 0, 0x8000));  // FREEB $0, 1-word block
            scenarios.Add(CreateFreebBasicScenario(variant, 4, 0x8000));  // FREEB $4, 16-word block

            // 2. Free to non-empty freelist (chaining)
            scenarios.Add(CreateFreebChainScenario(variant, 3));

            // 3. An element with no address: constant or register -> illegal operand specifier.
            scenarios.Add(CreateFreebIllegalElementScenario(variant, "Constant", "$0x8000"));
            scenarios.Add(CreateFreebIllegalElementScenario(variant, "Register", "I1"));

            return scenarios;
        }

        /// <summary>
        /// Create basic FREEB scenario - return block to empty freelist.
        /// Validates registers AND memory state after FREEB execution.
        /// </summary>
        private ComprehensiveTestScenario CreateFreebBasicScenario(InstructionSpec variant, byte logSize, uint blockAddress)
        {
            // FREEB format: freeb <log_size>, <element>. The element is the addressed location
            // itself (access code "s", manual 15.14; B30 FREEB_1 takes it with LADDR), so it is
            // named by an absolute address. A constant has no address and is illegal for write
            // access (8.12) - see CreateFreebIllegalElementScenario.
            string assembly = $"freeb ${logSize}, 0x{blockAddress:X}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Freeb_Basic_LogSize{logSize}",
                Category = "Freeb_Basic",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "freeb",
                InstructionClass = "SYSTEM",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,  // Flags unaffected per manual
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            // Initial registers
            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;
            scenario.InitialRegisters["tos"] = HEAP_VARS_BASE;

            // Setup heap with empty freelist for this size
            SetupHeapVariables(scenario, 8);

            // === EXPECTED REGISTERS after FREEB ===
            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_FREEB;
            scenario.ExpectedRegisters["st"] = 0;  // Flags unaffected
            scenario.ExpectedRegisters["tos"] = HEAP_VARS_BASE;

            // === EXPECTED MEMORY after FREEB ===
            // Block should now be head of FLOG[logSize]
            uint flogOffset = HEAP_VARS_BASE + HEAP_FLOG_BASE_OFFSET + (uint)(logSize * HEAP_FLOG_ENTRY_SIZE);
            SetupExpectedMemoryWord(scenario, flogOffset, blockAddress);

            // Block's next pointer should be 0 (was empty freelist)
            SetupExpectedMemoryWord(scenario, blockAddress, 0);

            scenario.Tags.Add("system");
            scenario.Tags.Add("buddy");
            scenario.Tags.Add("heap");
            scenario.Tags.Add("freeb");

            scenario.GenerateId();
            return scenario;
        }

        /// <summary>
        /// Create FREEB scenario - return block to non-empty freelist (chaining).
        /// Validates registers AND memory state including chain linkage.
        /// </summary>
        private ComprehensiveTestScenario CreateFreebChainScenario(InstructionSpec variant, byte logSize)
        {
            uint newBlock = 0x8000;
            uint existingBlock = 0x8100;

            // FREEB format: freeb <log_size>, <element> - the element by its address, see above.
            string assembly = $"freeb ${logSize}, 0x{newBlock:X}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Freeb_Chain_LogSize{logSize}",
                Category = "Freeb_Chain",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "freeb",
                InstructionClass = "SYSTEM",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;
            scenario.InitialRegisters["tos"] = HEAP_VARS_BASE;

            // Setup heap with one block already on freelist
            SetupHeapVariables(scenario, 8);
            uint flogOffset = HEAP_VARS_BASE + HEAP_FLOG_BASE_OFFSET + (uint)(logSize * HEAP_FLOG_ENTRY_SIZE);
            SetupInitialMemoryWord(scenario, flogOffset, existingBlock);
            SetupInitialMemoryWord(scenario, existingBlock, 0);  // existingBlock.next = 0

            // === EXPECTED REGISTERS after FREEB ===
            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_FREEB;
            scenario.ExpectedRegisters["st"] = 0;
            scenario.ExpectedRegisters["tos"] = HEAP_VARS_BASE;

            // === EXPECTED MEMORY after FREEB ===
            // newBlock should now be head of FLOG[logSize]
            SetupExpectedMemoryWord(scenario, flogOffset, newBlock);
            // newBlock.next should point to existingBlock (old head)
            SetupExpectedMemoryWord(scenario, newBlock, existingBlock);
            // existingBlock.next remains 0
            SetupExpectedMemoryWord(scenario, existingBlock, 0);

            scenario.Tags.Add("system");
            scenario.Tags.Add("buddy");
            scenario.Tags.Add("freeb");
            scenario.Tags.Add("chain");

            scenario.GenerateId();
            return scenario;
        }

        /// <summary>
        /// FREEB whose element is a constant or a register: neither has an address to append to
        /// the freelist, and constants are illegal for write access (manual 8.12), so the
        /// instruction raises IOS (ST2 bit 34, non-ignorable).
        /// </summary>
        private ComprehensiveTestScenario CreateFreebIllegalElementScenario(InstructionSpec variant, string what, string element)
        {
            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Freeb_IllegalElement_{what}",
                Category = "Freeb_Illegal",
                Assembly = $"freeb $3, {element}",
                DataType = "W",
                Mnemonic = "freeb",
                InstructionClass = "SYSTEM",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedTrap = TrapType.IllegalOperandSpecifier,
                ExpectedTrapBits = 1UL << 34,
                ValidateNoTrap = false,
            };
            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;
            scenario.InitialRegisters["tos"] = HEAP_VARS_BASE;
            SetupHeapVariables(scenario, 8);
            scenario.Tags.Add("system");
            scenario.Tags.Add("freeb");
            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region Helper

        /// <summary>
        /// SYSTEM-class instructions that are NOT privileged, so the catch-all below must not
        /// expect an Illegal Instruction Code trap for them.
        /// </summary>
        /// <remarks>
        /// TUTTI is the proven case and the reason this set exists. Manual ch.16.1 says
        /// unprivileged users are not allowed to run in SOLO for more than 256 cycles - a rule
        /// that only means something if unprivileged code can execute SOLO and TUTTI at all, and
        /// which the whole DT timeout mechanism is built around. The ND-5000 control store has no
        /// privilege test in either microroutine, this repository's own Tutti.cs enforces none,
        /// and TrapConditionSpec.cs lists tutti's conditions as DT and DE with no IIC. The
        /// expectation of IIC came from this catch-all alone and contradicted all four.
        ///
        /// DCC, PCC and DDIRT are here for the same reason and on the same evidence, which was
        /// already written down in nd500x's conformance quarantine before this set existed:
        ///   DCC   - manual 16.10 has no "Privileged instruction" line and says "Trap conditions:
        ///           None"; control store DCC (000720) -> DCC_IC (012275) -> the cache-clear
        ///           subroutines, with no PIA test in the path.
        ///   PCC   - manual 16.12, same shape; control store PCC (000717) -> PCC_IC (012273) ->
        ///           CLR_IC, no PIA test.
        ///   DDIRT - manual 16.11, no privileged line, "Trap Conditions: None". MICROCODE NOT
        ///           CHECKED: there is no DDIRT label in MICRO-5800-B30.LABE, so this one rests
        ///           on the manual plus its two siblings above having no privilege test.
        /// The manual marks privileged instructions EXPLICITLY (15.17 CLINIT, 16.13 DMON), so the
        /// absence of that line is evidence rather than silence.
        ///
        /// SOLO is not listed here because it is CONTROL class, not SYSTEM, so it never reaches
        /// this helper.
        ///
        /// Nothing else is added on suspicion: instructions.json carries no privilege flag, so
        /// any other entry would be a guess. An instruction stays in the privileged default until
        /// someone checks it against the manual or the control store, as these four were.
        /// </remarks>
        private static readonly HashSet<string> UnprivilegedSystemInstructions =
            new HashSet<string>(System.StringComparer.OrdinalIgnoreCase)
            { "tutti", "dcc", "pcc", "ddirt" };

        /// <summary>
        /// Encoded length of a no-operand SYSTEM instruction: a bare two-byte opcode, e.g. TUTTI
        /// = 0xFE01 (SOLO = 0xFE00 is the same shape over in CONTROL, where the generator calls
        /// the same number SIZE_CONTROL).
        /// </summary>
        private const uint SIZE_SYSTEM_NO_OPERANDS = 2;

        private ComprehensiveTestScenario CreateGenericSystemScenario(InstructionSpec variant, string dataType, string mnemonic)
        {
            string assembly = mnemonic;
            bool isPrivileged = !UnprivilegedSystemInstructions.Contains(mnemonic);

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"{mnemonic}_Default",
                Category = mnemonic,
                Assembly = assembly,
                DataType = "W",
                Mnemonic = mnemonic,
                InstructionClass = "SYSTEM",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                // Privileged instructions raise IIC when executed in user mode. An unprivileged
                // one simply runs - see UnprivilegedSystemInstructions for why TUTTI is not in
                // this class of expectation.
                ExpectedTrap = isPrivileged ? TrapType.IllegalInstructionCode : TrapType.None,
                ValidateNoTrap = !isPrivileged,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;

            // A privileged instruction traps before it completes, so PC stays put. An
            // unprivileged one executes and PC advances past it.
            scenario.ExpectedRegisters["pc"] = isPrivileged
                ? DefaultPC
                : DefaultPC + SIZE_SYSTEM_NO_OPERANDS;

            scenario.Tags.Add("system");
            if (isPrivileged)
            {
                scenario.Tags.Add("supervisor");
                scenario.Tags.Add("trap");
            }

            scenario.GenerateId();
            return scenario;
        }

        #endregion
    }
}
