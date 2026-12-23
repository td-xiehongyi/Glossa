using System;
using System.Diagnostics;
using System.Threading;
using System.Linq;

internal sealed class DraftSentence {
    internal readonly string Draft, Text;
    internal readonly int Start;
    internal DraftSentence(string draft, int start, int end) {
        Draft = draft; Start = start; Text = draft.Substring(start, end - start);
    }
    internal static bool ValidReplacement(string text) {
        return !string.IsNullOrWhiteSpace(text) && text.Length<=8000 && !text.Any(char.IsControl);
    }
    internal string ReplaceWith(string text) { return Draft.Remove(Start,Text.Length).Insert(Start,text); }
    internal bool Matches(DraftSentence next) {
        return next != null && Draft == next.Draft && Start == next.Start && Text == next.Text;
    }
    static bool Break(char c) { return "。！？!?．.\r\n".IndexOf(c) >= 0; }
    static bool EndsSentence(string draft,int i) {
        if(draft[i]!='.' || i+1==draft.Length) return Break(draft[i]);
        char next=draft[i+1];
        if(i>0 && draft[i-1]<128 && next<128 && char.IsLetterOrDigit(draft[i-1]) && char.IsLetterOrDigit(next)) return false;
        if(next!=' ') return true;
        int start=i;
        while(start>0 && i-start<5 && (char.IsLetter(draft[start-1]) || draft[start-1]=='.')) start--;
        switch(draft.Substring(start,i-start).ToLowerInvariant()) {
            case "mr": case "mrs": case "ms": case "dr": case "prof": case "e.g": case "i.e": return false;
            default: return true;
        }
    }
    static bool Closing(char c) { return "\"”’」』】）)]".IndexOf(c) >= 0; }
    internal static DraftSentence At(string draft, int caret) {
        if (caret < 0 || caret > draft.Length) return null;
        // Empty space after a newline belongs to the new paragraph.
        for (int i = 0; i < draft.Length;) {
            if (draft[i] == '\r' || draft[i] == '\n') { i++; continue; }
            int start = i;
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
        internal string Text, ResidualText;
        internal long Time;
        internal volatile string CommittedDraft;
    }
    Notice latest;
    readonly Func<string,bool> confirmCommitted;

    internal QqComposition() {}
    internal QqComposition(Func<string,bool> confirmCommitted) { this.confirmCommitted=confirmCommitted; }

    internal void Changed(bool pending,string text,long time,Func<string> readRange,Func<string> readDraft) {
        var notice=new Notice{Pending=pending && !string.IsNullOrEmpty(text),Text=text,Time=time};
        Volatile.Write(ref latest,notice);
        if(notice.Pending) return;
        // A committed pinyin-like range is only valid for that exact document.
        notice.ResidualText=readRange();
        if(IsPhonetic(notice.ResidualText)) notice.CommittedDraft=readDraft();
    }
    internal bool IsActive(Func<string> readRange,long now,Func<string> readDraft) {
        var notice=Volatile.Read(ref latest);
        string rangeText=readRange();
        if(notice!=Volatile.Read(ref latest)) return true;
        if(notice!=null) {
            var committed=notice.CommittedDraft;
            if(notice.Pending) {
                // Allow the range to catch up. Matching preedit stays active indefinitely.
                if(rangeText==notice.Text || now-notice.Time<Stopwatch.Frequency/4) return true;
            } else if(committed!=null && rangeText==notice.ResidualText && readDraft()==committed) {
                return Volatile.Read(ref latest)!=notice;
            }
            if(notice.Pending || committed!=null) {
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
