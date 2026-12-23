using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using F=System.Windows.Forms;

// A card, its glass backdrop and the typing indicator must never steal focus on show.
internal class Overlay : Window {
    [DllImport("user32")] static extern int GetWindowLong(IntPtr hwnd,int index);
    [DllImport("user32")] static extern int SetWindowLong(IntPtr hwnd,int index,int value);

    internal Overlay() {
        WindowStyle=WindowStyle.None;
        ResizeMode=ResizeMode.NoResize;
        ShowActivated=ShowInTaskbar=false;
        Topmost=AllowsTransparency=true;
        Background=Brushes.Transparent;
    }
    internal IntPtr ProtectFocus(bool protect, bool clickThrough=false) {
        const int ExStyle=-20, NoActivate=0x08000000, Transparent=0x20, ToolWindow=0x80;
        var helper=new WindowInteropHelper(this);
        var hwnd=protect ? helper.EnsureHandle() : helper.Handle;
        if(hwnd==IntPtr.Zero) return hwnd;
        int flags=GetWindowLong(hwnd,ExStyle);
        if(clickThrough) flags|=Transparent|ToolWindow;
        SetWindowLong(hwnd,ExStyle,protect ? flags|NoActivate : flags&~NoActivate);
        return hwnd;
    }
}

// One window for all modes. Only editing and direct selections need focus protection.
partial class App {
    Overlay card;
    TextBlock body, heading, headingIcon;
    ScrollViewer scroll;
    Button pin, configure;
    System.Windows.Shapes.Path tip;
    Point anchor;
    double selectionTop;
    bool pinned, spinning;
    FrameworkElement spinner;
    RotateTransform spinnerRotate;
    int copyAttempt;

