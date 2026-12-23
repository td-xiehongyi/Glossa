using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

partial class App {
    Border writingFooter;
    StackPanel writingKeys;
    DockPanel reasonRow;
    TextBlock writingReason;
    Button writingCopy, writingTranslate, writingProofread, writingSkip, writingRetry;

    void BindWritingCard(DockPanel layout,WrapPanel row) {
        writingFooter=layout.Find<Border>("WritingFooter");
        writingKeys=layout.Find<StackPanel>("WritingKeys");
        if(SystemParameters.HighContrast) layout.Resources["CapBorder"]=SystemColors.WindowTextBrush;
        reasonRow=layout.Find<DockPanel>("ReasonRow");
        writingCopy=layout.OnClick("WritingCopy",()=>{
            var session=writing;
            if(session!=null && !session.Closed && !session.Replacing)
                CopyText(session.VisibleAnswer,writingCopy);
        });
        writingReason=layout.Find<TextBlock>("WritingReason");
        writingTranslate=AddAction(row,"中译英",()=>ChooseWritingMode(WritingMode.Translate),false);
        writingProofread=AddAction(row,"英文纠错",()=>ChooseWritingMode(WritingMode.Proofread),false);
        writingRetry=AddAction(row,"重试",()=>{ if(writing!=null) ChooseWritingMode(writing.Mode); },false);
        writingSkip=AddAction(row,"本次跳过",()=>{
            if(writing==null) return;
            writing.SkipProofreading=true;
            ChooseWritingMode(WritingMode.Idle);
        },false);
    }
    void ClearWritingCard() {
        if(card==null) return;
        SetSpinner(false); card.Hide();
        copyAttempt++;
        writingFooter.Visibility=reasonRow.Visibility=configure.Visibility=Visibility.Collapsed;
        writingTranslate.Visibility=writingProofread.Visibility=writingRetry.Visibility=writingSkip.Visibility=Visibility.Collapsed;
        writingReason.Text="";
        body.Inlines.Clear();
    }
    void ShowCorrection(WritingSuggestion suggestion) {
        body.Inlines.Clear();
        int position=0;
        var deleted=new System.Collections.Generic.List<string>();
        foreach(var change in suggestion.Changes) {
            if(change.Start>position) body.Inlines.Add(suggestion.Text.Substring(position,change.Start-position));
            if(change.Length==0) deleted.Add(change.Before);
            else {
                var run=new System.Windows.Documents.Run(change.After) {
                    FontWeight=FontWeights.Bold, TextDecorations=TextDecorations.Underline
                };
                if(!SystemParameters.HighContrast) run.Background=new SolidColorBrush(
                    Color.FromArgb(82,70,219,175));
                body.Inlines.Add(run);
            }
            position=change.Start+change.Length;
        }
        if(position<suggestion.Text.Length) body.Inlines.Add(suggestion.Text.Substring(position));
        writingReason.Text=(deleted.Count==0 ? "" : "删去「"+String.Join("、",deleted)+"」  ")+suggestion.Reason;
        reasonRow.Visibility=Visibility.Visible;
    }
    void ShowWriting(WritingSession s,string message,WritingSuggestion suggestion=null,
                     bool busy=false,bool missing=false,bool error=false) {
        if(s.Closed) return;
        if(s.Status!=null && s.Status.IsVisible) s.Status.Hide();
        if(card==null) BuildCard();
        s.VisibleAnswer=suggestion==null ? null : suggestion.Text;
        SetSpinner(busy);
        inlineCopy.Visibility=shotFooter.Visibility=retry.Visibility=Visibility.Collapsed;
        configure.Visibility=View.Visible(missing || error);
        writingRetry.Visibility=View.Visible(error);
        writingSkip.Visibility=View.Visible(missing);
        bool mixed=s.Pending!=null && EnglishProofreading.Mixed(s.Pending.Text);
        writingTranslate.Visibility=View.Visible(mixed && s.Mode!=WritingMode.Translate);
        writingProofread.Visibility=View.Visible(mixed && s.Mode!=WritingMode.Proofread);
        PresentWriting(s.Mode,suggestion!=null);
        if(suggestion!=null && suggestion.Changes!=null) ShowCorrection(suggestion);
        else body.Text=message;
        ShowCard();
    }
    void PresentWriting(WritingMode mode, bool available) {
        directionBox.Visibility=Visibility.Collapsed;
        heading.Text=mode==WritingMode.Proofread?"英文纠错":mode==WritingMode.Translate?"中译英":"写作预览";
        headingIcon.Text=mode==WritingMode.Proofread?"\uE73A":"\uE70F";
        card.Width=Math.Min(404,SystemParameters.WorkArea.Width);
        SetPinned(pinned);
        SetResultType(available ? 21 : 16,available ? 32 : 25,FontWeights.Normal);
        reasonRow.Visibility=Visibility.Collapsed;
        writingFooter.Visibility=View.Visible(available);
        writingCopy.Content="复制建议";
        writingKeys.Children.Clear();
        if(!available) return;
        bool bound=ShortcutEnabled(ReplaceAction);
        if(bound) writingKeys.Children.Add(new TextBlock {
            FontFamily=(FontFamily)writingKeys.FindResource("Symbols"), Text="\uE73E", FontSize=13,
            VerticalAlignment=VerticalAlignment.Center
        });
        writingKeys.Children.Add(new TextBlock {
            Text=bound?"采纳当前句":"请在设置中绑定采纳键", FontSize=14,
            Margin=new Thickness(4,0,6,0), VerticalAlignment=VerticalAlignment.Center
        });
        if(bound) writingKeys.AddKeys(ShortcutKeys(ReplaceAction));
    }
    void PlaceWriting(WritingSession s,Matrix transform) {
        if(s.Bounds.IsEmpty || card.ActualWidth<=0 || card.ActualHeight<=0) return;
        var work=WritingWorkArea(s.CaretBounds.IsEmpty?s.Bounds:s.CaretBounds);
        var area=Rect.Transform(work,transform);
        if(pinned){
            // A refreshed suggestion can be taller. Keep even a pinned card inside the work area.
            card.Top=Math.Max(area.Top,Math.Min(card.Top,area.Bottom-card.ActualHeight));
            card.Left=Math.Max(area.Left,Math.Min(card.Left,area.Right-card.ActualWidth));
            return;
        }
        var bounds=Rect.Transform(s.Bounds,transform);
        var caret=Rect.Transform(s.CaretBounds,transform);
        var place=WritingPlacement.Calculate(bounds,caret,area,card.ActualWidth,card.ActualHeight);
        card.Left=place.Left; card.Top=place.Top;
        PointTip(!place.Below,place.TipLeft);
    }
    static Rect WritingWorkArea(Rect anchor) {
        var screen=System.Windows.Forms.Screen.FromRectangle(System.Drawing.Rectangle.FromLTRB(
            (int)Math.Floor(anchor.Left),(int)Math.Floor(anchor.Top),(int)Math.Ceiling(anchor.Right),(int)Math.Ceiling(anchor.Bottom)));
        var work=screen.WorkingArea;
        return new Rect(work.Left,work.Top,work.Width,work.Height);
    }
    // Keep session feedback separate from the actionable card. The badge is
    // click-through and cannot take focus or intercept clicks on text behind it.
    sealed class WritingStatus : Overlay {
        readonly TextBlock label;
        readonly HwndSource source;
        internal WritingStatus() {
            Title="译澈 · 写作状态";
            IsHitTestVisible=false; Focusable=false;
            Width=96; Height=27; UseLayoutRounding=true;
            bool contrast=SystemParameters.HighContrast;
            var row=new StackPanel {Orientation=Orientation.Horizontal,
                HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
            row.Children.Add(new System.Windows.Shapes.Ellipse {
                Width=7,Height=7,Margin=new Thickness(0,0,6,0),
                Fill=contrast ? SystemColors.WindowTextBrush : new SolidColorBrush(Color.FromRgb(18,142,108))});
            label=new TextBlock {FontFamily=new FontFamily("Microsoft YaHei UI"),FontSize=12,
                Foreground=contrast ? SystemColors.WindowTextBrush : new SolidColorBrush(Color.FromRgb(28,61,78))};
            row.Children.Add(label);
            Content=new Border {Child=row,CornerRadius=new CornerRadius(14),BorderThickness=new Thickness(1),
                Background=contrast ? SystemColors.WindowBrush : new SolidColorBrush(Color.FromArgb(248,244,250,252)),
                BorderBrush=contrast ? SystemColors.WindowTextBrush : new SolidColorBrush(Color.FromRgb(181,208,218))};
            source=HwndSource.FromHwnd(ProtectFocus(true,clickThrough:true));
        }
        internal void Update(Rect bounds,Rect caret,bool composing,bool checking) {
            string message=composing ? "等待上屏" : checking ? "英文检查中" : "写作已开启";
            if(label.Text!=message) label.Text=message;
            var transform=source.CompositionTarget.TransformFromDevice;
            var anchor=caret.IsEmpty?bounds:caret;
            var place=WritingPlacement.Calculate(Rect.Transform(anchor,transform),Rect.Transform(caret,transform),
                Rect.Transform(WritingWorkArea(anchor),transform),Width,Height);
            Left=place.Left; Top=place.Top;
            if(!IsVisible) Show();
        }
    }
}

internal struct WritingPlacement {
    internal double Left,Top,TipLeft;
    internal bool Below;

