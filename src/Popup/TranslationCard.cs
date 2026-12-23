using System;
using System.ComponentModel;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using D=System.Drawing;

partial class App {
    TextBlock sourceWord, sourceText, termOrigin, termDetails, contextStatus;
    Button copy, inlineCopy, shotCopy, copySource, more, retry, reselect, language, contextAction, saveTerm;
    Border directionBox, shotFooter, contextBar;
    Expander sourcePanel, termList;
    DockPanel ocrSection;
    bool termSaved;

    void BindTranslationCard(DockPanel layout, WrapPanel row) {
        sourceWord=layout.Find<TextBlock>("SourceWord");
        directionBox=layout.Find<Border>("DirectionBox");
        language=layout.OnClick("Direction",()=>{
            if(source==null || writing!=null) return;
            target=target=="中文"?"英文":"中文";
            RunTranslation();
        });
        copy=inlineCopy=layout.OnClick("InlineCopy",()=>CopyText(answer,inlineCopy));
        shotCopy=layout.OnClick("ShotCopy",()=>CopyText(answer,shotCopy));
        shotFooter=layout.Find<Border>("ShotFooter");
        retry=AddAction(row,"重试",RunTranslation);
        configure=AddAction(row,"引擎设置",()=>ShowSettingsPage(true));
        reselect=AddAction(row,"重新框选",BeginScreenshot);
        termOrigin=layout.Find<TextBlock>("TermOrigin");
        termDetails=layout.Find<TextBlock>("TermDetails");
        termList=layout.Find<Expander>("TermList");
        contextBar=layout.Find<Border>("ContextBar");
        contextStatus=layout.Find<TextBlock>("ContextStatus");
        contextAction=layout.OnClick("ContextAction",RequestContext);
        saveTerm=layout.OnClick("SaveTerm",QuickSaveTerm);
        sourcePanel = layout.Find<Expander>("OcrSource");
        sourceText = layout.Find<TextBlock>("OcrBody");
        ocrSection = layout.Find<DockPanel>("OcrSection");
        copySource=layout.OnClick("CopySource",()=>CopyText(source,copySource));
        more=layout.OnClick("More",()=>{
            bool open = retry.Visibility != Visibility.Visible;
            retry.Visibility = reselect.Visibility = View.Visible(open);
            more.ToolTip = open ? "收起操作" : "更多操作";
        });
    }
    void RefreshScreenshotCard() {
        bool haveText = isScreenshot && !String.IsNullOrEmpty(source);
        card.Width = Math.Min(isScreenshot ? 404 : 350, SystemParameters.WorkArea.Width);
        ocrSection.Visibility = copySource.Visibility = sourcePanel.Visibility = View.Visible(haveText);
        sourceText.Text = haveText ? source : "";
        copySource.Content = CopyLabel(copySource);
        retry.Content = isScreenshot && answer != null ? "重新翻译" : "重试";
        more.ToolTip = "更多操作";
        retry.Visibility = reselect.Visibility = Visibility.Collapsed;
    }
    void ResetTerms() {
        terms=initialTerms=null;
        initialAnswer=null;
        readingContext=false;
        termSaved=false;
        if(contextBar==null) return;
        contextBar.Visibility=termList.Visibility=contextStatus.Visibility=saveTerm.Visibility=Visibility.Collapsed;
        termList.IsExpanded=false;
        termDetails.Text=termOrigin.Text=contextStatus.Text="";
    }
    static readonly char[] TermSentenceMarks = {'.', '!', '?', '。', '！', '？', '\r', '\n'};
    bool TryTermPair(out string en, out string zh) {
        en=zh=null;
        if(answer==null || writing!=null || String.IsNullOrWhiteSpace(source)) return false;
        string s=source.Trim(), a=answer.Trim();
        if(s.Length==0 || a.Length==0 || s.Length>48 || a.Length>48) return false;
        if(s.IndexOfAny(TermSentenceMarks)>=0 || a.IndexOfAny(TermSentenceMarks)>=0) return false;
        en=target=="中文" ? s : a;
        zh=target=="中文" ? a : s;
        return Glossary.CanSavePair(en, zh);
    }
    void QuickSaveTerm() {
        string en, zh;
        if(termSaved || readingContext || !TryTermPair(out en, out zh)) return;
        try {
            bool added=Glossary.Upsert(GlossaryPath, en, zh);
            termSaved=true;
            ShowTranslationTools();
            ContextNote(added ? "已加入个人术语：" + en + " → " + zh : "已更新个人术语：" + en + " → " + zh);
        } catch(Exception ex) {
            ContextNote("保存术语失败：" + ex.Message);
        }
    }
    void ShowTranslationTools() {
        bool allow=CanRequestContext, showTerms=answer!=null && writing==null && terms!=null;
        string label=showTerms ? terms.Label : "";
        termDetails.Text=showTerms ? terms.Details ?? "" : "";
        termList.Visibility=View.Visible(showTerms && terms.HasDetails);
        termOrigin.Text=termSaved ? "个人术语"
            : initialAnswer!=null ? (label=="" ? "已结合上下文" : "已结合上下文 · "+label)
            : allow && label=="" ? "仅用选区" : label;
        contextAction.Visibility=View.Visible(allow);
        contextAction.IsEnabled=!readingContext;
        contextAction.Content=initialAnswer!=null ? "仅看选区" : readingContext ? "分析中…" : "结合上下文";
        contextAction.ToolTip=initialAnswer!=null ? "恢复刚才的选区译文" :
            "仅读取原选区同段前后各最多 160 个字符，在本机分析，不保存段落。";
        string en, zh;
        bool alreadyPersonal=showTerms && terms.Exact!=null && terms.Label=="个人术语";
        bool canSave=!alreadyPersonal && TryTermPair(out en, out zh);
        saveTerm.Visibility=View.Visible(canSave || termSaved);
        saveTerm.IsEnabled=canSave && !termSaved && !readingContext;
        saveTerm.Content=termSaved ? "已收藏" : "+ 术语";
        contextBar.Visibility=View.Visible(allow || termOrigin.Text!="" || saveTerm.Visibility==Visibility.Visible);
        ContextNote(showTerms ? terms.Warning : null);
    }
    void ContextNote(string message) {
        contextStatus.Text=message??"";
        contextStatus.Visibility=View.Visible(!String.IsNullOrEmpty(message));
    }

