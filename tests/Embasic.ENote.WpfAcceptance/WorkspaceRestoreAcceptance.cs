using System.Diagnostics;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Windows.Automation;

internal static partial class Program
{
    private static void CheckWorkspaceRestore(string application)
    {
        const string forgetId = "ForgetUnavailableWorkspaceButton";
        var fixture = Directory.CreateTempSubdirectory("enote-restore-ui-");
        var first = fixture.CreateSubdirectory("Çığ ve İğdır").CreateSubdirectory("İç Seçim");
        var second = fixture.CreateSubdirectory("Yeni Çalışma");
        var denied = fixture.CreateSubdirectory("Erişim Yok");
        string note = Path.Combine(first.FullName, "Taslak.md");
        File.WriteAllText(note, "# Diskteki içerik");
        File.WriteAllText(Path.Combine(second.FullName, "Yeni.md"), "# Yeni");
        string settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Embasic", "ENote", "last-workspace.json");
        byte[]? previous = File.Exists(settings) ? File.ReadAllBytes(settings) : null;
        Directory.CreateDirectory(Path.GetDirectoryName(settings)!);
        File.Delete(settings);
        Process? process = null;
        AutomationElement? window = null;
        const string pickerTitle = "Embasic E-Note — Çalışma alanı klasörünü seçin";
        try
        {
            Start();
            Choose(first);
            Require(ReadRemembered() == first.FullName, "The nested workspace was not stored as a single path");
            OpenSource(window!, process!.Id, note);
            var editor = (ValuePattern)ById(window!, "MarkdownSourceText").GetCurrentPattern(ValuePattern.Pattern);
            editor.SetValue("# Bellekte kalan taslak");
            Require(ReadRemembered() == first.FullName, "An edit changed the workspace setting");
            Require(process!.CloseMainWindow(), "The window could not be closed");
            var unsaved = FindDialog(process.Id, "Embasic E-Note", "Taslak.md kaydedilmemiş");
            Click(DialogButton(unsaved, ["7"], ["No", "Hayır"]));
            WaitForStopped();
            Start();
            Status("Son çalışma alanı yeniden açıldı.");
            var root = TreeRow(first.Name);
            ((ExpandCollapsePattern)root.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
            TreeRow("Taslak.md");
            Require(Find(window!, AutomationElement.NameProperty, "Taslak.md", ControlType.TabItem) is null &&
                File.ReadAllText(note) == "# Diskteki içerik" && ReadRemembered() == first.FullName,
                "Restart restored a document tab or wrote its draft");
            Console.WriteLine("1/1 workspace restore reopens a nested Unicode folder and its tree without restoring document tabs or drafts checks passed.");

            byte[] beforeCancel = File.ReadAllBytes(settings);
            OpenPicker();
            var picker = Dialog(process!.Id, pickerTitle);
            Click(DialogButton(picker, ["2"], ["Cancel", "İptal"]));
            WaitClosed(process.Id, pickerTitle);
            Require(File.ReadAllBytes(settings).SequenceEqual(beforeCancel), "Cancel modified the remembered path");
            Restart();
            Status("Son çalışma alanı yeniden açıldı.");
            TreeRow(first.Name);
            Console.WriteLine("1/1 workspace restore keeps the previous path after canceling the native picker checks passed.");

            Stop();
            string oldPath = first.FullName;
            string moved = Path.Combine(first.Parent!.FullName, "Taşındı");
            Directory.Move(oldPath, moved);
            Start();
            Status("Son çalışma alanı bulunamadı.");
            AssertNoWorkspace();
            Require(ReadRemembered() == oldPath && !Directory.Exists(oldPath) && Directory.Exists(moved),
                "Startup recreated or replaced a missing workspace");
            Console.WriteLine("1/1 workspace restore reports a moved folder without recreating it or changing the setting checks passed.");

            Click(ById(window!, forgetId));
            AssertCleared();
            Require(Directory.Exists(moved) && !Directory.Exists(oldPath) &&
                File.ReadAllText(Path.Combine(moved, "Taslak.md")) == "# Diskteki içerik",
                "Forgetting a moved workspace changed the folder or its note");
            Restart();
            AssertBlankStartup();
            Console.WriteLine("1/1 unavailable workspace forget removes the moved path and remains clear after restart checks passed.");

            Choose(second);
            Require(ReadRemembered() == second.FullName, "Reselection did not replace the previous path");
            Restart();
            Status("Son çalışma alanı yeniden açıldı.");
            TreeRow(second.Name);
            Console.WriteLine("1/1 workspace restore remembers a new successful selection and reopens it after restart checks passed.");

            Stop();
            File.WriteAllText(settings, JsonSerializer.Serialize(denied.FullName));
            var acl = denied.GetAccessControl(AccessControlSections.Access);
            using var identity = WindowsIdentity.GetCurrent();
            var rule = new FileSystemAccessRule(identity.User!, FileSystemRights.ListDirectory, AccessControlType.Deny);
            acl.AddAccessRule(rule);
            denied.SetAccessControl(acl);
            try
            {
                bool blocked = false;
                try { _ = denied.EnumerateFileSystemInfos().ToArray(); }
                catch (UnauthorizedAccessException) { blocked = true; }
                Require(blocked, "Windows did not deny listing the remembered folder");
                Start();
                Status("Son çalışma alanına erişilemiyor.");
                AssertNoWorkspace();
                Require(ReadRemembered() == denied.FullName, "Access denial changed the remembered path");
                Click(ById(window!, forgetId));
                AssertCleared();
                Restart();
                AssertBlankStartup();
                Console.WriteLine("1/1 unavailable workspace forget clears a path while Windows ACL still denies opening its folder checks passed.");
                Stop();
                File.WriteAllText(settings, JsonSerializer.Serialize(denied.FullName));
            }
            finally
            {
                var restored = denied.GetAccessControl(AccessControlSections.Access);
                restored.RemoveAccessRuleSpecific(rule);
                denied.SetAccessControl(restored);
            }
            Start();
            Status("Son çalışma alanı yeniden açıldı.");
            TreeRow(denied.Name);
            Console.WriteLine("1/1 workspace restore reports real Windows ACL denial and reopens after permissions return checks passed.");

            foreach (string invalid in new[] { "{", JsonSerializer.Serialize("göreli/yol") })
            {
                Stop();
                File.WriteAllText(settings, invalid);
                Start();
                Status("Son çalışma alanı ayarı geçersiz.");
                AssertNoWorkspace();
                Require(File.ReadAllText(settings) == invalid, "Invalid settings were overwritten without a selection");
            }
            Choose(second);
            AssertForgetHidden();
            Restart();
            Status("Son çalışma alanı yeniden açıldı.");
            TreeRow(second.Name);
            Require(ReadRemembered() == second.FullName, "Valid reselection failed to replace invalid settings");
            AssertForgetHidden();
            Console.WriteLine("1/1 workspace restore rejects malformed JSON and a relative path and recovers on reselection checks passed.");
            Console.WriteLine("1/1 unavailable workspace forget is hidden after a valid replacement opens and restores checks passed.");

            string secondNote = Path.Combine(second.FullName, "Yeni.md");
            OpenSource(window!, process!.Id, secondNote);
            var openEditor = (ValuePattern)ById(window!, "MarkdownSourceText").GetCurrentPattern(ValuePattern.Pattern);
            openEditor.SetValue("# Açık ve kaydedilmemiş");
            using (File.Open(settings, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Click(ById(window!, "CloseWorkspaceButton"));
                Status("Çalışma alanı kapatılamadı.");
                TreeRow(second.Name);
                Require(ReadRemembered() == second.FullName, "A failed close changed the remembered folder");
            }
            Console.WriteLine("1/1 workspace close leaves the active tree and setting intact when Windows denies deletion checks passed.");

            Click(ById(window!, "CloseWorkspaceButton"));
            Status("Çalışma alanı kapatıldı.");
            AssertNoWorkspace();
            Require(!ById(window!, "CloseWorkspaceButton").Current.IsEnabled &&
                Find(ById(window!, "WorkspaceTree"), AutomationElement.NameProperty, second.Name, ControlType.Text) is null &&
                !File.Exists(settings), "Close retained the previous root or its setting");
            Require(openEditor.Current.Value == "# Açık ve kaydedilmemiş" && File.ReadAllText(secondNote) == "# Yeni",
                "Close dropped the open draft or changed the note on disk");
            Console.WriteLine("1/1 workspace close clears the tree and setting while preserving an open unsaved draft checks passed.");

            Require(process.CloseMainWindow(), "The window could not be closed after closing the workspace");
            var discard = FindDialog(process.Id, "Embasic E-Note", "Yeni.md kaydedilmemiş");
            Click(DialogButton(discard, ["7"], ["No", "Hayır"]));
            WaitForStopped();
            Start();
            AssertNoWorkspace();
            Require(Find(ById(window!, "WorkspaceTree"), AutomationElement.NameProperty, second.Name, ControlType.Text) is null &&
                !File.Exists(settings), "Restart brought back the closed workspace");
            Choose(second);
            Restart();
            Status("Son çalışma alanı yeniden açıldı.");
            TreeRow(second.Name);
            Console.WriteLine("1/1 workspace close prevents restart restoration until a folder is selected again checks passed.");

            Stop();
            File.WriteAllText(settings, "{");
            Start();
            Status("Son çalışma alanı ayarı geçersiz.");
            OpenSource(window!, process!.Id, secondNote);
            var recoveryEditor = (ValuePattern)ById(window!, "MarkdownSourceText")
                .GetCurrentPattern(ValuePattern.Pattern);
            recoveryEditor.SetValue("# Kurtarma sırasında açık taslak");
            using (File.Open(settings, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Click(ById(window!, forgetId));
                Status("Son çalışma alanı kaydı silinemedi.");
                Require(ById(window!, forgetId).Current.IsEnabled && File.ReadAllText(settings) == "{",
                    "A blocked delete changed the setting or disabled retry");
                Require(recoveryEditor.Current.Value == "# Kurtarma sırasında açık taslak",
                    "A blocked delete changed the open draft");
            }
            Console.WriteLine("1/1 unavailable workspace forget reports a Windows deletion denial and allows retry checks passed.");

            Click(ById(window!, forgetId));
            AssertCleared();
            Require(recoveryEditor.Current.Value == "# Kurtarma sırasında açık taslak" &&
                File.ReadAllText(secondNote) == "# Yeni", "Successful recovery changed the draft or original note");

            Require(process.CloseMainWindow(), "The window could not be closed after clearing bad settings");
            var recoveryDiscard = FindDialog(process.Id, "Embasic E-Note", "Yeni.md kaydedilmemiş");
            Click(DialogButton(recoveryDiscard, ["7"], ["No", "Hayır"]));
            WaitForStopped();
            Start();
            AssertBlankStartup();
            Require(File.ReadAllText(secondNote) == "# Yeni", "Restart changed the original note");
            Console.WriteLine("1/1 unavailable workspace forget removes malformed settings without changing the open draft or original note checks passed.");
        }
        catch
        {
            if (process is { HasExited: false }) DumpWindows(process.Id);
            throw;
        }
        finally
        {
            if (process is not null)
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    process.WaitForExit(10000);
                }
                process.Dispose();
            }
            if (previous is null) File.Delete(settings);
            else File.WriteAllBytes(settings, previous);
            fixture.Delete(recursive: true);
        }

        void Start()
        {
            var instance = Process.Start(new ProcessStartInfo(Path.GetFullPath(application))
            {
                WorkingDirectory = fixture.FullName
            }) ?? throw new IOException("App launch failed");
            process = instance;
            window = Wait(() =>
            {
                instance.Refresh();
                return instance.MainWindowHandle == IntPtr.Zero ? null : AutomationElement.FromHandle(instance.MainWindowHandle);
            }, "workspace restart window");
        }

        void WaitForStopped()
        {
            Require(process!.WaitForExit(10000) && process.ExitCode == 0, "App did not exit normally");
            process.Dispose();
            process = null;
            window = null;
        }

        void Stop()
        {
            Require(process!.CloseMainWindow(), "The window could not be closed");
            WaitForStopped();
        }

        void Restart()
        {
            Stop();
            Start();
        }

        void OpenPicker() => Click(ById(window!, "ChooseWorkspaceButton"));

        void Choose(DirectoryInfo path)
        {
            OpenPicker();
            var picker = Dialog(process!.Id, pickerTitle);
            var field = Wait(() => Find(picker, AutomationElement.AutomationIdProperty, "1152", ControlType.Edit)
                ?? Find(picker, AutomationElement.AutomationIdProperty, "1148", ControlType.Edit)
                ?? Find(picker, AutomationElement.AutomationIdProperty, "1001", ControlType.Edit)
                ?? Find(picker, AutomationElement.NameProperty, "Folder:", ControlType.Edit), "workspace path");
            ((ValuePattern)field.GetCurrentPattern(ValuePattern.Pattern)).SetValue(path.FullName);
            Click(DialogButton(picker, ["1"], ["Select Folder", "Select folder", "Klasör Seç", "Klasörü Seç"]));
            WaitClosed(process.Id, pickerTitle);
            Status("Çalışma alanı açıldı.");
            TreeRow(path.Name);
        }

        void Status(string prefix) => Wait(() =>
            ById(window!, "WorkspaceStatus").Current.Name.StartsWith(prefix, StringComparison.Ordinal)
                ? "reported" : null, "workspace status " + prefix);

        void AssertForgetHidden() => Wait(() =>
        {
            var action = Find(window!, AutomationElement.AutomationIdProperty, forgetId);
            return action is null || action.Current.IsOffscreen ? "hidden" : null;
        }, "recovery action is hidden");

        void AssertCleared()
        {
            Status("Son çalışma alanı kaydı silindi.");
            AssertNoWorkspace();
            AssertForgetHidden();
            Require(!File.Exists(settings), "The failed workspace setting was not removed");
        }

        void AssertBlankStartup()
        {
            Status("Klasör seçerek başlayın");
            AssertNoWorkspace();
            AssertForgetHidden();
            Require(!File.Exists(settings), "Restart recreated the failed workspace setting");
        }

        void AssertNoWorkspace()
        {
            Require(ById(window!, "ChooseWorkspaceButton").Current.IsEnabled &&
                !ById(window!, "UndoTrashButton").Current.IsEnabled, "Workspace commands show an active root");
        }

        AutomationElement TreeRow(string name)
        {
            var text = ByName(ById(window!, "WorkspaceTree"), name, ControlType.Text);
            AutomationElement? item = text;
            while (item is not null && item.Current.ControlType != ControlType.TreeItem)
                item = TreeWalker.ControlViewWalker.GetParent(item);
            return item ?? throw new IOException("Tree item missing: " + name);
        }

        string? ReadRemembered() => JsonSerializer.Deserialize<string>(File.ReadAllBytes(settings));
    }
}
