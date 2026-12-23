param([string]$Exe=(Join-Path $PSScriptRoot '..\Glossa.exe'),[switch]$Desktop)
# Windows PowerShell 5.1. Default tests are entirely in memory.
# -Desktop opens one synthetic WPF window. It never sends keys or uses the clipboard.
$ErrorActionPreference='Stop'
$assembly=[Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $Exe).Path)
$selection=$assembly.GetType('Selection',$true)
$join=$selection.GetMethod('JoinContext',[Reflection.BindingFlags]'Static,NonPublic')
function AssertContext($left,$selected,$right,$expected) {
    $value=$join.Invoke($null,@($left,$selected,$right))
    if(-not [object]::Equals($value,$expected)){throw 'Context boundary assertion failed'}
}
AssertContext 'The river ' 'bank' ' is steep.' 'The river bank is steep.'
AssertContext '' 'bank' ' account' 'bank account'
AssertContext 'open a' ' bank ' '' 'open a bank'
AssertContext ('前一段'+[char]13+[char]10+'请打开') '文件' ('夹'+[char]10+'下一段') '请打开文件夹'
AssertContext ('外部'+[char]0x2029+'前') '原文' ('后'+[char]0x2028+'外部') '前原文后'
AssertContext ('不可带入'+[char]0xFFFC) 'bank' '  ' $null
AssertContext ' ' 'bank' '' $null
AssertContext 'a' ('b'+[char]13+'c') 'd' $null
AssertContext ('x'*160) 'a' ('y'*160) (('x'*160)+'a'+('y'*160))
AssertContext ('x'*161) 'a' '' $null
AssertContext '' 'a' ('y'*161) $null
AssertContext 'a' ('x'*4001) '' $null
AssertContext ([string][char]0xdc00) 'a' '' $null
AssertContext 'b' 'a' ([string][char]0xd800) $null
$plain=[Activator]::CreateInstance($selection,$true)
$selection.GetField('Text').SetValue($plain,'bank')
if($selection.GetProperty('CanReadContext').GetValue($plain,$null) -or
   $null -ne $selection.GetMethod('ReadContext').Invoke($plain,@([IntPtr]::Zero,[Threading.CancellationToken]::None))){
    throw 'A selection without a direct UIA source allowed context'
}
'PASS Context bounds, paragraph separators, no extra content, split surrogate and non-UIA fallback'
if(!$Desktop){return}

if([Threading.Thread]::CurrentThread.ApartmentState -ne 'STA'){throw 'Run the desktop fixture in Windows PowerShell with -STA'}
Add-Type -AssemblyName WindowsBase,PresentationCore,PresentationFramework
$references=@('System.dll','System.Core.dll','System.Xaml.dll',[Windows.Window].Assembly.Location,[Windows.Media.Visual].Assembly.Location,[Windows.Rect].Assembly.Location)
Add-Type -ReferencedAssemblies $references -TypeDefinition @'
using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

