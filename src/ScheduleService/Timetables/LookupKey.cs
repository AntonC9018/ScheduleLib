using System.Globalization;
using System.Text;

namespace ScheduleService.Timetables;

/// <summary>
/// The letters and digits of a name without case and diacritics. Requests write names in many ways.
/// </summary>
internal static class LookupKey
{
    public static string Of(string name)
    {
        var key = new StringBuilder(name.Length);
        foreach (var rune in name.Normalize(NormalizationForm.FormD)
                     .EnumerateRunes()
                     .Where(Rune.IsLetterOrDigit))
        {
            key.Append(Rune.ToLowerInvariant(rune));
        }
        return key.ToString();
    }
}
