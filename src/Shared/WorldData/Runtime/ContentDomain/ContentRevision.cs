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
        public static string Compute(IEnumerable<(string Kind, string Id, string Locale, string Revision)> files)
        {
            var entries = files.Select(file => file.Kind + "/" + file.Locale + "/" + file.Id + "=" + file.Revision);
            return WorldActorCompiler.ComputeSha256Hex(Encoding.UTF8.GetBytes(
                string.Join("\n", entries.OrderBy(entry => entry, StringComparer.Ordinal))));
        }
    }
}
