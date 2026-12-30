namespace Fenpo.Core.Transfers;

/// <summary>
/// Marks files received from a phone or another computer as coming from the internet (Mark of the Web), so Windows
/// warns before a downloaded program or an Office macro document runs.
/// </summary>
public static class MarkOfTheWeb
{
    private const string _zone = "[ZoneTransfer]\r\nZoneId=3\r\n";

    /// <summary>
    /// Writes the Zone.Identifier stream next to a received file. On a file system without alternate streams the file is
    /// kept without the mark.
    /// </summary>
    /// <param name="path">The saved file.</param>
    public static void Apply(string path)
    {
        try
        {
            File.WriteAllText(path + ":Zone.Identifier", _zone);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // Not NTFS, or the folder does not allow it: the file is still saved.
        }
    }
}