    void Display(string message) {
        if(card==null) BuildCard();
        SetSpinner(false);
        body.Text=message;
        PresentTranslation();
        ShowCard();
    }
    void PresentTranslation() {
        bool ready=answer!=null;
        string text=source==null ? "" : source.Trim();
        bool word=ready && !isScreenshot && text.Length>0 && source.Length<=36 &&
            (text.Length<=6 || !Regex.IsMatch(text,@"[\u3400-\u9fff]")) &&
            Regex.IsMatch(text,@"^[\p{L}][\p{L}\p{M}'’\-]*$");
        heading.Text=isScreenshot?"截图翻译":"划词翻译";
        headingIcon.Text=isScreenshot?"\uE924":"\uE8C1";
        sourceWord.Text=word ? text : "";
        sourceWord.Visibility=View.Visible(word);
        directionBox.Visibility=View.Visible(source!=null);
        language.Content=target=="英文"?"中 → 英":"英 → 中";
        language.ToolTip=target=="英文"?"改为译成中文":"改为译成英文";
        AutomationProperties.SetName(language,language.Content+"，"+language.ToolTip);
        configure.Visibility=Visibility.Collapsed;
        inlineCopy.Visibility=View.Visible(ready && !isScreenshot);
        shotFooter.Visibility=View.Visible(ready && isScreenshot);
        copy=isScreenshot ? shotCopy : inlineCopy;
        copy.Content=CopyLabel(copy);
        bool prose=ready && target=="中文" && !isScreenshot && answer.Length>10;
        if(word && answer.Length<=16) SetResultType(27,36,FontWeights.Bold);
        else if(prose && answer.Length<=24) SetResultType(19,29,FontWeights.Medium);
        else if(ready && !prose && answer.Length<=32) SetResultType(23,34,FontWeights.SemiBold);
        else SetResultType(17,26,FontWeights.Normal);
        RefreshScreenshotCard();
        ShowTranslationTools();
        if(ready && answer.Length>160) card.Width=Math.Min(480,SystemParameters.WorkArea.Width);
    }

    bool PlaceScreenshot() {
        var hwnd = new WindowInteropHelper(card).Handle;
        D.Rectangle rect, work;
        try {
            rect = ScreenPixels.CardRectangle(hwnd);
            work = ScreenPixels.WorkArea(screenshotBounds);
        } catch (Win32Exception) { return false; }
        if (rect.Width < 1 || rect.Height < 1 || card.ActualWidth <= 0) return false;
        bool above;
        double scale = rect.Width / card.ActualWidth;
        var location = ScreenshotOcr.Place(screenshotBounds, work, rect.Size, scale, out above);
        tip.Visibility = location.Y < screenshotBounds.Bottom && location.Y + rect.Height > screenshotBounds.Top
            ? Visibility.Hidden : Visibility.Visible;
        PointTip(above,(screenshotBounds.Left-location.X)/scale+13);
        return rect.Location == location || ScreenPixels.MoveCard(hwnd, location);
    }
}
