using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using QQAutomation;

internal sealed class DraftSentence {
    internal readonly string Draft, Text;
    internal readonly int Start;
    internal DraftSentence(string draft, int start, int end) {
        Draft = draft; Start = start; Text = draft.Substring(start, end - start);
    }
    internal bool Matches(DraftSentence next) {
        return next != null && Draft == next.Draft && Start == next.Start && Text == next.Text;
    }
    static bool Break(char c) { return "。！？!?．.\r\n".IndexOf(c) >= 0; }
    static bool EndsSentence(string draft,int i) {
        char c=draft[i];
        if(c=='.' && i>0 && i+1<draft.Length && draft[i-1]<128 && draft[i+1]<128 &&
           char.IsLetterOrDigit(draft[i-1]) && char.IsLetterOrDigit(draft[i+1])) return false;
        if(c=='.' && i+1<draft.Length && draft[i+1]==' ') {
            int start=i;
            while(start>0 && i-start<5 && (char.IsLetter(draft[start-1]) || draft[start-1]=='.')) start--;
            switch(draft.Substring(start,i-start).ToLowerInvariant()) {
                case "mr": case "mrs": case "ms": case "dr": case "prof": case "e.g": case "i.e": return false;
            }
        }
        return Break(c);
    }
    static bool Closing(char c) { return "\"”’」』】）)]".IndexOf(c) >= 0; }
    internal static DraftSentence At(string draft, int caret) {
        if (caret < 0 || caret > draft.Length) return null;
        // Empty space after a newline belongs to the new paragraph.
        int start = 0;
        for (int i = 0; i < draft.Length;) {
            if (draft[i] == '\r' || draft[i] == '\n') { start = ++i; continue; }
            start = i;
            while (i < draft.Length && !EndsSentence(draft,i)) i++;
            while (i < draft.Length && Break(draft[i]) && draft[i] != '\r' && draft[i] != '\n') i++;
            while (i < draft.Length && Closing(draft[i])) i++;
            int end = i;
            // A trailing space typed after a full stop still belongs to the previous sentence.
            // Keep it outside the range we select when accepting the suggestion.
            int trailing=end;
            while(trailing<draft.Length && (draft[trailing]==' ' || draft[trailing]=='\t')) trailing++;
            if (caret >= start && (caret <= end || (caret<=trailing &&
                (trailing==draft.Length || draft[trailing]=='\r' || draft[trailing]=='\n')))) {
                while (start < end && char.IsWhiteSpace(draft[start])) start++;
                while (end > start && char.IsWhiteSpace(draft[end-1])) end--;
                return end > start ? new DraftSentence(draft,start,end) : null;
            }
        }
        return null;
    }
}

// Events describe the IME operation. GetActiveComposition describes a cached
// range in the document, which Chromium can retain even after a commit.
internal sealed class QqComposition {
    sealed class Notice {
        internal bool Pending;
        internal string Text;
        internal long Time;
        internal string ResidualText;
        internal volatile string CommittedDraft;
    }
    Notice latest;
    readonly Func<string,bool> confirmCommitted;

    internal QqComposition() {}
    internal QqComposition(Func<string,bool> confirmCommitted) { this.confirmCommitted=confirmCommitted; }

