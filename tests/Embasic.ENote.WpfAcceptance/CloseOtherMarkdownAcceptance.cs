using System.Diagnostics;
using System.IO;
using System.Windows.Automation;
using Embasic.ENote.Core.Printing;
using Embasic.ENote.Storage;

internal static partial class Program
{
    private static void CheckCloseOtherMarkdownTabs(string application)
    {
        var folder = Directory.CreateTempSubdirectory("enote-close-others-ui-");
        const string saveName = "Birinci Taslak.md";
        const string discardName = "İkinci Taslak.md";
        const string activeName = "Etkin Not.md";
        const string saved = "# Kaydedilecek taslak";
        const string discarded = "# Vazgeçilecek taslak";
        const string activeDraft = "# Etkin taslak Çığ";
        string savePath = Create(saveName, "# Birinci kaynak");
        string discardPath = Create(discardName, "# İkinci kaynak");
        string activePath = Create(activeName, "# Etkin kaynak");
        var pages = new DocumentPageSettingsStore();
        pages.Save(activePath, PageLayoutSettings.Default with { Paper = PageLayoutCatalog.Get("A5"), Landscape = true }, null);
        byte[] activeSource = File.ReadAllBytes(activePath);
        byte[] activeLayout = File.ReadAllBytes(activePath + ".enote-layout.json");
        byte[] saveSource = File.ReadAllBytes(savePath);
        byte[] discardSource = File.ReadAllBytes(discardPath);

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
            }, "close other Markdown window");
            var closeOthers = ById(window, "CloseOtherMarkdownButton");
            Require(!closeOthers.Current.IsEnabled, "Close others was enabled with no tabs");

            OpenAndEdit(savePath, "# Birinci kaynak", saved);
            Require(!closeOthers.Current.IsEnabled, "Close others was enabled with only one tab");
            OpenAndEdit(discardPath, "# İkinci kaynak", discarded);
            OpenAndEdit(activePath, "# Etkin kaynak", activeDraft);
            var layoutTab = ByName(window, "Sayfa Düzeni (önizleme)", ControlType.TabItem);
            var notesTab = ById(window, "MarkdownNotesTab");
            Select(layoutTab);
            var orientation = ByName(window, "Sayfa yönünü seç", ControlType.ComboBox);
            Wait(() => SelectedLabel(orientation) == "Yatay" ? "loaded" : null, "saved orientation");
            var dropdown = (ExpandCollapsePattern)orientation.GetCurrentPattern(ExpandCollapsePattern.Pattern);
            dropdown.Expand();
            Select(ByName(orientation, "Dikey", ControlType.ListItem));
            if (dropdown.Current.ExpandCollapseState == ExpandCollapseState.Expanded) dropdown.Collapse();
            Wait(() => SelectedLabel(orientation) == "Dikey" ? "changed" : null, "unsaved orientation");
            Select(notesTab);

            Click(closeOthers);
            Answer(saveName, ["7"], ["No", "Hayır"]);
            var cancelPrompt = Answer(discardName, ["2"], ["Cancel", "İptal"]);
            Wait(() => !IsWindowVisible(cancelPrompt) ? "closed" : null, "cancel prompt closed");
            RequireAllDraftsOpen();
            Require(File.ReadAllBytes(savePath).SequenceEqual(saveSource) &&
                File.ReadAllBytes(discardPath).SequenceEqual(discardSource), "Cancel wrote pending drafts");


            const string foreignWrite = "# Haricî değişiklik";
            File.WriteAllText(savePath, foreignWrite);
            Click(closeOthers);
            Answer(saveName, ["6"], ["Yes", "Evet"]);
            var error = FindDialog(process.Id, "Embasic E-Note", "Kaydetme reddedildi.");
            var errorHandle = new IntPtr(error.Current.NativeWindowHandle);
            Click(DialogButton(error, ["1", "2"], ["OK", "Tamam"]));
            Wait(() => !IsWindowVisible(errorHandle) ? "closed" : null, "save error closed");
            RequireAllDraftsOpen();
            Require(File.ReadAllText(savePath) == foreignWrite &&
                File.ReadAllBytes(discardPath).SequenceEqual(discardSource), "A failed save overwrote an original file");
            File.WriteAllBytes(savePath, saveSource);
            Console.WriteLine("1/1 close other Markdown tabs stops on a real save conflict and retains every open draft checks passed.");

            Click(closeOthers);
            Answer(saveName, ["6"], ["Yes", "Evet"]);
            cancelPrompt = Answer(discardName, ["2"], ["Cancel", "İptal"]);
            Wait(() => !IsWindowVisible(cancelPrompt) ? "closed" : null, "cancel prompt closed after an approved save");
            Require(Tab(saveName) is not null && Tab(discardName + " *") is not null &&
                File.ReadAllText(savePath) == saved && File.ReadAllBytes(discardPath).SequenceEqual(discardSource),
                "A later cancel closed a tab, rolled back an approved save, or wrote an unapproved draft");
            RequireActiveDraft();
            Console.WriteLine("1/1 close other Markdown tabs cancels the batch after a discard or completed save without closing any tabs checks passed.");

            const string finalSaved = "# İkinci onaylı kaydetme";
            Select(ByName(window, saveName, ControlType.TabItem));
            Wait(() => Editor().Current.Value == saved ? "active" : null, "saved note active again");
            Editor().SetValue(finalSaved);
            Select(ByName(window, activeName + " *", ControlType.TabItem));
            RequireActiveDraft();

            Click(closeOthers);
            Answer(saveName, ["6"], ["Yes", "Evet"]);
            Answer(discardName, ["7"], ["No", "Hayır"]);
            Wait(() => Tab(saveName) is null && Tab(discardName + " *") is null &&
                !closeOthers.Current.IsEnabled ? "closed" : null, "only the active note remains");

            Require(File.ReadAllText(savePath) == finalSaved, "The approved draft was not saved before closing");
            Console.WriteLine("1/1 close other Markdown tabs saves the approved note and closes its tab checks passed.");
            Require(File.ReadAllBytes(discardPath).SequenceEqual(discardSource), "Discard overwrote the saved note");
            Console.WriteLine("1/1 close other Markdown tabs discards the chosen draft while keeping original disk bytes checks passed.");

            RequireActiveDraft();
            Select(layoutTab);
            Require(SelectedLabel(ByName(window, "Sayfa yönünü seç", ControlType.ComboBox)) == "Dikey" &&
                SelectedLabel(ByName(window, "Kâğıt boyutu seç", ControlType.ComboBox)).Contains("A5", StringComparison.Ordinal) &&
                File.ReadAllBytes(activePath).SequenceEqual(activeSource) &&
                File.ReadAllBytes(activePath + ".enote-layout.json").SequenceEqual(activeLayout),
                "Closing other tabs changed the active note's layout or disk bytes");
            Console.WriteLine("1/1 close other Markdown tabs keeps the active draft, selection, layout and saved bytes checks passed.");
            Select(notesTab);
            Require(!ById(window, "CloseOtherMarkdownButton").Current.IsEnabled, "Close others stayed enabled with one tab");
            Console.WriteLine("1/1 close other Markdown tabs is disabled when only one note is open checks passed.");

            void OpenAndEdit(string path, string original, string draft)
            {
                OpenSource(window, process.Id, path);
                Wait(() => Editor().Current.Value == original ? "opened" : null, "the expected Markdown note");
                Editor().SetValue(draft);
            }

            IntPtr Answer(string name, string[] ids, string[] labels)
            {
                var prompt = FindDialog(process.Id, "Embasic E-Note", name + " kaydedilmemiş");
                var handle = new IntPtr(prompt.Current.NativeWindowHandle);
                Click(DialogButton(prompt, ids, labels));
                return handle;
            }

            AutomationElement? Tab(string name) => Find(window, AutomationElement.NameProperty, name, ControlType.TabItem);

            ValuePattern Editor() => (ValuePattern)ById(window, "MarkdownSourceText").GetCurrentPattern(ValuePattern.Pattern);

            void RequireAllDraftsOpen()
            {
                Require(Tab(saveName + " *") is not null && Tab(discardName + " *") is not null,
                    "The batch closed another draft before every decision was accepted");
                RequireActiveDraft();
            }

            void RequireActiveDraft()
            {
                var tab = ByName(window, activeName + " *", ControlType.TabItem);
                Require(((SelectionItemPattern)tab.GetCurrentPattern(SelectionItemPattern.Pattern)).Current.IsSelected &&
                    Editor().Current.Value == activeDraft, "The active tab or its draft changed");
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
            folder.Delete(recursive: true);
        }

        string Create(string name, string content)
        {
            string path = Path.Combine(folder.FullName, name);
            File.WriteAllText(path, content);
            return path;
        }

        static string SelectedLabel(AutomationElement combo) =>
            ((SelectionPattern)combo.GetCurrentPattern(SelectionPattern.Pattern)).Current.GetSelection().Single().Current.Name;
    }
}
