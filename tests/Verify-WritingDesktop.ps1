param(
    [string]$Exe=(Join-Path $PSScriptRoot '..\Glossa.exe'),
    [switch]$MissingModel, [switch]$DefaultHotkeys,
    [string]$Preview, [string]$HostDirectory
)
# Run in Windows PowerShell 5.1 STA on an interactive desktop. Uses a dedicated editor and an
# isolated copy of the app's configuration. Never opens a chat or reads/writes clipboard content.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationCore,PresentationFramework,WindowsBase,UIAutomationClient,UIAutomationTypes,System.Net.Http,System.Web.Extensions
$binary=(Resolve-Path -LiteralPath $Exe).Path
if($HostDirectory){
    $asm=[Reflection.Assembly]::LoadFrom($binary)
    $type=$asm.GetType('App',$true)
    $private=[Reflection.BindingFlags]'NonPublic,Instance'
    $app=[Activator]::CreateInstance($type)
    $type.GetField('config',$private).SetValue($app,[IO.Path]::Combine($HostDirectory,'hotkey.txt'))
    if($MissingModel){
        Add-Type -Path "$PSScriptRoot\ModelSetupFixture.cs" -ReferencedAssemblies 'System.Net.Http.dll','System.dll','System.Core.dll'
        $mock=[ModelSetupFixture]::new()
        $client=[Net.Http.HttpClient]::new($mock)
        $client.BaseAddress=[uri]'http://127.0.0.1:1/'
        $translator=$type.GetField('translator',$private).GetValue($app)
        $http=$translator.GetType().GetField('http',$private)
        $http.GetValue($translator).Dispose()
        $http.SetValue($translator,$client)
    }
    $watch=[Windows.Threading.DispatcherTimer]::new()
    $watch.Interval=[TimeSpan]::FromMilliseconds(120)
    $start=[Diagnostics.Stopwatch]::StartNew()
    $watch.Add_Tick({
        if($start.Elapsed.TotalSeconds -gt 90 -or [IO.File]::Exists("$HostDirectory\stop")){
            $watch.Stop()
            if($MissingModel){[IO.File]::WriteAllText("$HostDirectory\pulls.txt","$($mock.Pulls)")}
            $app.Shutdown()
            return
        }
        if(![IO.File]::Exists("$HostDirectory\ready")){
            $registered=$type.GetField('actionRegistered',$private).GetValue($app)
            [IO.File]::WriteAllText("$HostDirectory\ready",($registered -join ','))
        }
        if(!$MissingModel -and ![IO.File]::Exists("$HostDirectory\checked")){
            $session=$type.GetField('writing',$private).GetValue($app)
            if($session){
                $state=$session.GetType()
                $sentence=$state.GetField('Pending',$private).GetValue($session)
                if($sentence -and $sentence.GetType().GetField('Text',$private).GetValue($sentence) -ceq 'hello' -and
                   $state.GetField('Attempted',$private).GetValue($session) -and
                   !$state.GetField('Translating',$private).GetValue($session) -and
                   !$state.GetField('Present',$private).GetValue($session)){
                    [IO.File]::WriteAllText("$HostDirectory\checked",'1')
                }
            }
        }
        if(!$Preview -or [IO.File]::Exists($Preview)){return}
        $popup=$type.GetField('card',$private).GetValue($app)
        if(!$popup -or !$popup.IsVisible){return}
        $label=$popup.Content.FindName('Body')
        if((($label.Inlines | ForEach-Object {$_.Text}) -join '') -cne 'He went to school yesterday.'){return}
        $marked=@($label.Inlines|Where-Object {$_.Text -ceq 'went' -and $_.TextDecorations.Count -ne 0})
        if($marked.Count -ne 1){return}
        $popup.UpdateLayout()
        $bmp=[Windows.Media.Imaging.RenderTargetBitmap]::new([int]$popup.ActualWidth*2,[int]$popup.ActualHeight*2,192,192,[Windows.Media.PixelFormats]::Pbgra32)
        $bmp.Render($popup)
        $encoder=[Windows.Media.Imaging.PngBitmapEncoder]::new()
        $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bmp))
        $file=[IO.File]::Open($Preview,'CreateNew','Write')
        try{$encoder.Save($file)}finally{$file.Dispose()}
    })
    $watch.Start()
    [void]$app.Run()
    return
}
if($DefaultHotkeys -and (Get-Process -Name 'Glossa','译澈' -ErrorAction SilentlyContinue)){throw 'Default keys require no other Glossa instance'}
if($Preview -and (Test-Path -LiteralPath $Preview)){throw 'Use a new preview filename'}
$dir=Join-Path $env:TEMP ('GlossaWritingTest-'+[Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($dir)
[IO.File]::WriteAllText("$dir\engine.txt",'argos')
[IO.File]::WriteAllText("$dir\hotkey.txt",'7,117')
if(!$DefaultHotkeys){
    [IO.File]::WriteAllText("$dir\writing-preview.txt",'7,120')
    [IO.File]::WriteAllText("$dir\writing-replace.txt",'7,121')
    [IO.File]::WriteAllText("$dir\screenshot.txt",'7,122')
}
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class WritingHarness {
    [DllImport("user32")]public static extern uint GetClipboardSequenceNumber();
    [DllImport("user32")]public static extern IntPtr GetForegroundWindow();
    [DllImport("user32")]static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("kernel32")]static extern uint GetCurrentThreadId();
    [DllImport("user32")]static extern uint GetWindowThreadProcessId(IntPtr w,out uint pid);
    [DllImport("user32")]static extern bool AttachThreadInput(uint a,uint b,bool at);
    [DllImport("user32")]static extern void keybd_event(byte key,byte scan,uint flags,UIntPtr extra);
    [DllImport("user32")]static extern short GetAsyncKeyState(int key);
    [DllImport("user32")]static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32",CharSet=CharSet.Unicode)]static extern int GetWindowText(IntPtr hwnd,StringBuilder text,int max);
    delegate bool Callback(IntPtr hwnd,IntPtr data);
    [DllImport("user32")]static extern bool EnumWindows(Callback callback,IntPtr data);
    [DllImport("user32")]public static extern int GetWindowLong(IntPtr hwnd,int index);
    public static IntPtr Popup(int pid) {return FindVisible(pid,"Glossa");}
    public static IntPtr Badge(int pid) {return FindVisible(pid,"译澈 · 写作状态");}
    static IntPtr FindVisible(int pid,string requested) {
        var result=IntPtr.Zero;
        EnumWindows((w,ignored)=>{
            uint id; GetWindowThreadProcessId(w,out id);
            if(id==pid && IsWindowVisible(w)) {
                var title=new StringBuilder(40); GetWindowText(w,title,40);
                if(title.ToString()==requested) result=w;
            }
            return true;
        },IntPtr.Zero);
        return result;
    }
    [StructLayout(LayoutKind.Sequential)] struct Pt {internal int X,Y;}
    [DllImport("user32")]static extern bool SetPhysicalCursorPos(int x,int y);
    [DllImport("user32")]static extern bool GetPhysicalCursorPos(out Pt cur);
    [DllImport("user32")]static extern IntPtr WindowFromPhysicalPoint(Pt p);
    [DllImport("user32")]static extern void mouse_event(uint flags,uint x,uint y,uint data,UIntPtr extra);
    public static void Click(IntPtr hwnd,int x,int y) {
        var hit=new Pt{X=x,Y=y};
        Pt previous,actual;
        if(hwnd==IntPtr.Zero || WindowFromPhysicalPoint(hit)!=hwnd || !GetPhysicalCursorPos(out previous))
            throw new Exception("Test control not visible");
        if(GetAsyncKeyState(1)<0 || GetAsyncKeyState(2)<0 || !SetPhysicalCursorPos(x,y))
            throw new Exception("Cursor unavailable");
        try {
            if(!GetPhysicalCursorPos(out actual) || actual.X!=x || actual.Y!=y || WindowFromPhysicalPoint(hit)!=hwnd)
                throw new Exception("Test control moved");
            mouse_event(2,0,0,0,UIntPtr.Zero); mouse_event(4,0,0,0,UIntPtr.Zero);
            // Let the other WPF dispatcher process the click before restoring the pointer.
            System.Threading.Thread.Sleep(80);
        } finally {
            if(GetPhysicalCursorPos(out actual) && actual.X==x && actual.Y==y)
                SetPhysicalCursorPos(previous.X,previous.Y);
        }
    }
    public static void Focus(IntPtr h) {
        uint ignore;
        uint a=GetCurrentThreadId(),b=GetWindowThreadProcessId(GetForegroundWindow(),out ignore);
        bool joined=a!=b && b!=0 && AttachThreadInput(a,b,true);
        try {SetForegroundWindow(h);} finally {if(joined)AttachThreadInput(a,b,false);}
    }
    public static void Press(IntPtr h,bool defaults,bool replace) {
        if(GetForegroundWindow()!=h) throw new Exception("Fixture lost focus");
        foreach(int k in new[]{16,17,18,91,92}) if(GetAsyncKeyState(k)<0)throw new Exception("Physical modifier held");
        byte key=(byte)(defaults?(replace?76:75):(replace?121:120));
        keybd_event(17,0,0,UIntPtr.Zero); keybd_event(16,0,0,UIntPtr.Zero);
        if(!defaults) keybd_event(18,0,0,UIntPtr.Zero);
        keybd_event(key,0,0,UIntPtr.Zero); keybd_event(key,0,2,UIntPtr.Zero);
        if(!defaults) keybd_event(18,0,2,UIntPtr.Zero);
        keybd_event(16,0,2,UIntPtr.Zero); keybd_event(17,0,2,UIntPtr.Zero);
    }
}
"@
function Pump([int]$ms){
    $frame=[Windows.Threading.DispatcherFrame]::new()
    $clock=[Windows.Threading.DispatcherTimer]::new()
    $clock.Interval=[TimeSpan]::FromMilliseconds($ms)
    $clock.Add_Tick({$clock.Stop();$frame.Continue=$false})
    $clock.Start()
    [Windows.Threading.Dispatcher]::PushFrame($frame)
}
function WaitProof([scriptblock]$check,[string]$case,[int]$ms=15000) {
    $stamp=[Diagnostics.Stopwatch]::StartNew()
    do {
        Pump 60
        if($server.HasExited){throw "Fixture host exited while waiting for $case"}
        if(& $check){return}
    }while($stamp.ElapsedMilliseconds -lt $ms)
    throw "Timeout during $case. Editor length $($box.Text.Length), focused $($box.IsKeyboardFocused)"
}
function PopupItems {
    $handle=[WritingHarness]::Popup($server.Id)
    if($handle -eq [IntPtr]::Zero){return}
    try{
        $element=[Windows.Automation.AutomationElement]::FromHandle($handle)
        $element.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition)|
            Where-Object {!$_.Current.IsOffscreen}
    }catch [Windows.Automation.ElementNotAvailableException]{return}
}
function PopupText { ((PopupItems|ForEach-Object {$_.Current.Name}) -join ' ').Trim() }
function ClickWritingButton([string]$text){
    $button=@(PopupItems|Where-Object {$_.Current.Name -ceq $text -and $_.Current.ControlType -eq [Windows.Automation.ControlType]::Button})
    if($button.Count -ne 1){throw "Missing button [$text] in $(PopupText)"}
    $area=$button[0].Current.BoundingRectangle
    [WritingHarness]::Click([WritingHarness]::Popup($server.Id),$area.Left+$area.Width/2,$area.Top+$area.Height/2)
    Pump 200
    if([WritingHarness]::GetForegroundWindow() -ne $hwnd){throw 'Button stole editor focus'}
}
function WriteDraft([string]$content,[int]$offset=-1){
    $box.Text=$content
    $box.CaretIndex=if($offset -lt 0){$content.Length}else{$offset}
}
function Shortcut([bool]$replace=$false){
    if(!$box.IsKeyboardFocused){throw 'Test editor lost keyboard focus'}
    [WritingHarness]::Press($hwnd,$DefaultHotkeys.IsPresent,$replace)
}
function ExpectQuiet([int]$ms){
    $timer=[Diagnostics.Stopwatch]::StartNew()
    while($timer.ElapsedMilliseconds -lt $ms){
        Pump 40
        if([WritingHarness]::Popup($server.Id) -ne [IntPtr]::Zero){throw "Unexpected writing popup [$(PopupText)]"}
    }
}
$w=[Windows.Window]::new()
$w.Title='Glossa writing test'
$w.Width=620; $w.Height=150; $w.WindowStartupLocation='CenterScreen'
$w.ShowInTaskbar=$false
$box=[Windows.Controls.TextBox]::new()
$box.FontSize=20; $box.TextWrapping='Wrap'; $box.Margin=12; $box.Padding=8
$box.AcceptsReturn=$true
$script:enterCount=0
$box.Add_PreviewKeyDown({param($sender,$eventArgs) if($eventArgs.Key -eq 'Return'){$script:enterCount++}})
$w.Content=$box
$arguments=@('-Sta','-NoProfile','-ExecutionPolicy','Bypass','-File',('"{0}"' -f $PSCommandPath),'-Exe',('"{0}"' -f $binary),'-HostDirectory',('"{0}"' -f $dir))
if($Preview){$arguments+=@('-Preview',('"{0}"' -f $Preview))}
if($MissingModel){$arguments+='-MissingModel'}
$server=Start-Process "$PSHOME\powershell.exe" -ArgumentList $arguments -WindowStyle Hidden -PassThru -RedirectStandardError "$dir\error.log"
"Isolated writing fixture $dir"
try{
    WaitProof {Test-Path -LiteralPath "$dir\ready"} 'hotkey registration'
    if([IO.File]::ReadAllText("$dir\ready") -ne 'True,True,True'){throw 'An intended test shortcut is already in use'}
    $sequence=[WritingHarness]::GetClipboardSequenceNumber()
    $w.Topmost=$true
    $w.Show(); Pump 250
    $hwnd=[Windows.Interop.WindowInteropHelper]::new($w).Handle
    [WritingHarness]::Focus($hwnd);[void]$w.Activate();[void]$box.Focus()
    if([WritingHarness]::GetForegroundWindow() -ne $hwnd){
        $point=$box.PointToScreen([Windows.Point]::new(40,22))
        [WritingHarness]::Click($hwnd,$point.X,$point.Y)
        Pump 180
    }
    $w.Topmost=$false
    $bad='He go to school yesterday.'
    $good='He went to school yesterday.'
    $initial="Before. $bad After."
    if($MissingModel){WriteDraft $initial 12}else{WriteDraft ''}
    Pump 200
    Shortcut
    if($MissingModel){
        WaitProof {(PopupText) -match '4\.68 GB.*6 GB.*引擎设置.*本次跳过'} 'missing-model prompt'
        ClickWritingButton '本次跳过'
        WriteDraft 'She are happy.'
        ExpectQuiet 1800
        if($box.Text -cne 'She are happy.'){throw 'Text changed on skip'}
        'PASS missing model, size estimate and skip for this session'
    }else{
        WaitProof {[WritingHarness]::Badge($server.Id) -ne [IntPtr]::Zero} 'turn on preview before typing'
        $badge=[WritingHarness]::Badge($server.Id)
        if(([WritingHarness]::GetWindowLong($badge,-20) -band 0x08000020) -ne 0x08000020){throw 'Badge can take focus or capture clicks'}
        ExpectQuiet 2000
        if([WritingHarness]::Badge($server.Id) -ne $badge){throw 'Idle marker disappeared'}
        WriteDraft 'hello'
        WaitProof {Test-Path -LiteralPath "$dir\checked"} 'model checked a single word'
        ExpectQuiet 400
        if(!$box.IsKeyboardFocused -or $box.Text -cne 'hello' -or [WritingHarness]::Badge($server.Id) -ne $badge){
            throw 'Short word was changed or status was lost'
        }
        'PASS non-activating, click-through status persists for an empty editor and a checked greeting'
        $full='hello ,i go to supermarket yestodey'
        $expected='Hello, I went to the supermarket yesterday'
        foreach($letter in $full.Substring($box.Text.Length).ToCharArray()){
            $box.AppendText([string]$letter)
            $box.CaretIndex=$box.Text.Length
            Pump 30
        }
        WaitProof {(PopupText).Contains($expected)} 'continued typing after a silent greeting'
        if($box.Text -cne $full -or [WritingHarness]::Badge($server.Id) -ne [IntPtr]::Zero){
            throw 'The full draft changed before acceptance or the marker obscured the card'
        }
        Shortcut $true
        WaitProof {$box.Text -ceq $expected -and [WritingHarness]::Badge($server.Id) -ne [IntPtr]::Zero} 'accept the combined corrections exactly once'
        ExpectQuiet 350
        'PASS silent greeting continued into a sentence, corrected card shown, accepted only on explicit shortcut'
        $plain='hello yestoday i go to supermarket'
        $plainFixed='Hello, yesterday I went to the supermarket'
        WriteDraft $plain
        WaitProof {(PopupText).Contains($plainFixed)} 'unpunctuated English'
        if($box.Text -cne $plain){throw 'Unpunctuated draft changed before manual acceptance'}
        Shortcut $true
        WaitProof {$box.Text -ceq $plainFixed} 'accept unpunctuated correction'
        ExpectQuiet 350
        'PASS corrected English without a trailing space, full stop or Enter'
        WriteDraft ''
        $example='i go to supermarket yestoday.'
        foreach($letter in $example.ToCharArray()){
            $box.AppendText([string]$letter)
            $box.CaretIndex=$box.Text.Length
            Pump 30
        }
        WaitProof {(PopupText).Contains('I went to the supermarket yesterday.')} 'first draft typed into an empty composer'
        if($box.Text -cne $example){throw 'Corrected without an explicit shortcut'}
        if([WritingHarness]::Badge($server.Id) -ne [IntPtr]::Zero){throw 'Status overlapped the suggestion'}
        'PASS draft with multiple errors replaces the status with a suggestion'
        WriteDraft $initial 12
        WaitProof {(PopupText).Contains($good)} 'correction'
        $display=PopupText
        if($display -notmatch '英文纠错' -or $display -notmatch '采纳当前句' -or $display -notmatch '过去'){throw "Correction details missing [$display]"}
        if($Preview){WaitProof {Test-Path -LiteralPath $Preview} 'rendering marked word'}
        if($box.Text -cne $initial){throw 'Automatically edited the draft'}
        "PASS non-activating card [$display]"
        WriteDraft 'I has a book.'
        Shortcut $true
        WaitProof {(PopupText).Contains('I have a book.')} 'fresh suggestion after stale keypress'
        if($box.Text -cne 'I has a book.'){throw 'Stale shortcut applied without another keypress'}
        WriteDraft $initial 12
        WaitProof {(PopupText).Contains($good)} 'middle sentence'
        Shortcut $true
        WaitProof {$box.Text -ceq "Before. $good After." -and [WritingHarness]::Popup($server.Id) -eq [IntPtr]::Zero} 'manual replacement'
        WaitProof {[WritingHarness]::Badge($server.Id) -ne [IntPtr]::Zero} 'status returns after manual acceptance'
        Pump 300
        Shortcut $true
        ExpectQuiet 1000
        if($box.Text -cne "Before. $good After."){throw 'Extra edits after acceptance'}
        'PASS stale keypress discarded, only the middle sentence changed once'
        WriteDraft 'I use 微信 every day.'
        ExpectQuiet 2200
        WriteDraft 'He use 微信 every day.'
        WaitProof {(PopupText).Contains('He uses 微信 every day.')} 'mixed correction'
        Shortcut $true
        WaitProof {$box.Text -ceq 'He uses 微信 every day.' -and [WritingHarness]::Popup($server.Id) -eq [IntPtr]::Zero} 'preserve Chinese name'
        Pump 250
        WriteDraft 'I has a book.'
        ExpectQuiet 250
        WriteDraft $good
        ExpectQuiet 2000
        'PASS mixed input, Chinese name preserved and correct sentences silent'
        WriteDraft 'Hello 世界'
        WaitProof {(PopupText) -match '中译英.*英文纠错'} 'manual choice'
        ClickWritingButton '中译英'
        WaitProof {(PopupText) -match '中译英.*[A-Za-z].*采纳当前句.*英文纠错'} 'manual translation'
        "PASS ambiguous input can be switched without taking focus [$(PopupText)]"
    }
    WriteDraft '这个 API 返回 404'
    WaitProof {(PopupText) -match '中译英.*API.*404.*采纳当前句'} 'Chinese translation'
    "PASS Argos still available [$(PopupText)]"
    Shortcut
    Pump 200
    WriteDraft $bad
    ExpectQuiet 1200
    if($box.Text -cne $bad){throw 'Edited after deactivation'}
    'PASS deactivated preview is silent'
    if([WritingHarness]::Badge($server.Id) -ne [IntPtr]::Zero){throw 'Status visible after deactivation'}
    Shortcut
    if($MissingModel){WaitProof {(PopupText) -match '本次跳过'} 'new session after skip'}
    else{WaitProof {(PopupText).Contains($good)} 're-opening preview'}
    $second=[Windows.Controls.TextBox]::new()
    $second.Text='This is a separate editor.'
    $w.Content=$second
    $w.UpdateLayout(); Pump 100
    [void]$second.Focus()
    WaitProof {$second.IsKeyboardFocused} 'second editor focus' 2500
    WaitProof {[WritingHarness]::Popup($server.Id) -eq [IntPtr]::Zero -and [WritingHarness]::Badge($server.Id) -eq [IntPtr]::Zero} 'different editor'
    $w.Content=$box
    $w.UpdateLayout(); Pump 100
    [void]$box.Focus()
    WaitProof {$box.IsKeyboardFocused} 'original editor focus' 2500
    WriteDraft 'I has a book.'
    Shortcut $true
    ExpectQuiet 1700
    if($script:enterCount -ne 0 -or $box.Text -cne 'I has a book.' -or $second.Text -cne 'This is a separate editor.'){
        throw 'Unexpected Enter or edit after a focus change'
    }
    'PASS re-opening preview, leaving an editor closes the session and invalidates its suggestion'
    if([WritingHarness]::GetClipboardSequenceNumber() -ne $sequence){throw 'Clipboard sequence changed'}
    'PASS manual deactivation, no Enter event, clipboard unchanged'
}finally{
    $w.Close()
    [IO.File]::WriteAllText("$dir\stop",'1')
    if(!$server.WaitForExit(6000)){throw 'Writing test host did not shut down'}
    if((Get-Item -LiteralPath "$dir\error.log").Length){Get-Content "$dir\error.log" -Encoding Default}
}
if($MissingModel -and [IO.File]::ReadAllText("$dir\pulls.txt") -ne '0'){throw 'Unconfirmed download attempt'}
