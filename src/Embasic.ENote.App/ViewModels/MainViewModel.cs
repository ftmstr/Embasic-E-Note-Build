using System.IO;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows.Input;
using Embasic.ENote.Storage.Workspaces;

namespace Embasic.ENote.App.ViewModels;

/// <summary>
/// View model for workspace browsing, folders and document classification.
/// No plaintext .emd reading, hidden auto-save or key access is implemented.
/// </summary>
public sealed class MainViewModel : INotifyPropertyChanged
{
    private readonly IWorkspaceStorage _storage;
    private readonly Func<string?> _chooseWorkspace;
    private readonly Func<string?> _askFolderName;
    private readonly LastWorkspaceSettings _lastWorkspace = new();
    private long _workspaceRequest;
    private WorkspaceRoot? _workspace;
    private bool _hasUnavailableWorkspace;
    private bool _retryingWorkspace;
    private WorkspaceTreeNode? _selectedNode;
    private string _workspaceLabel = "Çalışma alanı seçilmedi";
    private string _statusText = "Klasör seçerek başlayın · Şifreli .emd şu anda kapalı";
    private string _selectionDescription = "Henüz dosya veya klasör seçilmedi.";

    public MainViewModel(
        IWorkspaceStorage storage,
        Func<string?> chooseWorkspace,
        Func<string?> askFolderName)
    {
        _storage = storage;
        _chooseWorkspace = chooseWorkspace;
        _askFolderName = askFolderName;
        ChooseWorkspaceCommand = new RelayCommand(() => _ = ChooseWorkspaceAsync());
        CloseWorkspaceCommand = new RelayCommand(CloseWorkspace, () => _workspace is not null);
        RetryUnavailableWorkspaceCommand = new RelayCommand(() => _ = RetryUnavailableWorkspaceAsync(),
            () => HasUnavailableWorkspace && !_retryingWorkspace);
        ForgetUnavailableWorkspaceCommand = new RelayCommand(ForgetUnavailableWorkspace);
        CreateFolderCommand = new RelayCommand(() => _ = CreateFolderAsync(), () => _workspace is not null);
        RefreshCommand = new RelayCommand(() => _ = RefreshAsync(), () => _workspace is not null);
    }

    public ObservableCollection<WorkspaceTreeNode> Roots { get; } = new();
    public WorkspaceRoot? CurrentWorkspace => _workspace;
    public WorkspaceTreeNode? SelectedNode => _selectedNode;