    internal void Changed(bool pending,string text,long time,Func<string> readRange,Func<string> readDraft) {
        var notice=new Notice{Pending=pending && !string.IsNullOrEmpty(text),Text=text,Time=time};
        Volatile.Write(ref latest,notice);
        if(!notice.Pending) {
            // A finalized range can even look like pinyin in a mixed-language draft.
            // Bind that exception to the exact document and range seen at commit.
            notice.ResidualText=readRange();
            if(IsPhonetic(notice.ResidualText)) notice.CommittedDraft=readDraft();
        }
    }
    internal bool IsActive(Func<string> readRange,long now,Func<string> readDraft) {
        var notice=Volatile.Read(ref latest);
        string rangeText=readRange();
        if(notice!=Volatile.Read(ref latest)) return true;
        if(notice!=null && notice.Pending) {
            if(rangeText==notice.Text) return true;
            // Allow the range to catch up with a new event across the UIA calls.
            // Matching preedit stays active however long the user considers a candidate.
            if(now-notice.Time<Stopwatch.Frequency/4) return true;
            if(Interlocked.CompareExchange(ref latest,null,notice)!=notice) return true;
            notice=null;
        } else if(notice!=null) {
            var committed=notice.CommittedDraft;
            if(committed!=null) {
                if(rangeText==notice.ResidualText && readDraft()==committed)
                    return Volatile.Read(ref latest)!=notice;
                if(Interlocked.CompareExchange(ref latest,null,notice)!=notice) return true;
                notice=null;
            }
        }
        // A session can start mid-composition, and some providers omit events.
        // QQ reports the phonetic text even when its document offsets are wrong.
        // Inspect the whole range: a Latin initial alone is common in mixed drafts.
        if(!IsPhonetic(rangeText)) return false;
        // Only an unconfirmed, phonetic-looking range can be stale. An explicit
        // preedit above, or a new event during corroboration, always takes priority.
        if(confirmCommitted==null || !confirmCommitted(rangeText)) return true;
        return readRange()!=rangeText || Volatile.Read(ref latest)!=notice;
    }
    static bool IsPhonetic(string rangeText) {
        bool phonetic=false;
        foreach(char c in rangeText ?? "") {
            if((c>='a' && c<='z') || (c>='A' && c<='Z') ||
               (c>='\u3105' && c<='\u312f') || "üÜāáǎàēéěèīíǐìōóǒòūúǔùǖǘǚǜ".IndexOf(c)>=0) phonetic=true;
            else if(" '’12345ˉˊˇˋ˙".IndexOf(c)<0) return false;
        }
        return phonetic;
    }
}

internal sealed class QqEditor : DraftEditor {
    const int ClassProperty=30012;
    readonly IUIAutomationElement header,contact;
    readonly string conversation;
    QqEditor(IntPtr window, IUIAutomationElement input, IUIAutomationElement title, IUIAutomationElement selected,DraftDesktop desktop) : base(window,input,desktop) {
        header=title; contact=selected;
        conversation=header.CurrentName;
        // QQ exposes document ranges on TextPattern and IME state on TextEditPattern.
        if (Text==null || Composition==null || string.IsNullOrWhiteSpace(conversation)) throw new InvalidOperationException("无法确认当前 QQ 会话或输入法状态。");
    }
    static bool HasClass(IUIAutomationElement element,string name) {
        return element!=null && (element.CurrentClassName ?? "").Split(' ').Contains(name);
    }
    internal static bool IsQq(IntPtr window) {
        if (window==IntPtr.Zero || IsIconic(window) || !IsWindowVisible(window)) return false;
        try { using(var proc=Process.GetProcessById((int)Selection.Pid(window)))
            return string.Equals(proc.ProcessName,"QQ",StringComparison.OrdinalIgnoreCase);
        } catch(ArgumentException) { return false; }
    }
    internal static QqEditor TryOpen(IntPtr window,IUIAutomation api,IUIAutomationElement root,DraftDesktop desktop) {
        var input=api.GetFocusedElement();
        // The global UIA focus sometimes reports the desktop while QQ's own
        // provider correctly marks its focused editor. Scope the fallback to this window.
        if (!HasClass(input,"ExEditor-qq-msg-editor")) {
            var editorClass=api.CreatePropertyConditionEx(ClassProperty,"ExEditor-qq-msg-editor",(PropertyConditionFlags)2);
            var focused=api.CreatePropertyCondition(30008,true);
            input=root.FindFirst(TreeScope.TreeScope_Descendants,api.CreateAndCondition(editorClass,focused));
        }
        if (!HasClass(input,"ExEditor-qq-msg-editor") || input.CurrentIsPassword!=0 || input.CurrentHasKeyboardFocus==0) return null;
        // The Chrome renderer can live in a child process. Verify tree ancestry, not process-name heuristics.
        if(!InWindow(api,root,input)) return null;
        var title=root.FindFirst(TreeScope.TreeScope_Descendants,api.CreatePropertyCondition(ClassProperty,"chat-header__contact-name"));
        if(title==null) return null;
        var selected=root.FindFirst(TreeScope.TreeScope_Descendants,api.CreatePropertyConditionEx(ClassProperty,"recent-contact-item--selected",(PropertyConditionFlags)2));
        return new QqEditor(window,input,title,selected,desktop);
    }
    protected override bool SameEditor() {
        return desktop.Active(Window) && editor.CurrentIsOffscreen==0 && editor.CurrentHasKeyboardFocus!=0 &&
            editor.CurrentIsPassword==0 &&
            header.CurrentName==conversation && (contact==null || HasClass(contact,"recent-contact-item--selected"));
    }
}
