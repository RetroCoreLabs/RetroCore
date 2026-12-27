//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.CPU.ND100.OldFramework.Machine;
using RetroCore.CPU.ND100;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100;

namespace RetroCore.Machines.ND100.Tests
{
    /// <summary>
    /// Locks in the per-machine, config-driven CPU identity reported by VERSN (opcode 140133).
    ///
    /// Three things are regression-locked here:
    ///  - the DEFAULTS still reproduce the historical hardcoded values bit-for-bit
    ///  - all SIXTEEN installation-number bytes are readable (index 15 used to throw
    ///    IndexOutOfRangeException because the array only had 15 entries)
    ///  - the values are settable per machine through the standard CPU-config mechanism
    ///    (SetCpuConfigValue), which is what the machine .ini startup script drives
    /// </summary>
    public class ND110_VersnIdentityTests
    {
        /// <summary>VERSN opcode, octal 140133.</summary>
        private const ushort VersnOpcode = 0xC05B; // 0140133 octal

        /// <summary>Word address used to plant the single VERSN instruction under test.</summary>
        private const uint TestAddress = 0x0600;

        private ND100Machine machine;
        private CpuND100 cpu;
        private Registers regs;

        [SetUp]
        public void Setup()
        {
            machine = new ND100Machine(MachineEnvironment.Test, "ND-110-1");
            SelectCpu("ND110CX");
        }

        /// <summary>
        /// Reconfigure the machine to the given CPU type and re-cache the (rebuilt) CPU references.
        /// </summary>
        /// <param name="cpuType">CPU type name, e.g. "ND110CX" or "ND120CX".</param>
        private void SelectCpu(string cpuType)
        {
            Assert.That(machine.SetCpuConfigValue("cpu", cpuType), Is.True, $"set cpu={cpuType}");
            Assert.That(machine.ApplyCpuConfig(), Is.True, $"apply cpu={cpuType}");

            cpu = (CpuND100)machine.cpu;
            regs = (Registers)cpu.CpuRegisters;
        }

        /// <summary>
        /// Execute ONE VERSN instruction with the installation-byte index in A bits 8-11.
        /// </summary>
        /// <param name="index">Installation-number byte index, 0-15.</param>
        /// <param name="a">A register after execution (print version and ALD).</param>
        /// <param name="t">T register after execution (microprogram version and identity bit 15).</param>
        /// <param name="d">D register after execution (the selected installation-number byte).</param>
        private void ExecVersn(int index, out ushort a, out ushort t, out ushort d)
        {
            cpu.WriteVirtualMemory(TestAddress, VersnOpcode, CpuND100.PageTable.StandardPageTable);

            regs.currentRegisters.P = (ushort)TestAddress;
            regs.currentRegisters.A = (ushort)((index & 0x0F) << 8);

            cpu.ExecuteOneClockCycle(false);

            a = regs.currentRegisters.A;
            t = regs.currentRegisters.T;
            d = regs.currentRegisters.D;
        }

        /// <summary>
        /// Read all sixteen installation-number bytes by executing VERSN sixteen times.
        /// </summary>
        /// <returns>The sixteen bytes, in index order.</returns>
        private byte[] ReadInstallationNumber()
        {
            byte[] bytes = new byte[16];
            for (int i = 0; i < 16; i++)
            {
                ExecVersn(i, out _, out _, out ushort d);
                bytes[i] = (byte)(d & 0xFF);
            }
            return bytes;
        }

        /// <summary>
        /// ND-100/CX must be COMPLETELY unaffected by the back-wiring-PROM work.
        ///
        /// SINTRAN only calls GCPUNR on a 110/120 CPU ("CALLED ONLY IF 110/120 CPU",
        /// PH-P2-OPPSTART.NPL line 3538), so an ND-100 must keep the historical filler bytes
        /// BYTE-FOR-BYTE. Index 15 is the documented 0x01 placeholder that fixed the old
        /// 15-entry out-of-range defect.
        /// </summary>
        [Test]
        public void Versn_Nd100Cx_Defaults_MatchHistoricalHardcodedValues()
        {
            SelectCpu("ND100CX");

            // NOTE: the bytes are checked through the config surface, NOT by executing VERSN.
            // VERSN (opcode 140133) is an ND-110/ND-120 instruction and is not decoded on an ND-100/CX,
            // so running it there would just leave D at whatever it already held.
            Assert.That(machine.GetCpuConfigValue("installation_number"),
                Is.EqualTo("01 04 00 01 07 01 01 01 01 01 01 01 01 01 01 01"),
                "ND-100/CX must keep the historical filler bytes byte-for-byte");

            // 0x000B = octal 13, the ARG literal the ND-110 RASK VERSN microroutine loads into T
            // (ND-110-RASK.LISTING.TXT:107-109). The old 0x0708 had an unsourced 0x07 high byte.
            Assert.That(machine.GetCpuConfigValue("microcode_version"), Is.EqualTo("0x000B"),
                "ND-100/CX default microprogram version = the RASK ARG literal, octal 13");
            // 0x80C = A bits 15-4 = print number 4 | ECO straps 0 | CX 1 | release 4 - byte-for-byte the
            // historical ND-100/ND-110 value, now expressed as the four decoded fields.
            Assert.That(machine.GetCpuConfigValue("print_version"), Is.EqualTo("0x80C"),
                "ND-100/CX default composite print version (the four decoded A fields)");
        }

