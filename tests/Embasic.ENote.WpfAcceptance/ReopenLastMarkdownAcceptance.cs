using System.Diagnostics;
using System.IO;
using System.Windows.Automation;
using Embasic.ENote.Core.Printing;
using Embasic.ENote.Storage;

internal static partial class Program
{
    private static void CheckReopenLastMarkdownTab(string application)
    {
        var folder = Directory.CreateTempSubdirectory("enote-reopen-note-ui-");
        const string targetName = "Çığ ve Ölçü.md";
        const string peerName = "Açık Not.md";
        const string revised = "# Diskte güncellenen not";
        const string discarded = "# Vazgeçilen taslak";
        const string peerDraft = "# Açık notun korunan taslağı";
        const string targetDraft = "# Zaten açık olan notun taslağı";
        string target = Path.Combine(folder.FullName, targetName);
        string peer = Path.Combine(folder.FullName, peerName);
        File.WriteAllText(target, "# Eski disk sürümü");
        File.WriteAllText(peer, "# Açık notun kaynağı");

        using var process = Process.Start(new ProcessStartInfo(Path.GetFullPath(application))
        {
            WorkingDirectory = folder.FullName
        }) ?? throw new IOException("App launch failed");
        try
        {
            var window = Wait(() =>
            {
                process.Refresh();
                return process.MainWindowHandle == IntPtr.Zero ? null : AutomationElement.FromHandle(process.MainWindowHandle);
            }, "reopen Markdown window");
            var reopen = ById(window, "ReopenLastMarkdownButton");
            var close = ByName(window, "Sekmeyi Kapat", ControlType.Button);
            Require(!reopen.Current.IsEnabled, "Reopen was available before any note closed");

            Open(peer, "# Açık notun kaynağı");
            Editor().SetValue(peerDraft);
            Open(target, "# Eski disk sürümü");
            Editor().SetValue(discarded);
            Click(close);
            AnswerClose(["2"], ["Cancel", "İptal"]);
            Require(!reopen.Current.IsEnabled && Editor().Current.Value == discarded,
                "Cancel recorded a closure or discarded the live draft");
            Click(close);
            AnswerClose(["7"], ["No", "Hayır"]);
            Wait(() => Find(window, AutomationElement.NameProperty, targetName + " *", ControlType.TabItem) is null &&
                reopen.Current.IsEnabled ? "closed" : null, "discarded note closed");
            Require(File.ReadAllText(target) == "# Eski disk sürümü", "Closing without saving changed the disk note");
            File.WriteAllText(target, revised);
            var pages = new DocumentPageSettingsStore();
            pages.Save(target, PageLayoutSettings.Default with { Landscape = true }, null);
            Reopen(revised);
            Select(ByName(window, "Sayfa Düzeni (önizleme)", ControlType.TabItem));
            var orientation = ByName(window, "Sayfa yönünü seç", ControlType.ComboBox);
            Require(((SelectionPattern)orientation.GetCurrentPattern(SelectionPattern.Pattern))
                .Current.GetSelection().Single().Current.Name == "Yatay", "Reopen did not read the saved layout");
            Select(ById(window, "MarkdownNotesTab"));
            Console.WriteLine("1/1 reopen Markdown reads the current disk text and layout after discard and ignores canceled closes checks passed.");

            CloseCleanTarget();
            string moved = Path.Combine(folder.FullName, "Taşındı.md");
            File.Move(target, moved);
            ExpectUnavailable();
            Require(File.ReadAllText(moved) == revised && !File.Exists(target) && Editor().Current.Value == peerDraft,
                "A moved path was recreated or another draft changed");
            Console.WriteLine("1/1 reopen Markdown reports a moved file without recreating it or changing the active draft checks passed.");

            File.Delete(moved);
            ExpectUnavailable();
            Require(!File.Exists(target) && Editor().Current.Value == peerDraft,
                "A missing file was recreated or another draft changed");
            File.WriteAllText(target, revised);
            Reopen(revised);
            Console.WriteLine("1/1 reopen Markdown retains a missing path for retry and opens it when restored checks passed.");

            CloseCleanTarget();
            Open(target, revised);
            Editor().SetValue(targetDraft);
            Select(ByName(window, peerName + " *", ControlType.TabItem));
            WaitEditor(peerDraft);
            Reopen(targetDraft);
            Require(Find(window, AutomationElement.NameProperty, targetName, ControlType.TabItem) is null &&
                File.ReadAllText(target) == revised, "Reopen duplicated an already-open note or saved its draft");
            Console.WriteLine("1/1 reopen Markdown selects the existing tab without duplicating or reloading its unsaved buffer checks passed.");

            Select(ByName(window, peerName + " *", ControlType.TabItem));
            WaitEditor(peerDraft);
            Require(File.ReadAllText(peer) == "# Açık notun kaynağı", "Reopen wrote an unrelated draft");
            Console.WriteLine("1/1 reopen Markdown preserves an unrelated open draft and its original disk contents checks passed.");

            void Open(string path, string expected)
            {
                OpenSource(window, process.Id, path);
                WaitEditor(expected);
            }

            void Reopen(string expected)
            {
                Click(reopen);
                WaitEditor(expected);
                Wait(() => !reopen.Current.IsEnabled ? "consumed" : null, "reopen slot consumed");
            }

            void CloseCleanTarget()
            {
                Click(close);
                WaitEditor(peerDraft);
                Require(reopen.Current.IsEnabled, "Closing the clean note did not record the path");
            }

            void ExpectUnavailable()
            {
                Click(reopen);
                Dismiss(FindDialog(process.Id, "Embasic E-Note", "Not açılamadı:"), ["1", "2"], ["OK", "Tamam"]);
                Require(reopen.Current.IsEnabled, "A failed open removed the retryable path");
            }

            void AnswerClose(string[] ids, string[] labels) =>
                Dismiss(FindDialog(process.Id, "Embasic E-Note", targetName + " kaydedilmemiş"), ids, labels);

            void Dismiss(AutomationElement dialog, string[] ids, string[] labels)
            {
                var handle = new IntPtr(dialog.Current.NativeWindowHandle);
                Click(DialogButton(dialog, ids, labels));
                Wait(() => !IsWindowVisible(handle) ? "closed" : null, "dialog closed");
            }

            ValuePattern Editor() => (ValuePattern)ById(window, "MarkdownSourceText").GetCurrentPattern(ValuePattern.Pattern);

            void WaitEditor(string expected) => Wait(() =>
                Editor().Current.Value == expected ? "selected" : null, "expected Markdown buffer");
        }
        catch { if (!process.HasExited) DumpWindows(process.Id); throw; }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(10000);
            }
            folder.Delete(recursive: true);
        }
    }
}
