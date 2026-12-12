using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

partial class App {
    sealed class GlossaryPanel {
        readonly App app;
        readonly TextBox english, chinese;
        readonly TextBlock status, count, prompt;
        readonly ListBox list;
        readonly Button save, cancel, edit, delete, retry, cancelDelete, confirmDelete;
        readonly StackPanel empty, deleteBox;
        List<GlossaryEntry> entries;
        int editing = -1, deleting = -1;

        internal GlossaryPanel(App app, Border shell) {
            this.app = app;
            english = (TextBox)shell.FindName("GlossaryEnglish");
            chinese = (TextBox)shell.FindName("GlossaryChinese");
            status = (TextBlock)shell.FindName("GlossaryStatus");
            count = (TextBlock)shell.FindName("GlossaryCount");
            list = (ListBox)shell.FindName("GlossaryList");
            empty = (StackPanel)shell.FindName("GlossaryEmpty");
            save = (Button)shell.FindName("GlossarySave");
            cancel = (Button)shell.FindName("GlossaryCancel");
            edit = (Button)shell.FindName("GlossaryEdit");
            delete = (Button)shell.FindName("GlossaryDelete");
            deleteBox = (StackPanel)shell.FindName("GlossaryDeleteBox");
            prompt = (TextBlock)shell.FindName("GlossaryDeletePrompt");
            cancelDelete = (Button)shell.FindName("GlossaryCancelDelete");
            confirmDelete = (Button)shell.FindName("GlossaryConfirmDelete");
            retry = (Button)shell.FindName("GlossaryRetry");

            var pages = (TabControl)shell.FindName("Pages");
            var tab = (TabItem)shell.FindName("GlossaryTab");
            pages.SelectionChanged += (s,e) => {
                if (e.Source != pages) return;
                if (!tab.IsSelected) {
                    // Confirmation expires when the user leaves the page.
                    if (deleting >= 0) CancelDeletion();
                } else if (!HasDraft) Load();
            };
            retry.Click += (s,e) => Load();
            list.SelectionChanged += (s,e) => UpdateButtons();
            english.TextChanged += DraftChanged;
            chinese.TextChanged += DraftChanged;
            save.Click += (s,e) => Save(false);
            cancel.Click += (s,e) => { ClearDraft(); Message(""); english.Focus(); };
            edit.Click += (s,e) => {
                if (!edit.IsEnabled) return;
                editing = list.SelectedIndex;
                var item = entries[editing];
                english.Text = item.English;
                chinese.Text = item.Chinese;
                UpdateButtons();
                english.BringIntoView();
                english.Focus();
                english.SelectAll();
            };
            delete.Click += (s,e) => {
                if (!delete.IsEnabled) return;
                deleting = list.SelectedIndex;
                var item = entries[deleting];
                prompt.Text = "确认删除「" + item.English + " → " + item.Chinese + "」？";
                Message("");
                UpdateButtons();
                deleteBox.BringIntoView();
                cancelDelete.Focus();
            };
            cancelDelete.Click += (s,e) => CancelDeletion();
            confirmDelete.Click += (s,e) => Save(true);
        }

        bool HasDraft { get { return editing >= 0 || english.Text.Length != 0 || chinese.Text.Length != 0; } }

        void Message(string text, bool error = false) {
            status.Text = text;
            status.SetResourceReference(TextBlock.ForegroundProperty, error ? "SettingsWarning" : "SettingsMuted");
            if (error) status.BringIntoView();
        }

        void Load() {
            try {
                entries = Glossary.Load(app.GlossaryPath);
                Message("英文术语不能重复。同一中文译法可对应多个英文术语。");
            } catch (Exception ex) {
                // An unreadable glossary must never be replaced by an empty list.
                entries = null;
                Message("读取失败。" + ex.Message, true);
            }
            ShowEntries();
        }

        void ShowEntries() {
            list.ItemsSource = entries;
            count.Text = entries == null ? "已保存" : "已保存 · " + entries.Count;
            empty.Visibility = entries != null && entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            retry.Visibility = entries == null ? Visibility.Visible : Visibility.Collapsed;
            UpdateButtons();
        }

        void UpdateButtons() {
            bool ready = entries != null && deleting < 0;
            english.IsEnabled = chinese.IsEnabled = ready;
            save.Content = editing >= 0 ? "保存修改" : "添加术语";
            save.IsEnabled = ready && !String.IsNullOrWhiteSpace(english.Text) && !String.IsNullOrWhiteSpace(chinese.Text);
            cancel.Visibility = HasDraft ? Visibility.Visible : Visibility.Collapsed;
            list.IsEnabled = ready && !HasDraft;
            edit.IsEnabled = delete.IsEnabled = list.IsEnabled && list.SelectedIndex >= 0;
            deleteBox.Visibility = deleting >= 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void DraftChanged(object sender, TextChangedEventArgs e) {
            Message(HasDraft ? "英文术语不能重复。同一中文译法可对应多个英文术语。" : "");
            UpdateButtons();
        }

        void ClearDraft() {
            editing = deleting = -1;
            english.Clear();
            chinese.Clear();
            UpdateButtons();
        }

        void CancelDeletion() {
            deleting = -1;
            UpdateButtons();
            Message("");
        }

        void Save(bool remove) {
            if (entries == null || (remove ? deleting < 0 : !save.IsEnabled)) return;
            // Keep the last successfully loaded entries until validation and the atomic write both succeed.
            var next = new List<GlossaryEntry>(entries);
            if (remove) next.RemoveAt(deleting);
            else {
                var item = new GlossaryEntry { English = english.Text.Trim(), Chinese = chinese.Text.Trim() };
                if (editing < 0) next.Add(item);
                else next[editing] = item;
            }
            try {
                Glossary.Save(app.GlossaryPath, next);
                next = Glossary.Load(app.GlossaryPath);
            } catch (Exception ex) {
                Message("保存失败。" + ex.Message, true);
                return;
            }
            int index = editing < 0 ? next.Count - 1 : editing;
            entries = next;
            ClearDraft();
            ShowEntries();
            if (!remove) {
                list.SelectedIndex = index;
                list.ScrollIntoView(next[index]);
            }
            Message(remove ? "术语已删除。" : "术语已保存。");
        }
    }
}
