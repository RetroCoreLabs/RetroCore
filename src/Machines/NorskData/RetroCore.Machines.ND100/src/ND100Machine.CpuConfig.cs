//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using DapMemoryReference = RetroCore.Debugger.Abstractions.DebugMemoryReference;
using DapAddressSpace = RetroCore.Debugger.Abstractions.DebugAddressSpace;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Chips.Terminal.Terminals;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.SystemBus.Memory; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND100;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100.Utilities.FileLoader;
using static RetroCore.CPU.ND100.CpuND100;

namespace RetroCore.Machines.ND100
{
    // The settings of the processor and the machine's identity.
    public partial class ND100Machine
    {
        #region Generic CPU Configuration

        private static readonly string[] CpuConfigKeys = new[]
        {
            "cpu", "mms", "fpp", "memory", "charset",
            // Which SINTRAN generation the emulated back-wiring PROM should present itself to. This gates
            // everything below it, because K and L want OPPOSITE PROM contents - see SintranVersion.
            "sintran",
            // CPU identity reported by VERSN (opcode 140133), ND-110/ND-120 only.
            // Friendly, decoded back-wiring-PROM fields first - these are what a user normally wants.
            "cpu_number", "system_type", "legal_users",
            // The decoded VERSN A-register identity fields (see CpuND100 "VERSN A-REGISTER IDENTITY
            // BIT-FIELDS"): CPU-board print number, print release and ECO strap level.
            "print_number", "print_release", "eco_level",
            // Then the raw whole-image / version keys. "print_version" is the LEGACY composite of the
            // three keys above plus the CX bit (A bits 15-4) and is kept for configuration compatibility.
            "installation_number", "microcode_version", "print_version",
            // ND-500 / ND-5000 (SAMSON) coprocessor identity (Task #9). Applied to attached octobus
            // stations (and the 3022 servicer) via ApplyNd500Identity(); "auto"/"none" = use the
            // station/servicer constructor default.
            "nd500_cpu_type_and_model", "nd500_micro_version", "nd500_cpu_parameter", "nd500_system_parameters",
            // ND-100 machine behaviour.
            "nd100_clock_isolation",
            // Real-time clock time base: "wall" = one pulse per 20 ms of host time, "ticks" = one
            // pulse per fixed number of CPU clock ticks. See ApplyRtcPacing.
            "rtc",
            // Component settings, pushed down into the attached ND-500 / ND-5000 CPU and its
            // octobus station through IDeviceConfigurable (see SetComponentConfigValue). Listed
            // here so "Config" with no arguments shows them - a setting nobody can discover is
            // barely better than no setting at all. Each replaces an environment variable; the old
            // variable still works as a deprecated fallback and warns once when it is used.
            "demand_segments",              // was ND500X_NO_DEMAND_SEGMENTS (inverted)
            "trap_dispatch",                // was ND500X_NO_TRAP_DISPATCH   (inverted)
            "octobus_sniff_require_init",   // was ND5000_SNIFF_REQUIRE_INIT
            "octobus_sniff_repeat"          // was ND5000_SNIFF_REPEAT
        };

        public bool SupportsCpuReconfiguration => true;

        public string[] GetCpuConfigKeys() => CpuConfigKeys;

        public string GetCpuConfigValue(string key)
        {
            switch (key.ToLower())
            {
                case "cpu": return cpuType.ToString();
                case "mms": return mmsType.ToString();
                case "fpp": return fppType.ToString();
                case "memory": return (memSize / 1024).ToString(); // return in KB
                // Local-console national charset — short code (off/no/se/de).
                case "charset":
                    switch (ConsoleCharset)
                    {
                        case Nd100Charset.Norwegian: return "no";
                        case Nd100Charset.Swedish: return "se";
                        case Nd100Charset.German: return "de";
                        default: return "off";
                    }

                // Which SINTRAN generation the PROM is presenting itself to. "auto" is the unconfigured
                // state, which behaves as L and later.
                case "sintran":
                    return _sintranVersion == SintranVersion.Unset ? "auto" : _sintranVersion.ToString();

                // VERSN identity - always read back from the LIVE CPU, so what is reported is exactly
                // what the guest will see.
                case "installation_number":
                    return FormatInstallationNumber(NDcpu.VersnInstallationNumber);

                // Friendly decoded fields, read back from the LIVE PROM image so what is reported is
                // exactly what SINTRAN's GCPUNR will decode.
                case "cpu_number":
                case "sysno":
                {
                    int word = (NDcpu.VersnInstallationNumber[CpuND100.VersnPromSysnoHighByte] << 8)
                             | NDcpu.VersnInstallationNumber[CpuND100.VersnPromSysnoLowByte];
                    // 0xFFFF is the word -1 that tells SINTRAN "keep the image-baked value".
                    return word == 0xFFFF ? "none" : word.ToString();
                }

                case "system_type":
                {
                    int word = (NDcpu.VersnInstallationNumber[CpuND100.VersnPromSystemTypeHighByte] << 8)
                             | NDcpu.VersnInstallationNumber[CpuND100.VersnPromSystemTypeLowByte];
                    return word == 0xFFFF ? "none" : word.ToString();
                }

                case "legal_users":
                {
                    byte b = NDcpu.VersnInstallationNumber[CpuND100.VersnPromLegalUsersByte];
                    // 0377 octal means "GCPUNR must not touch NLEGU".
                    return b == CpuND100.VersnPromLegalUsersSkip ? "none" : b.ToString();
                }

                case "microcode_version":
                    return "0x" + (NDcpu.VersnMicroprogramVersion & 0x7FFF).ToString("X4");

                // Decoded VERSN A-register fields. Reported as plain decimal codes, and the print
                // release additionally as its letter, because that is how the board is labelled.
                case "print_number":
                    return NDcpu.VersnPrintNumber.ToString();
                case "print_release":
                    return NDcpu.VersnPrintRelease >= 1 && NDcpu.VersnPrintRelease <= 26
                        ? ((char)('A' + NDcpu.VersnPrintRelease - 1)).ToString()
                        : NDcpu.VersnPrintRelease.ToString();
                case "eco_level":
                    return NDcpu.VersnEcoLevel.ToString();

                case "print_version":
                    return "0x" + (NDcpu.VersnPrintVersion & 0x0FFF).ToString("X3");

                // ---- ND-500 / ND-5000 (SAMSON) coprocessor identity (Task #9) ----------------------
                // Read back the CONFIGURED value (not the live station), so "cpu config" reflects what
                // the operator set even before any ND-5000 CPU is attached. "auto" = unconfigured.
                case "nd500_cpu_type_and_model":
                    return _nd500CpuTypeAndModel < 0 ? "auto" : "0x" + _nd500CpuTypeAndModel.ToString("X2");
                case "nd500_micro_version":
                    return _nd500MicroVersion < 0 ? "auto" : "0x" + _nd500MicroVersion.ToString("X4");
                case "nd500_cpu_parameter":
                    return _nd500CpuParameter < 0 ? "auto" : "0x" + _nd500CpuParameter.ToString("X4");
                case "nd500_system_parameters":
                    return FormatNd500SystemParameters();

                case "nd100_clock_isolation":
                    return ClockIsolationEnabled ? "on" : "off";

                // Read back from the LIVE clock device, so what is shown is what is running.
                case "rtc":
                {
                    NDBusRTC rtc = FindRtc();
                    return rtc == null ? "none" : (rtc.WallClockPacing ? "wall" : "ticks");
                }

                // Anything else may belong to an attached ND-500 / ND-5000 component. Reading it
                // back from the component rather than from a machine-side copy means what is
                // displayed is what the component is actually using - a cached copy would let the
                // two drift and report a setting that is no longer in force.
                default: return GetComponentConfigValue(key);
            }
        }

