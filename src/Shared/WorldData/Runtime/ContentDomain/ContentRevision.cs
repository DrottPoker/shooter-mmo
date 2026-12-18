using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Mmorpg.WorldData.Actors;

namespace Mmorpg.WorldData.Content
{
    // One identity for the playable set, independent of file order, hosting and cache paths.
    public static class ContentRevision
    {
        // A relocation of an immutable release to another host does not change it.
        public static string WithAssets(string dataRevision, string assetRevision)
        {
            return string.IsNullOrEmpty(assetRevision)
                ? dataRevision
                : WorldActorCompiler.ComputeSha256Hex(Encoding.UTF8.GetBytes(dataRevision + "\nassets=" + assetRevision));
        }

        public static bool TryAssetRevision(string releaseUrl, out string revision)
        {
            revision = string.Empty;
            if (string.IsNullOrEmpty(releaseUrl))
            {
                return true;
            }

            if (!Uri.TryCreate(releaseUrl, UriKind.Absolute, out var url)
                || (url.Scheme != Uri.UriSchemeHttps && !(url.IsLoopback && url.Scheme == Uri.UriSchemeHttp))
                || url.Query.Length != 0 || url.Fragment.Length != 0 || url.UserInfo.Length != 0)
            {
                return false;
            }

            var file = url.Segments.LastOrDefault() ?? string.Empty;
            if (file.Length != 69 || !file.EndsWith(".json", StringComparison.Ordinal)
                || file.Take(64).Any(c => !(c >= '0' && c <= '9') && !(c >= 'a' && c <= 'f')))
            {
                return false;
            }

            revision = file.Substring(0, 64);
            return true;
        }

        public static string Compute(IEnumerable<(string Kind, string Id, string Locale, string Revision)> files)
        {
            var entries = files.Select(file => file.Kind + "/" + file.Locale + "/" + file.Id + "=" + file.Revision);
            return WorldActorCompiler.ComputeSha256Hex(Encoding.UTF8.GetBytes(
                string.Join("\n", entries.OrderBy(entry => entry, StringComparer.Ordinal))));
        }
    }
}
