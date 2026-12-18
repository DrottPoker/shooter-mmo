using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Mmorpg.WorldData.Content;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.AddressableAssets.ResourceLocators;
using UnityEngine.Networking;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceLocations;

namespace Mmorpg.Client.Core
{
    // Resolve a complete snapshot before a ticket. The active locator never depends on a network load.
    public sealed class ClientAssetRelease
    {
        private readonly Dictionary<string, string> paths = new Dictionary<string, string>(StringComparer.Ordinal);
        public string Revision { get; }
        public IResourceLocator Locator { get; }

        private ClientAssetRelease(string revision, IResourceLocator locator, string root, AssetRelease index)
        {
            Revision = revision;
            Locator = locator;
            foreach (var file in index.bundles)
            {
                paths.Add(AssetRelease.BundlePrefix + file.name, Path.Combine(root, file.FileName));
            }
        }

        public string Transform(IResourceLocation location)
        {
            var id = location.InternalId.Replace('\\', '/');
            if (!id.StartsWith(AssetRelease.BundlePrefix, StringComparison.Ordinal))
            {
                return location.InternalId;
            }

            return paths.TryGetValue(id, out var path) ? path : string.Empty;
        }

        public static IEnumerator Prepare(string url, IClientContentTransport transport,
            Action<ClientAssetRelease> ready, Action<string, string> fail, Action<long, long> progress)
        {
            if (!ContentRevision.TryAssetRevision(url, out var revision))
            {
                fail(ClientContentReport.UpdateRequiredCode, "Invalid asset release URL.");
                yield break;
            }

            if (string.IsNullOrEmpty(revision) || revision == ClientAssets.ReleaseRevision)
            {
                ready(string.IsNullOrEmpty(revision) ? null : ClientAssets.ActiveRelease);
                yield break;
            }

            ClientContentResponse response = null;
            yield return transport.Get(url, 15, AssetRelease.MaxIndexBytes, result => response = result);
            if (!response.Succeeded || !TryReadIndex(response.Body, revision, out var index))
            {
                fail(ClientContentReport.UnavailableCode, response.Succeeded ? "Invalid asset release index." : response.Error);
                yield break;
            }

            if (!index.IsCompatible())
            {
                fail(ClientContentReport.UpdateRequiredCode, "This client cannot load the published asset format.");
                yield break;
            }

            var root = Path.Combine(Application.persistentDataPath, "AssetReleases");
            var missing = Task.Run(() => MissingFiles(root, index));
            while (!missing.IsCompleted)
            {
                yield return null;
            }

            if (missing.IsFaulted)
            {
                fail(ClientContentReport.UnavailableCode, missing.Exception.GetBaseException().Message);
                yield break;
            }

            var total = missing.Result.Sum(file => file.size);
            var received = 0L;
            var baseUri = new Uri(url);
            foreach (var file in missing.Result)
            {
                var target = Path.Combine(root, file.FileName);
                var temp = target + "." + Guid.NewGuid().ToString("N") + ".part";
                var error = string.Empty;
                try
                {
                    using (var request = new UnityWebRequest(new Uri(baseUri, file.FileName), "GET"))
                    {
                        request.timeout = 180;
                        request.redirectLimit = 0;
                        var download = BeginDownload(request, temp, out error);
                        if (download == null)
                        {
                            fail(ClientContentReport.UnavailableCode, error);
                            yield break;
                        }

                        while (!download.isDone)
                        {
                            if (request.downloadedBytes > (ulong)file.size)
                            {
                                request.Abort();
                                break;
                            }

                            progress?.Invoke(received + (long)request.downloadedBytes, total);
                            yield return null;
                        }

                        if (request.result != UnityWebRequest.Result.Success || request.responseCode != 200)
                        {
                            error = "Asset download failed: " + request.error;
                        }
                    }

                    if (error.Length == 0)
                    {
                        var install = Task.Run(() => Install(temp, target, file));
                        while (!install.IsCompleted)
                        {
                            yield return null;
                        }

                        if (install.IsFaulted)
                        {
                            error = install.Exception.GetBaseException().Message;
                        }
                    }
                }
                finally
                {
                    TryRemove(temp);
                }

                if (error.Length > 0)
                {
                    fail(ClientContentReport.UnavailableCode, error);
                    yield break;
                }

                received += file.size;
                progress?.Invoke(received, total);
            }

            var catalog = Addressables.LoadContentCatalogAsync(Path.Combine(root, index.catalog.FileName), false);
            yield return catalog;
            if (catalog.Status != AsyncOperationStatus.Succeeded || catalog.Result == null)
            {
                var error = catalog.OperationException?.Message ?? "The asset catalog could not be loaded.";
                Addressables.Release(catalog);
                fail(ClientContentReport.UnavailableCode, error);
                yield break;
            }

            // Keep selection explicit, including in the Editor with an Asset Database locator.
            var locator = catalog.Result;
            Addressables.RemoveResourceLocator(locator);
            Addressables.Release(catalog);
            ready(new ClientAssetRelease(revision, locator, root, index));
        }

        private static UnityWebRequestAsyncOperation BeginDownload(UnityWebRequest request, string path, out string error)
        {
            error = string.Empty;
            try
            {
                request.downloadHandler = new DownloadHandlerFile(path) { removeFileOnAbort = true };
                return request.SendWebRequest();
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
                || exception is InvalidOperationException || exception is UnityException)
            {
                error = exception.Message;
                return null;
            }
        }

        public static bool TryReadIndex(byte[] bytes, string revision, out AssetRelease index)
        {
            index = null;
            if (bytes == null || bytes.LongLength > AssetRelease.MaxIndexBytes
                || AssetRelease.Digest(new MemoryStream(bytes)) != revision)
            {
                return false;
            }

            try
            {
                index = JsonUtility.FromJson<AssetRelease>(Encoding.UTF8.GetString(bytes));
                return index != null && index.IsValid();
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        private static List<AssetReleaseFile> MissingFiles(string root, AssetRelease index)
        {
            Directory.CreateDirectory(root);
            var result = new List<AssetReleaseFile>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var file in index.bundles.Concat(new[] { index.catalog }))
            {
                var path = Path.Combine(root, file.FileName);
                if (seen.Add(path) && (!File.Exists(path) || !Matches(path, file)))
                {
                    result.Add(file);
                }
            }

            return result;
        }

        private static bool Matches(string path, AssetReleaseFile file)
        {
            using var stream = File.OpenRead(path);
            return stream.Length == file.size && AssetRelease.Digest(stream) == file.sha256;
        }

        private static void Install(string temp, string target, AssetReleaseFile file)
        {
            if (!Matches(temp, file))
            {
                throw new InvalidDataException("Size or digest mismatch for " + file.name);
            }

            if (File.Exists(target))
            {
                File.Replace(temp, target, null);
            }
            else
            {
                File.Move(temp, target);
            }
        }

        private static void TryRemove(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
