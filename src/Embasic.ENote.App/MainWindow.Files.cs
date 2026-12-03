using Embasic.ENote.Storage.Documents;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Embasic.ENote.App.ViewModels;
using Embasic.ENote.Storage.Workspaces;
using Microsoft.Win32;

namespace Embasic.ENote.App;

public partial class MainWindow
{
    private readonly WorkspaceFileOperations _fileOperations = new();
    private bool _fileOperationBusy;

    private void UpdateWorkspaceActions()
    {
        if (_viewModel is null || RenameEntryButton is null) return;
        var root = _viewModel.CurrentWorkspace;
        var selected = _viewModel.SelectedNode;
        bool editable = root is not null && selected is not null &&
            selected.Kind is WorkspaceEntryKind.Folder or WorkspaceEntryKind.PlainMarkdown &&
            !string.Equals(root.FullPath, selected.FullPath, StringComparison.OrdinalIgnoreCase);
        RenameEntryButton.IsEnabled = MoveEntryButton.IsEnabled = TrashEntryButton.IsEnabled = editable;
        CopyWorkspaceMarkdownButton.IsEnabled = editable && selected?.Kind == WorkspaceEntryKind.PlainMarkdown;
        UndoTrashButton.IsEnabled = root is not null;
        CreateWorkspaceMarkdownButton.IsEnabled = root is not null &&
            WorkspaceTree?.SelectedItem is WorkspaceTreeNode { IsFolder: true };
        UpdateActiveRenameAction();
    }

    private void UpdateDocumentActions()
    {
        bool available = SelectedTab is { IsInTrash: false };
        RevealWorkspaceNoteButton.IsEnabled = available && !_revealingWorkspaceNote;
        RevealExplorerNoteButton.IsEnabled = available && !_revealingExplorerNote;
        CopyMarkdownPathButton.IsEnabled = available;
        SaveMarkdownButton.IsEnabled = SaveMarkdownMenu.IsEnabled = available;
        SaveAsMarkdownButton.IsEnabled = SaveAsMarkdownMenu.IsEnabled = available;
        UpdateActiveRenameAction();
        UpdateSaveAllMarkdownAction();
        CloseOtherMarkdownButton.IsEnabled = SelectedTab is not null && _tabs.Count > 1;
        ReopenLastMarkdownButton.IsEnabled = _lastClosedMarkdownPath is not null;
        ExportMarkdownUdfButton.IsEnabled = ExportDocumentCopyButton.IsEnabled =
            PrintPreviewButton.IsEnabled = available;
    }

    private void UpdateSaveAllMarkdownAction() =>
        SaveAllMarkdownButton.IsEnabled = SaveAllMarkdownMenu.IsEnabled = _tabs.Any(CanSaveInBatch);

