//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Desktop-only — part of the FxSsh SSH endpoint; excluded from the net10.0-browser build.
#if !BROWSER
using System;
using System.IO;
using System.Security.Cryptography;

namespace RetroCore.Transports.Tcp
{
    /// <summary>
    /// The SSH server's host key: the key a client remembers the server by. Made the first time
    /// and kept in a file, so a client that has seen the server once sees the same server every
    /// time and does not warn that it has changed.
    /// </summary>
    /// <remarks>
    /// <para>The key is ECDSA on the NIST P-256 curve (SSH name <see cref="Algorithm"/>), kept as
    /// PKCS#8 PEM text. Made and read with <see cref="ECDsa"/>, which works the same on Windows,
    /// Linux and macOS. Up to 2026-11-18 the server made a fresh RSA key at every start through
    /// <c>RSACryptoServiceProvider</c>, which exists on Windows only, so the SSH server did not
    /// start on Linux and every client warned at every start.</para>
    /// <para>On Linux and macOS the file is made readable by its owner only, as OpenSSH requires of
    /// its own host keys. A file that is there but cannot be read as such a key is NOT replaced:
    /// the server does not start and says which file it is, because a new key would make every
    /// client that knows the server refuse it.</para>
    /// </remarks>
    public static class SshHostKeyFile
    {
        /// <summary>The SSH name of the host key's algorithm.</summary>
        public const string Algorithm = "ecdsa-sha2-nistp256";

        /// <summary>
        /// Reads the host key from a file, making the file first when it is not there.
        /// </summary>
        /// <param name="path">The file.</param>
        /// <param name="pem">The key as PEM text, when it could be had.</param>
        /// <param name="problem">What went wrong, in plain words, when it could not.</param>
        /// <returns>True when <paramref name="pem"/> holds the key.</returns>
        public static bool LoadOrCreate(string path, out string pem, out string? problem)
        {
            pem = string.Empty;
            problem = null;
            if (string.IsNullOrWhiteSpace(path))
            {
                problem = "No file is set for the SSH host key.";
                return false;
            }
            try
            {
                if (File.Exists(path))
                {
                    string text = File.ReadAllText(path);
                    if (!IsP256Key(text))
                    {
                        problem = "The SSH host key file " + path + " is not an ECDSA P-256 private key. It was left as it is; move it away to have a new key made (clients that know the server will then warn that its key changed).";
                        return false;
                    }
                    pem = text;
                    return true;
                }

                string? folder = Path.GetDirectoryName(Path.GetFullPath(path));
                if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
                string made;
                using (ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256))
                {
                    made = key.ExportPkcs8PrivateKeyPem();
                }

                // Written to a side file and moved into place, so a crash never leaves half a key.
                string side = path + ".new";
                File.WriteAllText(side, made);
                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(side, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }
                File.Move(side, path, false);
                pem = made;
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException || ex is ArgumentException)
            {
                problem = "Could not read or make the SSH host key file " + path + ": " + ex.Message;
                return false;
            }
        }

        /// <summary>
        /// Gives the SHA-256 fingerprint of a host key the way OpenSSH prints it
        /// (<c>SHA256:</c> and unpadded base64), for showing the user what to expect.
        /// </summary>
        /// <param name="pem">The key as PEM text.</param>
        /// <returns>The fingerprint.</returns>
        public static string Fingerprint(string pem)
        {
            using ECDsa key = ECDsa.Create();
            key.ImportFromPem(pem);
            byte[] blob = PublicKeyBlob(key);
            byte[] hash = SHA256.HashData(blob);
            return "SHA256:" + Convert.ToBase64String(hash).TrimEnd('=');
        }

        // The public key in SSH wire form (RFC 5656 section 3.1): string "ecdsa-sha2-nistp256",
        // string "nistp256", string Q (04 || X || Y).
        internal static byte[] PublicKeyBlob(ECDsa key)
        {
            ECParameters p = key.ExportParameters(false);
            byte[] x = p.Q.X ?? Array.Empty<byte>();
            byte[] y = p.Q.Y ?? Array.Empty<byte>();
            byte[] name = System.Text.Encoding.ASCII.GetBytes(Algorithm);
            byte[] curve = System.Text.Encoding.ASCII.GetBytes("nistp256");
            int qLength = 1 + x.Length + y.Length;
            byte[] blob = new byte[4 + name.Length + 4 + curve.Length + 4 + qLength];
            int at = 0;
            at = PutString(blob, at, name);
            at = PutString(blob, at, curve);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(blob.AsSpan(at), qLength);
            at += 4;
            blob[at++] = 0x04;
            Buffer.BlockCopy(x, 0, blob, at, x.Length);
            at += x.Length;
            Buffer.BlockCopy(y, 0, blob, at, y.Length);
            return blob;
        }

        private static int PutString(byte[] blob, int at, byte[] value)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(blob.AsSpan(at), value.Length);
            Buffer.BlockCopy(value, 0, blob, at + 4, value.Length);
            return at + 4 + value.Length;
        }

        private static bool IsP256Key(string text)
        {
            try
            {
                using ECDsa key = ECDsa.Create();
                key.ImportFromPem(text);
                ECParameters p = key.ExportParameters(true);
                return p.D != null && p.Q.X != null && p.Q.X.Length == 32;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is CryptographicException)
            {
                return false;
            }
        }
    }
}
#endif
