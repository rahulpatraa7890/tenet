namespace Tenet.Cli.Tests;

/// <summary>Plants <c>.tenet/tenet.db</c> as a symbolic link (SPEC.md §5.7), or skips the test where links need rights the machine lacks.</summary>
internal static class DatabaseLinks
{
    public static void CreateOrSkip(string link, string target)
    {
        try
        {
            File.CreateSymbolicLink(link, target);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
        {
            Assert.Skip("This machine does not allow creating a file symbolic link: " + exception.Message);
        }
    }
}
