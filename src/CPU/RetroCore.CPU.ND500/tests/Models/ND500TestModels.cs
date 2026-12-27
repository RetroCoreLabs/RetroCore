//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace RetroCore.CPU.ND500.Tests.Models
{
    /// <summary>
    /// Represents a single ND-500 instruction test case in JSON format
    /// Similar to SingleStepTests format used for 8086/MC68K testing
    /// </summary>
    public class ND500Test
    {
        /// <summary>
        /// Human-readable test name (e.g., "+_ADD_Positive", "shl_SHL_Basic")
        /// This is the display name for the test
        /// </summary>
        [JsonProperty("name")]
        public string Name { get; set; }

        /// <summary>
        /// Assembly source code for validation (e.g., "W1 + $50", "w shl I1,1")
        /// If null, Name is used as the assembly source (backward compatible)
        /// </summary>
        [JsonProperty("assembly", NullValueHandling = NullValueHandling.Ignore)]
        public string Assembly { get; set; }

        /// <summary>
        /// Instruction bytes as integer array for JSON compatibility
        /// </summary>
        [JsonProperty("bytes")]
        public int[] Bytes { get; set; }

        /// <summary>
        /// Expected disassembly output (optional, for round-trip validation)
        /// If specified, the disassembler output is compared against this
        /// </summary>
        [JsonProperty("disassembly", NullValueHandling = NullValueHandling.Ignore)]
        public string Disassembly { get; set; }

        /// <summary>
        /// Initial CPU and memory state before instruction execution
        /// </summary>
        [JsonProperty("initial")]
        public ND500State Initial { get; set; }

        /// <summary>
        /// Expected CPU and memory state after instruction execution
        /// Uses sparse representation - only registers/memory that changed
        /// </summary>
        [JsonProperty("final")]
        public ND500State Final { get; set; }

        /// <summary>
        /// Optional test index for tracking
        /// </summary>
        [JsonProperty("idx", NullValueHandling = NullValueHandling.Ignore)]
        public int? Idx { get; set; }

        /// <summary>
        /// Optional test hash for validation
        /// </summary>
        [JsonProperty("hash", NullValueHandling = NullValueHandling.Ignore)]
        public string Hash { get; set; }

        /// <summary>
        /// Maximum number of instructions to execute in this test
        /// Default: 1 (execute single instruction only)
        /// Set to N to execute up to N instructions in sequence (e.g., CALL → ENTS → RET = 3)
        /// Useful for testing multi-instruction sequences like subroutine calls
        /// </summary>
        [JsonProperty("maxInstructions", DefaultValueHandling = DefaultValueHandling.Ignore)]
        public int MaxInstructions { get; set; } = 1;

        /// <summary>
        /// Enable strict memory validation mode
        /// Default: false (only validate explicitly listed memory locations in final.ram)
        /// Set to true to detect unexpected memory writes (any memory change not in final.ram is reported as an error)
        /// Useful for catching stack corruption, buffer overflows, or unintended side effects
        /// </summary>
        [JsonProperty("strictMemory", DefaultValueHandling = DefaultValueHandling.Ignore)]
        public bool StrictMemory { get; set; } = false;

        /// <summary>
        /// Indicates this test requires CALL context setup before execution.
        /// When true, the test framework should set PendingCallReturnAddress and
        /// PendingCallArgCount to simulate a CALL instruction having just executed.
        /// Required for testing ENT* instructions without triggering ISE trap.
        /// </summary>
        [JsonProperty("requiresCallContext", DefaultValueHandling = DefaultValueHandling.Ignore)]
        public bool RequiresCallContext { get; set; } = false;

        /// <summary>
        /// Expected trap type for this test.
        /// null = no trap expected (instruction completes normally)
        /// Non-null = trap expected with this type (e.g., "DivisionByZero", "IllegalOperandSpecifier")
        /// Test passes if actual trap matches expected trap type.
        /// </summary>
        [JsonProperty("expectedTrap", NullValueHandling = NullValueHandling.Ignore)]
        public string ExpectedTrap { get; set; }
        /// <summary>
        /// Exact ND-500 trap condition bits expected; null = not pinned.
        /// </summary>
        /// <remarks>
        /// <see cref="ExpectedTrap"/> names one status bit per token (ND-05.009.4
        /// section 6.5). It used to be a five-token enum that lumped several bits
        /// together (FloatException for IVO(11), FU(13) and FO(14); IllegalOperandValue
        /// for both IOV(16) and IOS(34)) and had no token for O(9), integer overflow - the bit that was wrong
        /// in ADD2 and fourteen other sites. This pins the exact condition.
        /// Bits run 0..41, so the value is lossless as a JSON number
        /// (2^41 &lt; 2^53) and the C runner reads it via cJSON valuedouble.
        /// </remarks>
        [JsonProperty("expectedTrapBits", NullValueHandling = NullValueHandling.Ignore)]
        public ulong? ExpectedTrapBits { get; set; }

        /// <summary>
        /// Mask of status (ST) bits the runner does not compare; null = every bit compared.
        /// </summary>
        /// <remarks>
        /// Owner decision: a value ND-05.009.4 leaves open is not tested. Example: the C and O
        /// bits after a float divide by zero (6.5.1 gives only the result value). The mask is in
        /// ST1 bit numbers, the same in this runner (64-bit ST, ST1 in the low half) and in the
        /// nd500x runner (test/test_conformance.c, "st" = ST1). Every bit not in the mask is
        /// still compared.
        /// </remarks>
        [JsonProperty("stUnchecked", NullValueHandling = NullValueHandling.Ignore)]
        public uint? StUnchecked { get; set; }

        // ═══════════════════════════════════════════════════════════════════
        // NEGATIVE TEST INFRASTRUCTURE
        // These fields support "expected-to-fail" tests that verify the test
        // framework correctly detects validation failures (prevents false positives)
        // ═══════════════════════════════════════════════════════════════════

        /// <summary>
        /// Marks this test as a "negative test" (expected to fail validation).
        /// When true, the test framework expects validation to FAIL.
        /// A passing negative test means the framework correctly detected an error.
        /// A failing negative test (validation passed) indicates a bug in the framework.
        /// Default: false (normal test behavior)
        /// </summary>
        [JsonProperty("isNegativeTest", DefaultValueHandling = DefaultValueHandling.Ignore)]
        public bool IsNegativeTest { get; set; } = false;

        /// <summary>
        /// Type of intentional error injected in this negative test.
        /// Only meaningful when IsNegativeTest is true.
        /// Values:
        ///   - "wrong_flag": Expected flags (Z, S, C, K, O) are intentionally incorrect
        ///   - "wrong_register": Expected register value is intentionally incorrect
        ///   - "wrong_memory": Expected memory value is intentionally incorrect
        ///   - "wrong_pc": Expected PC value is intentionally incorrect
        /// </summary>
        [JsonProperty("negativeTestType", NullValueHandling = NullValueHandling.Ignore)]
        public string NegativeTestType { get; set; }

        /// <summary>
        /// Specifies which field should fail validation in a negative test.
        /// Only meaningful when IsNegativeTest is true.
        /// Format examples:
        ///   - "st" or "st:Z" or "st:C" - Status register (specific flag)
        ///   - "i1", "i2", etc. - Integer register
        ///   - "a1", "e1", etc. - Float registers
        ///   - "pc" - Program counter
        ///   - "ram:0x1000" - Memory at specific address
        /// The test framework should verify this specific field causes the failure.
        /// </summary>
        [JsonProperty("expectedValidationFailure", NullValueHandling = NullValueHandling.Ignore)]
        public string ExpectedValidationFailure { get; set; }
    }

    /// <summary>
    /// Represents the complete ND-500 CPU and memory state at a point in time
    /// </summary>
    public class ND500State
    {
        /// <summary>
        /// Register state
        /// </summary>
        [JsonProperty("regs")]
        public ND500RegisterState Regs { get; set; }

        private int[][] _ram;

        /// <summary>
        /// Memory contents as array of [address, value] pairs.
        /// Values must be bytes (0-255). Larger values indicate a test framework bug.
        /// Example: [[0x1000, 0x12], [0x1001, 0x34]]
        /// </summary>
        [JsonProperty("ram")]
        public int[][] Ram
        {
            get => _ram;
            set
            {
                ValidateRamEntries(value);
                _ram = value;
            }
        }

        /// <summary>
        /// ND-100 memory contents for I/O instruction testing (RIOM).
        /// Array of [nd100_word_address, halfword_value] pairs.
        /// Physical address in emulator: cpu->nd100_memory_offset + (nd100_addr * 2)
        /// Example: [[0x1000, 0x1234], [0x1001, 0x5678]] sets halfwords at ND-100 addresses
        /// </summary>
        [JsonProperty("nd100_memory", NullValueHandling = NullValueHandling.Ignore)]
        public int[][] Nd100Memory { get; set; }

        /// <summary>
        /// Page Used table bits as [page, bit] pairs (RPGU, ZPGU, CPGU). Initial: the table is
        /// cleared and these bits set before the instruction; final: only these pages are checked,
        /// since instruction fetch and data accesses mark pages as well.
        /// </summary>
        [JsonProperty("pgu", NullValueHandling = NullValueHandling.Ignore)]
        public int[][] Pgu { get; set; }

        /// <summary>Written In Page table bits as [page, bit] pairs; see <see cref="Pgu"/>.</summary>
        [JsonProperty("wip", NullValueHandling = NullValueHandling.Ignore)]
        public int[][] Wip { get; set; }

        /// <summary>
        /// PROGRAM SPACE memory contents - separate from data space RAM.
        /// Array of [address, value] pairs, where values are bytes (0-255).
        ///
        /// On ND-500, program and data use separate capability tables:
        /// - Program space (PMON): Used for instruction fetch and FetchMemory()
        /// - Data space (DMON): Used for ReadMemory() data access
        ///
        /// This is critical for CALL/CALLG instructions which must read entry point
        /// opcodes from PROGRAM space to validate the target is a valid entry point.
        ///
        /// When both ram and program_ram specify values at the same virtual address,
        /// the test runner should configure separate physical mappings so:
        /// - FetchMemory reads from program_ram locations
        /// - ReadMemory reads from ram locations
        ///
        /// Reference: ND-500 Reference Manual, Chapter 2 (Memory Architecture)
        /// Bug fixed: CALLG was using ReadMemory instead of FetchMemory for entry validation
        /// </summary>
        [JsonProperty("program_ram", NullValueHandling = NullValueHandling.Ignore)]
        public int[][] ProgramRam { get; set; }

        public ND500State()
        {
            Regs = new ND500RegisterState();
            _ram = new int[0][];
        }

        /// <summary>
        /// Validates that all RAM entries contain byte values (0-255).
        /// Throws InvalidOperationException if a value > 255 is found,
        /// indicating a bug in the test generator (should use SetMemoryValue helper).
        /// </summary>
        private static void ValidateRamEntries(int[][] ram)
        {
            if (ram == null) return;

            foreach (var entry in ram)
            {
                if (entry == null || entry.Length < 2) continue;

                int address = entry[0];
                int value = entry[1];

                if (value < 0 || value > 255)
                {
                    throw new InvalidOperationException(
                        $"RAM entry at address 0x{address:X8} has value {value} (0x{value:X8}) which exceeds byte range (0-255). " +
                        $"This indicates a bug in the test generator. Use SetMemoryValue() helper to properly split multi-byte values into individual bytes.");
                }
            }
        }

        /// <summary>
        /// Adds a single byte to RAM. Use this for safe byte-by-byte memory setup.
        /// </summary>
        /// <param name="address">Memory address</param>
        /// <param name="value">Byte value (0-255)</param>
        public void AddRamByte(uint address, byte value)
        {
            var ramList = new List<int[]>(_ram ?? new int[0][]);
            ramList.Add(new int[] { (int)address, value });
            _ram = ramList.ToArray();
        }

        /// <summary>
        /// Adds a 32-bit word to RAM as 4 individual bytes in big-endian order.
        /// </summary>
        /// <param name="address">Starting memory address</param>
        /// <param name="value">32-bit word value</param>
        public void AddRamWord(uint address, uint value)
        {
            var ramList = new List<int[]>(_ram ?? new int[0][]);
            ramList.Add(new int[] { (int)address, (int)((value >> 24) & 0xFF) });
            ramList.Add(new int[] { (int)(address + 1), (int)((value >> 16) & 0xFF) });
            ramList.Add(new int[] { (int)(address + 2), (int)((value >> 8) & 0xFF) });
            ramList.Add(new int[] { (int)(address + 3), (int)(value & 0xFF) });
            _ram = ramList.ToArray();
        }

        /// <summary>
        /// Adds a 16-bit halfword to RAM as 2 individual bytes in big-endian order.
        /// </summary>
        /// <param name="address">Starting memory address</param>
        /// <param name="value">16-bit halfword value</param>
        public void AddRamHalfword(uint address, ushort value)
        {
            var ramList = new List<int[]>(_ram ?? new int[0][]);
            ramList.Add(new int[] { (int)address, (int)((value >> 8) & 0xFF) });
            ramList.Add(new int[] { (int)(address + 1), (int)(value & 0xFF) });
            _ram = ramList.ToArray();
        }
    }

    /// <summary>
    /// ND-500 CPU register state with explicit tracking for sparse validation
    /// Only registers that appear in JSON will be validated
    /// </summary>
    public class ND500RegisterState
    {
        // ═══════════════════════════════════════════════════════════════════
        // INTEGER REGISTERS (I1-I4)
        // Can be accessed as: W1-W4 (word), H1-H4 (halfword), BY1-BY4 (byte)
        // ═══════════════════════════════════════════════════════════════════

        private uint? _i1;
        [JsonProperty("i1", NullValueHandling = NullValueHandling.Ignore)]
        public uint? I1
        {
            get => _i1;
            set { _i1 = value; if (value.HasValue) ExplicitlySetRegisters.Add("i1"); }
        }

        private uint? _i2;
        [JsonProperty("i2", NullValueHandling = NullValueHandling.Ignore)]
        public uint? I2
        {
            get => _i2;
            set { _i2 = value; if (value.HasValue) ExplicitlySetRegisters.Add("i2"); }
        }

        private uint? _i3;
        [JsonProperty("i3", NullValueHandling = NullValueHandling.Ignore)]
        public uint? I3
        {
            get => _i3;
            set { _i3 = value; if (value.HasValue) ExplicitlySetRegisters.Add("i3"); }
        }

        private uint? _i4;
        [JsonProperty("i4", NullValueHandling = NullValueHandling.Ignore)]
        public uint? I4
        {
            get => _i4;
            set { _i4 = value; if (value.HasValue) ExplicitlySetRegisters.Add("i4"); }
        }

        // ═══════════════════════════════════════════════════════════════════
        // FLOAT ACCUMULATOR REGISTERS (A1-A4)
        // Accessed as: F1-F4 (single precision), D1-D4 (double with E1-E4)
        // ═══════════════════════════════════════════════════════════════════

        private uint? _a1;
        [JsonProperty("a1", NullValueHandling = NullValueHandling.Ignore)]
        public uint? A1
        {
            get => _a1;
            set { _a1 = value; if (value.HasValue) ExplicitlySetRegisters.Add("a1"); }
        }

        private uint? _a2;
        [JsonProperty("a2", NullValueHandling = NullValueHandling.Ignore)]
        public uint? A2
        {
            get => _a2;
            set { _a2 = value; if (value.HasValue) ExplicitlySetRegisters.Add("a2"); }
        }

        private uint? _a3;
        [JsonProperty("a3", NullValueHandling = NullValueHandling.Ignore)]
        public uint? A3
        {
            get => _a3;
            set { _a3 = value; if (value.HasValue) ExplicitlySetRegisters.Add("a3"); }
        }

        private uint? _a4;
        [JsonProperty("a4", NullValueHandling = NullValueHandling.Ignore)]
        public uint? A4
        {
            get => _a4;
            set { _a4 = value; if (value.HasValue) ExplicitlySetRegisters.Add("a4"); }
        }

        // ═══════════════════════════════════════════════════════════════════
        // FLOAT EXTENSION REGISTERS (E1-E4)
        // High 32 bits for double precision (D1 = A1 + E1, etc.)
        // ═══════════════════════════════════════════════════════════════════

        private uint? _e1;
        [JsonProperty("e1", NullValueHandling = NullValueHandling.Ignore)]
        public uint? E1
        {
            get => _e1;
            set { _e1 = value; if (value.HasValue) ExplicitlySetRegisters.Add("e1"); }
        }

        private uint? _e2;
        [JsonProperty("e2", NullValueHandling = NullValueHandling.Ignore)]
        public uint? E2
        {
            get => _e2;
            set { _e2 = value; if (value.HasValue) ExplicitlySetRegisters.Add("e2"); }
        }

        private uint? _e3;
        [JsonProperty("e3", NullValueHandling = NullValueHandling.Ignore)]
        public uint? E3
        {
            get => _e3;
            set { _e3 = value; if (value.HasValue) ExplicitlySetRegisters.Add("e3"); }
        }

        private uint? _e4;
        [JsonProperty("e4", NullValueHandling = NullValueHandling.Ignore)]
        public uint? E4
        {
            get => _e4;
            set { _e4 = value; if (value.HasValue) ExplicitlySetRegisters.Add("e4"); }
        }

        // ═══════════════════════════════════════════════════════════════════
        // ADDRESSING REGISTERS
        // ═══════════════════════════════════════════════════════════════════

        private uint? _pc;
        [JsonProperty("pc", NullValueHandling = NullValueHandling.Ignore)]
        public uint? PC
        {
            get => _pc;
            set { _pc = value; if (value.HasValue) ExplicitlySetRegisters.Add("pc"); }
        }

        private uint? _p;
        [JsonProperty("p", NullValueHandling = NullValueHandling.Ignore)]
        public uint? P
        {
            get => _p;
            set { _p = value; if (value.HasValue) ExplicitlySetRegisters.Add("p"); }
        }

        private uint? _l;
        [JsonProperty("l", NullValueHandling = NullValueHandling.Ignore)]
        public uint? L
        {
            get => _l;
            set { _l = value; if (value.HasValue) ExplicitlySetRegisters.Add("l"); }
        }

        private uint? _b;
        [JsonProperty("b", NullValueHandling = NullValueHandling.Ignore)]
        public uint? B
        {
            get => _b;
            set { _b = value; if (value.HasValue) ExplicitlySetRegisters.Add("b"); }
        }

        private uint? _r;
        [JsonProperty("r", NullValueHandling = NullValueHandling.Ignore)]
        public uint? R
        {
            get => _r;
            set { _r = value; if (value.HasValue) ExplicitlySetRegisters.Add("r"); }
        }

        // ═══════════════════════════════════════════════════════════════════
        // STATUS AND CONTROL REGISTERS
        // ═══════════════════════════════════════════════════════════════════

        private uint? _st;
        [JsonProperty("st", NullValueHandling = NullValueHandling.Ignore)]
        public uint? ST
        {
            get => _st;
            set { _st = value; if (value.HasValue) ExplicitlySetRegisters.Add("st"); }
        }

        private uint? _tos;
        [JsonProperty("tos", NullValueHandling = NullValueHandling.Ignore)]
        public uint? TOS
        {
            get => _tos;
            set { _tos = value; if (value.HasValue) ExplicitlySetRegisters.Add("tos"); }
        }

        private uint? _ll;
        [JsonProperty("ll", NullValueHandling = NullValueHandling.Ignore)]
        public uint? LL
        {
            get => _ll;
            set { _ll = value; if (value.HasValue) ExplicitlySetRegisters.Add("ll"); }
        }

        private uint? _hl;
        [JsonProperty("hl", NullValueHandling = NullValueHandling.Ignore)]
        public uint? HL
        {
            get => _hl;
            set { _hl = value; if (value.HasValue) ExplicitlySetRegisters.Add("hl"); }
        }

        private uint? _tha;
        [JsonProperty("tha", NullValueHandling = NullValueHandling.Ignore)]
        public uint? THA
        {
            get => _tha;
            set { _tha = value; if (value.HasValue) ExplicitlySetRegisters.Add("tha"); }
        }

        private uint? _ced;
        [JsonProperty("ced", NullValueHandling = NullValueHandling.Ignore)]
        public uint? CED
        {
            get => _ced;
            set { _ced = value; if (value.HasValue) ExplicitlySetRegisters.Add("ced"); }
        }

        private uint? _cad;
        [JsonProperty("cad", NullValueHandling = NullValueHandling.Ignore)]
        public uint? CAD
        {
            get => _cad;
            set { _cad = value; if (value.HasValue) ExplicitlySetRegisters.Add("cad"); }
        }

        private uint? _ps;
        [JsonProperty("ps", NullValueHandling = NullValueHandling.Ignore)]
        public uint? PS
        {
            get => _ps;
            set { _ps = value; if (value.HasValue) ExplicitlySetRegisters.Add("ps"); }
        }

        // ═══════════════════════════════════════════════════════════════════
        // TRAP ENABLE REGISTERS
        // OTE1/OTE2: Own Trap Enable (64-bit split into two 32-bit registers)
        // ═══════════════════════════════════════════════════════════════════

        private uint? _ote1;
        [JsonProperty("ote1", NullValueHandling = NullValueHandling.Ignore)]
        public uint? OTE1
        {
            get => _ote1;
            set { _ote1 = value; if (value.HasValue) ExplicitlySetRegisters.Add("ote1"); }
        }

        private uint? _ote2;
        [JsonProperty("ote2", NullValueHandling = NullValueHandling.Ignore)]
        public uint? OTE2
        {
            get => _ote2;
            set { _ote2 = value; if (value.HasValue) ExplicitlySetRegisters.Add("ote2"); }
        }

        // Trap enable registers of the domain (manual 6.5.3.3): mother, child and the
        // modification masks. Stored with the special register instructions (16.8).
        private uint? _mte1;
        [JsonProperty("mte1", NullValueHandling = NullValueHandling.Ignore)]
        public uint? MTE1
        {
            get => _mte1;
            set { _mte1 = value; if (value.HasValue) ExplicitlySetRegisters.Add("mte1"); }
        }

        private uint? _mte2;
        [JsonProperty("mte2", NullValueHandling = NullValueHandling.Ignore)]
        public uint? MTE2
        {
            get => _mte2;
            set { _mte2 = value; if (value.HasValue) ExplicitlySetRegisters.Add("mte2"); }
        }

        private uint? _cte1;
        [JsonProperty("cte1", NullValueHandling = NullValueHandling.Ignore)]
        public uint? CTE1
        {
            get => _cte1;
            set { _cte1 = value; if (value.HasValue) ExplicitlySetRegisters.Add("cte1"); }
        }

        private uint? _cte2;
        [JsonProperty("cte2", NullValueHandling = NullValueHandling.Ignore)]
        public uint? CTE2
        {
            get => _cte2;
            set { _cte2 = value; if (value.HasValue) ExplicitlySetRegisters.Add("cte2"); }
        }

        private uint? _temm1;
        [JsonProperty("temm1", NullValueHandling = NullValueHandling.Ignore)]
        public uint? TEMM1
        {
            get => _temm1;
            set { _temm1 = value; if (value.HasValue) ExplicitlySetRegisters.Add("temm1"); }
        }

        private uint? _temm2;
        [JsonProperty("temm2", NullValueHandling = NullValueHandling.Ignore)]
        public uint? TEMM2
        {
            get => _temm2;
            set { _temm2 = value; if (value.HasValue) ExplicitlySetRegisters.Add("temm2"); }
        }

        // ═══════════════════════════════════════════════════════════════════
        // TRACKING AND UTILITY
        // ═══════════════════════════════════════════════════════════════════

        /// <summary>
        /// Tracks which registers were explicitly set in JSON
        /// Used for sparse validation - only check registers that appear in final state
        /// </summary>
        [JsonIgnore]
        public HashSet<string> ExplicitlySetRegisters { get; private set; }

        public ND500RegisterState()
        {
            ExplicitlySetRegisters = new HashSet<string>();
        }

        /// <summary>
        /// Check if a specific register was explicitly set in JSON
        /// </summary>
        /// <param name="regName">Register name (case-insensitive)</param>
        /// <returns>True if register was in JSON and should be validated</returns>
        public bool WasExplicitlySet(string regName)
        {
            // If final state is empty (all registers null), don't validate anything
            if (IsEmptyFinalState())
                return false;

            return ExplicitlySetRegisters.Contains(regName.ToLower());
        }

        /// <summary>
        /// Check if this is an empty final state (all registers null)
        /// Empty final state means "don't validate anything"
        /// </summary>
        /// <returns>True if no registers were set</returns>
        public bool IsEmptyFinalState()
        {
            return ExplicitlySetRegisters.Count == 0;
        }

        /// <summary>
        /// Get all register names that were explicitly set
        /// </summary>
        public IEnumerable<string> GetExplicitlySetRegisterNames()
        {
            return ExplicitlySetRegisters.ToList();
        }
    }
}
