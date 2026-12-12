param([string]$Exe=(Join-Path $PSScriptRoot '..\译澈-冰蓝版.exe'),[string]$Preview)
# Windows PowerShell 5.1, STA. No process hooks, real selections, clipboard access or model requests.
# Render the embedded views with fixed text and default shortcuts. The model status is simulated.
$ErrorActionPreference='Stop'
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
Add-Type -AssemblyName PresentationFramework,PresentationCore,WindowsBase,System.Windows.Forms
$asm=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $Exe).Path))
$at=$asm.GetType("App")
$f=[Reflection.BindingFlags]'NonPublic,Public,Instance'
$app=[Runtime.Serialization.FormatterServices]::GetUninitializedObject($at)
function Set-GlossaValue($key,$v){$at.GetField($key,$f).SetValue($app,$v)}
function Get-GlossaValue($key){$at.GetField($key,$f).GetValue($app)}
function Get-GlossaView($file){$s=$asm.GetManifestResourceStream($file);try{[Windows.Markup.XamlReader]::Load($s)}finally{$s.Dispose()}}
function Measure-GlossaUI($view,[double]$width,[double]$height=0) {
 $limit=if ($height -eq 0) { [double]::PositiveInfinity } else { $height }
 $view.Measure([Windows.Size]::new($width,$limit))
 if (!$height){ $height=[math]::Ceiling($view.DesiredSize.Height) }
 $view.Arrange([Windows.Rect]::new(0,0,$width,$height))
 $view.UpdateLayout()
}

$style=[Activator]::CreateInstance($asm.GetType('GlassAppearance'))
$style.Blur=$false
Set-GlossaValue 'appearance' $style
$at.GetMethod('BuildCard',$f).Invoke($app,@())
$w=Get-GlossaValue 'card'
$view=$w.Content
$tip=$view.FindName('Tip')
$tip.Margin=[Windows.Thickness]::new(19,0,0,0)

Set-GlossaValue 'actionRegistered' ([bool[]]@($true,$true,$true))
Set-GlossaValue 'actionMods' ([uint32[]]@(6,6,6))
Set-GlossaValue 'actionKeys' ([uint32[]]@(75,76,74))
function Set-GlossaExample($sample,$tr,$img){
 Set-GlossaValue 'source' $sample
 Set-GlossaValue 'answer' $tr
 Set-GlossaValue 'isScreenshot' $img
 Set-GlossaValue 'target' '中文'
 (Get-GlossaValue 'body').Text=$tr
 $at.GetMethod('PresentTranslation',$f).Invoke($app,@())
}
function Set-GlossaCorrection {
 $at.GetMethod("ClearScreenshot",$f).Invoke($app,@())
 $at.GetMethod("ResetPopup",$f).Invoke($app,@())
 if((Get-GlossaValue 'copy') -ne (Get-GlossaValue 'inlineCopy')){throw 'Screenshot action carried into writing'}
 $at.GetMethod("PresentWriting",$f).Invoke($app,@([enum]::Parse($asm.GetType("WritingMode"),"Proofread"),$true))
 $pt=$asm.GetType('EnglishProofreading')
 $proofreader=$pt.GetConstructors($f)[0].Invoke(@('He go to school yesterday.'))
 $suggestion=$pt.GetMethod('Parse',$f).Invoke($proofreader,@('{"corrected":"He went to school yesterday.","explanation":"yesterday 表示过去，go 应改为 went。"}'))
 $at.GetMethod('ShowCorrection',$f).Invoke($app,@($suggestion))
}

