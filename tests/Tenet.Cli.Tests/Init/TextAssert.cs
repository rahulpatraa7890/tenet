namespace Tenet.Cli.Tests.Init;

/// <summary>Checks that init only added to a file: what was there is still there, byte for byte, in order.</summary>
internal static class TextAssert
{
    /// <summary><paramref name="after"/> is <paramref name="before"/> with text inserted at one or more places and nothing removed or changed.</summary>
    public static void OnlyInserted(string before, string after)
    {
        var position = 0;
        foreach (var character in before)
        {
            var found = after.IndexOf(character, position);
            Assert.True(found >= 0, $"The original text is not kept in order.\nBefore:\n{before}\nAfter:\n{after}");
            position = found + 1;
        }
    }

    /// <summary><paramref name="after"/> is <paramref name="before"/> with exactly one run of text inserted.</summary>
    public static void InsertedOnce(string before, string after)
    {
        var prefix = 0;
        while (prefix < before.Length && before[prefix] == after[prefix])
        {
            prefix++;
        }

        var suffix = 0;
        while (suffix < before.Length - prefix && before[^(suffix + 1)] == after[^(suffix + 1)])
        {
            suffix++;
        }

        Assert.True(prefix + suffix == before.Length, $"More than one place changed.\nBefore:\n{before}\nAfter:\n{after}");
    }

    /// <summary>What <c>tenet uninstall</c> will do to a script or YAML file (SPEC.md §7.15, T1.17): drop each marked line.</summary>
    public static string RemoveMarkedLines(string text)
    {
        while (true)
        {
            var lines = SplitKeepingBreaks(text);
            var index = lines.FindIndex(line => line.TrimEnd().EndsWith("# tenet", StringComparison.Ordinal));
            if (index < 0)
            {
                return text;
            }

            var removed = lines[index];
            lines.RemoveAt(index);
            if (!removed.EndsWith('\n') && index > 0)
            {
                lines[index - 1] = lines[index - 1].EndsWith("\r\n", StringComparison.Ordinal) ? lines[index - 1][..^2] : lines[index - 1][..^1];
            }

            text = string.Concat(lines);
        }
    }

    private static List<string> SplitKeepingBreaks(string text)
    {
        var lines = new List<string>();
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                lines.Add(text[start..(i + 1)]);
                start = i + 1;
            }
        }

        if (start < text.Length)
        {
            lines.Add(text[start..]);
        }

        return lines;
    }
}
