using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

// The three cards share a window so they never stack or steal the editor's focus.
// Keep the source/translation and editing session as the only sources of content.
partial class App {
    bool pinned;
    Button pin, inlineCopy, shotCopy, writingCopy, more;
    Border directionBox, shotFooter, writingFooter;
    TextBlock heading, headingIcon, sourceWord;
    StackPanel writingKeys;
    DockPanel reasonRow, ocrSection;

    void BindPopup(DockPanel layout, WrapPanel row) {
        heading=(TextBlock)layout.FindName("TitleBlock");
        headingIcon=(TextBlock)layout.FindName("HeadingIcon");
        sourceWord=(TextBlock)layout.FindName("SourceWord");
        directionBox=(Border)layout.FindName("DirectionBox");
        language=(Button)layout.FindName("Direction");
        language.Click+=(s,e)=>{
            if(source==null || writing!=null) return;
            target=target=="中文"?"英文":"中文";
            RunTranslation();
        };
        ((StackPanel)layout.FindName("HeaderActions")).Visibility=Visibility.Visible;
        pin=(Button)layout.FindName("Pin");
        pin.Click+=(s,e)=>{ SetPinned(!pinned); if(!pinned) Place(); };
        var close=(Button)layout.FindName("CloseCard");
        close.Click+=(s,e)=>Dismiss();
        pin.Focusable=close.Focusable=false;
        inlineCopy=(Button)layout.FindName("InlineCopy");
        shotCopy=(Button)layout.FindName("ShotCopy");
        copy=inlineCopy;
        inlineCopy.Click+=(s,e)=>CopyText(answer,inlineCopy);
        shotCopy.Click+=(s,e)=>CopyText(answer,shotCopy);
        shotFooter=(Border)layout.FindName("ShotFooter");
        retry=Action("重试",RunTranslation);
        configure=Action("引擎设置",()=>ShowSettingsPage(true));
        configure.Visibility=retry.Visibility=Visibility.Collapsed;
        row.Children.Add(retry);
        row.Children.Add(configure);
        writingFooter=(Border)layout.FindName("WritingFooter");
        writingKeys=(StackPanel)layout.FindName("WritingKeys");
        reasonRow=(DockPanel)layout.FindName("ReasonRow");
        writingCopy=(Button)layout.FindName("WritingCopy");
        writingCopy.Click+=(s,e)=>{
            var session=writing;
            if(session!=null && !session.Closed && !session.Replacing)
                CopyText(session.VisibleAnswer,writingCopy);
        };
        if(SystemParameters.HighContrast) {
            headingIcon.Foreground=SystemColors.WindowTextBrush;
            shotCopy.Background=SystemColors.HighlightBrush;
            shotCopy.Foreground=SystemColors.HighlightTextBrush;
        }
    }

    void SetPinned(bool value) {
        pinned=value;
        pin.Content=pinned?"\uE77A":"\uE718";
        string label=writing==null ? "固定卡片" : "固定当前输入框内的卡片位置";
        if(pinned) label="取消固定";
        pin.ToolTip=label;
        AutomationProperties.SetName(pin,label);
    }

    void ResetPopup() {
        copyAttempt++;
        copy=inlineCopy;
        SetPinned(false);
        ResetTerms();
        sourceWord.Text="";
        sourceWord.Visibility=Visibility.Collapsed;
        inlineCopy.Visibility=shotFooter.Visibility=writingFooter.Visibility=Visibility.Collapsed;
        retry.Visibility=reselect.Visibility=configure.Visibility=Visibility.Collapsed;
        reasonRow.Visibility=Visibility.Collapsed;
        card.Width=350;
    }

    void SetResultType(double size, double height, FontWeight weight) {
        body.FontSize=size;
        body.LineHeight=height;
        body.FontWeight=weight;
    }

