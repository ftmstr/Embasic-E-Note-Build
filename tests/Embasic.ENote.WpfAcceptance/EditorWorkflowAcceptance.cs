using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Documents;
using System.Xml.Linq;
using Embasic.ENote.Core.Printing;
using Embasic.ENote.Storage;
using Embasic.ENote.Storage.Documents;

internal static partial class Program
{
    private static void CheckEditorWorkflow(string application)
    {
        var folder=Directory.CreateTempSubdirectory("enote-daily-editor-");string source=Path.Combine(folder.FullName,"note.md"),target=Path.Combine(folder.FullName,"note-kopya.docx");
        const string original="Kaydedilmiş kaynak";const string edited="# Günlük Not\n\nÇığ not not 😀";
        File.WriteAllText(source,original,new System.Text.UTF8Encoding(true));File.WriteAllText(source+".enote-layout.json","{\"Version\":1,\"PaperId\":\"A4\",\"WidthMm\":210,\"HeightMm\":297,\"Landscape\":false,\"ZoomPercent\":100}");
        byte[] oldLayout=File.ReadAllBytes(source+".enote-layout.json");
        using var process=Process.Start(new ProcessStartInfo(Path.GetFullPath(application)){WorkingDirectory=folder.FullName})??throw new Exception("App did not start");
        try
        {
            var window=Wait(()=>{process.Refresh();return process.MainWindowHandle!=IntPtr.Zero?AutomationElement.FromHandle(process.MainWindowHandle):null;},"editor window");
            var workspaceTab=ByName(window,"Çalışma Alanı",ControlType.TabItem);Select(workspaceTab);workspaceTab.SetFocus();EditorControlKey(0x4f);
            var open=Dialog(process.Id,"Düz Markdown notu aç (.md)");FileName(open).SetValue(source);Click(DialogButton(open,["1"],["Open","Aç"]));
            var notes=ById(window,"MarkdownNotesTab");Require(((SelectionItemPattern)notes.GetCurrentPattern(SelectionItemPattern.Pattern)).Current.IsSelected,"Opening did not foreground the editor");
            var editor=ById(window,"MarkdownSourceText");var value=(ValuePattern)editor.GetCurrentPattern(ValuePattern.Pattern);
            CheckFindLiveRegion(window, editor, process.Id);
            value.SetValue(edited);
            Console.WriteLine("1/1 editor foreground and current unsaved buffer checks passed.");
            Click(ById(window,"ShowFindButton"));((ValuePattern)ById(window,"SearchTermBox").GetCurrentPattern(ValuePattern.Pattern)).SetValue("not");
            Wait(()=>ById(window,"FindStatusText").Current.Name.Contains("3 eşleşme")?"count":null,"live match count");
            Click(ById(window,"FindNextButton"));
            EditorKeybd(0x1b,0,0,UIntPtr.Zero);EditorKeybd(0x1b,0,2,UIntPtr.Zero);
            Wait(()=>Find(window,AutomationElement.AutomationIdProperty,"SearchTermBox",ControlType.Edit) is null?"hidden":null,"Escape hides find");
            editor.SetFocus();EditorControlKey(0x46);
            Wait(()=>Find(window,AutomationElement.AutomationIdProperty,"SearchTermBox",ControlType.Edit),"Ctrl+F opens find");
            Console.WriteLine("1/1 TUR73 magnifier, match count, Escape and Ctrl+F checks passed.");
            ((ValuePattern)ById(window,"SearchTermBox").GetCurrentPattern(ValuePattern.Pattern)).SetValue("not");((ValuePattern)ById(window,"ReplaceTermBox").GetCurrentPattern(ValuePattern.Pattern)).SetValue("belge");
            Click(ById(window,"ReplaceAllButton"));Wait(()=>value.Current.Value=="# Günlük belge\n\nÇığ belge belge 😀"?"changed":null,"literal replace all");
            // Ignore-case includes the heading's 'Not', preserving the original Unicode.
            EditorControlKey(0x5a);Wait(()=>value.Current.Value==edited?"undone":null,"single undo of replace all");
            Console.WriteLine("1/1 literal replace-all and one-step undo checks passed.");
            Click(ById(window,"ExportDocumentCopyButton"));var confirm=Dialog(process.Id,"Belge Kopyası");Click(DialogButton(confirm,["2"],["Cancel","İptal"]));WaitClosed(process.Id,"Belge Kopyası");Require(!File.Exists(target),"Confirmation cancel wrote a file");
            Console.WriteLine("1/1 new export confirmation cancellation checks passed.");
            BeginExport();var save=Dialog(process.Id,"Yeni belge kopyası oluştur");Click(DialogButton(save,["2"],["Cancel","İptal"]));WaitClosed(process.Id,"Yeni belge kopyası oluştur");Require(!File.Exists(target),"Save cancellation wrote a file");
            Console.WriteLine("1/1 new export native save cancellation checks passed.");
            BeginExport();save=Dialog(process.Id,"Yeni belge kopyası oluştur");FileName(save).SetValue(target);Click(DialogButton(save,["1"],["Save","Kaydet"]));Wait(()=>File.Exists(target)?target:null,"DOCX copy");
            byte[] saved=File.ReadAllBytes(target);using(var z=ZipFile.OpenRead(target)){using var stream=z.GetEntry("word/document.xml")!.Open();Require(XDocument.Load(stream).Root!.Value.Contains("Çığ not not 😀"),"DOCX missed unsaved Unicode text");}
            Require(value.Current.Value==edited&&File.ReadAllText(source)==original&&File.ReadAllBytes(source+".enote-layout.json").SequenceEqual(oldLayout),"Export modified buffer/source/old sidecar");
            Console.WriteLine("1/1 live DOCX export preserves source sidecar and unsaved buffer checks passed.");
            BeginExport();save=Dialog(process.Id,"Yeni belge kopyası oluştur");FileName(save).SetValue(target);Click(DialogButton(save,["1"],["Save","Kaydet"]));var warning=FindDialog(process.Id,"Embasic E-Note","Kopya oluşturulamadı");Click(DialogButton(warning,["1","2"],["OK","Tamam"]));Require(File.ReadAllBytes(target).SequenceEqual(saved),"Existing DOCX target changed");
            Console.WriteLine("1/1 new export existing-target protection checks passed.");
            RunSta(()=>{string rtf=Path.Combine(folder.FullName,"native.rtf");new MarkdownCopyExportStore().WriteNew(source,"# Çığ 😀\n\n| Ad | Değer |\n| --- | --- |\n| Türkçe | 42 |",rtf,PageLayoutSettings.Default);var doc=new FlowDocument();using var stream=File.OpenRead(rtf);var range=new TextRange(doc.ContentStart,doc.ContentEnd);range.Load(stream,DataFormats.Rtf);Require(range.Text.Contains("Çığ 😀")&&range.Text.Contains("Türkçe"),"Native WPF RTF reader lost Unicode/table text");});
            Console.WriteLine("1/1 exported RTF opens in native WPF rich-text reader checks passed.");

            // Turkish literal search and live tab switching, without saving either draft.
            value.SetValue("I ı İ i");
            var term=(ValuePattern)ById(window,"SearchTermBox").GetCurrentPattern(ValuePattern.Pattern);
            term.SetValue("i");
            Wait(()=>ById(window,"FindStatusText").Current.Name.Contains("2 eşleşme")?"count":null,"Turkish dotted I");
            term.SetValue("ı");
            Wait(()=>ById(window,"FindStatusText").Current.Name.Contains("2 eşleşme")?"count":null,"Turkish dotless I");
            string peer=Path.Combine(folder.FullName,"Peer.md");File.WriteAllText(peer,"İ i i");
            OpenSource(window,process.Id,peer);
            Wait(()=>ById(window,"FindStatusText").Current.Name=="Eşleşme bulunamadı."?"none":null,"peer search count");
            Select(ByName(window,"note.md *",ControlType.TabItem));
            Wait(()=>ById(window,"FindStatusText").Current.Name.Contains("2 eşleşme")?"count":null,"return search count");
            editor=ById(window,"MarkdownSourceText");value=(ValuePattern)editor.GetCurrentPattern(ValuePattern.Pattern);
            value.SetValue(edited);
            Console.WriteLine("1/1 TUR73 Turkish matching and live tab search isolation checks passed.");
            value.SetValue("I ı İ i");
            editor.SetFocus();EditorControlKey(0x24);
            term=(ValuePattern)ById(window,"SearchTermBox").GetCurrentPattern(ValuePattern.Pattern);
            term.SetValue("i");
            Click(ById(window,"FindNextButton"));
            Wait(()=>ById(window,"FindStatusText").Current.Name.Contains("5. karakter")?"first":null,"first dotted match");
            Click(ById(window,"FindNextButton"));
            Wait(()=>ById(window,"FindStatusText").Current.Name.Contains("7. karakter")?"next":null,"second dotted match");
            Click(ById(window,"FindPreviousButton"));
            Wait(()=>ById(window,"FindStatusText").Current.Name.Contains("5. karakter")?"previous":null,"previous dotted match");
            var caseToggle=(TogglePattern)ById(window,"FindCaseSensitive").GetCurrentPattern(TogglePattern.Pattern);
            caseToggle.Toggle();
            Wait(()=>ById(window,"FindStatusText").Current.Name.StartsWith("1 eşleşme")?"one":null,"case sensitive count");
            caseToggle.Toggle();
            value.SetValue(edited);
            Console.WriteLine("1/1 TUR73 next previous and case toggle checks passed.");
            editor.SetFocus();EditorControlKey(0x48);
            Wait(()=>ById(window,"ReplaceTermBox").Current.HasKeyboardFocus?"focused":null,"Ctrl+H replace focus");
            EditorKeybd(0x11,0,0,UIntPtr.Zero);EditorKeybd(0x10,0,0,UIntPtr.Zero);
            EditorKeybd(0x46,0,0,UIntPtr.Zero);EditorKeybd(0x46,0,2,UIntPtr.Zero);
            EditorKeybd(0x10,0,2,UIntPtr.Zero);EditorKeybd(0x11,0,2,UIntPtr.Zero);
            Wait(()=>Find(window,AutomationElement.AutomationIdProperty,"WorkspaceSearchQuery",ControlType.Edit) is { } q && q.Current.HasKeyboardFocus?"workspace":null,"Ctrl+Shift+F workspace search");
            EditorControlKey(0x46);
            Wait(()=>ById(window,"SearchTermBox").Current.HasKeyboardFocus?"focused":null,"Ctrl+F returns to document search");
            Require(ById(window,"ShowFindButton").Current.Name.Contains("Ctrl+F")&&
                ById(window,"SearchTermBox").Current.Name=="Belge içinde aranacak metin"&&
                ById(window,"ReplaceTermBox").Current.Name=="Yerine yazılacak metin"&&
                ById(window,"HideFindButton").Current.Name.Contains("Esc"),"Find controls lack accessible names");
            Click(ById(window,"ThemeToggleButton"));
            Wait(()=>ById(window,"ShowFindButton").Current.IsEnabled?"enabled":null,"find in alternate theme");
            Click(ById(window,"ThemeToggleButton"));
            editor=ById(window,"MarkdownSourceText");value=(ValuePattern)editor.GetCurrentPattern(ValuePattern.Pattern);
            Require(value.Current.Value==edited,"Search shortcuts or theme toggle changed draft");
            Console.WriteLine("1/1 TUR73 document/workspace shortcuts and theme command accessibility checks passed.");

            string copy=Path.Combine(folder.FullName,"Çığ ve Ölçü.md");
            Click(ById(window,"SaveAsMarkdownButton"));
            var saveAs=Dialog(process.Id,"Farklı kaydet (.md)");
            Click(ById(saveAs,"SaveAsCancelButton"));WaitClosed(process.Id,"Farklı kaydet (.md)");
            Require(!File.Exists(copy)&&File.ReadAllText(source)==original&&value.Current.Value==edited,"Save As cancellation changed source/draft");
            Console.WriteLine("1/1 TUR73 Save As cancellation preserves source and draft checks passed.");
            // Exercise the actual File menu command, not just its duplicate toolbar button.
            var fileMenu=ById(window,"MarkdownFileMenu");
            ((ExpandCollapsePattern)fileMenu.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
            Click(ById(fileMenu,"SaveAsMarkdownMenu"));
            var menuDialog=Dialog(process.Id,"Farklı kaydet (.md)");
            Click(ById(menuDialog,"SaveAsCancelButton"));WaitClosed(process.Id,"Farklı kaydet (.md)");
            Require(value.Current.Value==edited&&File.ReadAllText(source)==original,"File menu Save As cancellation changed draft");
            Console.WriteLine("1/1 TUR73 File menu Save As command checks passed.");
            string picked=Directory.CreateDirectory(Path.Combine(folder.FullName,"Seçilen klasör")).FullName;
            Click(ById(window,"SaveAsMarkdownButton"));
            var pickerDialog=Dialog(process.Id,"Farklı kaydet (.md)");
            var destinationField=(ValuePattern)ById(pickerDialog,"SaveAsDestinationInput").GetCurrentPattern(ValuePattern.Pattern);
            string suggested=destinationField.Current.Value;
            Click(ById(pickerDialog,"SaveAsBrowseButton"));
            const string browseTitle="Yeni Markdown dosyası için klasör seçin";
            var browse=Dialog(process.Id,browseTitle);
            Click(DialogButton(browse,["2"],["Cancel","İptal"]));WaitClosed(process.Id,browseTitle);
            Require(destinationField.Current.Value==suggested,"Folder picker cancellation changed the filename");
            Click(ById(pickerDialog,"SaveAsBrowseButton"));browse=Dialog(process.Id,browseTitle);
            var folderField=Wait(()=>Find(browse,AutomationElement.AutomationIdProperty,"1152",ControlType.Edit)
                ??Find(browse,AutomationElement.AutomationIdProperty,"1148",ControlType.Edit)
                ??Find(browse,AutomationElement.AutomationIdProperty,"1001",ControlType.Edit)
                ??Find(browse,AutomationElement.NameProperty,"Folder:",ControlType.Edit),"native folder path field");
            ((ValuePattern)folderField.GetCurrentPattern(ValuePattern.Pattern)).SetValue(picked);
            Click(DialogButton(browse,["1"],["Select Folder","Select folder","Klasör Seç","Klasörü Seç"]));
            WaitClosed(process.Id,browseTitle);
            Wait(()=>destinationField.Current.Value==Path.Combine(picked,Path.GetFileName(suggested))?"selected":null,"folder chooser target");
            destinationField.SetValue(Path.Combine(picked,"secret.emd"));
            Click(ById(pickerDialog,"SaveAsAcceptButton"));
            Wait(()=>ById(pickerDialog,"SaveAsPathError").Current.Name.Contains("yalnız .md")?"rejected":null,"secure extension refusal");
            Click(ById(pickerDialog,"SaveAsCancelButton"));WaitClosed(process.Id,"Farklı kaydet (.md)");
            Require(!Directory.EnumerateFileSystemEntries(picked).Any()&&File.ReadAllText(source)==original&&value.Current.Value==edited,"Folder chooser or invalid extension modified disk/draft");
            Console.WriteLine("1/1 TUR73 native folder chooser selection cancellation and secure extension refusal checks passed.");
            string occupied=Path.Combine(folder.FullName,"occupied.md");File.WriteAllText(occupied,"existing");
            Click(ById(window,"SaveAsMarkdownButton"));saveAs=Dialog(process.Id,"Farklı kaydet (.md)");
            SubmitSaveAs(saveAs,occupied);
            var saveWarning=FindDialog(process.Id,"Farklı kaydetme hatası","Farklı kaydetme tamamlanamadı");
            Click(DialogButton(saveWarning,["1","2"],["OK","Tamam"]));WaitClosed(process.Id,"Farklı kaydetme hatası");
            Require(File.ReadAllText(occupied)=="existing"&&File.ReadAllText(source)==original&&value.Current.Value==edited,"Save As collision changed source/draft/target");
            Console.WriteLine("1/1 TUR73 Save As collision refuses replacement checks passed.");
            string orphan=Path.Combine(folder.FullName,"orphan.md");
            File.WriteAllText(orphan+".enote-layout.json","existing layout");
            RejectSaveAs(orphan);
            Require(!File.Exists(orphan)&&File.ReadAllText(orphan+".enote-layout.json")=="existing layout","Save As replaced orphan sidecar");
            RejectSaveAs(peer);
            Require(File.ReadAllText(peer)=="İ i i"&&value.Current.Value==edited,"Save As changed open peer or source draft");
            Console.WriteLine("1/1 TUR73 Save As refuses orphan sidecar and open target checks passed.");

            var denied=Directory.CreateDirectory(Path.Combine(folder.FullName,"denied"));
            using(var identity=WindowsIdentity.GetCurrent())
            {
                var originalAcl=denied.GetAccessControl(AccessControlSections.Access);
                var restricted=denied.GetAccessControl(AccessControlSections.Access);
                restricted.AddAccessRule(new FileSystemAccessRule(identity.User!,FileSystemRights.CreateFiles|FileSystemRights.CreateDirectories,AccessControlType.Deny));
                denied.SetAccessControl(restricted);
                try
                {
                    bool blocked=false;
                    try{using var probe=File.Create(Path.Combine(denied.FullName,"probe"));}catch(UnauthorizedAccessException){blocked=true;}
                    Require(blocked,"Windows did not deny target directory creation");
                    RejectSaveAs(Path.Combine(denied.FullName,"ACL.md"));
                    Require(!Directory.EnumerateFileSystemEntries(denied.FullName).Any()&&File.ReadAllText(source)==original&&value.Current.Value==edited,"ACL refusal changed source, target or draft");
                }
                finally{denied.SetAccessControl(originalAcl);}
            }
            Console.WriteLine("1/1 TUR73 Save As real Windows ACL refusal preserves draft checks passed.");

            Select(ByName(window,"Sayfa Düzeni (önizleme)",ControlType.TabItem));
            var combo=ByName(window,"Sayfa yönünü seç",ControlType.ComboBox);
            var dropdown=(ExpandCollapsePattern)combo.GetCurrentPattern(ExpandCollapsePattern.Pattern);
            dropdown.Expand();Select(ByName(combo,"Yatay",ControlType.ListItem));
            if(dropdown.Current.ExpandCollapseState==ExpandCollapseState.Expanded)dropdown.Collapse();
            Wait(()=>((SelectionPattern)combo.GetCurrentPattern(SelectionPattern.Pattern)).Current.GetSelection().Single().Current.Name=="Yatay"?"changed":null,"unsaved landscape");
            Select(ById(window,"MarkdownNotesTab"));
            editor=ById(window,"MarkdownSourceText");value=(ValuePattern)editor.GetCurrentPattern(ValuePattern.Pattern);
            editor.SetFocus();EditorKeybd(0x11,0,0,UIntPtr.Zero);EditorKeybd(0x10,0,0,UIntPtr.Zero);
            EditorKeybd(0x53,0,0,UIntPtr.Zero);EditorKeybd(0x53,0,2,UIntPtr.Zero);EditorKeybd(0x10,0,2,UIntPtr.Zero);EditorKeybd(0x11,0,2,UIntPtr.Zero);
            saveAs=Dialog(process.Id,"Farklı kaydet (.md)");SubmitSaveAs(saveAs,copy);
            Wait(()=>Find(window,AutomationElement.NameProperty,"Çığ ve Ölçü.md",ControlType.TabItem),"new saved tab title");
            Require(File.ReadAllText(copy)==edited&&File.ReadAllText(source)==original&&File.ReadAllBytes(source+".enote-layout.json").SequenceEqual(oldLayout)
                &&new DocumentPageSettingsStore().Read(copy).Settings.Landscape
                &&File.ReadAllBytes(copy).Take(3).SequenceEqual(new byte[]{0xEF,0xBB,0xBF})
                &&File.ReadAllBytes(source).Take(3).SequenceEqual(new byte[]{0xEF,0xBB,0xBF})
                &&value.Current.Value==edited,"Save As lost content, BOM, unsaved layout or original");
            value.SetValue(edited+"!");editor.SetFocus();EditorControlKey(0x53);
            Wait(()=>File.ReadAllText(copy)==edited+"!"?"saved":null,"Ctrl+S new path");
            Require(File.ReadAllText(source)==original,"Ctrl+S after Save As changed original");
            Console.WriteLine("1/1 TUR73 Save As Unicode shortcut and subsequent save use the new path checks passed.");

            value.SetValue(edited+"! Menü");
            InvokeFileMenu("SaveMarkdownMenu");
            Wait(()=>File.ReadAllText(copy)==edited+"! Menü"?"saved":null,"File menu Save");
            value.SetValue(edited+"! Toplu");
            InvokeFileMenu("SaveAllMarkdownMenu");
            Wait(()=>File.ReadAllText(copy)==edited+"! Toplu"?"saved":null,"File menu Save All");
            Require(File.ReadAllText(source)==original&&File.ReadAllText(peer)=="İ i i","Menu save changed another clean source");
            Console.WriteLine("1/1 TUR73 File menu Save and Save All checks passed.");

            // Real hosted desktop pixel probe: two isolated matches at top, three at bottom.
            // No screenshot or document content is persisted; all data is synthetic.
            string highlightText="VURGU\n\nVURGU\n"+string.Join("\n",Enumerable.Repeat("sıradan satır",160))+"\nVURGU\n\nVURGU\n\nVURGU";
            value.SetValue(highlightText);
            editor.SetFocus();EditorControlKey(0x24);
            EditorControlKey(0x46);
            ((ValuePattern)ById(window,"SearchTermBox").GetCurrentPattern(ValuePattern.Pattern)).SetValue("VURGU");
            Wait(()=>ById(window,"FindStatusText").Current.Name.Contains("5 eşleşme")?"count":null,"five highlight matches");
            Wait(()=>CountAmberBands(editor.Current.BoundingRectangle)==2?"pixels":null,"two visible top highlight bands");
            Click(ById(window,"ThemeToggleButton"));
            Wait(()=>CountAmberBands(editor.Current.BoundingRectangle)==2?"pixels":null,"two top highlight bands after theme change");
            Click(ById(window,"ThemeToggleButton"));
            editor.SetFocus();EditorControlKey(0x23);
            Wait(()=>CountAmberBands(editor.Current.BoundingRectangle)==3?"pixels":null,"three bottom highlight bands after scrolling");
            EditorKeybd(0x1b,0,0,UIntPtr.Zero);EditorKeybd(0x1b,0,2,UIntPtr.Zero);
            Wait(()=>CountAmberBands(editor.Current.BoundingRectangle)==0?"clear":null,"Escape clears highlight pixels");
            Require(value.Current.Value==highlightText&&File.ReadAllText(copy)==edited+"! Toplu","Search rendering changed text or disk");
            Console.WriteLine("1/1 TUR73 hosted desktop highlight pixel bands, theme, scrolling and removal checks passed.");

            string large=string.Concat(Enumerable.Repeat("IŞIK ışık İĞDE iğde 😀\n",10000));
            // Keep the source canvas in write mode while measuring UIA-driven end-to-end search.
            var mode=ByName(window,"Markdown görünüm modu",ControlType.ComboBox);
            var modeExpand=(ExpandCollapsePattern)mode.GetCurrentPattern(ExpandCollapsePattern.Pattern);
            modeExpand.Expand();Select(ByName(mode,"Yaz",ControlType.ListItem));
            if(modeExpand.Current.ExpandCollapseState==ExpandCollapseState.Expanded)modeExpand.Collapse();
            editor=ById(window,"MarkdownSourceText");value=(ValuePattern)editor.GetCurrentPattern(ValuePattern.Pattern);
            var clock=Stopwatch.StartNew();value.SetValue(large);
            Wait(()=>value.Current.Value==large?"loaded":null,"large live editor buffer");
            long loadMs=clock.ElapsedMilliseconds;
            editor.SetFocus();EditorControlKey(0x24);EditorControlKey(0x46);
            var search=ById(window,"SearchTermBox");
            var largeTerm=(ValuePattern)search.GetCurrentPattern(ValuePattern.Pattern);
            clock.Restart();largeTerm.SetValue("ışık");
            Wait(()=>ById(window,"FindStatusText").Current.Name.StartsWith("20000 eşleşme")?"count":null,"large live query count");
            long queryMs=clock.ElapsedMilliseconds;
            clock.Restart();Click(ById(window,"FindNextButton"));
            Wait(()=>ById(window,"FindStatusText").Current.Name.Contains("1/20000")?"first":null,"large first ordinal");
            long nextMs=clock.ElapsedMilliseconds;
            Click(ById(window,"FindNextButton"));
            Wait(()=>ById(window,"FindStatusText").Current.Name.Contains("2/20000")?"second":null,"large next ordinal");
            Require(value.Current.Value==large&&File.ReadAllText(copy)==edited+"! Toplu","Large search modified buffer or disk");
            Console.WriteLine($"TUR73 WPF large chars={large.Length} hits=20000 load_ms={loadMs} query_ms={queryMs} next_ms={nextMs}");
            Console.WriteLine("1/1 TUR73 large WPF live buffer and search response checks passed.");

            // Sample the actual search box background; contrast uses the declared foreground palette,
            // not a claim that antialiased text glyphs have been independently color-measured.
            CheckSearchPalette(0x00FFFFFF,0x00172033,0x0064748B,"light");
            Click(ById(window,"ThemeToggleButton"));
            CheckSearchPalette(0x00172131,0x00E8EDF5,0x00A8B9CE,"dark");
            Click(ById(window,"ThemeToggleButton"));
            Console.WriteLine("1/1 TUR73 rendered search background and configured text contrast checks passed.");

            void CheckSearchPalette(uint background,uint foreground,uint secondary,string theme)
            {
                Wait(()=>SearchBackgroundMatches(ById(window,"SearchTermBox").Current.BoundingRectangle,background)
                    &&SearchBackgroundMatches(ById(window,"ReplaceTermBox").Current.BoundingRectangle,background)?"palette":null,"rendered "+theme+" search backgrounds");
                double primaryRatio=Contrast(foreground,background),secondaryRatio=Contrast(secondary,background);
                Require(primaryRatio>=4.5&&secondaryRatio>=4.5,"Configured search text contrast below 4.5:1");
                Console.WriteLine($"TUR73 contrast theme={theme} primary={primaryRatio:F2} secondary={secondaryRatio:F2}");
            }

            void InvokeFileMenu(string id)
            {
                var menu=ById(window,"MarkdownFileMenu");
                ((ExpandCollapsePattern)menu.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
                Click(ById(menu,id));
            }
            void SubmitSaveAs(AutomationElement dialog,string path)
            {
                var input=(ValuePattern)ById(dialog,"SaveAsDestinationInput").GetCurrentPattern(ValuePattern.Pattern);
                input.SetValue(path);
                Require(input.Current.Value==path,"Save As destination field did not retain the exact requested path");
                Click(ById(dialog,"SaveAsAcceptButton"));
                WaitClosed(process.Id,"Farklı kaydet (.md)");
            }
            void RejectSaveAs(string path)
            {
                Click(ById(window,"SaveAsMarkdownButton"));var d=Dialog(process.Id,"Farklı kaydet (.md)");
                SubmitSaveAs(d,path);
                var w=FindDialog(process.Id,"Farklı kaydetme hatası","Farklı kaydetme tamamlanamadı");
                Click(DialogButton(w,["1","2"],["OK","Tamam"]));WaitClosed(process.Id,"Farklı kaydetme hatası");
            }
            void BeginExport(){Click(ById(window,"ExportDocumentCopyButton"));var c=Dialog(process.Id,"Belge Kopyası");Click(DialogButton(c,["1"],["OK","Tamam"]));WaitClosed(process.Id,"Belge Kopyası");}
        }
        catch{if(!process.HasExited)DumpWindows(process.Id);throw;}
        finally{if(!process.HasExited){process.Kill(entireProcessTree:true);process.WaitForExit(10000);}Directory.Delete(folder.FullName,true);}
    }
    private static void CheckFindLiveRegion(AutomationElement window, AutomationElement editor, int processId)
    {
        // First opening in this fresh application process; do not pre-fetch FindStatusText.
        var events = new System.Collections.Concurrent.ConcurrentQueue<string>();
        AutomationEventHandler handler = (sender, _) =>
        {
            if (sender is not AutomationElement element) return;
            try
            {
                if (element.Current.ProcessId == processId && element.Current.AutomationId == "FindStatusText")
                    events.Enqueue(element.Current.Name);
            }
            catch (ElementNotAvailableException) { }
        };
        Automation.AddAutomationEventHandler(AutomationElementIdentifiers.LiveRegionChangedEvent, window, TreeScope.Subtree, handler);
        try
        {
            void Expect(Func<string, bool> predicate, string step)
            {
                var clock = Stopwatch.StartNew();
                while (clock.Elapsed < TimeSpan.FromSeconds(10))
                {
                    while (events.TryDequeue(out string? message))
                        if (predicate(message)) return;
                    Thread.Sleep(50);
                }
                throw new TimeoutException("UIA LiveRegionChanged event missed: " + step);
            }
            void Drain() { while(events.TryDequeue(out _)) { } }
            void Escape()
            {
                EditorKeybd(0x1b,0,0,UIntPtr.Zero);EditorKeybd(0x1b,0,2,UIntPtr.Zero);
                Wait(()=>editor.Current.HasKeyboardFocus?"focused":null,"E01 Esc returns focus");
            }

            editor.SetFocus();
            ((ValuePattern)editor.GetCurrentPattern(ValuePattern.Pattern)).SetValue("I ı İ i");
            EditorControlKey(0x24);EditorControlKey(0x46);
            Expect(s=>s.StartsWith("Metin araması"),"initial open");
            var term=(ValuePattern)ById(window,"SearchTermBox").GetCurrentPattern(ValuePattern.Pattern);
            Drain();term.SetValue("i");
            Expect(s=>s.StartsWith("2 eşleşme"),"live count");
            Drain();Click(ById(window,"FindNextButton"));
            Expect(s=>s.Contains("1/2")&&s.Contains("5. karakter"),"first");
            Drain();Click(ById(window,"FindNextButton"));
            Expect(s=>s.Contains("2/2")&&s.Contains("7. karakter"),"next");
            Drain();Click(ById(window,"FindPreviousButton"));
            Expect(s=>s.Contains("1/2")&&s.Contains("5. karakter"),"previous");
            Drain();term.SetValue("olmayan-terim");
            Expect(s=>s=="Eşleşme bulunamadı.","no match");
            Escape();
            // Observe a hidden-editor edit: no fresh result announcement is expected.
            // A late event carrying the previous message is not attributed to Esc.
            Drain();
            ((ValuePattern)editor.GetCurrentPattern(ValuePattern.Pattern)).SetValue("I ı İ i!");
            var quiet=Stopwatch.StartNew();
            while(quiet.ElapsedMilliseconds<500)
            {
                while(events.TryDequeue(out string? unexpected))
                    Require(unexpected=="Eşleşme bulunamadı.","Unexpected hidden find status: "+unexpected);
                Thread.Sleep(50);
            }
            Drain();EditorControlKey(0x46);
            Expect(s=>s=="Eşleşme bulunamadı.","reopen announces same status");
            term=(ValuePattern)ById(window,"SearchTermBox").GetCurrentPattern(ValuePattern.Pattern);
            Drain();term.SetValue("");
            Expect(s=>s.StartsWith("Metin araması"),"clear query");
            Escape();
            Console.WriteLine("1/1 TUR73 E01 external UIA live region event delivery and reopening checks passed.");
        }
        finally
        {
            Automation.RemoveAutomationEventHandler(AutomationElementIdentifiers.LiveRegionChangedEvent,window,handler);
        }
    }
    private static bool SearchBackgroundMatches(Rect bounds,uint expected)
    {
        if(bounds.IsEmpty||bounds.Width<30||bounds.Height<10)return false;
        IntPtr dc=HighlightGetDc(IntPtr.Zero);
        if(dc==IntPtr.Zero)return false;
        try
        {
            int matched=0;
            for(int dx=8;dx<=24;dx+=4)
            {
                uint rgb=HighlightGetPixel(dc,(int)bounds.Right-dx,(int)(bounds.Top+bounds.Height/2));
                if(rgb==0xffffffff)continue;
                uint normal=((rgb&255)<<16)|(rgb&0xff00)|((rgb>>16)&255);
                if(normal==expected)matched++;
            }
            return matched>=3;
        }
        finally{HighlightReleaseDc(IntPtr.Zero,dc);}
    }
    private static double Contrast(uint a,uint b)
    {
        static double L(uint c)
        {
            static double Channel(uint n)
            {double v=n/255.0;return v<=0.04045?v/12.92:Math.Pow((v+0.055)/1.055,2.4);}
            return 0.2126*Channel((c>>16)&255)+0.7152*Channel((c>>8)&255)+0.0722*Channel(c&255);
        }
        double x=L(a),y=L(b);
        return (Math.Max(x,y)+0.05)/(Math.Min(x,y)+0.05);
    }
    private static int CountAmberBands(Rect bounds)
    {
        if(bounds.IsEmpty||bounds.Width<20||bounds.Height<20)return -1;
        // The adorner's translucent amber over the white editor has RGB near 255/231/175.
        // Count separate horizontal pixel bands, rather than treating a single colored pixel as proof.
        IntPtr dc=HighlightGetDc(IntPtr.Zero);
        if(dc==IntPtr.Zero)throw new IOException("Could not access hosted desktop pixels");
        try
        {
            int bands=0,previous=-100;
            int left=(int)Math.Ceiling(bounds.Left)+3,right=Math.Min((int)Math.Floor(bounds.Right)-18,left+180);
            int top=(int)Math.Ceiling(bounds.Top)+3,bottom=(int)Math.Floor(bounds.Bottom)-3;
            for(int y=top;y<bottom;y+=3)
            {
                int hits=0;
                for(int x=left;x<right;x+=3)
                {
                    uint rgb=HighlightGetPixel(dc,x,y);
                    if(rgb==0xffffffff)continue;
                    int red=(int)(rgb&255),green=(int)((rgb>>8)&255),blue=(int)((rgb>>16)&255);
                    if(red>=245&&green>=215&&green<=242&&blue>=150&&blue<=195&&green-blue>=30)hits++;
                    if(hits>=3)break;
                }
                if(hits<3)continue;
                if(y-previous>9)bands++;
                previous=y;
            }
            return bands;
        }
        finally{HighlightReleaseDc(IntPtr.Zero,dc);}
    }
    [DllImport("user32.dll",EntryPoint="GetDC")]private static extern IntPtr HighlightGetDc(IntPtr window);
    [DllImport("user32.dll",EntryPoint="ReleaseDC")]private static extern int HighlightReleaseDc(IntPtr window,IntPtr dc);
    [DllImport("gdi32.dll",EntryPoint="GetPixel")]private static extern uint HighlightGetPixel(IntPtr dc,int x,int y);
    private static void EditorControlKey(byte key)
    {EditorKeybd(0x11,0,0,UIntPtr.Zero);EditorKeybd(key,0,0,UIntPtr.Zero);EditorKeybd(key,0,2,UIntPtr.Zero);EditorKeybd(0x11,0,2,UIntPtr.Zero);}
    [DllImport("user32.dll",EntryPoint="keybd_event")]private static extern void EditorKeybd(byte key,byte scan,uint flags,UIntPtr extra);
}