        /// <summary>
        /// The ND-110 default back-wiring PROM carries the identity fields but NOT the GCPUNR signature.
        /// Without the signature a SINTRAN K pack boots (K stops on the signature, see
        /// Versn_SintranK_SuppressesGcpunrSignature) and a SINTRAN L pack keeps the CPU NUMBER / CPU TYPE
        /// its system generation baked in (GCPUNR exits at once, PH-P2-OPPSTART.NPL line 3562). Both
        /// measured on 2026-10-29 with BIGDISK0-K-100 and BIGDISK0-L2-100 on ND120CX. The signature is
        /// switched on by the friendly identity keys (Versn_FriendlyKeys_WriteDecodedPromFields).
        ///
        /// Byte layout locked in here (all decoded from GCPUNR, PH-P2-OPPSTART.NPL lines 3534-3570):
        /// 0-1 SYSNO, 2-3 HWINFO(2), 4 NLEGU, 5 unused, 6-7 signature 52652 octal = 0x55AA when armed.
        /// The concrete values 102 / 100 / "leave NLEGU alone" are DELIBERATE DEFAULTS, not sourced
        /// PROM contents - see CpuND100.DefaultInstallationNumber.
        /// </summary>
        [Test]
        public void Versn_Nd110_Defaults_HaveTheFieldsButNoSignature()
        {
            byte[] actual = ReadInstallationNumber();

            Assert.That((actual[0] << 8) | actual[1], Is.EqualTo(102), "default SYSNO (banner CPU NUMBER once armed)");
            Assert.That((actual[2] << 8) | actual[3], Is.EqualTo(100), "default HWINFO(2) (banner CPU TYPE once armed)");
            Assert.That(actual[4], Is.EqualTo(0xFF), "default NLEGU byte = 0377 octal = leave alone");
            Assert.That(actual[5], Is.EqualTo(0x00), "byte 5 is never read by SINTRAN - documented filler");
            Assert.That((actual[6] << 8) | actual[7], Is.EqualTo(CpuND100.VersnPromSignatureNone),
                "no INF3 signature by default: a K pack stops on it, an L pack reads nothing without it");

            for (int i = 8; i < 16; i++)
                Assert.That(actual[i], Is.EqualTo(0x00), $"byte {i} is unread filler");

            ExecVersn(0, out ushort a, out ushort t, out _);
            Assert.That(t, Is.EqualTo(0x000B), "default microprogram version in T (ND-110 RASK ARG octal 13, bit 15 clear)");
            Assert.That(a, Is.EqualTo((ushort)(0x80C << 4 | (regs.ALD & 0x0F))), "default A identity bit-fields");
        }

        /// <summary>
        /// The ND-120 must get the same default PROM image as the ND-110 - it reaches GCPUNR too, and a
        /// K pack booted on it stops on the signature exactly as on the ND-110 (traced 2026-10-29).
        /// </summary>
        [Test]
        public void Versn_Nd120_Defaults_HaveTheFieldsButNoSignature()
        {
            SelectCpu("ND120CX");

            byte[] actual = ReadInstallationNumber();
            Assert.That((actual[0] << 8) | actual[1], Is.EqualTo(102), "default SYSNO");
            Assert.That((actual[2] << 8) | actual[3], Is.EqualTo(100), "default HWINFO(2)");
            Assert.That((actual[6] << 8) | actual[7], Is.EqualTo(CpuND100.VersnPromSignatureNone),
                "no INF3 signature by default on the ND-120 either");
        }

        /// <summary>
        /// A friendly key is the ONLY thing that switches the signature on, and it does so from the blank
        /// default on the ND-120 as well: this is what makes "cpu_number" change an L pack's banner.
        /// </summary>
        [Test]
        public void Versn_Nd120_FriendlyKey_ArmsTheSignature()
        {
            SelectCpu("ND120CX");
            Assert.That(machine.SetCpuConfigValue("cpu_number", "7"), Is.True, "set cpu_number");

            byte[] actual = ReadInstallationNumber();
            Assert.That((actual[0] << 8) | actual[1], Is.EqualTo(7), "SYSNO from the key");
            Assert.That((actual[6] << 8) | actual[7], Is.EqualTo(CpuND100.VersnPromSignature),
                "the key armed the signature so GCPUNR reads SYSNO");
        }

        /// <summary>
        /// The friendly decoded keys must land on the right PROM bytes and must FORCE the signature,
        /// because setting one of them only makes sense if GCPUNR is going to read the result.
        /// </summary>
        [Test]
        public void Versn_FriendlyKeys_WriteDecodedPromFields()
        {
            Assert.That(machine.SetCpuConfigValue("cpu_number", "4711"), Is.True, "set cpu_number");
            Assert.That(machine.SetCpuConfigValue("system_type", "502"), Is.True, "set system_type");
            Assert.That(machine.SetCpuConfigValue("legal_users", "32"), Is.True, "set legal_users");

            byte[] actual = ReadInstallationNumber();

            Assert.That((actual[0] << 8) | actual[1], Is.EqualTo(4711), "SYSNO in bytes 0-1");
            Assert.That((actual[2] << 8) | actual[3], Is.EqualTo(502), "HWINFO(2) in bytes 2-3");
            Assert.That(actual[4], Is.EqualTo(32), "NLEGU in byte 4");
            Assert.That((actual[6] << 8) | actual[7], Is.EqualTo(0x55AA), "signature forced by friendly keys");

            Assert.That(machine.GetCpuConfigValue("cpu_number"), Is.EqualTo("4711"), "cpu_number read-back");
            Assert.That(machine.GetCpuConfigValue("system_type"), Is.EqualTo("502"), "system_type read-back");
            Assert.That(machine.GetCpuConfigValue("legal_users"), Is.EqualTo("32"), "legal_users read-back");
        }

