//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Buses.IEC;
using RetroIO.Storage.Formats.Images;

namespace RetroCore.Devices.IEC.Lle
{
    /// <summary>
    /// Makes the disk of a real-ROM 1541 or 1571 from a <c>.g64</c> file, which holds the raw bytes of each
    /// track as the head sees them, with the speed they were written at. RetroIO reads the file
    /// (<see cref="G64Image"/>); <see cref="G64WriteBack"/> puts written tracks back into it.
    /// </summary>
    public static class G64Disk
    {
        private const string Extension = ".g64";

        /// <summary>Whether a file is taken for a <c>.g64</c> file, by its name.</summary>
        /// <param name="path">The file.</param>
        /// <returns><c>true</c> when the name ends in <c>.g64</c>; letter case does not matter.</returns>
        public static bool HasItsName(string path) => path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

        /// <summary>Whether bytes are those of a <c>.g64</c> file, by how they begin.</summary>
        /// <param name="file">The whole file.</param>
        /// <returns><c>true</c> when they are.</returns>
        public static bool IsG64(ReadOnlySpan<byte> file) => G64Image.IsG64(file);

        /// <summary>
        /// Says why a drive cannot use a <c>.g64</c> file, in words for the user.
        /// </summary>
        /// <param name="drive">The drive, or <see langword="null"/> when there is none.</param>
        /// <param name="path">The file.</param>
        /// <returns>The reason, or <see langword="null"/> when the drive can use it.</returns>
        public static string? Problem(IECDevice? drive, string path)
        {
            if (drive is not LleGcrDriveBoard)
            {
                return "A .g64 disk needs a 1541 or 1571 drive that runs its own ROM. Change the kind of this drive to one with \"genuine ROM\" in its name.";
            }
            try
            {
                Read(File.ReadAllBytes(path), out _);
                return null;
            }
            catch (InvalidDataException ex)
            {
                return ex.Message + ".";
            }
            catch (IOException ex)
            {
                return ex.Message;
            }
            catch (UnauthorizedAccessException ex)
            {
                return ex.Message;
            }
        }

        /// <summary>
        /// Builds the disk. A track the file does not have is unformatted; a half track it does have is found
        /// by a head that stands between two tracks.
        /// </summary>
        /// <param name="file">The whole file.</param>
        /// <param name="image">What the file holds, for writing it back.</param>
        /// <returns>The disk, with one side.</returns>
        /// <exception cref="InvalidDataException">The file is of another kind or is damaged.</exception>
        public static GcrDisk Read(ReadOnlySpan<byte> file, out G64Image image)
        {
            image = G64Image.Read(file);

            // The file may have places for more tracks than the head can reach.
            GcrTrack[] tracks = new GcrTrack[GcrDisk.LastHeadTrack];
            GcrTrack?[] between = new GcrTrack?[GcrDisk.LastHeadTrack];
            for (int i = 0; i < tracks.Length; i++)
            {
                tracks[i] = TrackAt(image, 2 * i) ?? GcrDisk.BuildUnformattedTrack(i + 1);
                between[i] = TrackAt(image, 2 * i + 1);
            }
            return new GcrDisk(tracks, null, between);
        }

        /// <summary>
        /// Lists the tracks of a file that are there but cannot be read, each with the reason. The drive finds
        /// such a track unformatted, which looks the same as a track the file does not have, so a caller that
        /// mounts the file tells the user.
        /// </summary>
        /// <param name="image">What the file holds.</param>
        /// <returns>One line for each such track, lowest first, as "track 18.5: reason"; empty when all could be read.</returns>
        public static string[] DamagedTracks(G64Image image)
        {
            int count = 0;
            for (int i = 0; i < image.HalfTracks; i++)
            {
                if (image.ProblemAt(i).Length != 0) count++;
            }

            string[] lines = new string[count];
            int next = 0;
            for (int i = 0; i < image.HalfTracks; i++)
            {
                string problem = image.ProblemAt(i);
                if (problem.Length != 0)
                {
                    // Place 0 is track 1, place 1 is track 1.5.
                    lines[next++] = "track " + (i / 2 + 1) + (i % 2 == 1 ? ".5" : string.Empty) + ": " + problem;
                }
            }
            return lines;
        }

        private static GcrTrack? TrackAt(G64Image image, int halfTrack)
        {
            G64Track? track = halfTrack < image.HalfTracks ? image.TrackAt(halfTrack) : null;
            if (track == null)
            {
                return null;
            }

            byte[] cells = new byte[track.Length];
            for (int i = 0; i < cells.Length; i++)
            {
                cells[i] = (byte)GcrSpeedZone.CellQuarterMicroseconds(track.SpeedZoneAt(i));
            }
            return new GcrTrack(track.Data.ToArray(), cells);
        }
    }
}