    internal static Rect VisibleCaret(Rect bounds,Rect caret) {
        return !caret.IsEmpty && caret.Width>0 && caret.Height>0 && bounds.Contains(caret) ? caret : Rect.Empty;
    }
    internal static bool CaretMoved(Rect last,Rect next) {
        if(last.IsEmpty || next.IsEmpty) return last!=next;
        return Math.Abs(next.Top-last.Top)>=Math.Max(2,Math.Min(last.Height,next.Height)/2) ||
               Math.Abs(next.Left-last.Left)>=16;
    }
    static double Clamp(double value,double min,double max) { return Math.Max(min,Math.Min(value,max)); }
    internal static WritingPlacement Calculate(Rect bounds,Rect caret,Rect area,double width,double height) {
        // Even a single-line composer may span the entire window. Keep the tip on
        // the insertion point, and keep a short draft under the left edge of the card.
        var active=VisibleCaret(bounds,caret);
        bool tracked=!active.IsEmpty && area.Contains(active);
        var anchor=tracked ? active : bounds;
        double center=anchor.Left+anchor.Width/2;
        double preferred=center-width/2;
        if(bounds.Width>width) {
            if(tracked) preferred=Clamp(center-width*.75,bounds.Left,bounds.Right-width);
            else { preferred=bounds.Left; center=bounds.Left+22; }
        }
        double left=Clamp(preferred,area.Left,area.Right-width);
        double above=anchor.Top-height-6;
        bool below=above<area.Top && area.Bottom-anchor.Bottom>anchor.Top-area.Top;
        return new WritingPlacement {
            Left=left, Top=Clamp(below?anchor.Bottom+6:above,area.Top,area.Bottom-height), Below=below,
            TipLeft=Clamp(center-left-8,12,width-38)
        };
    }
}
