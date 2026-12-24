using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;

namespace Mmorpg.Client.Core
{
    // One immutable publication. The DirectoryService manifest pins the digest of this file.
    [Serializable]
    public sealed class AssetRelease
    {
        public const int Format = 1;
        public const string BundlePrefix = "mmorpg-bundles/";
        public const string Platform = "StandaloneWindows64";
        public const long MaxIndexBytes = 4 * 1024 * 1024;
        public int formatVersion;
        public string platform;
        public string unityVersion;
        public AssetReleaseFile catalog;
        public AssetReleaseFile[] bundles;

        public bool IsCompatible()
        {
            return formatVersion == Format && platform == Platform
                && (Application.platform == RuntimePlatform.WindowsEditor
                    || Application.platform == RuntimePlatform.WindowsPlayer)
                && unityVersion == Application.unityVersion;
        }

        public bool IsValid()
        {
            if (catalog == null || !catalog.Valid(".bin") || catalog.size > 64L * 1024 * 1024
                || bundles == null || bundles.Length == 0 || bundles.Length > 16384)
            {
                return false;
            }

            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var total = 0L;
            foreach (var file in bundles)
            {
                if (file == null || !file.Valid(".bundle") || !names.Add(file.name))
                {
                    return false;
                }

                total += file.size;
            }

            return total <= 32L * 1024 * 1024 * 1024;
        }

        public static string Digest(Stream source)
        {
            using (var hash = SHA256.Create())
            {
                return BitConverter.ToString(hash.ComputeHash(source)).Replace("-", "").ToLowerInvariant();
            }
        }
    }

    [Serializable]
    public sealed class AssetReleaseFile
    {
        public string name;
        public string sha256;
        public long size;

        // Only the validated digest and a fixed suffix ever form a path or a network request.
        public string FileName => sha256 + (name.EndsWith(".bin", StringComparison.Ordinal) ? ".bin" : ".bundle");

        public bool Valid(string suffix)
        {
            if (string.IsNullOrEmpty(name) || name.Length > 256 || !name.EndsWith(suffix, StringComparison.Ordinal)
                || name.IndexOfAny(new[] { '/', '\\', ':', '?', '#' }) >= 0
                || sha256 == null || sha256.Length != 64 || size <= 0 || size > 2L * 1024 * 1024 * 1024)
            {
                return false;
            }

            foreach (var c in sha256)
            {
                if (!(c >= '0' && c <= '9') && !(c >= 'a' && c <= 'f'))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
