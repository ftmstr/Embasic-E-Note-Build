using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using Embasic.ENote.Core.Printing;
using Embasic.ENote.Storage;

internal static partial class Program
{
    private static void CheckMarkdownPathClipboard(string application)
    {
        var fixture = Directory.CreateTempSubdirectory("enote-note-path-ui-");
        var folder = fixture.CreateSubdirectory("İç Çığ ve Ölçü");
        const string firstName = "Özet Not.md";
        const string secondName = "İkinci Not.md";
        const string original = "# Diskteki not";
        const string draft = "# Açık taslak İğdır";
        string first = Path.Combine(folder.FullName, firstName);
        string second = Path.Combine(fixture.FullName, secondName);
        File.WriteAllText(first, original);
        File.WriteAllText(second, "# İkinci");
        var pages = new DocumentPageSettingsStore();
        var savedLayout = PageLayoutSettings.Default with { Paper = PageLayoutCatalog.Get("A5"), Landscape = true };
        pages.Save(first, savedLayout, null);
        byte[] originalBytes = File.ReadAllBytes(first);
        byte[] layoutBytes = File.ReadAllBytes(first + ".enote-layout.json");

        using var process = Process.Start(new ProcessStartInfo(Path.GetFullPath(application))
        {
            WorkingDirectory = fixture.FullName
        }) ?? throw new IOException("App launch failed");
        try
        {
            var window = Wait(() =>
            {
                process.Refresh();
                return process.MainWindowHandle == IntPtr.Zero ? null : AutomationElement.FromHandle(process.MainWindowHandle);
            }, "clipboard acceptance window");
            var copy = ById(window, "CopyMarkdownPathButton");
            const string sentinel = "TUR68 synthetic untouched clipboard";
            RunSta(() => Clipboard.SetText(sentinel, TextDataFormat.UnicodeText));
            Require(!copy.Current.IsEnabled && ReadClipboard() == sentinel,
                "Copy without an active note was enabled or changed the clipboard");
            Console.WriteLine("1/1 Markdown path clipboard is unavailable before a note opens and preserves the previous clipboard checks passed.");

            OpenSource(window, process.Id, first);
            Wait(() => Editor().Current.Value == original ? "opened" : null, "first Markdown note");
            CopyPath(first);
            Console.WriteLine("1/1 Markdown path clipboard contains the exact absolute Unicode and space path checks passed.");

            var layoutTab = ByName(window, "Sayfa Düzeni (önizleme)", ControlType.TabItem);
            var notesTab = ById(window, "MarkdownNotesTab");
            Select(layoutTab);
            var orientation = ByName(window, "Sayfa yönünü seç", ControlType.ComboBox);
            Wait(() => SelectedLabel(orientation) == "Yatay" ? "loaded" : null, "saved landscape layout");
            var paper = ByName(window, "Kâğıt boyutu seç", ControlType.ComboBox);
            Require(SelectedLabel(paper).Contains("A5", StringComparison.Ordinal), "A5 layout was not loaded");
            var dropdown = (ExpandCollapsePattern)orientation.GetCurrentPattern(ExpandCollapsePattern.Pattern);
            dropdown.Expand();
            Select(ByName(orientation, "Dikey", ControlType.ListItem));
            if (dropdown.Current.ExpandCollapseState == ExpandCollapseState.Expanded) dropdown.Collapse();
            Wait(() => SelectedLabel(orientation) == "Dikey" ? "changed" : null, "unsaved orientation");
            Select(notesTab);
            Editor().SetValue(draft);

            OpenSource(window, process.Id, second);
            Wait(() => Editor().Current.Value == "# İkinci" ? "opened" : null, "second Markdown note");
            CopyPath(second);
            Select(ByName(window, firstName + " *", ControlType.TabItem));
            Wait(() => Editor().Current.Value == draft ? "active" : null, "return to the first draft");
            CopyPath(first);
            Console.WriteLine("1/1 Markdown path clipboard tracks the active tab in both directions checks passed.");

            Require(Editor().Current.Value == draft, "Copying the path changed the open text");
            Select(layoutTab);
            Require(SelectedLabel(ByName(window, "Sayfa yönünü seç", ControlType.ComboBox)) == "Dikey" &&
                SelectedLabel(ByName(window, "Kâğıt boyutu seç", ControlType.ComboBox)).Contains("A5", StringComparison.Ordinal) &&
                File.ReadAllBytes(first).SequenceEqual(originalBytes) &&
                File.ReadAllBytes(first + ".enote-layout.json").SequenceEqual(layoutBytes),
                "Copying a path changed the draft, the in-memory page layout, or saved bytes");
            Console.WriteLine("1/1 Markdown path clipboard preserves unsaved text and page layout and both saved files checks passed.");

            Select(notesTab);
            var close = ByName(window, "Sekmeyi Kapat", ControlType.Button);
            Click(close);
            var discard = FindDialog(process.Id, "Embasic E-Note", firstName + " kaydedilmemiş");
            Click(DialogButton(discard, ["7"], ["No", "Hayır"]));
            Wait(() => Editor().Current.Value == "# İkinci" ? "remaining" : null, "remaining clean note");
            Click(close);
            Wait(() => !copy.Current.IsEnabled ? "disabled" : null, "copy after last note closes");
            Require(ReadClipboard() == first, "Closing the last active note changed the clipboard");

            ValuePattern Editor() => (ValuePattern)ById(window, "MarkdownSourceText").GetCurrentPattern(ValuePattern.Pattern);

            void CopyPath(string path)
            {
                Wait(() => copy.Current.IsEnabled ? "enabled" : null, "copy path enabled");
                Click(copy);
                Wait(() =>
                {
                    try
                    {
                        return ReadClipboard() == path &&
                            ById(window, "MarkdownStatusText").Current.Name == "Notun tam yolu panoya kopyalandı."
                            ? "copied" : null;
                    }
                    catch (ExternalException) { return null; }
                }, "Unicode clipboard with the current note path and confirmation");
            }
        }
        catch { if (!process.HasExited) DumpWindows(process.Id); throw; }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(10000);
            }
            fixture.Delete(recursive: true);
        }

        static string SelectedLabel(AutomationElement combo) =>
            ((SelectionPattern)combo.GetCurrentPattern(SelectionPattern.Pattern)).Current.GetSelection().Single().Current.Name;

        static string ReadClipboard()
        {
            string text = string.Empty;
            RunSta(() => text = Clipboard.GetText(TextDataFormat.UnicodeText));
            return text;
        }
    }
}