function Get-UiFrame($element,$width,[double]$height=0) {
    Measure-GlossaUI $element $width $height
    if(!$height){ $height=[Math]::Ceiling($element.DesiredSize.Height) }
    $bitmap=[Windows.Media.Imaging.RenderTargetBitmap]::new([int]($width*2),[int]($height*2),192,192,[Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($element)
    $bitmap.Freeze()
    return $bitmap
}
function Invoke-Click($element) {
    $element.RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Primitives.ButtonBase]::ClickEvent))
}
Set-GlossaExample 'Inference' '推理' $false
$word=Get-UiFrame $view $w.Width
if($view.FindName('SourceWord').Text -cne 'Inference' -or $view.FindName('InlineCopy').Visibility -ne 'Visible'){throw 'No word or copy'}
Invoke-Click $view.FindName('Pin')
if(!(Get-GlossaValue 'pinned')){throw 'Card did not pin'}
$at.GetMethod('ResetPopup',$f).Invoke($app,@())
if(Get-GlossaValue 'pinned'){throw 'Pin state leaked'}
Set-GlossaExample 'The library will open tomorrow morning.' '图书馆明天早上开馆。' $true
(Get-GlossaValue 'sourcePanel').IsExpanded=$true
$shot=Get-UiFrame $view $w.Width
Invoke-Click (Get-GlossaValue 'more')
if((Get-GlossaValue 'retry').Visibility -ne 'Visible' -or (Get-GlossaValue 'reselect').Visibility -ne 'Visible'){throw 'Screenshot secondary actions'}
Invoke-Click (Get-GlossaValue 'more')
if((Get-GlossaValue 'retry').Visibility -eq 'Visible'){throw 'Screenshot secondary actions should hide'}
Set-GlossaCorrection
$proof=Get-UiFrame $view $w.Width
if((Get-GlossaValue 'writingKeys').Children.Count -ne 7 -or (Get-GlossaValue 'sourcePanel').Visibility -eq 'Visible'){throw 'Incorrect shortcut or leaked screenshot source'}
'PASS word, pin reset, screenshot overflow, proofread and manual acceptance hint'
$at.GetMethod('ClearWritingCard',$f).Invoke($app,@())
Set-GlossaExample 'New screenshot' '新的截图' $true
Measure-GlossaUI $view $w.Width
if((Get-GlossaValue 'copy').Visibility -ne 'Visible' -or (Get-GlossaValue 'shotFooter').Visibility -ne 'Visible'){throw 'Screenshot copy disappeared after writing'}
$at.GetMethod('ClearScreenshot',$f).Invoke($app,@())
Set-GlossaExample 'A long paragraph.' ('这是一个用于检查换行和滚动的完整句子。'*140) $false
Measure-GlossaUI $view $w.Width
if($view.FindName('Scroll').ScrollableHeight -le 0 -or $view.FindName('WritingFooter').Visibility -eq 'Visible'){throw 'Long results should scroll independently'}
$w.Close()
$app=[Activator]::CreateInstance($at)
$app.ShutdownMode='OnExplicitShutdown'
Set-GlossaValue 'actionRegistered' ([bool[]]@($true,$true,$true))
Set-GlossaValue 'useArgos' $true
Set-GlossaValue 'mouseHook' ([IntPtr]1)
$view=Get-GlossaView 'Settings.xaml'
$choices=Get-GlossaView 'Hotkeys.xaml'
$pages=$view.FindName('Pages')
$pages.Items[0].Content=$choices
$window=[Windows.Window]::new()
$window.Content=$view
$paneltype=$asm.GetType('App+EnginePanel')
$ctrl=$paneltype.GetConstructors($f)[0].Invoke(@($app,$window.psobject.BaseObject,$view.psobject.BaseObject,$false))
$at.GetMethod("InitializeSettingsHome",$f).Invoke($app,@($window.psobject.BaseObject,$view.psobject.BaseObject,$false))
$state=[Enum]::Parse($asm.GetType('LocalTranslator+Availability'),'Ready')
$paneltype.GetMethod("ShowModel",$f).Invoke($ctrl,@($state))
$paneltype.GetMethod("Controls",$f).Invoke($ctrl,@())

