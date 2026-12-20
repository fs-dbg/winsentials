using System;
using System.Collections.Generic;
using System.IO;

namespace Winsentials.Core;

/// <summary>Executable-name normalisation shared by every exclusion list (same rules as Love4wallpaper).</summary>
internal static class ExeNames
{
    /// <summary>"C:\Apps\Foo.EXE", "\"foo\"" and "foo" all become "foo.exe". Returns "" for blank input.</summary>
    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        string name = Path.GetFileName(value.Trim().Trim('"').Trim()).ToLowerInvariant();
        if (name.Length == 0) return string.Empty;
        return name.EndsWith(".exe", StringComparison.Ordinal) ? name : name + ".exe";
    }

    /// <summary>Normalised, de-duplicated and sorted.</summary>
    public static List<string> NormalizeList(IEnumerable<string?>? values)
    {
        var set = new SortedSet<string>(StringComparer.Ordinal);
        if (values is not null)
        {
            foreach (string? value in values)
            {
                string name = Normalize(value);
                if (name.Length > 0) set.Add(name);
            }
        }
        return new List<string>(set);
    }
}