        /// <summary>
        /// "sysno" is an accepted alias of "cpu_number" (it is the SINTRAN variable name), and the
        /// friendly numbers accept the same radix forms as the rest of the identity keys.
        /// </summary>
        [Test]
        public void Versn_FriendlyKeys_AcceptAliasAndRadixForms()
        {
            Assert.That(machine.SetCpuConfigValue("sysno", "0x100"), Is.True, "sysno alias, hex");
            byte[] hex = ReadInstallationNumber();
            Assert.That((hex[0] << 8) | hex[1], Is.EqualTo(0x100), "hex SYSNO");

            Assert.That(machine.SetCpuConfigValue("cpu_number", "144B"), Is.True, "octal trailing-B");
            byte[] oct = ReadInstallationNumber();
            Assert.That((oct[0] << 8) | oct[1], Is.EqualTo(100), "octal 144 == 100 decimal");

            Assert.That(machine.SetCpuConfigValue("cpu_number", "0144"), Is.True, "octal bare leading zero");
            byte[] oct2 = ReadInstallationNumber();
            Assert.That((oct2[0] << 8) | oct2[1], Is.EqualTo(100), "octal 0144 == 100 decimal");
        }

        /// <summary>
        /// An unknown HWINFO(2) system type must be ACCEPTED - the SINTRAN source writes the list as
        /// "(100,102,500,502,5561..)", i.e. explicitly open-ended (PH-P2-OPPSTART.NPL line 3440).
        /// </summary>
        [Test]
        public void Versn_SystemType_AcceptsUndocumentedValues()
        {
            Assert.That(machine.SetCpuConfigValue("system_type", "9883"), Is.True,
                "an undocumented system type must not be rejected");

            byte[] actual = ReadInstallationNumber();
            Assert.That((actual[2] << 8) | actual[3], Is.EqualTo(9883), "HWINFO(2)");
        }

        /// <summary>
        /// "none" selects the SINTRAN skip markers: word -1 for SYSNO / HWINFO(2), 0377 octal for NLEGU.
        /// </summary>
        [Test]
        public void Versn_FriendlyKeys_NoneSelectsTheSkipMarkers()
        {
            Assert.That(machine.SetCpuConfigValue("cpu_number", "none"), Is.True, "cpu_number none");
            Assert.That(machine.SetCpuConfigValue("system_type", "none"), Is.True, "system_type none");
            Assert.That(machine.SetCpuConfigValue("legal_users", "none"), Is.True, "legal_users none");

            byte[] actual = ReadInstallationNumber();
            Assert.That((actual[0] << 8) | actual[1], Is.EqualTo(0xFFFF), "SYSNO word -1 = skip");
            Assert.That((actual[2] << 8) | actual[3], Is.EqualTo(0xFFFF), "HWINFO(2) word -1 = skip");
            Assert.That(actual[4], Is.EqualTo(0xFF), "NLEGU 0377 octal = skip");

            Assert.That(machine.GetCpuConfigValue("cpu_number"), Is.EqualTo("none"), "cpu_number read-back");
        }

        /// <summary>
        /// Documented precedence: the raw "installation_number" writes the whole image (and may
        /// deliberately break the signature), friendly keys then overlay their own fields and restore
        /// the signature. Order of the .ini lines must not matter.
        /// </summary>
        [Test]
        public void Versn_RawImage_ThenFriendlyKeys_Overlay()
        {
            // Raw image with a DELIBERATELY WRONG signature (0x0101 at bytes 6-7).
            Assert.That(machine.SetCpuConfigValue("installation_number",
                "101112131415161718191A1B1C1D1E1F"), Is.True, "set raw installation_number");

            byte[] raw = ReadInstallationNumber();
            Assert.That((raw[6] << 8) | raw[7], Is.EqualTo(0x1617), "raw image is written verbatim");

            // The friendly key overlays its own bytes AND repairs the signature.
            Assert.That(machine.SetCpuConfigValue("cpu_number", "7"), Is.True, "set cpu_number");

            byte[] overlaid = ReadInstallationNumber();
            Assert.That((overlaid[0] << 8) | overlaid[1], Is.EqualTo(7), "friendly SYSNO overlays the raw bytes");
            Assert.That(overlaid[2], Is.EqualTo(0x12), "untouched raw byte 2 survives");
            Assert.That((overlaid[6] << 8) | overlaid[7], Is.EqualTo(0x55AA), "signature forced back on");
            Assert.That(overlaid[15], Is.EqualTo(0x1F), "untouched raw byte 15 survives");
        }

        // ---- "sintran" version gate -------------------------------------------------------------
        // GCPUNR is an L-VERSION ADDITION. SINTRAN K does not read the back-wiring PROM at all, and it
        // HALTS when it sees the GCPUNR signature: verified by CPU trace on BIGDISK0-K-102.IMG and again
        // on BIGDISK0-K-100.IMG (2026-10-29, ND120CX and ND110CX), where the K start-up code enables
        // PIE = 0300 octal (levels 6 and 7 only), reads PROM bytes 6-7 via "VERSN; WAIT" on each level,
        // assembles 0x55AA, and on MATCH jumps to an "IOF; WAIT" stop stub at address 2.
        // The default PROM has no signature, so a K pack boots with no "sintran" setting at all; the
        // setting is for a K pack whose ini also carries cpu_number / system_type / legal_users.