Measure-GlossaUI $view 560 495
if($view.FindName('BrandName').Visibility -ne 'Collapsed'){throw 'Compact navigation not active'}
$overview=Get-UiFrame $view 720 760
if($view.FindName('BrandName').Visibility -ne 'Visible'){throw 'Wide navigation not restored'}
if($pages.SelectedIndex -ne 3 -or $view.FindName('HomeShortcuts').Children.Count -ne 8){throw 'Expected four real bindings on the home page'}
foreach($expected in 0,3,1,2){
    $i=@(0,3,1,2).IndexOf($expected)*2
    Invoke-Click $view.FindName('HomeShortcuts').Children[$i]
    if($pages.SelectedIndex -ne 0 -or $choices.FindName('BindingChoice').SelectedIndex -ne $expected){throw "Bad shortcut target $expected"}
    $pages.SelectedIndex=3
}
$view.FindName('NavWriting').IsChecked=$true
if($pages.SelectedIndex -ne 4){throw 'Writing navigation'}
Invoke-Click $view.FindName('AcceptKeys')
if($choices.FindName('BindingChoice').SelectedIndex -ne 2 -or $pages.SelectedIndex -ne 0){throw 'Acceptance hotkey navigation'}
$pages.SelectedIndex=3
Invoke-Click $view.FindName('ProofreadingRow')
if($pages.SelectedIndex -ne 2 -or !$view.FindName('NavComponents').IsChecked){throw 'Missing component navigation'}
if($view.FindName('TrialPanel').Visibility -ne 'Collapsed' -or $view.FindName('BasicHeading').Visibility -ne 'Visible'){throw 'Component pane leaked translation controls'}
$view.FindName('NavTranslate').IsChecked=$true
if($view.FindName('TrialPanel').Visibility -ne 'Visible' -or $view.FindName('BasicHeading').Visibility -ne 'Collapsed'){throw 'Could not get back to engine choice'}
$view.FindName('NavHome').IsChecked=$true
$state=[Enum]::Parse($asm.GetType('LocalTranslator+Availability'),'MissingModel')
$paneltype.GetMethod("ShowModel",$f).Invoke($ctrl,@($state))
$paneltype.GetMethod("Controls",$f).Invoke($ctrl,@())
if($view.FindName("ProofreadingState").Content -ne '缺少模型'){throw 'Missing model shown as ready'}
"PASS long results, settings navigation, four shortcut targets, runtime model status"
$window.Close()
Set-GlossaValue 'mouseHook' ([IntPtr]::Zero)
if(!$Preview){return}
# These popups share one window in the app. Scale their separate WPF captures to
# the design sheet for comparison; this does not represent simultaneous usage.
function Add-WindowCapture($image,[double]$left,[double]$top,[double]$width) {
    $context.DrawImage($image,[Windows.Rect]::new($left,$top,$width,($image.PixelHeight*$width/$image.PixelWidth)))
}
$canvas=[Windows.Media.DrawingVisual]::new()
$context=$canvas.RenderOpen()
$background=[Windows.Media.BrushConverter]::new().ConvertFromString('#DBEDFF')
$context.DrawRectangle($background,$null,[Windows.Rect]::new(0,0,1488,1058))
Add-WindowCapture $word 54 63 530
Add-WindowCapture $shot 54 309 530
Add-WindowCapture $proof 54 668 530
Add-WindowCapture $overview 616 89 816
$context.Close()
$scene=[Windows.Media.Imaging.RenderTargetBitmap]::new(1488,1058,96,96,[Windows.Media.PixelFormats]::Pbgra32)
$scene.Render($canvas)
$encoder=[Windows.Media.Imaging.PngBitmapEncoder]::new()
$encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($scene))

$path=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Preview)
$stream=[IO.File]::Open($path,[IO.FileMode]::Create,[IO.FileAccess]::Write)
try{$encoder.Save($stream)}finally{$stream.Dispose()}
"Rendered WPF comparison sheet $path"
