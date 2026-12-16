using System.Globalization;
using System.Text;

namespace Mmorpg.Server.Common.Social;

public static class ChatText
{
    public static string? Normalize(string input, int limit)
    {
        foreach (var rune in input.EnumerateRunes())
        {
            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.LineSeparator
                or UnicodeCategory.ParagraphSeparator || rune.Value is 0x061C or 0x200E or 0x200F
                or (>= 0x202A and <= 0x202E) or (>= 0x2066 and <= 0x2069))
            {
                return null;
            }
        }

        var text = input.Trim().Normalize(NormalizationForm.FormC);
        return text.Length > 0 && text.EnumerateRunes().Count() <= limit ? text : null;
    }
}
