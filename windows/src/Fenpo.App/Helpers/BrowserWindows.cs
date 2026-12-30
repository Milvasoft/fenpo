using System.Diagnostics;
using System.Runtime.InteropServices;
using Fenpo.Core.Pages;

namespace Fenpo.App.Helpers;

/// <summary>
/// A browser window and its page.
/// </summary>
/// <param name="Browser">Browser's name.</param>
/// <param name="Process">Its program's name, without ".exe".</param>
/// <param name="Title">The page's title.</param>
/// <param name="Address">The page's address; null for a private window.</param>
internal sealed record BrowserPage(string Browser, string Process, string Title, string? Address);

/// <summary>
/// Reads which page is open in the browser used last, from what its window tells screen readers (UI Automation). Only the
/// window's title and address bar are read, never the page.
/// </summary>
internal static partial class BrowserWindows
{
    private const int _editControl = 50004;
    private const int _documentControl = 50030;
    private const int _controlTypeProperty = 30003;
    private const int _nameProperty = 30005;
    private const int _classProperty = 30012;
    private const int _valueProperty = 30045;

    // The address bar is close to the top of the tree; a page would add thousands of elements.
    private const int _atMost = 400;

    private static readonly Dictionary<string, string> _browsers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome"] = "Chrome",
        ["msedge"] = "Edge",
        ["firefox"] = "Firefox",
        ["brave"] = "Brave",
        ["opera"] = "Opera",
        ["vivaldi"] = "Vivaldi",
    };

    /// <summary>
    /// Finds the page. Call it on a background thread: a browser that hangs keeps it waiting.
    /// </summary>
    /// <param name="only">For checks: looks at one program's windows only.</param>
    /// <returns>The page of the browser window used last; null when none has one.</returns>
    public static BrowserPage? Find(int? only = null)
    {
        IUIAutomation? automation = null;

        foreach (var (window, process) in Windows())
        {
            if (only is { } id && process.Id != id)
            {
                continue;
            }

            var title = TitleOf(window);

            if (title.Length == 0 || !_browsers.TryGetValue(process.Name, out var browser))
            {
                continue;
            }

            automation ??= (IUIAutomation)(object)new Automation();
            var walker = automation.ControlViewWalker;
            var root = automation.ElementFromHandle(window);

            // Only Chrome and its relatives say it nowhere but there. One that does not say it either way counts as private.
            var spoken = SpokenName(walker, root) ?? (process.Name.Equals("msedge", StringComparison.OrdinalIgnoreCase) || process.Name.Equals("firefox", StringComparison.OrdinalIgnoreCase) ? title : null);

            if (spoken is null || OpenPageText.IsPrivate(title, spoken))
            {
                return new BrowserPage(browser, process.Name, string.Empty, null);
            }

            // A window without an address bar is a web app or a picture in a picture.
            if (AddressBar(walker, root) is not { } shown)
            {
                continue;
            }

            return OpenPageText.Address(shown) is { } address ? new BrowserPage(browser, process.Name, browser == "Edge" ? OpenPageText.PageTitle(OpenPageText.PageTitle(title)) : OpenPageText.PageTitle(title), address) : null;
        }

        return null;
    }

    private static string? SpokenName(IUIAutomationTreeWalker walker, IUIAutomationElement root)
    {
        for (var child = walker.GetFirstChildElement(root); child is not null; child = walker.GetNextSiblingElement(child))
        {
            if (child.GetCurrentPropertyValue(_classProperty) is "BrowserRootView")
            {
                return child.GetCurrentPropertyValue(_nameProperty) as string;
            }
        }

        return null;
    }

    // In breadth: what is near the window comes before what is deep inside.
    private static string? AddressBar(IUIAutomationTreeWalker walker, IUIAutomationElement root)
    {
        var waiting = new Queue<IUIAutomationElement>([root]);

        for (var seen = 0; seen < _atMost && waiting.TryDequeue(out var element);)
        {
            for (var child = walker.GetFirstChildElement(element); child is not null && seen < _atMost; child = walker.GetNextSiblingElement(child))
            {
                seen++;

                switch (child.GetCurrentPropertyValue(_controlTypeProperty))
                {
                    case _editControl when child.GetCurrentPropertyValue(_valueProperty) is string { Length: > 0 } value:
                        return value;
                    case _documentControl:
                        break;
                    default:
                        waiting.Enqueue(child);
                        break;
                }
            }
        }

        return null;
    }

    // Front to back, which is the order they were used in.
    private static List<(nint Window, (int Id, string Name) Process)> Windows()
    {
        var found = new List<(nint, (int, string))>();
        var names = new Dictionary<uint, string>();

        for (var window = GetTopWindow(0); window != 0; window = GetWindow(window, 2))
        {
            if (!IsWindowVisible(window) || GetWindow(window, 4) != 0)
            {
                continue;
            }

            _ = GetWindowThreadProcessId(window, out var id);

            if (!names.TryGetValue(id, out var name))
            {
                try
                {
                    using var process = Process.GetProcessById((int)id);
                    name = process.ProcessName;
                }
                catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
                {
                    name = string.Empty;
                }

                names[id] = name;
            }

            if (_browsers.ContainsKey(name))
            {
                found.Add((window, ((int)id, name)));
            }
        }

        return found;
    }

    private static string TitleOf(nint window)
    {
        var text = new char[512];
        return new string(text, 0, GetWindowText(window, text, text.Length));
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetTopWindow(nint window);

    [LibraryImport("user32.dll")]
    private static partial nint GetWindow(nint window, uint command);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(nint window);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out uint process);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetWindowText(nint window, [Out] char[] text, int length);

    [ComImport]
    [Guid("ff48dba4-60ef-4201-aa87-54103eef594e")]
    private sealed class Automation;

    // Only the members used here; the ones before them keep the order of UIAutomationClient.h.
    [ComImport]
    [Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomation
    {
        void CompareElements();

        void CompareRuntimeIds();

        void GetRootElement();

        IUIAutomationElement ElementFromHandle(nint window);

        void ElementFromPoint();

        void GetFocusedElement();

        void GetRootElementBuildCache();

        void ElementFromHandleBuildCache();

        void ElementFromPointBuildCache();

        void GetFocusedElementBuildCache();

        void CreateTreeWalker();

        IUIAutomationTreeWalker ControlViewWalker { get; }
    }

    [ComImport]
    [Guid("4042c624-389c-4afc-a630-9df854a541fc")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationTreeWalker
    {
        void GetParentElement();

        IUIAutomationElement? GetFirstChildElement(IUIAutomationElement element);

        void GetLastChildElement();

        IUIAutomationElement? GetNextSiblingElement(IUIAutomationElement element);
    }

    [ComImport]
    [Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationElement
    {
        void SetFocus();

        void GetRuntimeId();

        void FindFirst();

        void FindAll();

        void FindFirstBuildCache();

        void FindAllBuildCache();

        void BuildUpdatedCache();

        [return: MarshalAs(UnmanagedType.Struct)]
        object? GetCurrentPropertyValue(int property);
    }
}