        /// <summary>
        /// Render the configured ND-500 system parameters as a comma-separated hex list (Task #9),
        /// or "auto" when unconfigured. No LINQ - manual join into a StringBuilder.
        /// </summary>
        private string FormatNd500SystemParameters()
        {
            if (_nd500SystemParameters == null || _nd500SystemParameters.Length == 0) return "auto";
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < _nd500SystemParameters.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append("0x").Append(_nd500SystemParameters[i].ToString("X4"));
            }
            return sb.ToString();
        }

        /// <summary>
        /// "auto" / "none" / "-1" all mean "clear this ND-500 identity field back to the
        /// station/servicer constructor default" (Task #9).
        /// </summary>
        private static bool IsNd500AutoKeyword(string value)
        {
            string v = value == null ? "" : value.Trim();
            return string.Equals(v, "auto", StringComparison.OrdinalIgnoreCase)
                || string.Equals(v, "none", StringComparison.OrdinalIgnoreCase)
                || v == "-1";
        }

        /// <summary>
        /// Parse a comma/space-separated list of up to three 16-bit words for
        /// nd500_system_parameters (the ACCP LOAD-SYSTEM-PARAMETERS trio). Task #9.
        /// </summary>
        private bool TryParseNd500SystemParameters(string value, out int[] words)
        {
            words = null;
            if (string.IsNullOrWhiteSpace(value)) return false;
            string[] parts = value.Split(new[] { ',', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || parts.Length > 3) return false; // ACCP micro-cmd 1 exposes exactly three words
            int[] result = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                if (!TryParseIdentityNumber(parts[i], out int w)) return false;
                if (w < 0 || w > 0xFFFF) return false;
                result[i] = w;
            }
            words = result;
            return true;
        }

        public string[] GetCpuConfigValidValues(string key)
        {
            switch (key.ToLower())
            {
                case "cpu":
                {
                    var values = Enum.GetValues(typeof(CpuND100.CpuType));
                    string[] result = new string[values.Length];
                    for (int i = 0; i < values.Length; i++)
                        result[i] = values.GetValue(i).ToString();
                    return result;
                }
                case "mms":
                {
                    var values = Enum.GetValues(typeof(CpuND100.MMSType));
                    string[] result = new string[values.Length];
                    for (int i = 0; i < values.Length; i++)
                        result[i] = values.GetValue(i).ToString();
                    return result;
                }
                case "fpp":
                {
                    var values = Enum.GetValues(typeof(CpuND100.FPPType));
                    string[] result = new string[values.Length];
                    for (int i = 0; i < values.Length; i++)
                        result[i] = values.GetValue(i).ToString();
                    return result;
                }
                case "memory":
                    return new[] { "256", "512", "1024", "2048", "4096" };
                case "charset":
                    return new[] { "off", "no", "se", "de" };
                // "auto" == unconfigured == behaves as L. K is the one that changes anything.
                case "sintran":
                    return new[] { "auto", "K", "L", "M", "N" };

                // Free-form numeric / byte-list values: there is no enumerable set, so return empty and
                // let the format documentation (see SetCpuConfigValue) describe what is accepted.
                case "installation_number":
                case "microcode_version":
                case "print_version":
                case "print_number":
                case "print_release":
                case "eco_level":
                case "cpu_number":
                case "sysno":
                case "legal_users":
                    return Array.Empty<string>();

                // The HWINFO(2) system-type list is explicitly OPEN-ENDED in the SINTRAN source
                // ("SYSTEM TYPE (100,102,500,502,5561..)", PH-P2-OPPSTART.NPL line 3440), so these are
                // SUGGESTIONS for the UI/CLI, not a closed validation set - SetCpuConfigValue accepts
                // any 16-bit number.
                case "system_type":
                    return new[] { "100", "102", "500", "502", "5561", "none" };

                // ND-500 identity: free-form 16-bit values; "auto" keeps the constructor default. The
                // listed numbers are the known 5800-B30 values (SUGGESTIONS, not a closed set).
                case "nd500_cpu_type_and_model":
                    return new[] { "auto", "0x38" };
                case "nd500_micro_version":
                    return new[] { "auto", "0x2E9A" };
                case "nd500_cpu_parameter":
                    return new[] { "auto", "0x0038" };
                case "nd500_system_parameters":
                    return new[] { "auto" };

                case "rtc":
                    return new[] { "wall", "ticks" };

                default:
                    return Array.Empty<string>();
            }
        }

