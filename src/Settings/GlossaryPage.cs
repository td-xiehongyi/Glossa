using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

partial class App {
    sealed class GlossaryPanel {
        const string Hint = "英文术语不能重复。同一中文译法可对应多个英文术语。";
        readonly string path;
        readonly TextBox english, chinese, search;
        readonly TextBlock status, count, prompt, searchHint;
        readonly ListBox list;
        readonly Button save, cancel, edit, delete, retry, importButton, exportButton;
        readonly StackPanel empty, deleteBox;
        List<GlossaryEntry> entries;
        GlossaryEntry editingEntry, deletingEntry;

        internal GlossaryPanel(App app, Border shell) {
            path = app.GlossaryPath;
            english = shell.Find<TextBox>("GlossaryEnglish");
            chinese = shell.Find<TextBox>("GlossaryChinese");
            search = shell.Find<TextBox>("GlossarySearch");
            searchHint = shell.Find<TextBlock>("GlossarySearchHint");
            status = shell.Find<TextBlock>("GlossaryStatus");
            count = shell.Find<TextBlock>("GlossaryCount");
            list = shell.Find<ListBox>("GlossaryList");
            empty = shell.Find<StackPanel>("GlossaryEmpty");
            save = shell.OnClick("GlossarySave", () => Save(false));
            cancel = shell.OnClick("GlossaryCancel", () => { ClearDraft(); english.Focus(); });
            edit = shell.Find<Button>("GlossaryEdit");
            delete = shell.Find<Button>("GlossaryDelete");
            importButton = shell.OnClick("GlossaryImport", ImportFromFile);
            exportButton = shell.OnClick("GlossaryExport", ExportToFile);
            deleteBox = shell.Find<StackPanel>("GlossaryDeleteBox");
            prompt = shell.Find<TextBlock>("GlossaryDeletePrompt");
            var cancelDelete = shell.OnClick("GlossaryCancelDelete", ClearDraft);
            shell.OnClick("GlossaryConfirmDelete", () => Save(true));
            retry = shell.OnClick("GlossaryRetry", Load);

            var pages = shell.Find<TabControl>("Pages");
            var tab = shell.Find<TabItem>("GlossaryTab");
            pages.SelectionChanged += (s,e) => {
                if (e.Source != pages) return;
                // A pending confirmation expires when leaving this page.
                if (!tab.IsSelected && deletingEntry != null) ClearDraft();
                if (tab.IsSelected && !HasDraft) Load();
            };
            list.SelectionChanged += (s,e) => UpdateButtons();
            list.MouseDoubleClick += (s,e) => StartEdit();
            TextChangedEventHandler changed = (s,e) => { Message(HasDraft ? Hint : ""); UpdateButtons(); };
            english.TextChanged += changed;
            chinese.TextChanged += changed;
            english.KeyDown += (s,e) => {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                if (String.IsNullOrWhiteSpace(chinese.Text)) chinese.Focus();
                else if (save.IsEnabled) Save(false);
            };
            chinese.KeyDown += (s,e) => {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                if (save.IsEnabled) Save(false);
            };
            search.TextChanged += (s,e) => {
                searchHint.Visibility = View.Visible(search.Text.Length == 0);
                ShowEntries();
            };
            edit.Click += (s,e) => StartEdit();
            delete.Click += (s,e) => {
                if (!delete.IsEnabled) return;
                var item = list.SelectedItem as GlossaryEntry;
                if (item == null) return;
                deletingEntry = item;
                prompt.Text = "确认删除「" + item.English + " → " + item.Chinese + "」？";
                Message("");
                UpdateButtons();
                deleteBox.BringIntoView();
                cancelDelete.Focus();
            };
        }

        bool HasDraft { get { return editingEntry != null || english.Text.Length != 0 || chinese.Text.Length != 0; } }

        void StartEdit() {
            if (!edit.IsEnabled) return;
            var item = list.SelectedItem as GlossaryEntry;
            if (item == null) return;
            editingEntry = item;
            english.Text = item.English;
            chinese.Text = item.Chinese;
            UpdateButtons();
            english.BringIntoView();
            english.Focus();
            english.SelectAll();
        }

        void Message(string text, bool error = false) {
            status.Text = text;
            status.SetResourceReference(TextBlock.ForegroundProperty, error ? "SettingsWarning" : "SettingsMuted");
            if (error) status.BringIntoView();
        }

        void Load() {
            try { entries = Glossary.Load(path); Message(Hint); }
            catch (Exception ex) {
                // An unreadable glossary must never be replaced by an empty list.
                entries = null;
                Message("读取失败。" + ex.Message, true);
            }
            ShowEntries();
        }

