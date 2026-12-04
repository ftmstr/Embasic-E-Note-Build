using System.Windows;
using System.IO;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;
using Embasic.ENote.Storage;
using Embasic.ENote.Storage.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using Embasic.ENote.Core.Printing;
using Embasic.ENote.Export.UdfWriter;
using Microsoft.Win32;
using Embasic.ENote.App.ViewModels;
using Embasic.ENote.Storage.Workspaces;
using System.Windows.Threading;

namespace Embasic.ENote.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private bool _darkTheme;
    private bool _syncingPageControls;
    private string? _lastClosedMarkdownPath;
    private readonly PlainMarkdownDocumentStore _noteStore = new();
    private readonly DocumentPageSettingsStore _pageStore = new();
    private readonly ObservableCollection<PlainMarkdownEditorTab> _tabs = new();
    private readonly DispatcherTimer _previewDebounce = new() { Interval = TimeSpan.FromMilliseconds(300) };

    public MainWindow()
    {
        InitializeComponent();
        _viewModel = new MainViewModel(
            new WorkspaceStorage(), PickWorkspace, RequestFolderName);
        DataContext = _viewModel;
        _viewModel.PropertyChanged += (_, args) =>
        {
            UpdateWorkspaceActions();
            if (args.PropertyName == nameof(MainViewModel.CurrentWorkspace))
            {
                ClearWorkspaceSearch();
                StartWorkspaceWatch();
            }
        };
        _workspaceWatchTimer.Tick += async (_, _) => await RefreshWorkspaceWatchAsync();
        PageSizeComboBox.ItemsSource = PageLayoutCatalog.Presets;
        PageSizeComboBox.SelectedItem = PageLayoutCatalog.Get("A4");
        Loaded += async (_, _) =>
        {
            UpdatePagePreview();
            _revisionTimer.Start();
            await _viewModel.RestoreWorkspaceAsync();
        };
        Closed += (_, _) =>
        {
            _viewModel.CancelPendingWorkspaceOpen();
            _revisionTimer.Stop();
            StopWorkspaceWatch();
            _workspaceSearchCancellation?.Cancel();
        };
        _revisionTimer.Tick += async (_, _) => await CheckSelectedRevisionAsync();
        MarkdownTabs.ItemsSource = _tabs;
        _previewDebounce.Tick += (_, _) =>
        {
            _previewDebounce.Stop();
            if (SelectedTab is { } tab) tab.RefreshPreview();
        };
    }

    private void ToggleTheme_Click(object sender, RoutedEventArgs e)
    {
        _darkTheme = !_darkTheme;
        Resources["WindowSurface"] = new SolidColorBrush(
            (Color)ColorConverter.ConvertFromString(_darkTheme ? "#0F1724" : "#F7F9FC"));
        Resources["PanelSurface"] = new SolidColorBrush(
            (Color)ColorConverter.ConvertFromString(_darkTheme ? "#172131" : "#FFFFFF"));
        Resources["PrimaryInk"] = new SolidColorBrush(
            (Color)ColorConverter.ConvertFromString(_darkTheme ? "#E8EDF5" : "#172033"));
        Resources["SecondaryInk"] = new SolidColorBrush(
            (Color)ColorConverter.ConvertFromString(_darkTheme ? "#A8B9CE" : "#64748B"));
        BrandLogo.Source = new BitmapImage(new Uri(_darkTheme
            ? "pack://application:,,,/Assets/Logo-Dark.png"
            : "pack://application:,,,/Assets/Logo-Light.png"));
        ThemeToggleButton.Content = _darkTheme ? "Açık tema" : "Koyu tema";
    }

    private void PageLayout_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _syncingPageControls || PageSizeComboBox is null ||
            PageZoomComboBox is null || PageOrientationComboBox is null) return;
        if (MarkdownTabs.SelectedItem is PlainMarkdownEditorTab tab &&
            PageSizeComboBox.SelectedItem is PagePaper paper)
        {
            if (paper.Id == "Custom" && tab.Layout.Paper.Id == "Custom")
                paper = tab.Layout.Paper;
            var zoomItem = PageZoomComboBox.SelectedItem as ComboBoxItem;
            int zoom = int.TryParse(zoomItem?.Tag?.ToString(), out int z) ? z : 100;
            var changed = tab.Layout with
            {
                Paper = paper, Landscape = PageOrientationComboBox.SelectedIndex == 1,
                ZoomPercent = zoom
            };
            try { changed.Validate(); tab.Layout = changed; }
            catch (ArgumentOutOfRangeException error)
            {
                MarkdownStatusText.Text = "Geçersiz sayfa ayarı: " + error.Message;
                return;
            }
        }
        UpdatePagePreview();
    }

    private void UpdatePagePreview()
    {
        if (PageSizeComboBox.SelectedItem is not PagePaper paper) return;
        var landscape = PageOrientationComboBox.SelectedIndex == 1;
        var zoomItem = PageZoomComboBox.SelectedItem as ComboBoxItem;
        int zoom = int.TryParse(zoomItem?.Tag?.ToString(), out int z) ? z : 100;
        var setup = MarkdownTabs.SelectedItem is PlainMarkdownEditorTab active
            ? active.Layout
            : PageLayoutSettings.Default with { Paper = paper, Landscape = landscape, ZoomPercent = zoom };
        setup.Validate();
        double scale = Math.Min(220d / (double)setup.WidthMm,
            300d / (double)setup.HeightMm) * (zoom / 100d);
        PagePreviewBorder.Width = (double)setup.WidthMm * scale;
        PagePreviewBorder.Height = (double)setup.HeightMm * scale;
        PageLayoutSummary.Text =
            $"{paper.Name} · {setup.WidthMm} × {setup.HeightMm} mm · " +
            $"{(landscape ? "Yatay" : "Dikey")} · %{zoom}";
    }

    private PlainMarkdownEditorTab? SelectedTab => MarkdownTabs.SelectedItem as PlainMarkdownEditorTab;

    private void OpenMarkdown_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Düz Markdown notu aç (.md)",
            Filter = "Markdown (.md)|*.md",
            CheckFileExists = true,
            Multiselect = true
        };
        if (dialog.ShowDialog(this) != true) return;
        foreach (string file in dialog.FileNames) OpenMarkdown(file);
    }

    private void NewMarkdown_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Yeni düz Markdown notu (.md, şifresiz)",
            Filter = "Markdown (.md)|*.md", AddExtension = true,
            DefaultExt = ".md", OverwritePrompt = true
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            _noteStore.Save(dialog.FileName, "", expectedSha256: null);
            OpenMarkdown(dialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   ArgumentException or NotSupportedException)
        {
            MessageBox.Show(this, "Dosya oluşturulmadı: " + ex.Message, "Embasic E-Note",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private bool OpenMarkdown(string path)
    {
        try
        {
            string absolute = Path.GetFullPath(path);
            var existing = _tabs.FirstOrDefault(t => string.Equals(t.FilePath,
                absolute, StringComparison.OrdinalIgnoreCase) && !t.IsInTrash);
            if (existing is not null) { MarkdownTabs.SelectedItem = existing; MainSections.SelectedItem = MarkdownSectionTab; return true; }
            var snap = _noteStore.Read(absolute);
            var layout = _pageStore.Read(absolute);
            var tab = new PlainMarkdownEditorTab(absolute, snap, layout);
            tab.PropertyChanged += MarkdownTab_PropertyChanged;
            _tabs.Add(tab);
            MarkdownTabs.SelectedItem = tab;
            MainSections.SelectedItem = MarkdownSectionTab;
            MarkdownStatusText.Text = "Şifresiz Markdown dosyası açıldı: " + Path.GetFileName(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   ArgumentException or NotSupportedException or InvalidDataException or
                                   System.Text.Json.JsonException)
        {
            MessageBox.Show(this, "Not açılamadı: " + ex.Message, "Embasic E-Note",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    private bool SaveTab(PlainMarkdownEditorTab tab, List<string>? batchErrors = null)
    {
        if (_fileOperationBusy) return false;
        try
        {
            bool changed = tab.IsDirty || tab.IsLayoutDirty;
            tab.Save(_noteStore, _pageStore);
            if (changed && ReferenceEquals(SelectedTab, tab)) ShowRevisionState(PlainMarkdownRevisionState.Current);
            MarkdownStatusText.Text = "Kaydedildi: " + Path.GetFileName(tab.FilePath);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   ArgumentException or NotSupportedException)
        {
            _ = CheckSelectedRevisionAsync();
            if (batchErrors is null)
                MessageBox.Show(this, "Kaydetme reddedildi. Haricî değişiklik veya erişim sorunu olabilir: "
                    + ex.Message, "Embasic E-Note", MessageBoxButton.OK, MessageBoxImage.Warning);
            else
                batchErrors.Add($"{tab.FilePath} — {ex.Message}");
            return false;
        }
    }

    private void SaveMarkdown_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedTab is { } tab) SaveTab(tab);
    }

    private static bool CanSaveInBatch(PlainMarkdownEditorTab tab) =>
        !tab.IsInTrash && (tab.IsDirty || tab.IsLayoutDirty);

    private void SaveAllMarkdown_Click(object sender, RoutedEventArgs e)
    {
        if (_fileOperationBusy) return;

        var pending = _tabs.Where(CanSaveInBatch).ToArray();
        var errors = new List<string>();
        foreach (var tab in pending)
            SaveTab(tab, errors);

        int saved = pending.Length - errors.Count;
        MarkdownStatusText.Text = $"Toplu kayıt: {saved} not kaydedildi, {errors.Count} not tam kaydedilemedi.";
        if (errors.Count == 0) return;

        const int maxShownErrors = 5;
        string details = string.Join("\n\n", errors.Take(maxShownErrors));
        if (errors.Count > maxShownErrors)
            details += $"\n\n{errors.Count - maxShownErrors} hata daha var.";
        MessageBox.Show(this, MarkdownStatusText.Text + "\n\n" + details,
            "Toplu kayıt sonucu", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void PrintPreview_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedTab is not { IsInTrash: false } tab) return;
        try
        {
            new A4PrintPreviewWindow(tab.Text, tab.Layout) { Owner = this }.ShowDialog();
        }
        catch (NotSupportedException error)
        {
            MessageBox.Show(this, "Baskı önizlemesi açılamadı: " + error.Message, "Embasic E-Note",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ExportMarkdownUdf_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedTab is not { IsInTrash: false } tab) return;
        var result = MessageBox.Show(this,
            "Düzenleyicideki metin, kaydedilmemiş değişiklikler dahil, imzasız ve şifresiz yeni bir UDF kopyası olarak yazılır. " +
            "Markdown işaretleri metin olarak kalır. Bu aktarım A4 dikey sayfayı destekler.",
            "UDF Kopyası", MessageBoxButton.OKCancel, MessageBoxImage.Information);
        if (result != MessageBoxResult.OK) return;

        var dialog = new SaveFileDialog
        {
            Title = "Yeni imzasız UDF kopyası oluştur", Filter = "UYAP Dokümanı (.udf)|*.udf",
            InitialDirectory = Path.GetDirectoryName(tab.FilePath),
            FileName = Path.GetFileNameWithoutExtension(tab.FilePath) + "-kopya.udf",
            AddExtension = true, DefaultExt = ".udf", OverwritePrompt = false, CheckPathExists = true
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            MarkdownUdfCopy.WriteNew(tab.FilePath, tab.Text, dialog.FileName, tab.Layout);
            MarkdownStatusText.Text = "İmzasız UDF kopyası oluşturuldu: " + Path.GetFileName(dialog.FileName);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                                      ArgumentException or NotSupportedException)
        {
            MessageBox.Show(this, "UDF kopyası oluşturulamadı: " + error.Message, "Embasic E-Note",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private bool ConfirmCloseTab(PlainMarkdownEditorTab tab)
    {
        if (!tab.IsDirty && !tab.IsLayoutDirty) return true;
        var decision = MessageBox.Show(this,
            Path.GetFileName(tab.FilePath) + " kaydedilmemiş değişiklikler içeriyor. Kaydetmek ister misiniz?",
            "Embasic E-Note", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
        if (decision == MessageBoxResult.Cancel) return false;
        if (decision == MessageBoxResult.Yes) return SaveTab(tab);
        return true;
    }

    private void CloseMarkdown_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedTab is not { } tab || !ConfirmCloseTab(tab)) return;
        RemoveMarkdownTab(tab);
    }

    private void CloseOtherMarkdown_Click(object sender, RoutedEventArgs e)
    {
        if (_fileOperationBusy || SelectedTab is not { } active || _tabs.Count < 2) return;

        var otherTabs = _tabs.Where(tab => !ReferenceEquals(tab, active)).ToArray();
        foreach (var tab in otherTabs)
            if (!ConfirmCloseTab(tab)) return;

        // Keep every tab open until all decisions and requested saves have succeeded.
        foreach (var tab in otherTabs)
            RemoveMarkdownTab(tab);
    }

    private void ReopenLastMarkdown_Click(object sender, RoutedEventArgs e)
    {
        if (_fileOperationBusy || _lastClosedMarkdownPath is not { } path || !OpenMarkdown(path)) return;

        _lastClosedMarkdownPath = null;
        UpdateDocumentActions();
        MarkdownStatusText.Text = "Son kapatılan not açıldı: " + Path.GetFileName(path);
    }

    private void RemoveMarkdownTab(PlainMarkdownEditorTab tab)
    {
        if (!tab.IsInTrash) _lastClosedMarkdownPath = tab.FilePath;
        tab.PropertyChanged -= MarkdownTab_PropertyChanged;
        _tabs.Remove(tab);
        UpdateDocumentActions();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_fileOperationBusy) { e.Cancel = true; return; }
        foreach (var tab in _tabs)
            if (!ConfirmCloseTab(tab)) { e.Cancel = true; return; }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (WorkspaceTree.IsKeyboardFocusWithin && Keyboard.Modifiers == ModifierKeys.None)
        {
            if (e.Key == Key.F2 && RenameEntryButton.IsEnabled)
            { RenameEntry_Click(sender, e); e.Handled = true; return; }
            if (e.Key == Key.Delete && TrashEntryButton.IsEnabled)
            { TrashEntry_Click(sender, e); e.Handled = true; return; }
        }
        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Alt) && e.Key == Key.N)
        { NewMarkdown_Click(sender, e); e.Handled = true; return; }
        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Alt) && e.Key == Key.R)
        { OpenRtf_Click(sender, e); e.Handled = true; return; }
        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Alt) && e.Key == Key.D)
        { OpenOfflineWord_Click(sender, e); e.Handled = true; return; }
        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.F)
        {
            ShowWorkspaceSearch_Click(sender, e);
            e.Handled = true;
            return;
        }
        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.S)
        { SaveAsMarkdown_Click(sender, e); e.Handled = true; return; }
        if (e.Key == Key.Escape && MainSections.SelectedItem == MarkdownSectionTab && FindBar.Visibility == Visibility.Visible)
        { HideFind_Click(sender, e); e.Handled = true; return; }
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        switch (e.Key)
        {
            case Key.S: if (SelectedTab is { } tab) SaveTab(tab); e.Handled = true; break;
            case Key.F: ShowFind_Click(sender, e); e.Handled = true; break;
            case Key.H: ShowFind_Click(sender, e); ReplaceTermBox.Focus(); e.Handled = true; break;
            case Key.W: CloseMarkdown_Click(sender, e); e.Handled = true; break;
            case Key.O: OpenMarkdown_Click(sender, e); e.Handled = true; break;
            case Key.P: PrintPreview_Click(sender, e); e.Handled = true; break;
            case Key.N:
                MarkdownStatusText.Text = "Ctrl+N şifreli .emd notuna ayrıldı; güvenlik kabulüne kadar kapalı. Düz .md: Ctrl+Alt+N.";
                e.Handled = true; break;
        }
    }

    private void MarkdownTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, MarkdownTabs)) return;
        UpdateDocumentActions();
        ShowRevisionState(PlainMarkdownRevisionState.Current);
        RefreshFindStatus();
        if (SelectedTab is not { } tab) return;
        _previewDebounce.Stop();
        tab.RefreshPreview();
        MarkdownModeSelector.SelectedIndex = (int)tab.ViewMode;
        SyncPageControls(tab);
        _ = CheckSelectedRevisionAsync();
    }

    private void SyncPageControls(PlainMarkdownEditorTab tab)
    {
        _syncingPageControls = true;
        try
        {
            PageSizeComboBox.SelectedItem = PageLayoutCatalog.Get(tab.Layout.Paper.Id);
            PageOrientationComboBox.SelectedIndex = tab.Layout.Landscape ? 1 : 0;
            foreach (var item in PageZoomComboBox.Items.OfType<ComboBoxItem>())
                if (item.Tag?.ToString() == tab.Layout.ZoomPercent.ToString())
                { PageZoomComboBox.SelectedItem = item; break; }
        }
        finally { _syncingPageControls = false; }
        UpdatePagePreview();
    }

    private void OpenOfflineWord_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Yerel DOCX/ODT — basit paragrafları yeni kopyaya kaydet",
            Filter = "Word / OpenDocument (.docx; .odt)|*.docx;*.odt",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) == true) OpenOfflineWord(dialog.FileName);
    }

    private void OpenOfflineWord(string path)
    {
        try
        {
            new OfflineWordEditorWindow(path) { Owner = this }.ShowDialog();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   ArgumentException or NotSupportedException or
                                   System.Xml.XmlException)
        {
            MessageBox.Show(this, "DOCX/ODT okunamadı: " + ex.Message,
                "Embasic E-Note", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OpenRtf_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Office gerektirmeyen RTF görsel editörü — yeni kopya kaydı",
            Filter = "Rich Text Format (.rtf)|*.rtf",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) == true) OpenRtf(dialog.FileName);
    }

    private void OpenRtf(string path)
    {
        try
        {
            var editor = new RtfEditorWindow(path) { Owner = this };
            editor.ShowDialog();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   ArgumentException or NotSupportedException)
        {
            MessageBox.Show(this, "RTF açılamadı: " + ex.Message, "Embasic E-Note",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void WorkspaceTree_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (WorkspaceTree.SelectedItem is not WorkspaceTreeNode node ||
            node.IsFolder || node.IsPlaceholder) return;
        switch (node.Kind)
        {
            case WorkspaceEntryKind.PlainMarkdown:
                OpenMarkdown(node.FullPath);
                e.Handled = true;
                break;
            case WorkspaceEntryKind.RichTextRtf:
                OpenRtf(node.FullPath);
                e.Handled = true;
                break;
            case WorkspaceEntryKind.WordDocument:
                if (Path.GetExtension(node.FullPath).Equals(".docx", StringComparison.OrdinalIgnoreCase) ||
                    Path.GetExtension(node.FullPath).Equals(".odt", StringComparison.OrdinalIgnoreCase))
                {
                    OpenOfflineWord(node.FullPath);
                    e.Handled = true;
                }
                break;
        }
    }

    private void MarkdownMode_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || MarkdownTabs is null || MarkdownModeSelector is null) return;
        if (SelectedTab is not { } tab) return;
        tab.ViewMode = (MarkdownEditorViewMode)Math.Clamp(MarkdownModeSelector.SelectedIndex, 0, 2);
        if (tab.ViewMode != MarkdownEditorViewMode.Write) tab.RefreshPreview();
        QueueFindHighlights();
    }

    private void MarkdownTab_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PlainMarkdownEditorTab.IsDirty) or
            nameof(PlainMarkdownEditorTab.IsLayoutDirty) or nameof(PlainMarkdownEditorTab.IsInTrash))
            UpdateSaveAllMarkdownAction();

        if (e.PropertyName == nameof(PlainMarkdownEditorTab.Text) &&
            ReferenceEquals(sender, SelectedTab))
        {
            RefreshFindStatus();
            _previewDebounce.Stop();
            _previewDebounce.Start();
        }
    }

    private string? PickWorkspace()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Embasic E-Note — Çalışma alanı klasörünü seçin"
        };
        return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
    }

    private string? RequestFolderName()
    {
        var dialog = new FolderNameDialog { Owner = this };
        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }

    private void WorkspaceTree_SelectedItemChanged(
        object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        _viewModel.SelectNode(e.NewValue as WorkspaceTreeNode);
        UpdateWorkspaceActions();
    }

    private async void WorkspaceTree_Expanded(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is TreeViewItem item &&
            item.DataContext is WorkspaceTreeNode node)
        {
            await node.ExpandAsync();
        }
    }
}
