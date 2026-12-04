using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace Embasic.ENote.App;

/// <summary>Explicit destination for a new Markdown copy; never writes to disk.</summary>
public partial class SaveAsPathDialog : Window
{
    private readonly string _source;
    public string Destination { get; private set; } = "";

    public SaveAsPathDialog(string source)
    {
        _source = source;
        InitializeComponent();
        DestinationInput.Text = Path.Combine(Path.GetDirectoryName(source)!,
            Path.GetFileNameWithoutExtension(source) + "-kopya.md");
    }

    private void Dialog_Loaded(object sender, RoutedEventArgs e)
    {
        DestinationInput.Focus();
        string name = Path.GetFileNameWithoutExtension(DestinationInput.Text);
        int start = DestinationInput.Text.Length - name.Length - 3;
        if (start >= 0) DestinationInput.Select(start, name.Length);
    }

    private void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        string folder = Path.GetDirectoryName(_source)!;
        string name = Path.GetFileNameWithoutExtension(_source) + "-kopya.md";
        try
        {
            string candidate = DestinationInput.Text;
            if (Path.IsPathFullyQualified(candidate))
            {
                string? parent = Path.GetDirectoryName(candidate);
                if (Directory.Exists(parent)) folder = parent!;
                string currentName = Path.GetFileName(candidate);
                if (!string.IsNullOrWhiteSpace(currentName)) name = currentName;
            }
        }
        catch (ArgumentException) { }
        var dialog = new OpenFolderDialog { Title = "Yeni Markdown dosyası için klasör seçin",
            InitialDirectory = Directory.Exists(folder) ? folder : "" };
        if (dialog.ShowDialog(this) != true) return;
        DestinationInput.Text = Path.Combine(dialog.FolderName, name);
        PathError.Text = "";
        DestinationInput.Focus();
    }

    private void Accept_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string path = DestinationInput.Text;
            if (!Path.IsPathFullyQualified(path))
                throw new ArgumentException("Tam bir dosya yolu girin.");
            if (string.IsNullOrWhiteSpace(Path.GetFileName(path)))
                throw new ArgumentException("Bir dosya adı girin.");
            if (string.IsNullOrEmpty(Path.GetExtension(path))) path += ".md";
            if (!Path.GetExtension(path).Equals(".md", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Farklı kaydet yalnız .md biçimini destekler.");
            Destination = Path.GetFullPath(path);
            DialogResult = true;
        }
        catch (Exception error) when (error is ArgumentException or IOException or NotSupportedException)
        {
            PathError.Text = error.Message;
            DestinationInput.Focus();
        }
    }
}