        /// <summary>
        /// "sintran K" must stop presenting the GCPUNR signature even after a friendly key armed it,
        /// otherwise a K kernel halts on boot.
        /// </summary>
        [Test]
        public void Versn_SintranK_SuppressesGcpunrSignature()
        {
            SelectCpu("ND120CX");

            Assert.That(machine.SetCpuConfigValue("cpu_number", "102"), Is.True, "set cpu_number");
            byte[] before = ReadInstallationNumber();
            Assert.That((before[6] << 8) | before[7], Is.EqualTo(0x55AA), "the friendly key armed the signature");

            Assert.That(machine.SetCpuConfigValue("sintran", "K"), Is.True, "set sintran K");

            byte[] after = ReadInstallationNumber();
            Assert.That((after[6] << 8) | after[7], Is.Not.EqualTo(0x55AA),
                "K halts on the GCPUNR signature - it must not be presented");
            Assert.That((after[6] << 8) | after[7], Is.EqualTo(0x0000),
                "K-mode signature bytes (VALUE NOT VERIFIED - see CpuND100.VersnPromSignatureNone)");

            // Bytes 0-5 are never read by K, so they are left exactly as they were.
            Assert.That((after[0] << 8) | after[1], Is.EqualTo(102), "SYSNO bytes untouched by the gate");
            Assert.That((after[2] << 8) | after[3], Is.EqualTo(100), "HWINFO(2) bytes untouched by the gate");
        }

        /// <summary>
        /// In K mode a friendly key must NOT force the signature back on. This is the regression that
        /// made a config-only fix impossible: "Config sysno 102" silently re-armed the halt.
        /// </summary>
        [Test]
        public void Versn_SintranK_FriendlyKeyDoesNotForceSignature()
        {
            Assert.That(machine.SetCpuConfigValue("sintran", "K"), Is.True, "set sintran K");
            Assert.That(machine.SetCpuConfigValue("cpu_number", "102"), Is.True, "set cpu_number");

            byte[] actual = ReadInstallationNumber();
            Assert.That((actual[6] << 8) | actual[7], Is.Not.EqualTo(0x55AA),
                "a friendly key must not re-arm the K halt");
            Assert.That((actual[0] << 8) | actual[1], Is.EqualTo(102),
                "the friendly key still writes its own bytes - it is inert on K, not rejected");
        }

        /// <summary>
        /// Order of the .ini lines must not matter: a normal RetroCore.ini lists "cpu config" and the
        /// identity keys BEFORE the "Config sintran K" line.
        /// </summary>
        [Test]
        public void Versn_SintranK_IsOrderIndependent()
        {
            Assert.That(machine.SetCpuConfigValue("cpu_number", "102"), Is.True, "cpu_number FIRST");
            byte[] mid = ReadInstallationNumber();
            Assert.That((mid[6] << 8) | mid[7], Is.EqualTo(0x55AA), "friendly key armed the signature");

            Assert.That(machine.SetCpuConfigValue("sintran", "K"), Is.True, "sintran K AFTERWARDS");

            byte[] actual = ReadInstallationNumber();
            Assert.That((actual[6] << 8) | actual[7], Is.Not.EqualTo(0x55AA),
                "setting the version later must still disarm the signature");
        }

        /// <summary>
        /// The raw escape hatch stays authoritative in K mode. This is what lets a candidate byte 6-7
        /// value be swept while still in K mode, which is how the correct K value will be established.
        /// </summary>
        [Test]
        public void Versn_SintranK_RawInstallationNumberStaysAuthoritative()
        {
            Assert.That(machine.SetCpuConfigValue("sintran", "K"), Is.True, "set sintran K");
            Assert.That(machine.SetCpuConfigValue("installation_number",
                "00660064FF0001010000000000000000"), Is.True, "raw image with bytes 6-7 = 0101");

            byte[] actual = ReadInstallationNumber();
            Assert.That((actual[6] << 8) | actual[7], Is.EqualTo(0x0101),
                "K mode must not overwrite an explicitly supplied raw image");
        }

        /// <summary>
        /// L / M / N and the unconfigured default must keep the existing GCPUNR behaviour untouched.
        /// </summary>
        [TestCase("L")]
        [TestCase("M")]
        [TestCase("N")]
        [TestCase("auto")]
        public void Versn_SintranLaterVersions_KeepGcpunrSignature(string version)
        {
            Assert.That(machine.SetCpuConfigValue("sintran", version), Is.True, $"set sintran {version}");
            Assert.That(machine.SetCpuConfigValue("cpu_number", "4711"), Is.True, "set cpu_number");

            byte[] actual = ReadInstallationNumber();
            Assert.That((actual[6] << 8) | actual[7], Is.EqualTo(0x55AA),
                $"sintran {version} must still present the GCPUNR signature");
            Assert.That((actual[0] << 8) | actual[1], Is.EqualTo(4711), "friendly key still applies");
        }

        /// <summary>
        /// Switching back from K must re-arm the signature, so the setting is not a one-way door.
        /// </summary>
        [Test]
        public void Versn_SintranK_ThenBackToAuto_RestoresSignature()
        {
            Assert.That(machine.SetCpuConfigValue("sintran", "K"), Is.True, "set sintran K");
            Assert.That(machine.SetCpuConfigValue("cpu_number", "102"), Is.True, "set cpu_number");
            byte[] inK = ReadInstallationNumber();
            Assert.That((inK[6] << 8) | inK[7], Is.Not.EqualTo(0x55AA), "K disarms the signature");

            Assert.That(machine.SetCpuConfigValue("sintran", "auto"), Is.True, "back to auto");
            byte[] inAuto = ReadInstallationNumber();
            Assert.That((inAuto[6] << 8) | inAuto[7], Is.EqualTo(0x55AA), "auto re-arms the signature");
        }