    private async void CreateWorkspaceMarkdown_Click(object sender, RoutedEventArgs e)
    {
        if (_fileOperationBusy || _viewModel.CurrentWorkspace is not { } root ||
            WorkspaceTree.SelectedItem is not WorkspaceTreeNode { IsFolder: true } folder) return;

        var dialog = new FolderNameDialog("Klasörde yeni Markdown notu", $"Not adı · {folder.Name}",
            "", "Oluştur") { Owner = this };
        if (dialog.ShowDialog() != true) return;

        string name = dialog.FolderName;
        string[] openPaths = _tabs.Where(tab => !tab.IsInTrash).Select(tab => tab.FilePath).ToArray();
        _fileOperationBusy = true;
        IsEnabled = false;
        bool opened = false;
        Exception? failure = null;
        try
        {
            string created = await Task.Run(() =>
                WorkspaceFileOperations.CreateMarkdown(root, folder.FullPath, name, openPaths));
            opened = OpenMarkdown(created);
            await folder.RefreshAsync();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            failure = error;
        }
        finally
        {
            _fileOperationBusy = false;
            IsEnabled = true;
            if (opened)
                ActiveEditor?.Focus();
        }
        if (failure is not null)
            MessageBox.Show(this, failure.Message, "Not oluşturulamadı", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private async void CopyWorkspaceMarkdown_Click(object sender, RoutedEventArgs e)
    {
        if (_fileOperationBusy || _viewModel.CurrentWorkspace is not { } root ||
            _viewModel.SelectedNode is not { Kind: WorkspaceEntryKind.PlainMarkdown } selected) return;

        _fileOperationBusy = true;
        Exception? failure = null;
        try
        {
            IsEnabled = false;
            var snapshot = await Task.Run(() => WorkspaceFileOperations.ReadMarkdownCopySource(root, selected.FullPath));
            if (_tabs.Any(tab => !tab.IsInTrash &&
                string.Equals(tab.FilePath, snapshot.Path, StringComparison.OrdinalIgnoreCase) &&
                (tab.Digest != snapshot.NoteDigest || tab.LayoutDigest != snapshot.LayoutDigest)))
                throw new IOException("Açık notun diskteki içeriği veya sayfa düzeni dışarıdan değişti. Önce farkı çözün.");

            IsEnabled = true;
            var picker = new OpenFolderDialog { Title = "Markdown kopyası için hedef klasörü seçin" };
            if (picker.ShowDialog(this) != true) return;
            var dialog = new FolderNameDialog("Markdown kopyasının adı",
                "Kopya adı · diskteki not ve varsa sayfa düzeni", selected.Name, "Kopyala") { Owner = this };
            if (dialog.ShowDialog() != true) return;

            string name = dialog.FolderName;
            string folder = picker.FolderName;
            string[] openPaths = _tabs.Where(tab => !tab.IsInTrash).Select(tab => tab.FilePath).ToArray();
            IsEnabled = false;
            string copied = await Task.Run(() => WorkspaceFileOperations.CopyMarkdown(root, snapshot, folder, name, openPaths));
            if (_viewModel.Roots.FirstOrDefault() is { } treeRoot)
                await treeRoot.RefreshLoadedBranchesAsync(CancellationToken.None);
            MarkdownStatusText.Text = $"Diskteki not kopyalandı: {Path.GetRelativePath(root.FullPath, copied)}";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or
            NotSupportedException or InvalidDataException)
        {
            failure = error;
        }
        finally
        {
            _fileOperationBusy = false;
            IsEnabled = true;
            UpdateWorkspaceActions();
        }
        if (failure is not null)
            MessageBox.Show(this, failure.Message, "Markdown kopyalanamadı", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private bool CanRenameActiveMarkdown() =>
        !_fileOperationBusy && _viewModel?.CurrentWorkspace is { } root &&
        MarkdownTabs?.SelectedItem is PlainMarkdownEditorTab { IsInTrash: false } tab &&
        Path.GetExtension(tab.FilePath).Equals(".md", StringComparison.OrdinalIgnoreCase) &&
        WorkspaceFileOperations.ContainsPath(root.FullPath, tab.FilePath) &&
        !WorkspaceFileOperations.ContainsPath(Path.Combine(root.FullPath, WorkspaceFileOperations.TrashName), tab.FilePath);

    private void UpdateActiveRenameAction()
    {
        if (RenameActiveMarkdownButton is not null)
            RenameActiveMarkdownButton.IsEnabled = CanRenameActiveMarkdown();
    }

    private async void RenameActiveMarkdown_Click(object sender, RoutedEventArgs e)
    {
        if (!CanRenameActiveMarkdown() || SelectedTab is not { } tab) return;
        await RenamePathAsync(tab.FilePath, Path.GetFileName(tab.FilePath), isFolder: false);
    }

    private async void RenameEntry_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedNode is not { } selected) return;
        await RenamePathAsync(selected.FullPath, selected.Name, selected.IsFolder);
    }

    private async Task RenamePathAsync(string source, string currentName, bool isFolder)
    {
        if (_fileOperationBusy) return;
        var dialog = new FolderNameDialog("Yeniden adlandır", isFolder ? "Yeni klasör adı" : "Yeni not adı (.md)",
            currentName, "Değiştir") { Owner = this };
        if (dialog.ShowDialog() != true) return;
        string name = dialog.FolderName;
        await RunFileChangeAsync((root, tabs) =>
        {
            ValidateOpenSnapshots(tabs, source);
            ValidateNewTabPaths(tabs, source, Path.Combine(Path.GetDirectoryName(source)!, name));
            return _fileOperations.Rename(root, source, name);
        });
    }

    private async void MoveEntry_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedNode is not { } selected) return;
        var dialog = new OpenFolderDialog { Title = "Çalışma alanı içinde hedef klasörü seçin" };
        if (dialog.ShowDialog(this) != true) return;
        string destination = dialog.FolderName;
        await RunFileChangeAsync((root, tabs) =>
        {
            ValidateOpenSnapshots(tabs, selected.FullPath);
            ValidateNewTabPaths(tabs, selected.FullPath, Path.Combine(destination, selected.Name));
            return _fileOperations.Move(root, selected.FullPath, destination);
        });
    }

