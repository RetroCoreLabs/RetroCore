//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    // Which model and microprogram version the ND-5000 says it is, read from the loaded control store.
    public partial class OctobusND5000Station
    {
        /// <summary>
        /// Task #16: source the 3RMICV reply fields (MicroVersion, CpuParameter) from the LOADED
        /// control store instead of the servicer's constructor defaults, so a different image is
        /// reported faithfully rather than as a hardcoded 5800.
        /// <para>
        /// The microcode's <c>CPU_READ</c> (@017130) composes both at INIT:
        ///   - <b>version</b> = control-store <b>word 1</b> (LARG), last halfword - answered by
        ///     <c>MSG_VERSRD</c> (@015331) verbatim. Read directly (0x2E9A for 5800-B30). [V]
        ///   - <b>CPUPAR</b> = a PER-MODEL constant selected by the word-7 model byte (e.g.
        ///     <c>CPUMOD08 @017243 SARG=001741B</c> for model 8), stored to <c>srf[0o2015]</c> and
        ///     returned by 3RMICV. It is NOT a raw control-store cell, so it is looked up from the
        ///     word-7 model byte. [V for model 8; other packed bytes [OPEN] - see TryCpuParForModelByte]
        /// </para>
        /// Precedence: operator config (Task #9, the *Explicit flags) wins; otherwise CS-derived; a
        /// model byte we cannot map leaves the existing CpuParameter (constructor default) untouched.
        /// </summary>
        private void DeriveCpuIdentityFromControlStore()
        {
            if (!HaveControlStore || _servicer == null)
                return;

            // word 1 = LARG version halfword; word 7 = CPUMODEL packed byte (type<<4 | digit).
            ushort version = ReadCsHalfword(1, 7);
            byte modelByte = (byte)(ReadCsHalfword(7, 7) & 0xFF);

            // MicroVersion: direct, verified read. Skip on a zero (unloaded/unpatched) store, and
            // never override an operator-set value.
            if (!_servicer.MicroVersionExplicit)
            {
                if (version != 0)
                {
                    _servicer.MicroVersion = version;
                    Log($"3RMICV MicroVersion := 0x{version:X4} from control-store word 1 (LARG)");
                }
                else
                {
                    Log("3RMICV MicroVersion: control-store word 1 is 0 (store not loaded/patched) - "
                        + $"keeping default 0x{_servicer.MicroVersion:X4}");
                }
            }

            // CpuParameter: the model word this ACCP answers to the microprogram's AIB command 3.
            if (!_servicer.CpuParameterExplicit)
            {
                if (TryCpuParForModelByte(CpuTypeAndModel, modelByte, out ushort cpupar))
                {
                    _servicer.CpuParameter = cpupar;
                    Log($"3RMICV CpuParameter := 0x{cpupar:X4} (ACCP command-3 model answer; control-store "
                        + $"model byte 0x{modelByte:X2})");
                }
                else
                {
                    // Neither the station nor the store names a model: keep the current value and say so.
                    Log($"3RMICV CpuParameter: no ACCP model and control-store model byte 0 - keeping "
                        + $"current 0x{_servicer.CpuParameter:X4}");
                }
            }
        }

        /// <summary>
        /// The CPU parameter 3RMICV returns: the model word the ACCP answers to the microprogram's
        /// AIB command 3. Read off the B30 listing (<c>MICRO-5800-B30.md</c>):
        /// <list type="bullet">
        ///   <item><description><c>CPU_READ</c> @017132 sends AIB command 3 (SC11 = BM01+1) and
        ///   @017136 reads the answer from AOB into SC13.</description></item>
        ///   <item><description>@017137 writes SC13 (halfword) through RF1, which the call at @017133
        ///   pointed at <c>srf[0o2015]</c> (<c>ADR_CPUPAR</c> @017364). No other word writes that
        ///   cell.</description></item>
        ///   <item><description><c>MSG_VERSRD</c> @015330-015334 returns <c>srf[0o2015]</c> as the
        ///   second 3RMICV halfword.</description></item>
        ///   <item><description><c>CPUMOD08</c> @017244 then requires the answer to be exactly 070B
        ///   (and <c>CPUMOD04/05/07</c> 044B/045B/047B), or the CPU is reported unavailable.</description></item>
        /// </list>
        /// So on a machine that comes up the value is the packed model byte (type &lt;&lt; 4 | model),
        /// 0x0038 for an ND-5800. The value this method used to return, 0x03E1 (001741B), is the SARG
        /// of <c>CPUMOD08</c> @017243, which <c>CPUSAVE</c> @017252-017253 writes to
        /// <c>srf[0o2014]</c> (<c>ADR_MODMASK</c>), not to <c>srf[0o2015]</c>. SINTRAN's GETCP
        /// (MON 60 function 170B) hands the parameter out, and the NUCLEUS server refuses any model
        /// digit other than 2, 4, 5, 7 or 10B with error 101035B "Not correct hardware
        /// configuration" - which 0x03E1 (digit 1) triggered, so Backup Manager could not use a
        /// streamer on an ND-5000 (nd100x BUGS.md P2).
        /// <para>
        /// The station's own command-3 answer (<see cref="CpuTypeAndModel"/>) wins when it is set,
        /// because that is what the microcode reads. When it is 0 (not configured) the control
        /// store's word-7 byte stands in for it - the same byte the station reports as the model
        /// everywhere else. That fallback cannot express <c>CPUMOD02</c> @017164-017173, which lets a
        /// 5200 microprogram (byte 022B) run on a machine whose ACCP reports another model; configure
        /// <see cref="CpuTypeAndModel"/> for that case.
        /// </para>
        /// </summary>
        /// <param name="accpModel">The station's command-3 answer, 0 when not configured.</param>
        /// <param name="modelByte">The control store's word-7 packed model byte, 0 when not loaded.</param>
        /// <param name="cpupar">The CPU parameter, or 0 when neither source names a model.</param>
        /// <returns>True when a value was found.</returns>
        internal static bool TryCpuParForModelByte(ushort accpModel, byte modelByte, out ushort cpupar)
        {
            cpupar = accpModel != 0 ? accpModel : modelByte;
            return cpupar != 0;
        }

        /// <summary>
        /// Send a canned ACCP Messack (status = OK) to the ND-100 on <paramref name="replyOmd"/>.
        ///
        /// Per the carves (CARVE-ANSWER-OCTOBUS-ACCP-SELFTEST-CSLOAD-2026-07-18.md +
        /// CARVE-ANSWER-OCTOBUS-CPU-PRESENCE-2026-07-18.md) the ACCP command library
        /// answers EVERY OMD-3 command with a multibyte Messack whose leading status /
        /// ETYPE high byte = MFACK(0). The same all-zero reply satisfies:
        ///  - the CMSYSPAR presence ACK (sets CPUAVAILABLE.5ALIVE in 5OMBREAD, MP-P2-N500.NPL:3470),
        ///  - the RTEST/CMRSE 060B self-test poll ("2-byte self-test status = 0 = OK", §5.3.54),
        ///  - each LOCSD/LOCSM control-store-load message (§5.3.17/18), and
        ///  - the post-terminate CMALI 037B alive-check (§5.3.26).
        /// The wire body is [srcOMD, count, payload...]; the requester reads the status/
        /// ETYPE from the first payload word, so payload[0] (its high byte) must be
        /// MFACK = 0. The fabric stamps OUR station (70B) as the source, which SINTRAN
        /// verifies is in FN5DEST..LN5DEST.
        /// </summary>
        /// <param name="replyOmd">Reply-to OMD: the command's srcOMD (body[0]) for most
        /// commands, or the CMSYSPAR S5 field (body[4] = 5OMDNO) for the presence ACK.</param>
        /// <summary>
        /// Send the microprogram's model/version report to the ND-100 as a TRAP_OCBM multibyte,
        /// which is what a real ND-5000 does at the end of its post-STAMIC0 INIT sequence
        /// (CPU_READ @017130 validates model+version, then CPU_AVAIL @017266 / CPU_UNAVA1 @017276
        /// -> CPU_MESSAGE @017301 -> TRAP_OCBM @016727) [V MICRO-5800-B30.md].
        ///
        /// Wire format [V manual ND-05.017.01 "Multibyte Message Description"]:
        ///   FaultType 202B (0x82) = NotFatal, 203B (0x83) = Fatal, both 6 bytes total;
        ///   NumberOfBytes = MessageBody + 2, where the 2 are FaultType + ErrorReporter;
        ///   ErrorReporter 1 = MicroProgram; MessageBody = Current CPUModel (1B),
        ///   My CPUModel (1B), MicroprogramVersion (2B); SourceCmd = 4.
        /// The manual labels BOTH codes "Wrong microprogram" - that is a naming artefact. It is
        /// one model/version report: NotFatal(202B) means the model matched and the version was
        /// in range ("CPU available"), Fatal(203B) means it did not. We therefore MUST send 202B
        /// with matching models, or SINTRAN prints "Wrong microprogram" again.
        ///
        /// "Current CPUModel" (what the ACCP/backplane reports) and "My CPUModel" (word 7 of the
        /// loaded control store) are both taken from the image we modelled as loaded, so they are
        /// equal by construction and the version is necessarily inside its own model's window
        /// [V CARVE-ANSWER-OCTOBUS-WRONG-MICROPROGRAM-2026-07-19.md]. Addressed to SINTRAN's
        /// receive OMD (5OMDNO = LSYSPAR word 1 &gt;&gt; 8) exactly like the GIVEINT answer word;
        /// 5OMBREAD (MP-P2-N500.NPL:3459-3511) decodes it and sets 5ALIVE.
        /// </summary>
        /// <summary>
        /// Trace how the CPU model we hand the ACCP was derived from the loaded control store.
        /// Enabled with DEBUGTRACE 2 (Logger.LogLevel.Device) like all other station tracing.
        ///
        /// THE MODEL BYTE IS TWO PACKED FIELDS, NOT A CHARACTER. Authoritative layout from
        /// ND-60230-5-EN SINTRAN III Release Information K-version, Function 156a WRSYSINFO
        /// (the "ND-500 CPU and Microprogram version" INTEGER4):
        ///     bits  0-15  microprogram version
        ///     bits 16-19  CPU MODEL digit: 2=5200, 4=5400, 5=5500, 6=5600, 7=5700, 8=5800
        ///     bits 20-21  CPU TYPE:        1=5200, 2=5400/5500/5600/5700, 3=5800
        /// The model byte we report is exactly (INTEGER4 >> 16) &amp; 0x3F, i.e.
        ///     bits 0-3 = model digit, bits 4-5 = CPU type.
        /// So 0x38 = type 3, digit 8 = ND-5800.
        ///
        /// **0x38 IS NOT ASCII '8', despite being the same byte value.** The collision is exact
        /// and dangerous: ASCII '0'-'9' are 0x30-0x39, and CPU type 3 puts 0b11 in precisely the
        /// bits where ASCII's 0x30 marker sits, so EVERY type-3 model (5800, 5900) reads as a
        /// plausible ASCII digit. A type-2 machine would report 0x24/0x25/0x27 and the ASCII
        /// reading would collapse immediately. Do not treat this byte as text.
        ///
        /// The ACCP's own CMD-5 discovery reply uses a DIFFERENT encoding - content byte 1 is the
        /// bare digit (8 for ND-5800) and the firmware computes model = 0x5000 | (byte1 &lt;&lt; 8).
        /// Feeding our packed 0x38 into that formula yields 0x7800, which is not a model. The two
        /// encodings must be converted, never plumbed together:
        ///     their digit = ourByte &amp; 0x0F;    ourByte = (type &lt;&lt; 4) | digit
        ///
        /// The ACCP does not accept an arbitrary digit: it derives the CPU TYPE from its signature
        /// matrix at 0x00114550 and rejects any digit outside that type's set. Accepted sets, from
        /// the ACCP firmware carve [V ANSWERS-TO-ND5000-TEAM-2026-07-30.md section 2, ND-324716 /
        /// PCB 5616 firmware] - note they line up exactly with the WRSYSINFO CPU-type field, which
        /// is what tells us their "class" and ND's "CPU type" are the same thing:
        ///     type 1 -> 0x5200
        ///     type 2 -> 0x5400, 0x5500, 0x5700   (WRSYSINFO also lists 5600 in this type)
        ///     type 3 -> 0x5800, 0x5900           (WRSYSINFO predates 5900 and omits it)
        /// With the signature matrix reading zero the type is 3, which is WHY ND-5800 is the only
        /// value that currently passes - it is forced by the image, not chosen by us.
        /// </summary>
        /// <param name="cpuModel">The packed model byte taken from control-store word 7.</param>
        /// <param name="version">The microprogram version from control-store word 1 (LARG).</param>
        private void LogCpuModelDerivation(byte cpuModel, ushort version)
        {
            // WRSYSINFO field split: bits 4-5 = CPU type, bits 0-3 = model digit. Masking the type
            // to 2 bits rather than taking the high nibble is deliberate - bits 6-7 are not part
            // of the field, so a nibble read would silently fold them in if they were ever set.
            int cpuType = (cpuModel >> 4) & 0x03;      // bits 4-5 = CPU type
            int modelDigit = cpuModel & 0x0F;          // bits 0-3 = model digit (ND-5<digit>00)

            // What this CPU type will accept, so a mismatch is visible in the log itself rather
            // than only as a downstream "Wrong microprogram".
            string accepted;
            switch (cpuType)
            {
                case 1: accepted = "5200"; break;
                case 2: accepted = "5400, 5500, 5600, 5700"; break;
                case 3: accepted = "5800, 5900"; break;
                default: accepted = "UNKNOWN TYPE - not in the carved table (1-3)"; break;
            }

            Log($"CPU MODEL derivation: control-store word 7 last halfword = 0x{_controlStore![7 * 8 + 7]:X4}"
                + $" -> model byte 0x{cpuModel:X2} = CPU type {cpuType} (bits 4-5), model digit"
                + $" {modelDigit} (bits 0-3) -> ND-5{modelDigit}00. Type {cpuType} accepts: {accepted}.");
            // The bare digit is what the ACCP's CMD-5 discovery encoding carries. Print it next to
            // the packed byte so nobody ever plumbs 0x38 into model = 0x5000 | (byte << 8), which
            // would produce 0x7800 - not a model, and refused by the type check.
            Log($"CPU MODEL derivation: bare digit for the ACCP CMD-5 encoding = 0x{modelDigit:X2}"
                + $" (model = 0x5000 | (0x{modelDigit:X2} << 8) = 0x{0x5000 | (modelDigit << 8):X4})."
                + " NOTE the packed byte 0x38 is NOT ASCII '8' even though the values coincide.");
            Log($"CPU MODEL derivation: control-store word 1 last halfword = 0x{_controlStore[1 * 8 + 7]:X4}"
                + $" -> microprogram version 0x{version:X4}.");
            Log($"CPU MODEL derivation: reporting Current=0x{cpuModel:X2} My=0x{cpuModel:X2}"
                + " (equal by construction - both read from the SAME loaded image, so they cannot"
                + " disagree and the version is necessarily inside its own model's window).");

            // A zero model byte means we are reporting a model out of an image we never loaded.
            // Say so loudly rather than letting SINTRAN report the confusing EWRON instead.
            if (cpuModel == 0)
                Log("CPU MODEL derivation: WARNING - model byte is 0x00. The control store"
                    + " appears not to be loaded (or word 7 is not where we think). SINTRAN will"
                    + " answer this with 'Wrong microprogram' (EWRON).");

            // ALSO put it in the exchange log, so a capture handed to the ACCP team shows WHERE
            // the model digit came from and not merely which byte went on the wire. Their side
            // cross-checks this exact digit, so the derivation is the useful half.
            if (_accpExchangeLog.Count < ACCP_EXCHANGE_LOG_CAP)
                _accpExchangeLog.Add(
                    $"CPUMODEL-DERIV csWord7=0x{_controlStore[7 * 8 + 7]:X4} packedModel=0x{cpuModel:X2}"
                    + $" cpuType={cpuType}(bits4-5) modelDigit={modelDigit}(bits0-3) (ND-5{modelDigit}00)"
                    + $" accepts=[{accepted}] bareDigitForCmd5=0x{modelDigit:X2} NOT-ASCII"
                    + $" csWord1=0x{_controlStore[1 * 8 + 7]:X4} version=0x{version:X4}");
        }

        private void SendMicroprogramModelReport()
        {
            if (Fabric == null || !HaveControlStore)
                return;

            // Read model + version out of the control store we modelled as loaded, rather than
            // hardcoding them - that way "Current" and "My" cannot disagree and the version is
            // necessarily inside its own model's window. Word N of the image is microword N
            // (word 7 = bytes 0x70-0x7F); each microword is 8 halfwords and both fields sit in
            // the LAST halfword (byte offsets 14-15) [V docs\MC\README.md:54-98, 4-image diff].
            // Measured on the loaded 5800-B30 image, last halfword per word 0..9:
            //   2E9A 2E9A 0000 4800 0000 0000 0000 0038 0000 0000
            // i.e. word 1 = 0x2E9A (LARG version), word 7 = 0x0038 (packed type 3, model 8).
            ushort version = ReadCsHalfword(1, 7);                  // word 1 = LARG     -> 0x2E9A for 5800-B30
            byte cpuModel = (byte)(ReadCsHalfword(7, 7) & 0xFF);    // word 7 = CPUMODEL -> 0x38 for 5800

            // TRACE THE DERIVATION, not just the result. The model byte is the single value the
            // ACCP cross-checks and the only thing standing between us and "Wrong microprogram"
            // (EWRON), and it is DERIVED from the loaded control-store image rather than chosen -
            // so a wrong image silently produces a wrong model. Printing the raw halfwords next
            // to the decoded class/digit makes "which image did we actually load" answerable from
            // a log instead of a debugger. Costs nothing: Log() is gated on DEBUGTRACE 2.
            LogCpuModelDerivation(cpuModel, version);

            byte[] report = new byte[]
            {
                0x82,       // FaultType 202B - NotFatal model/version report ("CPU available")
                0x01,       // ErrorReporter = 1 (MicroProgram)
                cpuModel,   // Current CPUModel (ACCP/backplane side)
                cpuModel,   // My CPUModel (loaded CS word 7) - equal by construction
                (byte)(version >> 8),
                (byte)(version & 0xFF),
            };

            int destOmd = (LSysparWord1 >> 8) & 0x3F; // 5OMDNO - runtime-allocated, never hardcode
            RecordAccpExchange(outbound: true, omd: destOmd, payload: report,
                note: $"TRAP_OCBM 202B model/version report (model=0x{cpuModel:X2} version=0x{version:X4})");
            NoteAccpReply();
            SendMultibyteMessage(Fabric, _accpMessage.Source, destOmd, sourceOmd: 4, report);
        }
    }
}