        public bool SetCpuConfigValue(string key, string value)
        {
            switch (key.ToLower())
            {
                case "cpu":
                    if (Enum.TryParse<CpuND100.CpuType>(value, true, out var ct))
                    {
                        _pendingCpuType = ct;
                        _hasPendingConfig = true;
                        return true;
                    }
                    return false;

                case "mms":
                    if (Enum.TryParse<CpuND100.MMSType>(value, true, out var mt))
                    {
                        _pendingMmsType = mt;
                        _hasPendingConfig = true;
                        return true;
                    }
                    return false;

                case "fpp":
                    if (Enum.TryParse<CpuND100.FPPType>(value, true, out var ft))
                    {
                        _pendingFppType = ft;
                        _hasPendingConfig = true;
                        return true;
                    }
                    return false;

                case "memory":
                    if (uint.TryParse(value, out uint memKB) && memKB > 0)
                    {
                        _pendingMemSize = memKB * 1024; // KB to bytes
                        _hasPendingConfig = true;
                        return true;
                    }
                    return false;

                case "charset":
                    // Local-console national charset is a pure presentation setting —
                    // it needs no CPU/memory rebuild, so apply it immediately instead
                    // of deferring to ApplyCpuConfig() (do NOT set _hasPendingConfig).
                    if (Nd100NationalCharset.TryParse(value, out Nd100Charset cs))
                    {
                        ConsoleCharset = cs;
                        return true;
                    }
                    return false;

                case "sintran":
                {
                    // Selects which SINTRAN generation the back-wiring PROM presents itself to. This must
                    // be ORDER-INDEPENDENT relative to the identity keys below, because a .ini normally
                    // lists "cpu config ..." before the "Config ..." lines. ApplyVersnIdentity() recomputes
                    // the WHOLE PROM overlay from the remembered fields on every change, so setting this
                    // after cpu_number still corrects the signature bytes.
                    string v = value.Trim();
                    if (v.Length == 0) return false;

                    // "auto" / "none" clear the setting back to the historical (L and later) default.
                    if (string.Equals(v, "auto", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(v, "none", StringComparison.OrdinalIgnoreCase))
                    {
                        _sintranVersion = SintranVersion.Unset;
                        ApplyVersnIdentity();
                        return true;
                    }

                    if (!Enum.TryParse<SintranVersion>(v, true, out SintranVersion sv)) return false;
                    // Reject "Unset" spelled out - "auto" is the documented spelling for that.
                    if (sv == SintranVersion.Unset) return false;

                    _sintranVersion = sv;
                    ApplyVersnIdentity();
                    return true;
                }

                // ---- CPU identity reported by VERSN (opcode 140133) -------------------------------
                // All three apply IMMEDIATELY to the live CPU (no rebuild needed, so _hasPendingConfig
                // is deliberately NOT set) and are remembered so ApplyCpuConfig can re-apply them to a
                // rebuilt CPU.

                case "installation_number":
                {
                    byte[] parsed = ParseInstallationNumber(value);
                    if (parsed == null) return false;
                    _versnInstallationNumber = parsed;
                    ApplyVersnIdentity();
                    return true;
                }

                // ---- Friendly, decoded back-wiring-PROM fields --------------------------------------
                // These are the keys a user actually wants. Each writes only its own bytes and forces
                // the 0x55/0xAA signature, so SINTRAN's GCPUNR accepts the PROM and the boot banner
                // shows the configured values instead of the ones baked into the disk image.

                case "cpu_number":
                case "sysno":
                {
                    // SYSNO -> "CPU NUMBER" in the SINTRAN banner. "none"/"-1" writes the word -1, which
                    // GCPUNR treats as "leave SINTRAN's image-baked CPU number alone".
                    if (IsSkipKeyword(value)) { _versnCpuNumber = 0xFFFF; ApplyVersnIdentity(); return true; }
                    if (!TryParseIdentityNumber(value, out int sysno)) return false;
                    if (sysno < 0 || sysno > 0xFFFF) return false;
                    _versnCpuNumber = sysno;
                    ApplyVersnIdentity();
                    return true;
                }

                case "system_type":
                {
                    // HWINFO(2) -> "CPU TYPE" in the SINTRAN banner.
                    // The documented codes are 100 / 102 / 500 / 502 / 5561, but the SINTRAN source
                    // writes that list with a trailing ".." (PH-P2-OPPSTART.NPL line 3440), i.e. it is
                    // OPEN-ENDED. Any 16-bit value is therefore accepted; unknown values are NOT an
                    // error, they simply print verbatim in the banner.
                    if (IsSkipKeyword(value)) { _versnSystemType = 0xFFFF; ApplyVersnIdentity(); return true; }
                    if (!TryParseIdentityNumber(value, out int sysType)) return false;
                    if (sysType < 0 || sysType > 0xFFFF) return false;
                    _versnSystemType = sysType;
                    ApplyVersnIdentity();
                    return true;
                }

                case "legal_users":
                {
                    // NLEGU, a SINGLE byte (GCPUNR uses INF2 SHZ -10, the high byte of INF2 only).
                    // 0377 octal = 255 is reserved as the "do not set" marker, so the usable range is
                    // 0..254; "none" selects the marker explicitly.
                    if (IsSkipKeyword(value))
                    {
                        _versnLegalUsers = CpuND100.VersnPromLegalUsersSkip;
                        ApplyVersnIdentity();
                        return true;
                    }
                    if (!TryParseIdentityNumber(value, out int users)) return false;
                    if (users < 0 || users > 0xFE) return false;
                    _versnLegalUsers = users;
                    ApplyVersnIdentity();
                    return true;
                }

                case "microcode_version":
                {
                    if (!TryParseMicrocodeVersion(value, out int micro)) return false;
                    // Bit 15 is the CPU-TYPE identity bit and is owned by the CPU type, never by config.
                    if (micro < 0 || micro > 0x7FFF) return false;
                    // SINTRAN refuses to boot on a microprogram version below octal 013.
                    if (micro < MinimumSintranMicrocodeVersion) return false;
                    _versnMicrocodeVersion = micro;
                    ApplyVersnIdentity();
                    return true;
                }

                // ---- ND-500 / ND-5000 (SAMSON) coprocessor identity (Task #9) -----------------------
                // Apply IMMEDIATELY to every attached octobus station via ApplyNd500Identity() (no CPU
                // rebuild needed, so _hasPendingConfig is deliberately NOT set) and remember the value so
                // a later attach re-applies it. "auto"/"none"/"-1" clears back to the constructor default.
                // All take the same radix forms as the VERSN identity keys (0x.. hex, trailing-B / leading-0
                // octal, otherwise decimal) via TryParseIdentityNumber.

                case "nd500_cpu_type_and_model":
                {
                    if (IsNd500AutoKeyword(value)) { _nd500CpuTypeAndModel = -1; ApplyNd500Identity(); return true; }
                    if (!TryParseIdentityNumber(value, out int tm)) return false;
                    if (tm < 0 || tm > 0xFF) return false; // one byte: type (bits 6-4) + model (bits 3-0)
                    _nd500CpuTypeAndModel = tm;
                    ApplyNd500Identity();
                    return true;
                }

                case "nd500_micro_version":
                {
                    if (IsNd500AutoKeyword(value)) { _nd500MicroVersion = -1; ApplyNd500Identity(); return true; }
                    if (!TryParseIdentityNumber(value, out int mv)) return false;
                    if (mv < 0 || mv > 0xFFFF) return false;
                    _nd500MicroVersion = mv;
                    ApplyNd500Identity();
                    return true;
                }

                case "nd500_cpu_parameter":
                {
                    if (IsNd500AutoKeyword(value)) { _nd500CpuParameter = -1; ApplyNd500Identity(); return true; }
                    if (!TryParseIdentityNumber(value, out int cp)) return false;
                    if (cp < 0 || cp > 0xFFFF) return false;
                    _nd500CpuParameter = cp;
                    ApplyNd500Identity();
                    return true;
                }

                case "nd500_system_parameters":
                {
                    if (IsNd500AutoKeyword(value)) { _nd500SystemParameters = null; ApplyNd500Identity(); return true; }
                    if (!TryParseNd500SystemParameters(value, out int[] words)) return false;
                    _nd500SystemParameters = words;
                    ApplyNd500Identity();
                    return true;
                }

                // ---- Decoded VERSN A-register identity fields ---------------------------------------
                // See the "VERSN A-REGISTER IDENTITY BIT-FIELDS" block in CpuND100 for the sourcing of
                // every field. All three take the same radix forms as the other identity keys
                // (0x.. hex, 0o../trailing-B/leading-0 octal, otherwise decimal).

                case "print_number":
                {
                    // A bits 15-13. The only code with a documented meaning is 5 (101 binary) => board
                    // print 3202, so "3202" is accepted as a friendly alias for it. Everything else is a
                    // raw 3-bit code; TPE prints "????" for a code it does not recognise.
                    // NOTE (root-caused & fixed 2026-07-20, see CpuND100.DefaultPrintNumber): code 5 on an
                    // ND-120 USED to abort the SINTRAN boot with "Mismatch  CPU / micro-code-segm". That was
                    // an emulator gap - the CPU control-store version (TRA CS) did not carry the ND-120
                    // bit-15 identity the microcode segment declares. Fixed in Registers.ReadControlStore,
                    // so code 5 now BOOTS on the ND-120 and is the ND-120 default.
                    string pn = value == null ? "" : value.Trim();
                    if (pn == "3202") { _versnPrintNumber = 5; ApplyVersnIdentity(); return true; }
                    if (!TryParseIdentityNumber(pn, out int printNo)) return false;
                    if (printNo < 0 || printNo > 7) return false;
                    _versnPrintNumber = printNo;
                    ApplyVersnIdentity();
                    return true;
                }

                case "print_release":
                {
                    // A bits 6-4. Accepts the RELEASE LETTER the board is actually labelled with
                    // ("D" = 4, the 3202D value) as well as the raw 3-bit code, exactly like
                    // "microcode_version" accepts a revision letter. A=1 ... G=7; the alphabet is not
                    // compressed, and only A-G fit in three bits.
                    string pr = value == null ? "" : value.Trim();
                    if (pr.Length == 1 && ((pr[0] >= 'A' && pr[0] <= 'Z') || (pr[0] >= 'a' && pr[0] <= 'z')))
                    {
                        int letter = (pr[0] >= 'a') ? (pr[0] - 'a' + 1) : (pr[0] - 'A' + 1);
                        if (letter < 0 || letter > 7) return false;
                        _versnPrintRelease = letter;
                        ApplyVersnIdentity();
                        return true;
                    }
                    if (!TryParseIdentityNumber(pr, out int rel)) return false;
                    if (rel < 0 || rel > 7) return false;
                    _versnPrintRelease = rel;
                    ApplyVersnIdentity();
                    return true;
                }

                case "eco_level":
                {
                    // A bits 12-8 = the five CPU-board ECO straps 5..9 (bit 8 = strap 9 ... bit 12 =
                    // strap 5); a FITTED strap reads 0. This is the raw strap field, NOT the letter TPE
                    // prints. TPE's letter decode was MEASURED, not sourced (see CpuND100.VersnEcoLevel):
                    // bit 12 clear always prints "B"; bit 12 set makes bits 11-8 index the descending,
                    // I/O-skipping list T S R Q P N M L K J H G F E D C. Because that list is inferred
                    // from three probe points rather than read out of TPE, no letter form is offered here.
                    if (!TryParseIdentityNumber(value, out int eco)) return false;
                    if (eco < 0 || eco > 31) return false;
                    _versnEcoLevel = eco;
                    ApplyVersnIdentity();
                    return true;
                }

                case "print_version":
                {
                    if (!TryParseIdentityNumber(value, out int print)) return false;
                    // LEGACY COMPOSITE KEY, kept for configuration compatibility. It is A bits 15-4 as a
                    // single 12-bit number - which is exactly what the old flat model
                    // ((print_version << 4) | (ALD & 0x0F)) meant - so it still selects the same bits.
                    // CpuND100.VersnPrintVersion splits it back into the four real fields.
                    if (print < 0 || print > 0x0FFF) return false;
                    _versnPrintVersion = print;
                    // A composite write supersedes any individual field set earlier, otherwise the
                    // individual fields (applied after it in ApplyVersnIdentity) would silently win.
                    _versnPrintNumber = -1;
                    _versnPrintRelease = -1;
                    _versnEcoLevel = -1;
                    ApplyVersnIdentity();
                    return true;
                }

                case "rtc":
                    // Applied immediately to the live clock device and remembered, so that
                    // ApplyCpuConfig(), which builds a new ND100Memory and with it a new clock
                    // device, can apply it again. Not part of the rebuild set: do NOT set
                    // _hasPendingConfig.
                    if (string.Equals(value, "wall", StringComparison.OrdinalIgnoreCase))
                        _rtcWallClock = true;
                    else if (string.Equals(value, "ticks", StringComparison.OrdinalIgnoreCase))
                        _rtcWallClock = false;
                    else
                        return false;
                    ApplyRtcPacing();
                    return true;

                case "nd100_clock_isolation":
                    // Applied immediately - it is a pure runtime guard, not part of the CPU/memory
                    // rebuild, so do NOT set _hasPendingConfig.
                    if (RetroCore.CPU.ND500.Configuration.LegacyEnvFallback.TryParseFlag(value, out bool isolate))
                    {
                        ClockIsolationEnabled = isolate;
                        return true;
                    }
                    return false;

                default:
                    // COMPONENT KEYS. Anything not handled above is offered to the attached ND-500 /
                    // ND-5000 components, each of which states its own settings through
                    // IDeviceConfigurable. This is the bottom half of the environment-variable
                    // migration: the machine PUSHES a value down into the component, the component
                    // never reaches up for it. Same shape as ApplyNd500Identity() already uses for
                    // the nd500_* identity keys.
                    //
                    // Applied to EVERY attached CPU, not just the first, and the result is the OR of
                    // the attempts - a two-CPU machine would otherwise silently configure one of
                    // them. Full analysis:
                    // E:\Dev\Ronny\ND5000UC\docs\RETROCORE-ENV-VAR-CATALOG-AND-CONFIG-DESIGN-2026-08-26.md
                    return SetComponentConfigValue(key, value);
            }
        }

        /// <summary>
        /// Offer a configuration key to every attached ND-500 / ND-5000 component.
        /// </summary>
        /// <returns>
        /// True if at least one component recognised the key AND parsed the value. False means
        /// "nobody owns this key", which the caller reports - so a typo is visible rather than
        /// silently swallowed.
        /// </returns>
        /// <remarks>
        /// Indexed by CPU number (1-4) rather than enumerated, so this allocates no enumerator and
        /// keeps to the project's no-foreach convention even though config is not a hot path.
        /// </remarks>
        private bool SetComponentConfigValue(string key, string value)
        {
            bool handled = false;

            // THE ND500 3022 LANE FIRST, and it is easy to forget: that CPU is NOT in the
            // Nd5000Cpus dictionary. It is held on its own in _nd500Cpu, because the two
            // lanes attach through different cards (NDBusND500IF vs the octobus station). Missing
            // it here would mean "Config demand_segments off" quietly did nothing on the 3022 lane
            // while reporting success - precisely the silently-ignored-setting failure this whole
            // migration exists to remove.
            if (Nd500Cpu?.Cpu != null && Nd500Cpu.Cpu.SetConfigValue(key, value))
                handled = true;

            for (int cpuNo = 1; cpuNo <= 4; cpuNo++)
            {
                if (!Nd5000Cpus.TryGetValue(cpuNo, out Nd5000CpuAttachment attachment) || attachment == null)
                    continue;

                if (attachment.Cpu != null && attachment.Cpu.SetConfigValue(key, value))
                    handled = true;

                if (attachment.Station != null && attachment.Station.SetConfigValue(key, value))
                    handled = true;
            }

            return handled;
        }

        /// <summary>
        /// Read a configuration key back from the first attached ND-500 / ND-5000 component that
        /// owns it.
        /// </summary>
        /// <returns>
        /// The value, or an empty string when no attached component owns the key.
        /// </returns>
        private string GetComponentConfigValue(string key)
        {
            // The ND500 3022 lane's CPU is held separately from the octobus dictionary - see the
            // note in SetComponentConfigValue.
            if (Nd500Cpu?.Cpu != null)
            {
                string classic = Nd500Cpu.Cpu.GetConfigValue(key);
                if (!string.IsNullOrEmpty(classic)) return classic;
            }

            for (int cpuNo = 1; cpuNo <= 4; cpuNo++)
            {
                if (!Nd5000Cpus.TryGetValue(cpuNo, out Nd5000CpuAttachment attachment) || attachment == null)
                    continue;

                if (attachment.Cpu != null)
                {
                    string v = attachment.Cpu.GetConfigValue(key);
                    if (!string.IsNullOrEmpty(v)) return v;
                }

                if (attachment.Station != null)
                {
                    string v = attachment.Station.GetConfigValue(key);
                    if (!string.IsNullOrEmpty(v)) return v;
                }
            }

            return string.Empty;
        }

        /// <summary>
        /// Push the configured VERSN identity values onto the live CPU.
        /// </summary>
        /// <remarks>
        /// Values that were never configured are left alone so the CpuND100 defaults (the historical
        /// hardcoded values) survive untouched. Called both when a value is set and after
        /// <see cref="ApplyCpuConfig"/> has replaced the CpuND100 instance.
        /// </remarks>
        private void ApplyVersnIdentity()
        {
            if (NDcpu == null) return;

            byte[] prom = NDcpu.VersnInstallationNumber;

            if (_versnInstallationNumber != null)
            {
                // Copy into the CPU's own array - the CPU owns the storage, config only supplies content.
                // This is the RAW escape hatch and writes all sixteen bytes verbatim, signature included,
                // so it CAN deliberately produce a PROM that GCPUNR rejects.
                for (int i = 0; i < 16; i++)
                    prom[i] = _versnInstallationNumber[i];
            }

            // Friendly fields overlay the raw image (see the precedence comment on the fields).
            bool anyFriendly = _versnCpuNumber >= 0 || _versnSystemType >= 0 || _versnLegalUsers >= 0;

            if (_versnCpuNumber >= 0)
            {
                prom[CpuND100.VersnPromSysnoHighByte] = (byte)(_versnCpuNumber >> 8);
                prom[CpuND100.VersnPromSysnoLowByte] = (byte)_versnCpuNumber;
            }

            if (_versnSystemType >= 0)
            {
                prom[CpuND100.VersnPromSystemTypeHighByte] = (byte)(_versnSystemType >> 8);
                prom[CpuND100.VersnPromSystemTypeLowByte] = (byte)_versnSystemType;
            }

            if (_versnLegalUsers >= 0)
                prom[CpuND100.VersnPromLegalUsersByte] = (byte)_versnLegalUsers;

            if (anyFriendly && SintranUsesGcpunr)
            {
                // A friendly key can only have been set because the user wants SINTRAN to READ the value,
                // and GCPUNR exits immediately unless INF3 (bytes 6-7) is exactly 52652 octal. Forcing the
                // signature here is what makes "set cpu_number 7" actually change the boot banner. It is
                // also the ONLY place the signature is switched on: the CPU's default PROM has none, so a
                // pack booted without identity keys keeps its own banner values (L) or boots at all (K).
                prom[CpuND100.VersnPromSignatureHighByte] = (byte)(CpuND100.VersnPromSignature >> 8);
                prom[CpuND100.VersnPromSignatureLowByte] = (byte)(CpuND100.VersnPromSignature & 0xFF);
            }
            else if (!SintranUsesGcpunr && _versnInstallationNumber == null)
            {
                // SINTRAN K and earlier HALT on the GCPUNR signature, so it must not be presented. The
                // default PROM already has none; this write matters after a friendly key had armed it and
                // "sintran K" is set afterwards (the ini order must not matter). Only
                // do this when the raw "installation_number" escape hatch was NOT used - that key writes
                // all sixteen bytes verbatim and stays authoritative, which is what makes it possible to
                // sweep candidate byte 6-7 values while still in K mode.
                prom[CpuND100.VersnPromSignatureHighByte] = (byte)(CpuND100.VersnPromSignatureNone >> 8);
                prom[CpuND100.VersnPromSignatureLowByte] = (byte)(CpuND100.VersnPromSignatureNone & 0xFF);
            }

            if (anyFriendly && !SintranUsesGcpunr)
            {
                // Warn rather than fail: the keys are harmless here, just INERT. Verified by CPU trace -
                // the K start-up code sets PIE = 0300 octal (levels 6 and 7 only) and so reads ONLY PROM
                // bytes 6-7. Bytes 0-5 (SYSNO / HWINFO(2) / NLEGU) are never fetched on K.
                Logger.Log(
                    "[ND100] 'sintran K' is set: cpu_number / system_type / legal_users are IGNORED. " +
                    "SINTRAN K does not read the back-wiring PROM (no GCPUNR) - it reads only the bytes 6-7 " +
                    "signature. On K, set CPU number and CPU type with the NEW-SYSTEM program inside SINTRAN; " +
                    "they are stored in the disk image.",
                    Logger.LogLevel.Error);
            }

            if (_versnMicrocodeVersion >= 0)
                NDcpu.VersnMicroprogramVersion = (ushort)_versnMicrocodeVersion;

            // Legacy composite first: it writes ALL FOUR A-register fields at once. The individual
            // decoded keys are applied afterwards so a field the user named explicitly always wins.
            if (_versnPrintVersion >= 0)
                NDcpu.VersnPrintVersion = (ushort)_versnPrintVersion;

            if (_versnPrintNumber >= 0)
                NDcpu.VersnPrintNumber = (byte)_versnPrintNumber;

            if (_versnPrintRelease >= 0)
                NDcpu.VersnPrintRelease = (byte)_versnPrintRelease;

            if (_versnEcoLevel >= 0)
                NDcpu.VersnEcoLevel = (byte)_versnEcoLevel;
        }

        /// <summary>
        /// Render a 16-byte installation number as the canonical space-separated 2-digit hex form.
        /// </summary>
        /// <param name="bytes">The 16-byte installation number.</param>
        /// <returns>A string such as "01 04 00 01 07 01 01 01 01 01 01 01 01 01 01 01".</returns>
        private static string FormatInstallationNumber(byte[] bytes)
        {
            if (bytes == null) return "";

            // 16 bytes * 2 hex digits + 15 separators = 47 chars.
            var sb = new System.Text.StringBuilder(47);
            for (int i = 0; i < bytes.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(bytes[i].ToString("X2"));
            }
            return sb.ToString();
        }

        /// <summary>
        /// Parse the 16-byte EPROM installation number reported by VERSN.
        /// </summary>
        /// <remarks>
        /// Accepted formats (all case-insensitive, all meaning the same 16 bytes):
        ///  - space separated hex bytes: "01 04 00 01 07 01 01 01 01 01 01 01 01 01 01 01"
        ///  - comma separated hex bytes: "01,04,00,01,..."
        ///  - one contiguous 32-digit hex string: "01040001070101010101010101010101"
        /// Separators (space, tab, comma, colon, dash, underscore) and a leading "0x" on the whole
        /// string are ignored. Exactly 32 hex digits (16 bytes) must remain, otherwise the value is
        /// rejected. Anything shorter would reintroduce the out-of-range defect this replaced.
        /// </remarks>
        /// <param name="value">The raw configuration text.</param>
        /// <returns>A new 16-byte array, or null when the text is not a valid 16-byte hex value.</returns>
        private static byte[] ParseInstallationNumber(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;

            // Strip separators into a stack buffer - no allocation until the result array itself.
            Span<char> digits = stackalloc char[32];
            int count = 0;

            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == ' ' || c == '\t' || c == ',' || c == ':' || c == '-' || c == '_') continue;

                // Allow a single "0x"/"0X" prefix per token (and on the whole string).
                if ((c == 'x' || c == 'X') && count == 1 && digits[0] == '0')
                {
                    count = 0;
                    continue;
                }

                int nibble = HexDigitValue(c);
                if (nibble < 0) return null;      // not hex -> reject
                if (count >= 32) return null;     // too many digits -> reject
                digits[count++] = c;
            }

