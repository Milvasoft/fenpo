namespace Fenpo.Transport.Share;

/// <summary>
/// What the page on the other device says, in Fenpo's language.
/// </summary>
/// <param name="Language">Language code of the page.</param>
/// <param name="Title">Heading, with the PC's name.</param>
/// <param name="Lead">One line under it.</param>
/// <param name="Empty">Shown while there is nothing to download.</param>
/// <param name="Download">Button next to a file.</param>
/// <param name="SendTitle">Heading of the part that sends files to the PC.</param>
/// <param name="Send">Button that picks files.</param>
/// <param name="Sending">While a file is on its way; "{0}" is the percentage.</param>
/// <param name="Sent">Next to a file that arrived.</param>
/// <param name="Failed">Next to a file that did not.</param>
/// <param name="Full">Next to a file the PC has no room for.</param>
public sealed record ShareTexts(string Language, string Title, string Lead, string Empty, string Download, string SendTitle, string Send, string Sending, string Sent, string Failed, string Full);