    void PresentTranslation() {
        bool ready=answer!=null;
        bool word=ready && !isScreenshot && source!=null && source.Length<=36 &&
            (source.Trim().Length<=6 || !System.Text.RegularExpressions.Regex.IsMatch(source,@"[\u3400-\u9fff]")) &&
            System.Text.RegularExpressions.Regex.IsMatch(source.Trim(),@"^[\p{L}][\p{L}\p{M}'’\-]*$");
        heading.Text=isScreenshot?"截图翻译":"划词翻译";
        headingIcon.Text=isScreenshot?"\uE924":"\uE8C1";
        sourceWord.Text=word ? source.Trim() : "";
        sourceWord.Visibility=word ? Visibility.Visible : Visibility.Collapsed;
        directionBox.Visibility=source==null ? Visibility.Collapsed : Visibility.Visible;
        language.Content=target=="英文"?"中 → 英":"英 → 中";
        language.ToolTip=target=="英文"?"改为译成中文":"改为译成英文";
        AutomationProperties.SetName(language,language.Content+"，"+language.ToolTip);
        retry.Visibility=configure.Visibility=Visibility.Collapsed;
        inlineCopy.Visibility=ready && !isScreenshot ? Visibility.Visible : Visibility.Collapsed;
        shotFooter.Visibility=ready && isScreenshot ? Visibility.Visible : Visibility.Collapsed;
        copy=isScreenshot ? shotCopy : inlineCopy;
        shotCopy.Visibility=Visibility.Visible;
        copy.Content=CopyLabel(copy);
        if(word && answer.Length<=16) SetResultType(27,36,FontWeights.Bold);
        else if(ready && target=="中文" && !isScreenshot && answer.Length>10) {
            if(answer.Length<=24) SetResultType(19,29,FontWeights.Medium);
            else SetResultType(17,26,FontWeights.Normal);
        } else if(ready && answer.Length<=32) SetResultType(23,34,FontWeights.SemiBold);
        else SetResultType(17,26,FontWeights.Normal);
        RefreshScreenshotCard();
        ShowTranslationTools();
        if(ready && answer.Length>160)
            card.Width=Math.Min(480,SystemParameters.WorkArea.Width);
    }

    void PresentWriting(WritingMode mode, bool available) {
        directionBox.Visibility=Visibility.Collapsed;
        heading.Text=mode==WritingMode.Proofread?"英文纠错":mode==WritingMode.Translate?"中译英":"写作预览";
        headingIcon.Text=mode==WritingMode.Proofread?"\uE73A":"\uE70F";
        card.Width=Math.Min(404,SystemParameters.WorkArea.Width);
        SetPinned(pinned);
        SetResultType(available ? 21 : 16,available ? 32 : 25,FontWeights.Normal);
        reasonRow.Visibility=Visibility.Collapsed;
        writingFooter.Visibility=available ? Visibility.Visible : Visibility.Collapsed;
        writingCopy.Content="复制建议";
        writingKeys.Children.Clear();
        if(!available) return;
        var ink=body.Foreground;
        bool bound=actionRegistered[ReplaceAction];
        if(bound) {
            writingKeys.Children.Add(new TextBlock {
                FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),Text="\uE73E",FontSize=13,
                Foreground=ink,VerticalAlignment=VerticalAlignment.Center
            });
        }
        writingKeys.Children.Add(new TextBlock {
            Text=bound?"采纳当前句":"请在设置中绑定采纳键",FontSize=14,
            Margin=new Thickness(4,0,6,0),Foreground=ink,VerticalAlignment=VerticalAlignment.Center
        });
        if(!bound) return;
        uint mask=actionMods[ReplaceAction];
        foreach(string key in new[]{(mask&2)!=0?"Ctrl":null,(mask&1)!=0?"Alt":null,
            (mask&4)!=0?"Shift":null,KeyName(actionKeys[ReplaceAction])}) {
            if(key==null) continue;
            if(writingKeys.Children.Count>2) writingKeys.Children.Add(new TextBlock {
                Text="+",Foreground=ink,Margin=new Thickness(2,0,2,0),VerticalAlignment=VerticalAlignment.Center
            });
            writingKeys.Children.Add(new Border {
                BorderBrush=SystemParameters.HighContrast ? SystemColors.WindowTextBrush : new SolidColorBrush(Color.FromRgb(147,172,201)),
                BorderThickness=new Thickness(1,1,1,2),CornerRadius=new CornerRadius(4),
                Padding=new Thickness(5,1,5,1),VerticalAlignment=VerticalAlignment.Center,
                Child=new TextBlock { Text=key,Foreground=ink,FontSize=13,FontWeight=FontWeights.SemiBold }
            });
        }
    }
}