        /// <summary>
        /// The config surface must round-trip and must reject values that are not SINTRAN versions.
        /// </summary>
        [Test]
        public void Versn_SintranKey_RoundTripsAndValidates()
        {
            Assert.That(machine.GetCpuConfigValue("sintran"), Is.EqualTo("auto"), "unconfigured reads as auto");

            Assert.That(machine.SetCpuConfigValue("sintran", "k"), Is.True, "lower case accepted");
            Assert.That(machine.GetCpuConfigValue("sintran"), Is.EqualTo("K"), "reads back canonicalised");

            Assert.That(machine.SetCpuConfigValue("sintran", "J"), Is.False, "J is not a supported version");
            Assert.That(machine.SetCpuConfigValue("sintran", "Unset"), Is.False, "'Unset' is spelled 'auto'");
            Assert.That(machine.SetCpuConfigValue("sintran", ""), Is.False, "empty is rejected");
            Assert.That(machine.GetCpuConfigValue("sintran"), Is.EqualTo("K"), "a rejected value changes nothing");

            string[] valid = machine.GetCpuConfigValidValues("sintran");
            Assert.That(valid, Is.EqualTo(new[] { "auto", "K", "L", "M", "N" }), "advertised valid values");
        }

        /// <summary>
        /// The microprogram version must accept the REVISION LETTER a user reads off the EPROM label.
        /// The alphabet is NOT compressed - "I" is not skipped - so L is 12 = octal 014, and the high
        /// byte is preserved because no source documents what it should be.
        /// </summary>
        [Test]
        public void Versn_MicrocodeVersion_AcceptsRevisionLetter()
        {
            Assert.That(machine.SetCpuConfigValue("microcode_version", "L"), Is.True, "revision letter L");
            ExecVersn(0, out _, out ushort tL, out _);
            Assert.That(tL, Is.EqualTo(0x000C), "L = 12 = octal 014; the high byte is zero in the microcode literal");

            Assert.That(machine.SetCpuConfigValue("microcode_version", "k"), Is.True, "lower-case letter");
            ExecVersn(0, out _, out ushort tK, out _);
            Assert.That(tK, Is.EqualTo(0x000B), "k = 11 = octal 013");

            // The letter, the two octal spellings, the hex form and the decimal form must all agree.
            Assert.That(machine.SetCpuConfigValue("microcode_version", "014"), Is.True, "bare-leading-zero octal");
            ExecVersn(0, out _, out ushort tOct, out _);
            Assert.That(tOct, Is.EqualTo(0x000C), "014 octal = 12 (an ABSOLUTE value - no high byte)");

            Assert.That(machine.SetCpuConfigValue("microcode_version", "0o14"), Is.True, "0o octal prefix");
            ExecVersn(0, out _, out ushort tOct2, out _);
            Assert.That(tOct2, Is.EqualTo(0x000C), "0o14 == 014");

            Assert.That(machine.SetCpuConfigValue("microcode_version", "14B"), Is.True, "trailing-B octal");
            ExecVersn(0, out _, out ushort tOct3, out _);
            Assert.That(tOct3, Is.EqualTo(0x000C), "14B == 014");

            Assert.That(machine.SetCpuConfigValue("microcode_version", "0x0C"), Is.True, "hex");
            ExecVersn(0, out _, out ushort tHex, out _);
            Assert.That(tHex, Is.EqualTo(0x000C), "0x0C == 12");

            Assert.That(machine.SetCpuConfigValue("microcode_version", "12"), Is.True, "decimal");
            ExecVersn(0, out _, out ushort tDec, out _);
            Assert.That(tDec, Is.EqualTo(0x000C), "decimal 12");

            // The octal-013 SINTRAN LOCOSTORE floor still applies to the letter form: "J" = 10 < 013.
            Assert.That(machine.SetCpuConfigValue("microcode_version", "J"), Is.False,
                "revision J = 10 is below the SINTRAN minimum of octal 013 and must be rejected");
        }

        /// <summary>
        /// All sixteen bytes must be addressable. This is the direct regression lock for the
        /// IndexOutOfRangeException that index 15 used to raise.
        /// </summary>
        [Test]
        public void Versn_ReadsAllSixteenInstallationBytes_NoOutOfRange()
        {
            Assert.That(machine.SetCpuConfigValue("installation_number",
                "10 11 12 13 14 15 16 17 18 19 1A 1B 1C 1D 1E 1F"), Is.True, "set installation_number");

            byte[] actual = ReadInstallationNumber();
            for (int i = 0; i < 16; i++)
                Assert.That(actual[i], Is.EqualTo((byte)(0x10 + i)), $"installation number byte {i}");
        }

        /// <summary>
        /// The compact 32-hex-digit form must parse to the same bytes as the spaced form.
        /// </summary>
        [Test]
        public void Versn_InstallationNumber_AcceptsCompactHexString()
        {
            Assert.That(machine.SetCpuConfigValue("installation_number",
                "101112131415161718191A1B1C1D1E1F"), Is.True, "set compact installation_number");

            byte[] actual = ReadInstallationNumber();
            for (int i = 0; i < 16; i++)
                Assert.That(actual[i], Is.EqualTo((byte)(0x10 + i)), $"installation number byte {i}");
        }