    public async Task RefreshRootAsync()
    {
        _selectedNode = null;
        if (Roots.FirstOrDefault() is { } root) await root.RefreshAsync();
    }
    public ICommand ChooseWorkspaceCommand { get; }
    public ICommand CloseWorkspaceCommand { get; }
    public ICommand RetryUnavailableWorkspaceCommand { get; }
    public ICommand ForgetUnavailableWorkspaceCommand { get; }
    public bool HasUnavailableWorkspace
    {
        get => _hasUnavailableWorkspace;
        private set => SetField(ref _hasUnavailableWorkspace, value);
    }
    public ICommand CreateFolderCommand { get; }
    public ICommand RefreshCommand { get; }
    public string WorkspaceLabel { get => _workspaceLabel; private set => SetField(ref _workspaceLabel, value); }
    public string StatusText { get => _statusText; private set => SetField(ref _statusText, value); }
    public string SelectionDescription
    {
        get => _selectionDescription;
        private set => SetField(ref _selectionDescription, value);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void SetField<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    private async Task ChooseWorkspaceAsync()
    {
        var chosen = _chooseWorkspace();
        if (string.IsNullOrWhiteSpace(chosen)) return;
        await OpenWorkspaceAsync(() => _storage.OpenExisting(chosen), remember: true);
    }

    public Task RestoreWorkspaceAsync() => _workspaceRequest == 0
        ? OpenWorkspaceAsync(OpenRememberedWorkspace, remember: false)
        : Task.CompletedTask;

    private WorkspaceRoot? OpenRememberedWorkspace() =>
        _lastWorkspace.Read() is { } path ? _storage.OpenExisting(path) : null;

    private async Task RetryUnavailableWorkspaceAsync()
    {
        if (!HasUnavailableWorkspace || _retryingWorkspace) return;

        _retryingWorkspace = true;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            StatusText = "Son çalışma alanı yeniden deneniyor…";
            await OpenWorkspaceAsync(OpenRememberedWorkspace, remember: false, retry: true);
        }
        finally
        {
            _retryingWorkspace = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public void CancelPendingWorkspaceOpen() => _workspaceRequest++;

    private void CloseWorkspace()
    {
        if (!TryForgetWorkspace("Çalışma alanı kapatılamadı. Yerel ayar silinemedi.")) return;

        CancelPendingWorkspaceOpen();
        _workspace = null;
        Roots.Clear();
        SelectNode(null);
        WorkspaceLabel = "Çalışma alanı seçilmedi";
        StatusText = "Çalışma alanı kapatıldı. Açık notlar sekmelerinde kaldı.";
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentWorkspace)));
    }

    private void ForgetUnavailableWorkspace()
    {
        if (!HasUnavailableWorkspace ||
            !TryForgetWorkspace("Son çalışma alanı kaydı silinemedi. Tekrar deneyin.")) return;

        CancelPendingWorkspaceOpen();
        HasUnavailableWorkspace = false;
        StatusText = "Son çalışma alanı kaydı silindi. Yeni bir klasör seçebilirsiniz.";
    }

    private bool TryForgetWorkspace(string failureStatus)
    {
        try { _lastWorkspace.Forget(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            StatusText = failureStatus;
            return false;
        }
        return true;
    }

    private async Task OpenWorkspaceAsync(Func<WorkspaceRoot?> open, bool remember, bool retry = false)
    {
        long request = ++_workspaceRequest;
        WorkspaceRoot? workspace;
        try
        {
            workspace = await Task.Run(open);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or
            InvalidDataException or JsonException or NotSupportedException)
        {
            if (request == _workspaceRequest)
            {
                if (!remember)
                {
                    HasUnavailableWorkspace = true;
                    CommandManager.InvalidateRequerySuggested();
                }
                string status = remember ? "Çalışma alanı açılamadı. Klasörü kontrol edin."
                    : error switch
                    {
                        JsonException or InvalidDataException or ArgumentException or NotSupportedException =>
                            "Son çalışma alanı ayarı geçersiz. Klasör seçin.",
                        DirectoryNotFoundException or FileNotFoundException => "Son çalışma alanı bulunamadı. Klasör seçin.",
                        UnauthorizedAccessException => "Son çalışma alanına erişilemiyor. Klasör seçin.",
                        _ => "Son çalışma alanı açılamadı. Klasör seçin."
                    };
                StatusText = retry ? $"Yeniden deneme başarısız. {status}" : status;
            }
            return;
        }
        if (request != _workspaceRequest) return;
        if (workspace is null)
        {
            if (retry)
            {
                HasUnavailableWorkspace = false;
                StatusText = "Son çalışma alanı kaydı bulunamadı. Yeni bir klasör seçebilirsiniz.";
            }
            return;
        }

        HasUnavailableWorkspace = false;
        _workspace = workspace;
        _selectedNode = null;
        Roots.Clear();
        var name = Path.GetFileName(workspace.FullPath);
        if (string.IsNullOrEmpty(name)) name = workspace.FullPath;
        Roots.Add(new WorkspaceTreeNode(
            name, workspace.FullPath, WorkspaceEntryKind.Folder,
            _storage, workspace, message =>
            {
                if (ReferenceEquals(_workspace, workspace)) StatusText = message;
            }));
        WorkspaceLabel = workspace.FullPath;
        SelectionDescription = "Alt klasörleri açın; .md metin ve .rtf zengin düzenleme desteklenir.";
        StatusText = remember ? "Çalışma alanı açıldı. Klasörler genişletildikçe yüklenir."
            : "Son çalışma alanı yeniden açıldı.";
        if (remember)
        {
            try { _lastWorkspace.Save(workspace.FullPath); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                StatusText = "Çalışma alanı açıldı. Yerel ayar kaydedilemedi.";
            }
        }
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentWorkspace)));
        CommandManager.InvalidateRequerySuggested();
    }

    public void SelectNode(WorkspaceTreeNode? node)
    {
        _selectedNode = node is { IsPlaceholder: false } ? node : null;
        SelectionDescription = _selectedNode?.Kind switch
        {
            WorkspaceEntryKind.Folder => $"Klasör: {_selectedNode!.FullPath}",
            WorkspaceEntryKind.PlainMarkdown => $"Standart .md (şifresiz): {_selectedNode!.FullPath}. Çift tıklayarak metin editöründe açın.",
            WorkspaceEntryKind.RichTextRtf => $"RTF: {_selectedNode!.FullPath}. Çift tıklayarak yerel zengin editörde açın; yalnız yeni .rtf kopyasına kaydedilir.",
            WorkspaceEntryKind.WordDocument => $"Word/Writer belgesi: {_selectedNode!.FullPath}. Tam sadakatli yerel DOCX/ODT editörü henüz yok; orijinal korunur.",
            WorkspaceEntryKind.ReadOnlyDocument => $"Referans belgesi: {_selectedNode!.FullPath}. Yalnız dosya ağacında listelenir; içerik önizlemesi henüz eklenmedi.",
            WorkspaceEntryKind.OnlineShortcut => $"Google Docs bağlantısı: {_selectedNode!.FullPath}. İnternet yokken içerik çevrimdışı okunamaz.",
            WorkspaceEntryKind.EncryptedEmd => "Şifreli .emd: güvenli açma henüz uygulanmadı. İçerik okunmuyor.",
            _ => "Seçim yok"
        };
        CommandManager.InvalidateRequerySuggested();
    }

    private async Task RefreshAsync()
    {
        var root = Roots.FirstOrDefault();
        if (root is null) return;
        var folder = _selectedNode?.IsFolder == true ? _selectedNode : root;
        await folder.RefreshAsync();
    }

    private async Task CreateFolderAsync()
    {
        if (_workspace is null) return;
        var folderName = _askFolderName();
        if (folderName is null) return;
        var root = Roots.FirstOrDefault();
        var parent = _selectedNode?.IsFolder == true ? _selectedNode : root;
        if (parent is null) return;
        try
        {
            var createdPath = _storage.CreateFolder(_workspace, parent.FullPath, folderName);
            await parent.RefreshAsync();
            StatusText = $"Klasör oluşturuldu: {createdPath}";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            StatusText = $"Klasör oluşturulamadı: {error.Message}";
        }
    }
}