public static class ContextSelectionFixture {
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,IntPtr pid);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint id,uint other,bool attach);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    static void FocusFixture(IntPtr hwnd,IntPtr foreground) {
        uint id=GetCurrentThreadId(),other=GetWindowThreadProcessId(foreground,IntPtr.Zero);
        bool attached=other!=0 && id!=other && AttachThreadInput(id,other,true);
        try { SetForegroundWindow(hwnd); }
        finally { if(attached)AttachThreadInput(id,other,false); }
    }
    static void Require(bool passed,string message) { if(!passed)throw new Exception(message); }
    // Exercise the real card while leaving the physical mouse, bindings and user's configuration alone.
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd,int message,IntPtr w,IntPtr l);
    static async Task CheckCard(Type selection,TextBox editor,IntPtr hwnd,Func<object> capture) {
        editor.Focus();
        editor.Text="A separate line about OAuth.\r\nThe LLM processes each token.\r\nAPI key and credentials.";
        editor.Select(editor.Text.IndexOf("token"),5);
        var range=await Task.Run(capture);
        Require(range!=null && (bool)selection.GetProperty("CanReadContext").GetValue(range,null),"Expected direct UIA selection");
        Type type=selection.Assembly.GetType("App");
        const BindingFlags fields=BindingFlags.Instance|BindingFlags.NonPublic;
        var app=System.Runtime.Serialization.FormatterServices.GetUninitializedObject(type);
        Action<string,object> set=(name,value)=>type.GetField(name,fields).SetValue(app,value);
        Func<string,object> get=name=>type.GetField(name,fields).GetValue(app);
        Action<string> call=name=>type.GetMethod(name,fields).Invoke(app,null);
        set("config",System.IO.Path.Combine(System.IO.Path.GetTempPath(),Guid.NewGuid().ToString("N"),"hotkey.txt"));
        set("selectedRange",range);
        set("selectedWindow",hwnd);
        set("source","token");
        set("answer","象征");
        set("target","中文");
        set("useArgos",true);
        set("anchor",editor.PointToScreen(new Point(20,60)));
        call("BuildCard");
        var card=(Window)get("card");
        var action=(Button)get("contextAction");
        var status=(TextBlock)get("contextStatus");
        Action click=()=>action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Func<Task> wait=async delegate {
            for(int i=0;i<100 && (bool)get("readingContext");i++) await Task.Delay(25);
            Require(!(bool)get("readingContext"),"Context request hung");
        };
        try {
            ((TextBlock)get("body")).Text="象征";
            call("PresentTranslation");
            card.Show();
            var handle=new WindowInteropHelper(card).Handle;
            Require(action.IsVisible && !action.Focusable,"Expected non-focusing context action");
            Require(SendMessage(handle,0x21,handle,new IntPtr(0x02010001)).ToInt32()==3,"WM_MOUSEACTIVATE lost original focus");
            click();
            await wait();
            Require((string)get("answer")=="词元" && (string)action.Content=="仅看选区","Wrong context result "+status.Text);
            Require(editor.SelectedText=="token" && editor.IsKeyboardFocused,"Lost text focus");
            click();
            Require((string)get("answer")=="象征" && (string)action.Content=="结合上下文","Original result lost");
            editor.Select(0,0);
            click();
            await wait();
            Require((string)get("answer")=="象征" && status.IsVisible,"Stale selection did not preserve result");
            set("isScreenshot",true);
            call("PresentTranslation");
            Require(!action.IsVisible && !status.IsVisible,"Context leaked into screenshot");
            click();
            Require(!(bool)get("readingContext"),"Screenshot read nearby text");
            set("isScreenshot",false);
            call("PresentTranslation");
            click();
            call("Cancel");
            call("ResetPopup");
            await Task.Delay(120);
            Require(!action.IsVisible && !status.IsVisible && get("initialAnswer")==null,"Late result on reset");
        } finally {
            call("Cancel");
            card.Close();
        }
        Console.WriteLine("PASS non-activating popup, paragraph-only token, restore, stale selection, screenshot isolation and cancellation");
    }
    public static void Verify(Type selection) {
        var read=selection.GetMethod("ReadDirect");
        var context=selection.GetMethod("ReadContext");
        var eligible=selection.GetProperty("CanReadContext");
        var front=selection.GetMethod("GetForegroundWindow");
        var window=new Window { Title="Glossa context test",Width=480,Height=215,ShowInTaskbar=false };
        var panel=new StackPanel();
        var first=new TextBox { Height=80,AcceptsReturn=true,Text="excluded\r\nriver bank vs bank loan\r\nexcluded" };
        var other=new TextBox { Text="other bank" };
        var secret=new PasswordBox { Password="synthetic" };
        panel.Children.Add(first);panel.Children.Add(other);panel.Children.Add(secret);
        window.Content=panel;
        Exception failure=null;
        bool complete=false,started=false;
        window.ContentRendered+=async delegate {
            if(started)return;
            started=true;
            try {
                var hwnd=new WindowInteropHelper(window).Handle;
                window.Activate();
                for(int i=0;i<3 && (IntPtr)front.Invoke(null,null)!=hwnd;i++) {
                    FocusFixture(hwnd,(IntPtr)front.Invoke(null,null));
                    await Task.Delay(100);
                }
                var point=first.PointToScreen(new Point(10,10));
                Func<object> capture=delegate {
                    Require((IntPtr)front.Invoke(null,null)==hwnd,"Test window lost focus");
                    return read.Invoke(null,new object[]{hwnd,point});
                };
                Func<object,Task<string>> sample=item=>Task.Run(()=>
                    (string)context.Invoke(item,new object[]{hwnd,System.Threading.CancellationToken.None}));
                first.Focus();first.Select(first.Text.IndexOf("bank"),4);
                await Task.Delay(180);
                var saved=await Task.Run(capture);
                Require(saved!=null && (bool)eligible.GetValue(saved,null),"Direct selection unavailable");
                Require(await sample(saved)=="river bank vs bank loan","Wrong same-paragraph sample");
                Require(first.SelectedText=="bank" && first.SelectionStart==first.Text.IndexOf("bank"),"Selection moved");
                first.Select(first.Text.LastIndexOf("bank"),4);
                Require(await sample(saved)==null,"Accepted a repeated word at a different position");
                var current=await Task.Run(capture);
                other.Focus();other.Select(6,4);
                Require(await sample(current)==null,"Accepted a changed control");
                secret.Focus();secret.SelectAll();
                var password=await Task.Run(capture);
                Require(password==null || !(bool)eligible.GetValue(password,null),"Password selection was eligible");

                first.Focus();
                first.Text=new string('x',220)+"bank"+new string('y',230);
                first.Select(220,4);
                var bounded=await Task.Run(capture);
                Require(await sample(bounded)==new string('x',160)+"bank"+new string('y',160),"Wrong character limit");
                first.Select(0,0);
                Require(await sample(bounded)==null,"Accepted a cleared selection");
                first.Text="The LLM counts each token. Copy the API token.";
                first.Select(first.Text.IndexOf("token"),5);
                var firstToken=await Task.Run(capture);
                Require(await sample(firstToken)=="The LLM counts each token.","First token sense");
                first.Select(first.Text.LastIndexOf("token"),5);
                var lastToken=await Task.Run(capture);
                Require(await sample(lastToken)=="Copy the API token.","Second token sense");
                first.Text="bank";first.SelectAll();
                var full=await Task.Run(capture);
                Require(await sample(full)==null,"Returned a selection without extra context");
                await CheckCard(selection,first,hwnd,capture);
                complete=true;
            }catch(Exception ex){failure=ex;}
            finally{window.Close();}
        };
        window.ShowDialog();
        if(failure!=null)throw failure;
        Require(complete,"Desktop fixture interrupted");
    }
}
'@
[ContextSelectionFixture]::Verify($selection)
'PASS Real WPF UIA selection, repeated-word offset, unchanged selection, changed focus, password, length and no context'
