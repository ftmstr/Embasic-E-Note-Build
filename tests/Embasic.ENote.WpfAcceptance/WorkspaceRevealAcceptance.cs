using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Windows.Automation;

internal static partial class Program
{
    private static void CheckWorkspaceReveal(string application)
    {
        var fixture = Directory.CreateTempSubdirectory("enote-reveal-ui-");
        var root = fixture.CreateSubdirectory("Çalışma");
        var branch = root.CreateSubdirectory("Türkçe").CreateSubdirectory("İç Çığ");
        var duplicateBranch = root.CreateSubdirectory("Başka");
        var restricted = root.CreateSubdirectory("Erişim");
        var outside = fixture.CreateSubdirectory("Çalışma-Dış");
        for (int i = 0; i < 96; i++) root.CreateSubdirectory($"A-{i:D2}");
        const string name = "Özet.md";
        const string draft = "# Kaydedilmemiş çığ ve İğdır";
        string target = Write(branch, name, "# Doğru not");
        string duplicate = Write(duplicateBranch, name, "# Diğer not");
        string external = Write(outside, name, "# Dış not");
        string locked = Write(restricted, "Kısıtlı.md", "# İzin notu");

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
            }, "workspace reveal window");

            Click(ById(window, "ChooseWorkspaceButton"));
            const string title = "Embasic E-Note — Çalışma alanı klasörünü seçin";
            var chooser = Dialog(process.Id, title);
            var field = Wait(() => Find(chooser, AutomationElement.AutomationIdProperty, "1152", ControlType.Edit)
                ?? Find(chooser, AutomationElement.AutomationIdProperty, "1148", ControlType.Edit)
                ?? Find(chooser, AutomationElement.AutomationIdProperty, "1001", ControlType.Edit)
                ?? Find(chooser, AutomationElement.NameProperty, "Folder:", ControlType.Edit), "workspace path");
            ((ValuePattern)field.GetCurrentPattern(ValuePattern.Pattern)).SetValue(root.FullName);
            Click(DialogButton(chooser, ["1"], ["Select Folder", "Select folder", "Klasör Seç", "Klasörü Seç"]));
            WaitClosed(process.Id, title);
            Require(!ById(window, "RevealExplorerNoteButton").Current.IsEnabled, "Explorer was available without an open note");
            if (GetShellWindow() == IntPtr.Zero)
            {
                using var launch = Process.Start(Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
                Wait(() => GetShellWindow() != IntPtr.Zero ? "ready" : null, "interactive Explorer shell");
            }
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", throwOnError: true)!)
                ?? throw new IOException("Windows Shell Automation is unavailable");

            Open(duplicate, "# Diğer not");
            Open(target, "# Doğru not");
            Editor().SetValue(draft);
            Reveal(@"Not ağaçta seçildi: Türkçe\İç Çığ\Özet.md");
            AssertSelection(branch.Name);
            AssertEditor(draft);
            Require(File.ReadAllText(target) == "# Doğru not", "Locating draft wrote to disk");
            Console.WriteLine("1/1 workspace reveal opens nested Unicode branches and selects a virtualized note without losing the draft checks passed.");

            ShowInExplorer(target);
            AssertSelection(branch.Name);
            AssertEditor(draft);
            Require(File.ReadAllText(target) == "# Doğru not", "Explorer selection wrote the active draft to disk");
            Console.WriteLine("1/1 Explorer reveal selects the saved Unicode and space path and preserves the active draft and workspace selection checks passed.");

            SelectTab(name);
            AssertEditor("# Diğer not");
            Reveal(@"Not ağaçta seçildi: Başka\Özet.md");
            AssertSelection(duplicateBranch.Name);
            SelectTab(name + " *");
            AssertEditor(draft);
            Console.WriteLine("1/1 workspace reveal selects the correct open duplicate by path and leaves both editor buffers intact checks passed.");

            Open(external, "# Dış not");
            Reveal("Açık not seçili çalışma alanının dışında.");
            AssertSelection(duplicateBranch.Name);
            AssertEditor("# Dış not");
            Console.WriteLine("1/1 workspace reveal rejects an outside note in a similarly named sibling folder checks passed.");

            ShowInExplorer(external);
            AssertEditor("# Dış not");
            AssertSelection(duplicateBranch.Name);
            Console.WriteLine("1/1 Explorer reveal selects the explicitly opened outside Markdown without changing the workspace tree checks passed.");

            SelectTab(name + " *");
            string renamed = Path.Combine(branch.FullName, "Yeniden.md");
            File.Move(target, renamed);
            Reveal("Açık not çalışma alanındaki bu konumda bulunamadı.");
            AssertSelection(duplicateBranch.Name);
            AssertEditor(draft);
            Require(File.ReadAllText(renamed) == "# Doğru not" && !File.Exists(target), "Locating a renamed note changed disk");
            ExplorerUnavailable();
            Require(File.ReadAllText(renamed) == "# Doğru not" && !File.Exists(target),
                "Explorer changed the renamed note or recreated its old path");
            Console.WriteLine("1/1 Explorer reveal reports a moved Markdown path and preserves the draft and moved note checks passed.");

            File.Move(renamed, target);
            ShowInExplorer(target);
            File.Delete(target);
            ExplorerUnavailable();
            Require(!File.Exists(target), "Explorer recreated the deleted source");
            Console.WriteLine("1/1 Explorer reveal reports a deleted Markdown path and preserves the draft without opening its folder checks passed.");
            Reveal("Açık not çalışma alanındaki bu konumda bulunamadı.");
            AssertSelection(duplicateBranch.Name);
            AssertEditor(draft);
            Require(!File.Exists(target), "Locating a deleted note recreated the source");
            Console.WriteLine("1/1 workspace reveal refuses externally renamed and deleted paths and preserves the existing draft checks passed.");

            Open(locked, "# İzin notu");
            Reveal(@"Not ağaçta seçildi: Erişim\Kısıtlı.md");
            AssertSelection(restricted.Name, "Kısıtlı.md");
            var acl = restricted.GetAccessControl(AccessControlSections.Access);
            using var identity = WindowsIdentity.GetCurrent();
            var deny = new FileSystemAccessRule(identity.User!, FileSystemRights.ListDirectory, AccessControlType.Deny);
            acl.AddAccessRule(deny);
            restricted.SetAccessControl(acl);
            try
            {
                bool denied = false;
                try { _ = Directory.EnumerateFileSystemEntries(restricted.FullName).ToArray(); }
                catch (UnauthorizedAccessException) { denied = true; }
                Require(denied, "Windows must deny the directory enumeration");
                Reveal("Klasör okunamadı (Erişim):");
                AssertEditor("# İzin notu");
                Require(File.ReadAllText(locked) == "# İzin notu", "Access denial changed the note");
            }
            finally
            {
                var restored = restricted.GetAccessControl(AccessControlSections.Access);
                restored.RemoveAccessRuleSpecific(deny);
                restricted.SetAccessControl(restored);
            }
            Reveal(@"Not ağaçta seçildi: Erişim\Kısıtlı.md");
            AssertSelection(restricted.Name, "Kısıtlı.md");
            Console.WriteLine("1/1 workspace reveal reports a real Windows ACL denial for a cached branch and succeeds when access returns checks passed.");

            void Open(string path, string contents)
            {
                OpenSource(window, process.Id, path);
                Wait(() => Editor().Current.Value == contents ? "opened" : null, "active source " + path);
            }

            ValuePattern Editor() => (ValuePattern)ById(window, "MarkdownSourceText").GetCurrentPattern(ValuePattern.Pattern);

            void AssertEditor(string expected) => Require(Editor().Current.Value == expected, "The active tab or its buffer changed");

            void SelectTab(string label) => Select(ByName(window, label, ControlType.TabItem));

            void Reveal(string status)
            {
                var button = ById(window, "RevealWorkspaceNoteButton");
                Wait(() => button.Current.IsEnabled ? "ready" : null, "reveal button enabled");
                Click(button);
                Wait(() => ById(window, "MarkdownStatusText").Current.Name.StartsWith(status, StringComparison.Ordinal) &&
                    button.Current.IsEnabled ? "reported" : null, "reveal status " + status);
            }

            void ShowInExplorer(string path)
            {
                ExplorerAction("Not Dosya Gezgini’nde seçildi:");
                string folder = Path.GetDirectoryName(path)!;
                object browser;
                try
                {
                    browser = Wait(() =>
                    {
                        dynamic? candidate = FindExplorerFolder(folder);
                        if (candidate is null) return null;
                        try
                        {
                            dynamic selected = candidate.Document.SelectedItems();
                            return selected.Count == 1 &&
                                string.Equals((string)selected.Item(0).Path, path, StringComparison.OrdinalIgnoreCase)
                                ? (object)candidate : null;
                        }
                        catch (COMException) { return null; }
                    }, "real Explorer selection for " + path);
                }
                catch (TimeoutException)
                {
                    DescribeExplorerWindows();
                    throw;
                }

                ((dynamic)browser).Quit();
                Wait(() => FindExplorerFolder(folder) is null ? "closed" : null, "fixture Explorer window closed");
            }

            void ExplorerUnavailable()
            {
                ExplorerAction("Not diskteki bu konumda bulunamadı.");
                AssertEditor(draft);
                Require(FindExplorerFolder(branch.FullName) is null, "Explorer opened on a stale note path");
            }

            void ExplorerAction(string status)
            {
                var button = ById(window, "RevealExplorerNoteButton");
                Wait(() => button.Current.IsEnabled ? "ready" : null, "Explorer button enabled");
                Click(button);
                Wait(() => ById(window, "MarkdownStatusText").Current.Name.StartsWith(status, StringComparison.Ordinal) &&
                    button.Current.IsEnabled ? "reported" : null, "Explorer status " + status);
            }

            object? FindExplorerFolder(string folder)
            {
                dynamic windows = shell.Windows();
                int count = windows.Count;
                for (int i = 0; i < count; i++)
                {
                    dynamic? browser = windows.Item(i);
                    if (browser is null) continue;
                    try
                    {
                        string browserFolder = browser.Document.Folder.Self.Path;
                        if (string.Equals(browserFolder, folder, StringComparison.OrdinalIgnoreCase))
                            return browser;
                    }
                    catch (COMException) { }
                }

                return null;
            }

            void DescribeExplorerWindows()
            {
                dynamic windows = shell.Windows();
                int count = windows.Count;
                Console.WriteLine($"Explorer diagnostics: shell={GetShellWindow()}, registered windows={count}");
                for (int i = 0; i < count; i++)
                {
                    dynamic? browser = windows.Item(i);
                    if (browser is null) continue;
                    try
                    {
                        string browserFolder = browser.Document.Folder.Self.Path;
                        dynamic selected = browser.Document.SelectedItems();
                        Console.WriteLine($"Explorer folder {browserFolder}; selected items {selected.Count}");
                        for (int j = 0; j < (int)selected.Count; j++)
                            Console.WriteLine($"Explorer selection {(string)selected.Item(j).Path}");
                    }
                    catch (COMException error) { Console.WriteLine($"Explorer automation HRESULT: {error.HResult:X8}"); }
                }
            }

            void AssertSelection(string parentLabel, string noteLabel = name)
            {
                var tree = ById(window, "WorkspaceTree");
                var selection = (SelectionPattern)tree.GetCurrentPattern(SelectionPattern.Pattern);
                var selectedRow = selection.Current.GetSelection().Single();
                Require(Find(selectedRow, AutomationElement.NameProperty, noteLabel, ControlType.Text) is not null,
                    "The selected row was not the expected note");
                var parent = TreeWalker.ControlViewWalker.GetParent(selectedRow);
                while (parent is not null && parent.Current.ControlType != ControlType.TreeItem)
                    parent = TreeWalker.ControlViewWalker.GetParent(parent);
                Require(parent is not null && Find(parent, AutomationElement.NameProperty, parentLabel, ControlType.Text) is not null,
                    "The note was selected in the wrong folder");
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

        static string Write(DirectoryInfo directory, string fileName, string text)
        {
            string path = Path.Combine(directory.FullName, fileName);
            File.WriteAllText(path, text);
            return path;
        }
    }
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetShellWindow();
}
