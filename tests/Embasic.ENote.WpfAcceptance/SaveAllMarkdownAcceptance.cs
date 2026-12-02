using System.Diagnostics;
using System.IO;
using System.Windows.Automation;
using Embasic.ENote.Storage;

internal static partial class Program
{
    private static void CheckSaveAllMarkdownTabs(string application)
    {
        var folder = Directory.CreateTempSubdirectory("enote-save-all-ui-");
        const string firstName = "Birinci Çığ.md";
        const string layoutName = "Sayfa Düzeni.md";
        const string activeName = "Etkin Not.md";
        const string firstDraft = "# İlk kaydedilen taslak";
        const string activeDraft = "# Etkin taslak";
        const string conflictDraft = "# Korunan taslak";
        const string laterDraft = "# Çakışmadan sonra kaydedilen not";
        const string external = "# Haricî disk değişikliği";
        string first = Write(firstName, "# Birinci kaynak");
        string layout = Write(layoutName, "# Yalnız düzen");
        string active = Write(activeName, "# Etkin kaynak");
        byte[] layoutSource = File.ReadAllBytes(layout);
        var pages = new DocumentPageSettingsStore();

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
            }, "save all Markdown window");
            var saveAll = ById(window, "SaveAllMarkdownButton");
            Require(!saveAll.Current.IsEnabled, "Save all was enabled with no open notes");

            Open(first, "# Birinci kaynak");
            Require(!saveAll.Current.IsEnabled, "Save all was enabled with only a clean note");
            Editor().SetValue(firstDraft);

            Open(layout, "# Yalnız düzen");
            SetLandscape();
            Open(active, "# Etkin kaynak");
            Editor().SetValue(activeDraft);

            Click(saveAll);
            WaitStatus("Toplu kayıt: 3 not kaydedildi, 0 not tam kaydedilemedi.");
            Require(File.ReadAllText(first) == firstDraft && File.ReadAllText(active) == activeDraft,
                "The batch failed to save active and inactive text");
            RequireActive(activeName, activeDraft);
            Console.WriteLine("1/1 save all Markdown tabs saves dirty text across open tabs, reports success and keeps the active note checks passed.");

            Require(File.ReadAllBytes(layout).SequenceEqual(layoutSource) && pages.Read(layout).Settings.Landscape,
                "The layout-only save failed or rewrote the Markdown bytes");
            Require(!saveAll.Current.IsEnabled, "Save all stayed enabled after every tab was saved");
            Console.WriteLine("1/1 save all Markdown tabs saves a layout-only change without changing Markdown bytes and disables when clean checks passed.");

            Select(ByName(window, firstName, ControlType.TabItem));
            Wait(() => Editor().Current.Value == firstDraft ? "selected" : null, "first note selected");
            Editor().SetValue(conflictDraft);
            SetLandscape();
            Select(ByName(window, activeName, ControlType.TabItem));
            Wait(() => Editor().Current.Value == activeDraft ? "selected" : null, "active note selected");
            Editor().SetValue(laterDraft);
            byte[] lastSavedFirst = File.ReadAllBytes(first);
            File.WriteAllText(first, external);

            Click(saveAll);
            var warning = FindDialog(process.Id, "Toplu kayıt sonucu", "Toplu kayıt: 1 not kaydedildi, 1 not tam kaydedilemedi.");
            Require(warning.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text))
                .Cast<AutomationElement>().Any(item => item.Current.Name.Contains(first, StringComparison.Ordinal)),
                "The batch warning did not identify the failed note");
            var warningHandle = new IntPtr(warning.Current.NativeWindowHandle);
            Click(DialogButton(warning, ["1"], ["OK", "Tamam"]));
            Wait(() => !IsWindowVisible(warningHandle) ? "dismissed" : null, "batch warning dismissed");
            WaitStatus("Toplu kayıt: 1 not kaydedildi, 1 not tam kaydedilemedi.");
            Require(File.ReadAllText(first) == external && File.ReadAllText(active) == laterDraft,
                "A conflict overwrote the newer file or stopped the remaining saves");
            RequireActive(activeName, laterDraft);
            Console.WriteLine("1/1 save all Markdown tabs reports a real external conflict and continues with later eligible tabs checks passed.");

            Select(ByName(window, firstName + " *", ControlType.TabItem));
            Wait(() => Editor().Current.Value == conflictDraft ? "retained" : null, "conflicting draft retained");
            Select(ByName(window, "Sayfa Düzeni (önizleme)", ControlType.TabItem));
            Require(SelectedOrientation() == "Yatay" && !pages.Read(first).Settings.Landscape,
                "A failed save changed the in-memory layout or wrote its sidecar");
            Select(ById(window, "MarkdownNotesTab"));
            Require(Editor().Current.Value == conflictDraft && saveAll.Current.IsEnabled,
                "The unsaved draft or retry action was lost");
            Console.WriteLine("1/1 save all Markdown tabs retains the unsaved text and layout of the failed tab checks passed.");

            File.WriteAllBytes(first, lastSavedFirst);
            Click(saveAll);
            WaitStatus("Toplu kayıt: 1 not kaydedildi, 0 not tam kaydedilemedi.");
            Require(File.ReadAllText(first) == conflictDraft && pages.Read(first).Settings.Landscape &&
                !saveAll.Current.IsEnabled, "Retry did not save the preserved draft and orientation");
            RequireActive(firstName, conflictDraft);
            Console.WriteLine("1/1 save all Markdown tabs retries the remaining note after its disk conflict is resolved checks passed.");

            string SelectedOrientation()
            {
                var combo = ByName(window, "Sayfa yönünü seç", ControlType.ComboBox);
                return ((SelectionPattern)combo.GetCurrentPattern(SelectionPattern.Pattern)).Current.GetSelection().Single().Current.Name;
            }

            void SetLandscape()
            {
                Select(ByName(window, "Sayfa Düzeni (önizleme)", ControlType.TabItem));
                var combo = ByName(window, "Sayfa yönünü seç", ControlType.ComboBox);
                var dropdown = (ExpandCollapsePattern)combo.GetCurrentPattern(ExpandCollapsePattern.Pattern);
                dropdown.Expand();
                Select(ByName(combo, "Yatay", ControlType.ListItem));
                if (dropdown.Current.ExpandCollapseState == ExpandCollapseState.Expanded) dropdown.Collapse();
                Wait(() => SelectedOrientation() == "Yatay" ? "changed" : null, "changed page orientation");
                Select(ById(window, "MarkdownNotesTab"));
            }

            void Open(string path, string expected)
            {
                OpenSource(window, process.Id, path);
                Wait(() => Editor().Current.Value == expected ? "opened" : null, "expected Markdown tab");
            }

            void WaitStatus(string expected) => Wait(() =>
                ById(window, "MarkdownStatusText").Current.Name == expected ? "reported" : null, "status " + expected);

            void RequireActive(string name, string expected)
            {
                var tab = ByName(window, name, ControlType.TabItem);
                Require(((SelectionItemPattern)tab.GetCurrentPattern(SelectionItemPattern.Pattern)).Current.IsSelected &&
                    Editor().Current.Value == expected, "Active note or text changed");
            }

            ValuePattern Editor() => (ValuePattern)ById(window, "MarkdownSourceText").GetCurrentPattern(ValuePattern.Pattern);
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

        string Write(string name, string content)
        {
            string path = Path.Combine(folder.FullName, name);
            File.WriteAllText(path, content);
            return path;
        }
    }
}
