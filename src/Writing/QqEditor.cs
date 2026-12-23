using System;
using System.Linq;
using QQAutomation;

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
        return window!=IntPtr.Zero && !Desktop.IsIconic(window) && Desktop.IsWindowVisible(window)
            && Desktop.ProcessName(Desktop.Pid(window))=="qq";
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
