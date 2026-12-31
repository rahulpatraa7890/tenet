namespace Tenet.Hooks.Bypass;

/// <summary>What the next word of a command is, when it is not one of the command's own words.</summary>
internal enum RedirectionTarget
{
    /// <summary>The next word belongs to the command.</summary>
    None,

    /// <summary>A file or a file descriptor.</summary>
    File,

    /// <summary>The text of a here-string (<c>&lt;&lt;&lt;</c>).</summary>
    HereString,

    /// <summary>The delimiter of a here-document (<c>&lt;&lt;</c>).</summary>
    HereDocument,

    /// <summary>The delimiter of a here-document whose leading tabs are dropped (<c>&lt;&lt;-</c>).</summary>
    IndentedHereDocument,
}