        /// <summary>
        /// A configured microprogram version and print version must reach the guest through VERSN.
        /// </summary>
        [Test]
        public void Versn_ConfiguredVersions_AreReported()
        {
            Assert.That(machine.SetCpuConfigValue("microcode_version", "0x1234"), Is.True, "set microcode_version");
            Assert.That(machine.SetCpuConfigValue("print_version", "0x123"), Is.True, "set print_version");

            ExecVersn(0, out ushort a, out ushort t, out _);

            Assert.That(t, Is.EqualTo(0x1234), "configured microprogram version in T");
            Assert.That(a, Is.EqualTo((ushort)(0x123 << 4 | (regs.ALD & 0x0F))), "configured print version in A");
        }

        /// <summary>
        /// The octal (trailing B) and decimal radix forms must parse.
        /// </summary>
        [Test]
        public void Versn_MicrocodeVersion_AcceptsOctalAndDecimal()
        {
            Assert.That(machine.SetCpuConfigValue("microcode_version", "3410B"), Is.True, "set octal 3410B");
            ExecVersn(0, out _, out ushort t1, out _);
            Assert.That(t1, Is.EqualTo(0x708), "octal 3410B == 0x708");

            Assert.That(machine.SetCpuConfigValue("microcode_version", "4660"), Is.True, "set decimal 4660");
            ExecVersn(0, out _, out ushort t2, out _);
            Assert.That(t2, Is.EqualTo(4660), "decimal 4660");
        }

        /// <summary>
        /// The ND-120 must report microprogram revision "L" by DEFAULT.
        ///
        /// The revision letter is the plain alphabet position held in the low 8 bits of the version
        /// word: "L" = octal 014 = 12 (VERIFIED against the ND-120 EPROM microword octal 020, see
        /// CpuND100.DefaultMicroprogramVersion). The high byte is ZERO - the DELILAH L microcode loads
        /// T from the ARG literal octal 100014 (ND-120-DELILAH-L.LISTING.txt:106-108), whose bit 15 is
        /// the CPU-type identity bit VERSN adds anyway. So T = 0x800C (octal 100014).
        ///
        /// This also clears SINTRAN's LOCOSTORE floor (octal 013 = "K") so no microcode-download loop.
        /// </summary>
        [Test]
        public void Versn_Nd120_DefaultsToRevisionL()
        {
            SelectCpu("ND120CX");

            ExecVersn(0, out _, out ushort t, out _);

            Assert.That(t, Is.EqualTo(0x800C), "ND-120 default microprogram version = DELILAH L ARG literal octal 100014");
            Assert.That(t & 0xFF, Is.EqualTo(0x0C), "low 8 bits = alphabet position 12 = revision 'L'");
            Assert.That(t & 0x7FFF, Is.GreaterThanOrEqualTo(0x0B), "must be >= octal 013 (rev K) for LOCOSTORE");
        }

        /// <summary>
        /// The ND-110 default must be EXACTLY the ARG literal its own microcode loads into T:
        /// the RASK listing lines 107-109 show
        /// "VERSN: B,T ALUF,PASSD ALUD,B / IDBS,ARG T,NEXT T,HOLD / 13;" = octal 13 = 0x000B = rev "K".
        /// This test is the guard against somebody re-inventing an unsourced high byte.
        /// </summary>
        [Test]
        public void Versn_Nd110_DefaultUnchanged()
        {
            ExecVersn(0, out _, out ushort t, out _);
            Assert.That(t, Is.EqualTo(0x000B), "ND-110 default microprogram version must be the RASK ARG literal, octal 13");
        }

        /// <summary>
        /// The CPU type ALWAYS owns T bit 15: on an ND-120 the bit is set even though the configured
        /// microprogram version has it clear, and configuration can never clear it.
        /// </summary>
        [Test]
        public void Versn_Nd120_IdentityBit15_AlwaysWinsOverConfig()
        {
            SelectCpu("ND120CX");

            Assert.That(machine.SetCpuConfigValue("microcode_version", "0x1234"), Is.True, "set microcode_version");

            ExecVersn(0, out _, out ushort t, out _);
            Assert.That(t, Is.EqualTo(0x9234), "ND-120 must set T bit 15 on top of the configured low bits");

            // And the configured value can never carry bit 15 itself - that range is rejected outright.
            Assert.That(machine.SetCpuConfigValue("microcode_version", "0x8234"), Is.False,
                "microcode_version with bit 15 set must be rejected");
        }

        /// <summary>
        /// The config values reported back must be the values the guest will actually see.
        /// </summary>
        [Test]
        public void Versn_GetCpuConfigValue_RoundTrips()
        {
            Assert.That(machine.SetCpuConfigValue("installation_number",
                "101112131415161718191A1B1C1D1E1F"), Is.True, "set installation_number");

            Assert.That(machine.GetCpuConfigValue("installation_number"),
                Is.EqualTo("10 11 12 13 14 15 16 17 18 19 1A 1B 1C 1D 1E 1F"), "installation_number read-back");
            Assert.That(machine.GetCpuConfigValue("microcode_version"), Is.EqualTo("0x000B"), "microcode_version read-back");
            Assert.That(machine.GetCpuConfigValue("print_version"), Is.EqualTo("0x80C"), "print_version read-back");
        }

        /// <summary>
        /// ApplyCpuConfig throws the CpuND100 away and builds a new one - the configured identity must
        /// survive that rebuild instead of silently reverting to the defaults.
        /// </summary>
        [Test]
        public void Versn_ConfiguredIdentity_SurvivesCpuRebuild()
        {
            Assert.That(machine.SetCpuConfigValue("installation_number",
                "101112131415161718191A1B1C1D1E1F"), Is.True, "set installation_number");
            Assert.That(machine.SetCpuConfigValue("microcode_version", "0x1234"), Is.True, "set microcode_version");

            SelectCpu("ND110CX"); // forces a full CPU + memory rebuild

            ExecVersn(15, out _, out ushort t, out ushort d);
            Assert.That(d, Is.EqualTo(0x1F), "installation number byte 15 after rebuild");
            Assert.That(t, Is.EqualTo(0x1234), "microprogram version after rebuild");
        }