        List<GlossaryEntry> FilteredEntries() {
            if (entries == null) return null;
            string query = (search.Text ?? "").Trim();
            if (query.Length == 0) return entries;
            return entries.Where(x =>
                x.English.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                x.Chinese.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        }

        void ShowEntries() {
            var visible = FilteredEntries();
            list.ItemsSource = visible;
            bool filtering = entries != null && !String.IsNullOrWhiteSpace(search.Text);
            count.Text = entries == null ? "已保存" :
                filtering ? "匹配 " + visible.Count + " / " + entries.Count :
                "已保存 · " + entries.Count;
            empty.Visibility = View.Visible(entries != null && entries.Count == 0);
            retry.Visibility = View.Visible(entries == null);
            UpdateButtons();
        }

        void UpdateButtons() {
            bool ready = entries != null && deletingEntry == null;
            english.IsEnabled = chinese.IsEnabled = ready;
            search.IsEnabled = ready && entries.Count > 0;
            importButton.IsEnabled = ready && !HasDraft;
            exportButton.IsEnabled = ready && entries.Count > 0 && !HasDraft;
            save.Content = editingEntry != null ? "保存修改" : "添加术语";
            save.IsEnabled = ready && !String.IsNullOrWhiteSpace(english.Text) && !String.IsNullOrWhiteSpace(chinese.Text);
            cancel.Visibility = View.Visible(HasDraft);
            list.IsEnabled = ready && editingEntry == null;
            edit.IsEnabled = delete.IsEnabled = list.IsEnabled && list.SelectedItem != null;
            deleteBox.Visibility = View.Visible(deletingEntry != null);
        }

        void ClearDraft() {
            editingEntry = deletingEntry = null;
            english.Clear();
            chinese.Clear();
            UpdateButtons();
            Message("");
        }

        void ImportFromFile() {
            if (entries == null) return;
            var dialog = new OpenFileDialog {
                Title = "导入个人术语",
                Filter = "术语文件 (*.csv;*.tsv;*.json)|*.csv;*.tsv;*.json|所有文件 (*.*)|*.*",
                CheckFileExists = true
            };
            if (dialog.ShowDialog() != true) return;
            try {
                var imported = Glossary.ParseImportFile(dialog.FileName);
                int added, updated;
                var merged = Glossary.MergeEntries(entries, imported, out added, out updated);
                entries = Glossary.SaveEntries(path, merged);
                ClearDraft();
                ShowEntries();
                Message("导入完成：新增 " + added + " 条，更新 " + updated + " 条。");
            } catch (Exception ex) {
                Message("导入失败。" + ex.Message, true);
            }
        }

        void ExportToFile() {
            if (entries == null || entries.Count == 0) return;
            var dialog = new SaveFileDialog {
                Title = "导出个人术语",
                Filter = "CSV 表格 (*.csv)|*.csv|JSON 文件 (*.json)|*.json",
                FileName = "glossa-glossary.csv"
            };
            if (dialog.ShowDialog() != true) return;
            try {
                if (dialog.FileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    Glossary.ExportJson(dialog.FileName, entries);
                else Glossary.ExportCsv(dialog.FileName, entries);
                Message("已导出 " + entries.Count + " 条术语。");
            } catch (Exception ex) {
                Message("导出失败。" + ex.Message, true);
            }
        }

        void Save(bool remove) {
            if (entries == null || (remove ? deletingEntry == null : !save.IsEnabled)) return;
            // Keep the last successfully loaded entries until validation and the atomic write both succeed.
            var next = new List<GlossaryEntry>(entries);
            GlossaryEntry savedItem = null;
            if (remove) {
                int idx = next.IndexOf(deletingEntry);
                if (idx < 0) { ClearDraft(); return; }
                next.RemoveAt(idx);
            } else {
                var item = new GlossaryEntry { English = english.Text.Trim(), Chinese = chinese.Text.Trim() };
                if (editingEntry == null) next.Add(item);
                else {
                    int idx = next.IndexOf(editingEntry);
                    if (idx < 0) next.Add(item);
                    else next[idx] = item;
                }
                savedItem = item;
            }
            try { entries = Glossary.SaveEntries(path, next); }
            catch (Exception ex) { Message("保存失败。" + ex.Message, true); return; }
            string targetEnglish = savedItem == null ? null : savedItem.English;
            ClearDraft();
            ShowEntries();
            if (!remove && targetEnglish != null) {
                var shown = list.ItemsSource as IEnumerable<GlossaryEntry>;
                var match = shown == null ? null : shown.FirstOrDefault(x => String.Equals(x.English, targetEnglish, StringComparison.OrdinalIgnoreCase));
                if (match != null) {
                    list.SelectedItem = match;
                    list.ScrollIntoView(match);
                }
            }
            Message(remove ? "术语已删除。" : "术语已保存。");
        }
    }
}