            if (count != 32) return null;         // must be EXACTLY 16 bytes

            byte[] result = new byte[16];
            for (int i = 0; i < 16; i++)
                result[i] = (byte)((HexDigitValue(digits[i * 2]) << 4) | HexDigitValue(digits[i * 2 + 1]));

            return result;
        }

        /// <summary>
        /// Value of a single hexadecimal digit.
        /// </summary>
        /// <param name="c">Character to convert.</param>
        /// <returns>0-15, or -1 when the character is not a hex digit.</returns>
        private static int HexDigitValue(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }

        /// <summary>
        /// Parse a single VERSN identity number.
        /// </summary>
        /// <remarks>
        /// Accepted radix forms:
        ///  - "0x708" / "0X708" - hexadecimal
        ///  - "3410B" / "0o3410" / "03410" - octal (trailing B is the Norsk Data convention; a bare
        ///    leading zero is also octal, so "014" is 12, matching how ND documentation writes octal)
        ///  - "1800" - decimal (no prefix, no suffix, no leading zero)
        /// </remarks>
        /// <param name="value">The raw configuration text.</param>
        /// <param name="result">Parsed value on success, 0 on failure.</param>
        /// <returns>True when the text parsed cleanly.</returns>
        private static bool TryParseIdentityNumber(string value, out int result)
        {
            result = 0;
            if (string.IsNullOrWhiteSpace(value)) return false;

            string s = value.Trim();
            int radix = 10;

            if (s.Length > 2 && (s[0] == '0') && (s[1] == 'x' || s[1] == 'X'))
            {
                radix = 16;
                s = s.Substring(2);
            }
            else if (s.Length > 2 && (s[0] == '0') && (s[1] == 'o' || s[1] == 'O'))
            {
                radix = 8;
                s = s.Substring(2);
            }
            else if (s.Length > 1 && (s[s.Length - 1] == 'b' || s[s.Length - 1] == 'B'))
            {
                radix = 8;
                s = s.Substring(0, s.Length - 1);
            }
            else if (s.Length > 1 && s[0] == '0')
            {
                // Bare leading zero = octal, the way ND manuals and the SINTRAN listings write it
                // ("014" = revision L, "0377" = the NLEGU skip marker). "0" alone stays decimal zero.
                radix = 8;
                s = s.Substring(1);
            }

            if (s.Length == 0) return false;

            int acc = 0;
            for (int i = 0; i < s.Length; i++)
            {
                int d = HexDigitValue(s[i]);
                if (d < 0 || d >= radix) return false;
                acc = acc * radix + d;
                if (acc > 0xFFFF) return false; // identity values are at most 16 bits
            }

            result = acc;
            return true;
        }

        /// <summary>
        /// True when a friendly identity value means "do not let SINTRAN overwrite this field".
        /// </summary>
        /// <remarks>
        /// GCPUNR skips SYSNO and HWINFO(2) when their PROM word is -1, and skips NLEGU when its byte
        /// is 0377 octal. All three spellings below select that skip marker.
        /// </remarks>
        /// <param name="value">The raw configuration text.</param>
        /// <returns>True when the text is the "leave this field alone" keyword.</returns>
        private static bool IsSkipKeyword(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return false;

            string s = value.Trim();
            return string.Equals(s, "none", StringComparison.OrdinalIgnoreCase)
                || string.Equals(s, "keep", StringComparison.OrdinalIgnoreCase)
                || string.Equals(s, "image", StringComparison.OrdinalIgnoreCase)
                || s == "-1";
        }

        /// <summary>
        /// Parse the microprogram (microcode) version reported by VERSN in T.
        /// </summary>
        /// <remarks>
        /// Everything <see cref="TryParseIdentityNumber"/> accepts is accepted here, plus the form a
        /// user actually has in hand - the REVISION LETTER printed on the microcode EPROM label.
        ///
        /// A single letter A-Z (case-insensitive) is the plain alphabet position, and the alphabet is
        /// NOT compressed - "I" is NOT skipped. So A=1, ... I=9, ... K=11 (octal 013), L=12 (octal 014).
        /// The letter only supplies the LOW 8 BITS; the high byte is left at whatever the CPU-type
        /// default already put there. Since the defaults now come straight from the VERSN microcode ARG
        /// literals (octal 13 / 100014), that high byte is ZERO on every CPU type.
        ///
        /// All of these therefore mean exactly the same thing, revision L:
        ///  - "L" or "l"   - revision letter
        ///  - "014"        - ND octal, bare leading zero
        ///  - "0o14"       - explicit octal prefix
        ///  - "14B"        - ND octal, trailing-B convention
        ///  - "0x0C"       - hexadecimal
        ///  - "12"         - decimal
        /// Note "B" alone is the revision letter B (= 2); the trailing-B octal form needs at least one
        /// digit in front of it ("14B"), so the two never collide.
        ///
        /// The result keeps the current high byte, so setting a bare letter never destroys it.
        /// </remarks>
        /// <param name="value">The raw configuration text.</param>
        /// <param name="result">Parsed version word on success, 0 on failure.</param>
        /// <returns>True when the text parsed cleanly.</returns>
        private bool TryParseMicrocodeVersion(string value, out int result)
        {
            result = 0;
            if (string.IsNullOrWhiteSpace(value)) return false;

            string s = value.Trim();

            if (s.Length == 1)
            {
                char c = s[0];
                int letter = -1;
                if (c >= 'A' && c <= 'Z') letter = c - 'A' + 1;
                else if (c >= 'a' && c <= 'z') letter = c - 'a' + 1;

                if (letter > 0)
                {
                    // Keep the existing high byte - only the revision (low 8 bits) is being set.
                    // The microcode ARG literals have a ZERO high byte, so the fallback is 0 too.
                    int high = NDcpu != null ? (NDcpu.VersnMicroprogramVersion & 0x7F00) : 0x0000;
                    result = high | letter;
                    return true;
                }

                // A single character that is not a letter still has to be a valid number ("7").
            }

            return TryParseIdentityNumber(s, out result);
        }

        public bool ApplyCpuConfig()
        {
            if (!_hasPendingConfig) return true; // nothing to do

            // Copy pending → active
            cpuType = _pendingCpuType;
            mmsType = _pendingMmsType;
            fppType = _pendingFppType;
            memSize = _pendingMemSize;

            // Unhook old event handlers
            // (The CPU's clock event of the old code is not here: the device scheduler gives the
            // cards their time, and it is started again below.)
            if (mem != null)
                mem.OnActiveTerminalChanged = null;

            // Clear all controllers
            IReadOnlyList<string> controllerIds = GetControllerIds();
            for (int i = 0; i < controllerIds.Count; i++)
            {
                RemoveController(controllerIds[i]);
            }

            // Create new Memory and CPU
            mem = new ND100Memory(memSize, cpuType, Environment);

            NDcpu = new CpuND100(mem.Bus, cpuType, mmsType, fppType);
            // The CPU asks the memory class which addresses hold memory and of which kind,
            // because a card's own memory lies over main memory (see ND100Memory).
            NDcpu.PhysicalMemory = mem;
            // The machine base hands out the new bus and the new CPU from here on, and moves an
            // attached debugger over to them.
            ReplaceBusAndCpu(mem.Bus, NDcpu);

            // The rebuilt CpuND100 starts from its own default VERSN identity, so re-apply anything the
            // user configured before the rebuild (otherwise "cpu config" would silently reset it).
            ApplyVersnIdentity();

            // Same for the real-time clock: the new ND100Memory carries a new clock device.
            ApplyRtcPacing();

            // Re-wire event handlers
            NDcpu.OnIdentIODevice = IdentIODevice;
            mem.OnActiveTerminalChanged = (idx) => ConnectionManager.SwitchConsole(idx);

            // Rebuild caches
            CacheIODevices();
            // The cards are new objects: a fresh device scheduler, and every card's clock and
            // interrupt lines registered again (where the old code hooked the CPU's clock event).
            RegisterScheduledDevices();
            RegisterDiskControllers();

            // Re-register default console terminal with ConnectionManager
            // (ConnectionManager persists across reconfiguration but devices are new)
            var newConsole = mem.DefaultConsoleTerminal;
            if (newConsole != null)
            {
                ConnectionManager.RegisterConsoleDevice(newConsole);
            }
            ConnectionManager.ForgetAddedCards();
            AddTerminalsOfSettings();

            // Update window title
            WindowTitle = "Norsk Data - " + cpuType.ToString();

            _hasPendingConfig = false;

            Logger.Log($"CPU reconfigured: {cpuType}, {mmsType}, {fppType}, {memSize / 1024} KB", Logger.LogLevel.Device);
            return true;
        }

        #endregion
    }
}