        /// <summary>
        /// The COPY-PASTEABLE .ini line shipped in RetroCore\scripts\ND100\ND100-configs.ini must
        /// actually work.
        ///
        /// The debugger's "cpu config" command splits the command line on whitespace and then splits
        /// each "--key=value" token on the first '=' (DebugCommands.Devices.cs CpuCommand), so this test
        /// reproduces exactly that tokenisation on the literal line from the .ini. It is what proves the
        /// documented forms are usable - in particular that no value contains a space.
        /// </summary>
        [Test]
        public void Versn_IniExampleLine_ParsesAndApplies()
        {
            const string iniLine =
                "cpu config --cpu=ND110CX --mms=MMS2 --fpp=FPP48 --memory=2048 " +
                "--cpu_number=102 --system_type=100 --legal_users=none --microcode_version=L";

            string[] tokens = iniLine.Split(' ');
            for (int i = 2; i < tokens.Length; i++)
            {
                string arg = tokens[i];
                Assert.That(arg.StartsWith("--"), Is.True, $"token '{arg}' must be a --key=value option");

                int eq = arg.IndexOf('=');
                Assert.That(eq, Is.GreaterThan(2), $"token '{arg}' must carry a value");

                string key = arg.Substring(2, eq - 2).ToLower();
                string val = arg.Substring(eq + 1);
                Assert.That(machine.SetCpuConfigValue(key, val), Is.True, $"cpu config --{key}={val}");
            }

            Assert.That(machine.ApplyCpuConfig(), Is.True, "apply the .ini config");
            cpu = (CpuND100)machine.cpu;
            regs = (Registers)cpu.CpuRegisters;

            byte[] prom = ReadInstallationNumber();
            Assert.That((prom[0] << 8) | prom[1], Is.EqualTo(102), "SYSNO from the .ini line");
            Assert.That((prom[2] << 8) | prom[3], Is.EqualTo(100), "HWINFO(2) from the .ini line");
            Assert.That(prom[4], Is.EqualTo(0xFF), "legal_users=none keeps SINTRAN's own NLEGU");
            Assert.That((prom[6] << 8) | prom[7], Is.EqualTo(0x55AA), "signature survives the CPU rebuild");

            ExecVersn(0, out _, out ushort t, out _);
            Assert.That(t, Is.EqualTo(0x000C), "microcode_version=L survives the CPU rebuild");
        }

        /// <summary>
        /// Malformed or out-of-contract values must be rejected rather than silently accepted.
        /// The microprogram-version floor is octal 013 because SINTRAN rejects anything lower at boot.
        /// </summary>
        [Test]
        public void Versn_InvalidValues_AreRejected()
        {
            Assert.That(machine.SetCpuConfigValue("installation_number", "01 02 03"), Is.False,
                "short installation number must be rejected (would reintroduce the out-of-range defect)");
            Assert.That(machine.SetCpuConfigValue("installation_number",
                "101112131415161718191A1B1C1D1E1F20"), Is.False, "17-byte installation number must be rejected");
            Assert.That(machine.SetCpuConfigValue("installation_number",
                "ZZ1112131415161718191A1B1C1D1E1F"), Is.False, "non-hex installation number must be rejected");

            Assert.That(machine.SetCpuConfigValue("microcode_version", "12B"), Is.False,
                "octal 012 is below the SINTRAN minimum of 013 and must be rejected");
            Assert.That(machine.SetCpuConfigValue("microcode_version", "13B"), Is.True,
                "octal 013 is exactly the SINTRAN minimum and must be accepted");

            Assert.That(machine.SetCpuConfigValue("print_version", "0x1000"), Is.False,
                "print version wider than 12 bits must be rejected");
        }

        /// <summary>
        /// The A register VERSN returns is a BIT-FIELD, not a flat number, and the DEFAULTS must be the
        /// values sourced from the ND-120 CPU board and its microcode.
        /// </summary>
        /// <remarks>
        /// Layout (ND-120-DELILAH-L.LISTING.txt lines 128-129):
        /// bits 15-13 PRINT NUMBER, bits 12-8 ECO LEVEL straps, bit 7 CX, bits 6-4 PRINT RELEASE,
        /// bits 3-0 ALD. The sourced default field values come from the CPU board 3202 sheet 41
        /// (IO_REG_41.v): print-release straps 011 -&gt; post-XOR 100 = "D"; ECO straps 5..9 = 1,0,1,0,0;
        /// print-number code 101 =&gt; board print 3202.
        /// Verified end-to-end: the ND-120 default print_number=5 makes TPE INSTRUCTION print
        /// "Print number.........: 3202" (release "D"), and the SINTRAN boot no longer aborts.
        /// "Print release version: D" and "ECO level............: P" come out of these values as-is.
        /// </remarks>
        [Test]
        public void Versn_ARegister_IsTheDocumentedBitField()
        {
            SelectCpu("ND120CX");

            ExecVersn(0, out ushort a, out _, out _);

            // 5 (101 binary) = the SOURCED board print 3202. The old "Mismatch CPU / micro-code-segm"
            // boot abort that forced the boot-safe 4 was root-caused to an emulator gap (the control-store
            // version did not carry the ND-120 bit-15 identity) and fixed in Registers.ReadControlStore,
            // so the ND-120 now defaults to its real print number - see CpuND100.DefaultPrintNumber.
            Assert.That((a >> 13) & 0x07, Is.EqualTo(5), "A bits 15-13 = the sourced ND-120 print number (3202)");
            Assert.That((a >> 8) & 0x1F, Is.EqualTo(20), "A bits 12-8 = ECO straps 5..9 (10100 binary)");
            Assert.That((a >> 7) & 0x01, Is.EqualTo(1), "A bit 7 = CX / HIGH SPEED");
            Assert.That((a >> 4) & 0x07, Is.EqualTo(4), "A bits 6-4 = print release 100 => release D");
            Assert.That(a & 0x0F, Is.EqualTo(regs.ALD & 0x0F), "A bits 3-0 = the ALD switch code");
        }

