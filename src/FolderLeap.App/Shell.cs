using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace FolderLeap.App;

/// <summary>Opening things, the clipboard and the "start with Windows" setting. Nothing here writes into an archive.</summary>
internal static class Shell
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunValue = "FolderLeap";

    /// <summary>Opens a folder in Explorer, or a file with its default program.</summary>
    public static bool Open(string path)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
            return true;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException)
        {
            return false;
        }
    }

    /// <summary>Opens the folder that contains a file, with the file selected.</summary>
    public static bool SelectInExplorer(string filePath)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = "/select,\"" + filePath + "\"",
                UseShellExecute = true,
            });
            return true;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException)
        {
            return false;
        }
    }

    /// <summary>Puts a file or folder on the clipboard, as Explorer does with Ctrl+C (copy, never cut).</summary>
    public static bool CopyItem(string path)
    {
        try
        {
            Clipboard.SetFileDropList(new StringCollection { path });
            return true;
        }
        catch (ExternalException)
        {
            return false;       // another program is holding the clipboard
        }
    }

    /// <summary>Puts several files or folders on the clipboard, to be pasted as copies.</summary>
    public static bool CopyItems(IReadOnlyList<string> paths)
    {
        try
        {
            var list = new StringCollection();
            foreach (var path in paths) list.Add(path);
            if (list.Count == 0) return false;
            Clipboard.SetFileDropList(list);
            return true;
        }
        catch (ExternalException)
        {
            return false;
        }
    }

    public static bool CopyText(string text)
    {
        try
        {
            Clipboard.SetText(text);
            return true;
        }
        catch (ExternalException)
        {
            return false;
        }
    }

    public static bool IsAutostartEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunValue) is string;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    public static void SetAutostart(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (key is null) return;
            string? executable = Environment.ProcessPath;
            if (enabled && executable is not null) key.SetValue(RunValue, "\"" + executable + "\"");
            else key.DeleteValue(RunValue, false);
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            // Not being able to change the autostart setting is not worth an error message.
        }
    }
}