    static Button AddAction(Panel row, string label, Action click, bool focusable=true) {
        var button=new Button { Content=label, Visibility=Visibility.Collapsed, Focusable=focusable };
        button.Click+=(s,e)=>click();
        row.Children.Add(button);
        return button;
    }
    void BuildCard() {
        var layout=View.Load<DockPanel>("Popup.xaml");
        card=new Overlay { Title="Glossa", Content=layout, Width=350, SizeToContent=SizeToContent.Height };
        tip=layout.Find<System.Windows.Shapes.Path>("Tip");
        body=layout.Find<TextBlock>("Body");
        scroll=layout.Find<ScrollViewer>("Scroll");
        spinner=layout.Find<FrameworkElement>("Spinner");
        spinnerRotate=layout.Find<RotateTransform>("SpinnerRotate");
        var row=layout.Find<WrapPanel>("Actions");
        heading=layout.Find<TextBlock>("TitleBlock");
        headingIcon=layout.Find<TextBlock>("HeadingIcon");
        layout.Find<StackPanel>("HeaderActions").Visibility=Visibility.Visible;
        pin=layout.OnClick("Pin",()=>{ SetPinned(!pinned); if(!pinned) Place(); });
        layout.OnClick("CloseCard",Dismiss);
        BindTranslationCard(layout,row);
        BindWritingCard(layout,row);
        var surface=layout.Find<Border>("Surface");
        var style=appearance ?? new GlassAppearance();
        style.Apply(surface,tip,body);
        if(SystemParameters.HighContrast) {
            shotCopy.Background=SystemColors.HighlightBrush;
            shotCopy.Foreground=SystemColors.HighlightTextBrush;
        } else if(style.Blur) PopupGlass.Attach(card,surface);
        // EnsureHandle can raise SourceInitialized before WPF attaches the visual tree.
        card.SourceInitialized+=(sender,e)=>{
            var handle=new WindowInteropHelper((Window)sender).Handle;
            HwndSource.FromHwnd(handle).AddHook(PopupMouseActivate);
        };
        card.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){e.Handled=true;Dismiss();}};
        card.SizeChanged+=(s,e)=>Place();
    }
    // Keep the original selection or editor focused while the user clicks a card.
    IntPtr PopupMouseActivate(IntPtr hwnd,int message,IntPtr w,IntPtr l,ref bool handled) {
        const int WM_MOUSEACTIVATE=0x0021, MA_NOACTIVATE=3;
        if(message!=WM_MOUSEACTIVATE || (writing==null && selectedRange==null)) return IntPtr.Zero;
        handled=true;
        return new IntPtr(MA_NOACTIVATE);
    }

    string CopyLabel(Button button){
        return button==writingCopy?"复制建议":button==copySource?"复制原文":button==shotCopy?"复制译文":"复制";
    }
    async void CopyText(string text, Button button){
        if(string.IsNullOrEmpty(text))return;
        var request=current;
        var attempt=++copyAttempt;
        if(button!=writingCopy) {
            var other=button==copy ? copySource : copy;
            other.Content=CopyLabel(other);
        }
        uint sequence=Selection.GetClipboardSequenceNumber();
        var result=Selection.TryCopyText(sink.Handle,text,sequence);
        // Yield to the UI while another app holds the clipboard. Only the most
        // recent click on the current card may retry or change its feedback.
        for(int i=1;result==Selection.CopyResult.Busy && i<=12;i++){
            button.Content="重试中…";
            await Task.Delay(Math.Min(250,i*30));
            if(current!=request || copyAttempt!=attempt)return;
            result=Selection.TryCopyText(sink.Handle,text,sequence);
        }
        if(current!=request || copyAttempt!=attempt)return;
        button.Content=result==Selection.CopyResult.Copied ? "已复制" :
            result==Selection.CopyResult.Busy ? "剪贴板忙" :
            result==Selection.CopyResult.Changed ? "请重新复制" : "复制失败";
        await Task.Delay(1200);
        if(current==request && copyAttempt==attempt)button.Content=CopyLabel(button);
    }
    void SetSpinner(bool active) {
        if(spinner==null || spinning==active) return;
        spinning=active;
        spinner.Visibility=View.Visible(active);
        spinnerRotate.BeginAnimation(RotateTransform.AngleProperty,active ?
            new DoubleAnimation(0,360,TimeSpan.FromMilliseconds(850)) { RepeatBehavior=RepeatBehavior.Forever } : null);
    }
    void ShowCard() {
        scroll.ScrollToTop();
        if(!card.IsVisible) {
            if(writing!=null) card.ProtectFocus(true);
            card.Show();
            if(writing==null) RegisterEscape();
            UpdateMouse();
        }
        card.UpdateLayout();
        Place();
    }
    static readonly ScaleTransform TipDown=new ScaleTransform(1,-1);
    void PointTip(bool above,double left) {
        DockPanel.SetDock(tip,above ? Dock.Bottom : Dock.Top);
        tip.RenderTransform=above ? TipDown : Transform.Identity;
        tip.Margin=new Thickness(Math.Max(12,Math.Min(left,card.ActualWidth-38)),0,0,0);
    }
    void Place() {
        if(card==null || !card.IsVisible) return;
        var src=PresentationSource.FromVisual(card);
        if(src==null || src.CompositionTarget==null) return;
        var transform=src.CompositionTarget.TransformFromDevice;
        if(writing!=null) { PlaceWriting(writing,transform); return; }
        if(!screenshotBounds.IsEmpty && PlaceScreenshot()) return;
        var area=F.Screen.FromPoint(new System.Drawing.Point((int)anchor.X,(int)anchor.Y)).WorkingArea;
        var point=transform.Transform(anchor);
        var work=Rect.Transform(new Rect(area.X,area.Y,area.Width,area.Height), transform);
        card.Left=Math.Max(work.Left,Math.Min(point.X-32,work.Right-card.ActualWidth));
        double above=transform.Transform(new Point(anchor.X,selectionTop)).Y;
        bool flip=point.Y+card.ActualHeight>work.Bottom && above-work.Top>work.Bottom-point.Y;
        card.Top=Math.Max(work.Top,Math.Min(flip ? above-card.ActualHeight : point.Y,work.Bottom-card.ActualHeight));
        PointTip(flip,point.X-card.Left-13);
    }
    void SetPinned(bool value) {
        pinned=value;
        pin.Content=pinned?"\uE77A":"\uE718";
        string label=pinned ? "取消固定" : writing==null ? "固定卡片" : "固定当前输入框内的卡片位置";
        pin.ToolTip=label;
        AutomationProperties.SetName(pin,label);
    }

    void ResetPopup() {
        copyAttempt++;
        copy=inlineCopy;
        SetPinned(false);
        ResetTerms();
        sourceWord.Text="";
        sourceWord.Visibility=inlineCopy.Visibility=shotFooter.Visibility=Visibility.Collapsed;
        writingFooter.Visibility=reasonRow.Visibility=Visibility.Collapsed;
        retry.Visibility=reselect.Visibility=configure.Visibility=Visibility.Collapsed;
        card.Width=350;
    }

    void SetResultType(double size, double height, FontWeight weight) {
        body.FontSize=size;
        body.LineHeight=height;
        body.FontWeight=weight;
    }
}