        /// <summary>
        /// The three decoded A-register fields must be individually settable and must reach the guest.
        /// </summary>
        [Test]
        public void Versn_DecodedAFields_AreConfigurable()
        {
            Assert.That(machine.SetCpuConfigValue("print_number", "3"), Is.True, "set print_number");
            Assert.That(machine.SetCpuConfigValue("print_release", "6"), Is.True, "set print_release");
            Assert.That(machine.SetCpuConfigValue("eco_level", "9"), Is.True, "set eco_level");

            ExecVersn(0, out ushort a, out _, out _);

            Assert.That((a >> 13) & 0x07, Is.EqualTo(3), "configured print number reaches A bits 15-13");
            Assert.That((a >> 4) & 0x07, Is.EqualTo(6), "configured print release reaches A bits 6-4");
            Assert.That((a >> 8) & 0x1F, Is.EqualTo(9), "configured ECO level reaches A bits 12-8");

            Assert.That(machine.GetCpuConfigValue("print_number"), Is.EqualTo("3"), "print_number read-back");
            Assert.That(machine.GetCpuConfigValue("print_release"), Is.EqualTo("F"), "print_release read-back as its letter");
            Assert.That(machine.GetCpuConfigValue("eco_level"), Is.EqualTo("9"), "eco_level read-back");
        }

        /// <summary>
        /// print_number accepts the board print 3202 as a friendly alias for code 101 binary, and
        /// print_release accepts the RELEASE LETTER the board is labelled with.
        /// </summary>
        [Test]
        public void Versn_DecodedAFields_AcceptFriendlyForms()
        {
            Assert.That(machine.SetCpuConfigValue("print_number", "3202"), Is.True, "board print number alias");
            Assert.That(machine.SetCpuConfigValue("print_release", "D"), Is.True, "release letter D");

            ExecVersn(0, out ushort a, out _, out _);
            Assert.That((a >> 13) & 0x07, Is.EqualTo(5), "3202 == code 101 binary");
            Assert.That((a >> 4) & 0x07, Is.EqualTo(4), "D == 4");

            Assert.That(machine.SetCpuConfigValue("print_release", "d"), Is.True, "lower-case letter");
            ExecVersn(0, out ushort a2, out _, out _);
            Assert.That((a2 >> 4) & 0x07, Is.EqualTo(4), "case-insensitive");

            // Same radix rules as every other identity key.
            Assert.That(machine.SetCpuConfigValue("eco_level", "24B"), Is.True, "trailing-B octal");
            ExecVersn(0, out ushort a3, out _, out _);
            Assert.That((a3 >> 8) & 0x1F, Is.EqualTo(20), "octal 24 == 20 decimal");

            Assert.That(machine.SetCpuConfigValue("eco_level", "0x14"), Is.True, "hex");
            ExecVersn(0, out ushort a4, out _, out _);
            Assert.That((a4 >> 8) & 0x1F, Is.EqualTo(20), "0x14 == 20 decimal");
        }

        /// <summary>
        /// Out-of-range decoded A-register field values must be rejected.
        /// </summary>
        [Test]
        public void Versn_DecodedAFields_RejectOutOfRange()
        {
            Assert.That(machine.SetCpuConfigValue("print_number", "8"), Is.False, "print number is 3 bits");
            Assert.That(machine.SetCpuConfigValue("print_release", "8"), Is.False, "print release is 3 bits");
            Assert.That(machine.SetCpuConfigValue("print_release", "H"), Is.False, "H = 8 does not fit in 3 bits");
            Assert.That(machine.SetCpuConfigValue("eco_level", "32"), Is.False, "ECO level is 5 bits");
            Assert.That(machine.SetCpuConfigValue("print_number", "zz"), Is.False, "non-numeric");
        }

        /// <summary>
        /// The LEGACY "print_version" key must still work and must write all four decoded fields at once,
        /// so an existing .ini keeps meaning exactly the bits it always meant (A bits 15-4).
        /// </summary>
        [Test]
        public void Versn_LegacyPrintVersion_StillDrivesTheSameBits()
        {
            Assert.That(machine.SetCpuConfigValue("print_version", "0xB4C"), Is.True, "legacy composite");

            ExecVersn(0, out ushort a, out _, out _);
            Assert.That(a >> 4, Is.EqualTo(0xB4C), "the composite is exactly A bits 15-4");
            Assert.That((a >> 13) & 0x07, Is.EqualTo(5), "decomposes into the print number");
            Assert.That((a >> 8) & 0x1F, Is.EqualTo(20), "decomposes into the ECO level");
            Assert.That((a >> 7) & 0x01, Is.EqualTo(1), "decomposes into the CX bit");
            Assert.That((a >> 4) & 0x07, Is.EqualTo(4), "decomposes into the print release");
            Assert.That(machine.GetCpuConfigValue("print_version"), Is.EqualTo("0xB4C"), "round-trips");
        }
    }
}