    private async void TrashEntry_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedNode is not { } selected) return;
        var answer = MessageBox.Show(this,
            $"{selected.Name} silinenlere taşınacak. Kalıcı silme yapılmaz; 'Silmeyi geri al' ile geri getirebilirsiniz. " +
            "Açık notların kaydedilmemiş metni bellekte kalır; geri alınana kadar bu sekmeler salt okunur. " +
            "Bu ilk akış yalnız .md notları ve .md/sayfa yan dosyası içeren klasörleri destekler.",
            "Silinenlere taşı", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.OK) return;
        await RunFileChangeAsync((root, tabs) =>
        {
            ValidateOpenSnapshots(tabs, selected.FullPath);
            return _fileOperations.Trash(root, selected.FullPath);
        });
    }

    private async void UndoTrash_Click(object sender, RoutedEventArgs e)
    {
        await RunFileChangeAsync((root, tabs) =>
        {
            var latest = _fileOperations.LatestTrash(root);
            if (latest is null) return null;
            if (tabs.Any(t => t.TrashId is null && WorkspaceFileOperations.ContainsPath(latest.OriginalPath, t.Path)))
                throw new IOException("Özgün yolda başka bir açık sekme var; geri alma mevcut sekmeyi değiştirmedi.");
            return _fileOperations.Restore(root, latest);
        });
    }

    private async Task RunFileChangeAsync(Func<WorkspaceRoot, TabLocation[], WorkspaceChange?> action)
    {
        if (_fileOperationBusy || _viewModel.CurrentWorkspace is not { } root) return;
        var locations = _tabs.Select(t => new TabLocation(t, t.FilePath, t.Digest, t.LayoutDigest, t.TrashId)).ToArray();
        _fileOperationBusy = true; IsEnabled = false; Mouse.OverrideCursor = Cursors.Wait;
        Exception? failure = null;
        try
        {
            MarkdownStatusText.Text = "Dosya işlemi sürüyor; açık metin otomatik kaydedilmez.";
            var change = await Task.Run(() => action(root, locations));
            if (change is null) { MarkdownStatusText.Text = "Geri alınacak silme yok."; return; }
            foreach (var item in locations)
            {
                if (change.Kind == WorkspaceChangeKind.Restore)
                {
                    if (item.TrashId == change.TrashId) item.Tab.SetTrashState(null);
                }
                else if (item.TrashId is null && WorkspaceFileOperations.ContainsPath(change.Source, item.Path))
                {
                    if (change.Kind == WorkspaceChangeKind.Trash) item.Tab.SetTrashState(change.TrashId);
                    else item.Tab.RelocatePath(WorkspaceFileOperations.MapPath(item.Path, change.Source, change.Target));
                }
            }
            UpdateDocumentActions();
            await _viewModel.RefreshRootAsync();
            MarkdownStatusText.Text = change.Kind switch
            {
                WorkspaceChangeKind.Trash => "Silinenlere taşındı. Açık metin korundu; kaydetmek için silmeyi geri alın.",
                WorkspaceChangeKind.Restore => "Silme geri alındı. Açık metin ve kaydedilmemiş değişiklikler korundu.",
                _ => "Dosya yolu güncellendi. Açık metin ve geri alma geçmişi korundu."
            };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException or System.Text.Json.JsonException)
        { failure = error; }
        finally
        {
            _fileOperationBusy = false; IsEnabled = true; Mouse.OverrideCursor = null;
            UpdateWorkspaceActions(); UpdateDocumentActions();
            if (SelectedTab is { IsInTrash: true }) ShowRevisionState(PlainMarkdownRevisionState.Current);
            else _ = CheckSelectedRevisionAsync();
        }
        if (failure is not null)
            MessageBox.Show(this, "İşlem tamamlanamadı: " + failure.Message, "Dosya işlemi",
                MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void ValidateOpenSnapshots(IEnumerable<TabLocation> tabs, string source)
    {
        foreach (var item in tabs.Where(t => t.TrashId is null && WorkspaceFileOperations.ContainsPath(source, t.Path)))
        {
            if (_noteStore.Read(item.Path).Sha256 != item.Digest || _pageStore.Read(item.Path).Sha256 != item.LayoutDigest)
                throw new IOException("Açık not veya sayfa yan dosyası dışarıdan değişti. Dosya işlemi reddedildi; açık metin korundu.");
        }
    }

    private static void ValidateNewTabPaths(IEnumerable<TabLocation> tabs, string source, string target)
    {
        var open = tabs.Where(t => t.TrashId is null).ToArray();
        foreach (var item in open.Where(t => WorkspaceFileOperations.ContainsPath(source, t.Path)))
        {
            string mapped = WorkspaceFileOperations.MapPath(item.Path, source, target);
            if (open.Any(t => !WorkspaceFileOperations.ContainsPath(source, t.Path) &&
                string.Equals(t.Path, mapped, StringComparison.OrdinalIgnoreCase)))
                throw new IOException("Hedef yol başka bir açık sekmeye ait; işlem reddedildi.");
        }
    }

    private sealed record TabLocation(PlainMarkdownEditorTab Tab, string Path, string Digest,
        string? LayoutDigest, string? TrashId);
}
