using System.IO;

namespace RetroCore.Machines.ND100.Tests
{
    /// <summary>
    /// Where the ND-500 test media actually live on this box, resolved at run time.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this exists</b></para>
    /// Both ND-500 boot harnesses hardcoded
    /// <c>C:\Users\ronny\Downloads\210319H02-XX-01D.img</c> for the LINKAGE-LOADER
    /// distribution floppy, and one of them additionally hardcoded a path inside a
    /// deleted session scratchpad. The file has since been moved to
    /// <c>Downloads\OLD\</c>, so BOTH paths were dead on 2026-08-27.
    /// <para>
    /// A dead media path does not fail loudly here - the octobus harness prints
    /// "NLL floppy NOT FOUND ... not attached" and carries on, and the ND500 one
    /// simply never mounts fd0. The run then reports that LINKAGE-LOAD-H02 cannot be
    /// placed, which is TRUE and says nothing about the emulator. A missing fixture
    /// and a real defect look identical in that transcript, which is the whole reason
    /// resolution is centralised and ordered here rather than repeated per file.
    /// </para>
    /// <para><b>Order of resolution</b></para>
    /// The first candidate that exists wins:
    ///  - the environment override, so a box with the media elsewhere needs no edit.
    ///  - the current home under the user's Downloads\OLD folder.
    ///  - the older Downloads location, kept so a box that never moved it still works.
    /// The test data folder (NdFloppies) comes second, after the environment override: since
    /// 2026-12-29 the floppy is there. Downloads\OLD had been moved again, and the runs of that
    /// day answered DIRECTORY NOT ENTERED because no floppy was in the drive.
    /// </remarks>
    internal static class Nd500TestMedia
    {
        /// <summary>
        /// The ND LINKAGE-LOADER distribution floppy, product 210319 (volume label
        /// 210319H02-XX-01D), or null when no candidate exists on this box.
        /// </summary>
        /// <remarks>
        /// Contents verified with ndfs on 2026-08-27 - 8 files, all under FLOPPY-USER:
        ///  - <c>IN-NLL-XX-H02:PROG</c> / <c>:XCOM</c> / <c>:INIT</c> - the vendor installer.
        ///  - <c>LINKAGE-LOAD-H02:PSEG</c> / <c>:DSEG</c> / <c>:LINK</c> / <c>:UTIL</c>.
        ///  - <c>DESCRIPTION-FILE:DESC</c>, and THIS is the file that matters: it is the
        ///    only description file on any medium here that REGISTERS LINKAGE-LOAD-H02.
        ///    The hard packs carry the segment files too and still answer NO SUCH DOMAIN,
        ///    because copying a PSEG/DSEG pair onto a pack is not installing a domain.
        /// </remarks>
        internal static string? NllFloppy => Resolve(
            System.Environment.GetEnvironmentVariable("RETROCORE_NLL_FLOPPY_IMAGE"),
            Path.Combine(RetroCore.Testing.TestDataFiles.Folder("NdFloppies"), "210319H02-XX-01D.img"),
            @"C:\Users\ronny\Downloads\OLD\210319H02-XX-01D.img",
            @"C:\Users\ronny\Downloads\210319H02-XX-01D.img");

        /// <summary>
        /// First candidate path that exists, or null.
        /// </summary>
        /// <param name="candidates">
        /// Paths in priority order. Null and empty entries are skipped, so an unset
        /// environment override costs nothing.
        /// </param>
        /// <returns>
        /// The first existing path, or null when none of <paramref name="candidates"/> is there.
        /// </returns>
        private static string? Resolve(params string?[] candidates)
        {
            for (int i = 0; i < candidates.Length; i++)
            {
                string? c = candidates[i];
                if (!string.IsNullOrWhiteSpace(c) && File.Exists(c))
                    return c;
            }
            return null;
        }
    }
}
