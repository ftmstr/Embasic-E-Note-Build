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
            ArgumentException or NotSupportedException or COMException)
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
        try
        {
            Marshal.ThrowExceptionForHR(SHParseDisplayName(path, IntPtr.Zero, out item, 0, IntPtr.Zero));
            if (item == IntPtr.Zero) throw new IOException("Windows Shell did not resolve the note.");

            // With no child array, the fully qualified item identifies the file to select.
            Marshal.ThrowExceptionForHR(SHOpenFolderAndSelectItems(item, 0, IntPtr.Zero, 0));
        }
        finally
        {
            Marshal.FreeCoTaskMem(item);
            CoUninitialize();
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
    private static extern int SHOpenFolderAndSelectItems(IntPtr item, uint childCount, IntPtr children, uint flags);
}
