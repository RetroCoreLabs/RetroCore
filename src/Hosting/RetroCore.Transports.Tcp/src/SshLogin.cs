//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Desktop-only — part of the FxSsh SSH endpoint; excluded from the net10.0-browser build.
#if !BROWSER
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace RetroCore.Transports.Tcp
{
    /// <summary>
    /// Who may log in to the shared serial server's SSH side: one user name, with a password, a
    /// key file of allowed public keys, or both. Nothing else gets in.
    /// </summary>
    /// <remarks>
    /// <para>Read once when the server starts, from <see cref="SharedSerialServerOptions"/>.</para>
    /// <para>The key file is in the OpenSSH <c>authorized_keys</c> form: one key per line, the
    /// key's type, its base64 text and an optional comment; empty lines and lines starting with
    /// <c>#</c> are skipped. A client's key is let in when its public key is one of them. FxSsh
    /// 1.4.0 then checks the client's signature with that key before the login counts, so a client
    /// that only knows the public half gets nowhere. FxSsh takes ECDSA (P-256, P-384, P-521) and
    /// RSA (with SHA-256 or SHA-512) user keys; an Ed25519 line is read but no client can log in
    /// with it, because FxSsh has no Ed25519.</para>
    /// </remarks>
    internal sealed class SshLogin
    {
        private readonly string _user;
        private readonly byte[]? _passwordHash;
        private readonly List<byte[]> _keys;

        private SshLogin(string user, byte[]? passwordHash, List<byte[]> keys)
        {
            _user = user;
            _passwordHash = passwordHash;
            _keys = keys;
        }

        /// <summary>Gets the number of public keys read from the key file.</summary>
        internal int KeyCount => _keys.Count;

        /// <summary>
        /// Reads the login from the server's settings.
        /// </summary>
        /// <param name="options">The settings.</param>
        /// <param name="login">The login, when the settings hold one.</param>
        /// <param name="problem">What is missing or wrong, in plain words, when they do not.</param>
        /// <returns>True when there is a login a client can use.</returns>
        internal static bool TryRead(SharedSerialServerOptions options, out SshLogin? login, out string? problem)
        {
            login = null;
            problem = options.SshLoginProblem();
            if (problem != null) return false;

            List<byte[]> keys = new List<byte[]>();
            if (!string.IsNullOrWhiteSpace(options.SshKeyFile))
            {
                string[] lines;
                try { lines = File.ReadAllLines(options.SshKeyFile); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException || ex is ArgumentException)
                {
                    problem = "Could not read the SSH key file " + options.SshKeyFile + ": " + ex.Message;
                    return false;
                }
                for (int i = 0; i < lines.Length; i++)
                {
                    byte[]? key = ReadKeyLine(lines[i]);
                    if (key != null) keys.Add(key);
                }
                if (keys.Count == 0 && string.IsNullOrEmpty(options.SshPassword))
                {
                    problem = "The SSH key file " + options.SshKeyFile + " holds no public key, and no password is set.";
                    return false;
                }
            }

            byte[]? hash = string.IsNullOrEmpty(options.SshPassword) ? null : SHA256.HashData(Encoding.UTF8.GetBytes(options.SshPassword));
            login = new SshLogin(options.SshUser.Trim(), hash, keys);
            return true;
        }

        /// <summary>Checks a password login.</summary>
        /// <param name="user">The user name the client gave.</param>
        /// <param name="password">The password it gave.</param>
        /// <returns>True when both are right.</returns>
        /// <remarks>
        /// The passwords are compared as SHA-256 hashes in fixed time, so how long a wrong guess
        /// takes does not tell how much of it was right.
        /// </remarks>
        internal bool CheckPassword(string? user, string? password)
        {
            if (_passwordHash == null || password == null) return false;
            if (!string.Equals(user, _user, StringComparison.Ordinal)) return false;
            byte[] given = SHA256.HashData(Encoding.UTF8.GetBytes(password));
            return CryptographicOperations.FixedTimeEquals(given, _passwordHash);
        }

        /// <summary>Checks that a public key may log in (FxSsh checks the signature after).</summary>
        /// <param name="user">The user name the client gave.</param>
        /// <param name="key">The client's public key in SSH wire form.</param>
        /// <returns>True when the user is right and the key is in the key file.</returns>
        internal bool CheckKey(string? user, byte[]? key)
        {
            if (key == null || !string.Equals(user, _user, StringComparison.Ordinal)) return false;
            for (int i = 0; i < _keys.Count; i++)
            {
                if (CryptographicOperations.FixedTimeEquals(_keys[i], key)) return true;
            }
            return false;
        }

        // One authorized_keys line: "<type> <base64> [comment]". Lines with options in front of the
        // type (OpenSSH's "from=..." and the like) are not read: they set rules this server does not
        // follow, and letting the key in without them would be wrong.
        private static byte[]? ReadKeyLine(string line)
        {
            string text = line.Trim();
            if (text.Length == 0 || text[0] == '#') return null;
            int space = text.IndexOf(' ');
            if (space <= 0) return null;
            string type = text.Substring(0, space);
            if (!type.StartsWith("ssh-", StringComparison.Ordinal) && !type.StartsWith("ecdsa-", StringComparison.Ordinal))
            {
                return null;
            }
            string rest = text.Substring(space + 1).TrimStart();
            int end = rest.IndexOf(' ');
            string base64 = end < 0 ? rest : rest.Substring(0, end);
            try { return Convert.FromBase64String(base64); }
            catch (FormatException) { return null; }
        }
    }
}
#endif
