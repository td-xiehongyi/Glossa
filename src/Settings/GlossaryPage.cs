using System;
using System.Collections.Generic;
using System.Windows.Controls;

partial class App {
    sealed class GlossaryPanel {
        const string Hint = "英文术语不能重复。同一中文译法可对应多个英文术语。";
        readonly string path;
        readonly TextBox english, chinese;
        readonly TextBlock status, count, prompt;
        readonly ListBox list;
        readonly Button save, cancel, edit, delete, retry;
        readonly StackPanel empty, deleteBox;
        List<GlossaryEntry> entries;
        int editing = -1, deleting = -1;

        internal GlossaryPanel(App app, Border shell) {
            path = app.GlossaryPath;
            english = shell.Find<TextBox>("GlossaryEnglish");
            chinese = shell.Find<TextBox>("GlossaryChinese");
            status = shell.Find<TextBlock>("GlossaryStatus");
            count = shell.Find<TextBlock>("GlossaryCount");
            list = shell.Find<ListBox>("GlossaryList");
            empty = shell.Find<StackPanel>("GlossaryEmpty");
            save = shell.OnClick("GlossarySave", () => Save(false));
            cancel = shell.OnClick("GlossaryCancel", () => { ClearDraft(); english.Focus(); });
            edit = shell.Find<Button>("GlossaryEdit");
            delete = shell.Find<Button>("GlossaryDelete");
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
                if (!tab.IsSelected && deleting >= 0) ClearDraft();
                if (tab.IsSelected && !HasDraft) Load();
            };
            list.SelectionChanged += (s,e) => UpdateButtons();
            TextChangedEventHandler changed = (s,e) => { Message(HasDraft ? Hint : ""); UpdateButtons(); };
            english.TextChanged += changed;
            chinese.TextChanged += changed;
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
        }

        bool HasDraft { get { return editing >= 0 || english.Text.Length != 0 || chinese.Text.Length != 0; } }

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

        void ShowEntries() {
            list.ItemsSource = entries;
            count.Text = entries == null ? "已保存" : "已保存 · " + entries.Count;
            empty.Visibility = View.Visible(entries != null && entries.Count == 0);
            retry.Visibility = View.Visible(entries == null);
            UpdateButtons();
        }

        void UpdateButtons() {
            bool ready = entries != null && deleting < 0;
            english.IsEnabled = chinese.IsEnabled = ready;
            save.Content = editing >= 0 ? "保存修改" : "添加术语";
            save.IsEnabled = ready && !String.IsNullOrWhiteSpace(english.Text) && !String.IsNullOrWhiteSpace(chinese.Text);
            cancel.Visibility = View.Visible(HasDraft);
            list.IsEnabled = ready && !HasDraft;
            edit.IsEnabled = delete.IsEnabled = list.IsEnabled && list.SelectedIndex >= 0;
            deleteBox.Visibility = View.Visible(deleting >= 0);
        }

        void ClearDraft() {
            editing = deleting = -1;
            english.Clear();
            chinese.Clear();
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
            try { entries = Glossary.SaveEntries(path, next); }
            catch (Exception ex) { Message("保存失败。" + ex.Message, true); return; }
            int index = editing < 0 ? entries.Count - 1 : editing;
            ClearDraft();
            ShowEntries();
            if (!remove) {
                list.SelectedIndex = index;
                list.ScrollIntoView(entries[index]);
            }
            Message(remove ? "术语已删除。" : "术语已保存。");
        }
    }
}
