using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;

namespace Embasic.ENote.App;

public partial class MainWindow
{
    private bool _revealingExplorerNote;

    private async void RevealExplorerNote_Click(object sender, RoutedEventArgs e)
    {
        if (_revealingExplorerNote || _fileOperationBusy || SelectedTab is not { IsInTrash: false } tab) return;

        string path = tab.FilePath;
        _revealingExplorerNote = true;
        UpdateDocumentActions();
        string status;
        try
        {
            await Task.Run(() => SelectFileInExplorer(path));
            status = $"Not Dosya Gezgini’nde seçildi: {Path.GetFileName(path)}";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException or COMException or
            Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            status = error switch
            {
                FileNotFoundException or DirectoryNotFoundException =>
                    "Not diskteki bu konumda bulunamadı. Açık taslak korunuyor.",
                UnauthorizedAccessException => "Nota erişilemedi. Açık taslak korunuyor.",
                _ => "Not Dosya Gezgini’nde gösterilemedi. Açık taslak korunuyor."
            };
        }
        finally
        {
            _revealingExplorerNote = false;
            UpdateDocumentActions();
        }

        if (IsLoaded && ReferenceEquals(SelectedTab, tab) && !tab.IsInTrash && tab.FilePath == path)
            MarkdownStatusText.Text = status;
    }

    private static void SelectFileInExplorer(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.Directory) != 0)
            throw new FileNotFoundException();

        const uint coinitMultithreaded = 0;
        Marshal.ThrowExceptionForHR(CoInitializeEx(IntPtr.Zero, coinitMultithreaded));
        IntPtr item = IntPtr.Zero;
        IntPtr folder = IntPtr.Zero;
        try
        {
            Marshal.ThrowExceptionForHR(SHParseDisplayName(path, IntPtr.Zero, out item, 0, IntPtr.Zero));
            Marshal.ThrowExceptionForHR(SHParseDisplayName(Path.GetDirectoryName(path)!, IntPtr.Zero,
                out folder, 0, IntPtr.Zero));
            if (item == IntPtr.Zero || folder == IntPtr.Zero)
                throw new IOException("Windows Shell did not resolve the note or its folder.");

            // The child ID is relative to the parent and borrows storage from the full item ID.
            Marshal.ThrowExceptionForHR(SHOpenFolderAndSelectItems(folder, 1, [ILFindLastID(item)], 0));
            ConfirmExplorerSelection(path);
        }
        finally
        {
            Marshal.FreeCoTaskMem(folder);
            Marshal.FreeCoTaskMem(item);
            CoUninitialize();
        }
    }

    private static void ConfirmExplorerSelection(string path)
    {
        string parent = Path.GetDirectoryName(path)!;
        string name = Path.GetFileName(path);
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", throwOnError: true)!)
            ?? throw new IOException("Windows Shell Automation is unavailable.");

        var elapsed = Stopwatch.StartNew();
        do
        {
            if (TrySelectInOpenExplorerFolder((object)shell, parent, name, path)) return;
            Thread.Sleep(100);
        }
        while (elapsed.Elapsed < TimeSpan.FromSeconds(5));

        // The file may have moved while Explorer was loading the folder.
        _ = File.GetAttributes(path);
        throw new IOException("Windows Explorer did not confirm the requested selection.");
    }

    private static bool TrySelectInOpenExplorerFolder(object shell, string parent, string name, string path)
    {
        const int select = 1;
        const int deselectOthers = 4;
        const int ensureVisible = 8;
        const int focus = 16;
        dynamic windows = ((dynamic)shell).Windows();
        int count = windows.Count;
        for (int i = 0; i < count; i++)
        {
            try
            {
                dynamic? browser = windows.Item(i);
                if (browser is null) continue;
                dynamic view = browser.Document;
                dynamic folder = view.Folder;
                if (!string.Equals((string)folder.Self.Path, parent, StringComparison.OrdinalIgnoreCase)) continue;

                if (IsSelected((object)view, path)) return true;
                dynamic? item = folder.ParseName(name);
                if (item is null) continue;
                view.SelectItem(item, select | deselectOthers | ensureVisible | focus);
                if (IsSelected((object)view, path)) return true;
            }
            catch (COMException)
            {
                // Explorer can rebuild the view while navigating to the requested folder.
            }
        }

        return false;

        static bool IsSelected(object view, string path)
        {
            dynamic items = ((dynamic)view).SelectedItems();
            return items.Count == 1 &&
                string.Equals((string)items.Item(0).Path, path, StringComparison.OrdinalIgnoreCase);
        }
    }

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoInitializeEx(IntPtr reserved, uint apartment);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern void CoUninitialize();

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHParseDisplayName(string name, IntPtr bindContext, out IntPtr item,
        uint attributesToRead, IntPtr attributes);

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern IntPtr ILFindLastID(IntPtr item);

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHOpenFolderAndSelectItems(IntPtr folder, uint childCount, [In] IntPtr[] children, uint flags);
}
