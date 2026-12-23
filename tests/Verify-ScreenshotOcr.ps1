param([string]$Exe=(Join-Path $PSScriptRoot '..\Glossa.exe'))
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing,PresentationCore,PresentationFramework,WindowsBase,System.Web.Extensions,System.Net.Http
$a=[Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $Exe).Path)
$engine=[Activator]::CreateInstance($a.GetType('ArgosTranslator'),$true)
$f=[Reflection.BindingFlags]'NonPublic,Static'
$read=$a.GetType('ScreenshotOcr').GetMethod('Read',$f)
$picker=$a.GetType('RegionPicker')
$desktop=[Drawing.Rectangle]::new(-1920,-200,4480,1640)
$backwards=$picker.GetMethod('Normalize',$f).Invoke($null,@([Drawing.Point]::new(120,160),[Drawing.Point]::new(-1020,-120),$desktop))
if($backwards -ne [Drawing.Rectangle]::new(-1020,-120,1140,280)){throw 'Negative monitor origin or reverse drag'}
foreach($scale in 1.0,1.25,1.5,2.0){
    $r=$picker.GetMethod('ToCanvas',$f).Invoke($null,@($backwards,$desktop,[double]($desktop.Width/$scale),[double]($desktop.Height/$scale)))
    if([Math]::Abs($r.Left*$scale-900) -gt .01 -or [Math]::Abs($r.Width*$scale-1140) -gt .01 -or [Math]::Abs($r.Height*$scale-280) -gt .01){throw "Scale mismatch at $scale"}
    $work=[Drawing.Rectangle]::new(-1920,-200,1920,1040)
    $argsPlace=@([Drawing.Rectangle]::new(-220,650,180,130),$work,[Drawing.Size]::new([int](350*$scale),[int](142*$scale)),[double]$scale,$false)
    $position=$a.GetType('ScreenshotOcr').GetMethod('Place',$f).Invoke($null,$argsPlace)
    if(!$argsPlace[4] -or !$work.Contains([Drawing.Rectangle]::new($position,$argsPlace[2]))){throw "Card escaped at $scale"}
    foreach($left in -1920,-340){
        $argsPlace[0]=[Drawing.Rectangle]::new($left,-190,300,1000)
        $position=$a.GetType('ScreenshotOcr').GetMethod('Place',$f).Invoke($null,$argsPlace)
        $card=[Drawing.Rectangle]::new($position,$argsPlace[2])
        if(!$work.Contains($card) -or $card.IntersectsWith($argsPlace[0])){throw "Side placement at $scale"}
    }
}
'PASS reverse drag, negative origins, virtual 100/125/150/200% and edge placement'
$failures=@()
function ReadSample([string]$case,[string]$sample,[string]$family,[int]$px,[int]$width,[int]$height,[string]$fg,[string]$bg,[string]$pattern) {
    $bitmap=[Drawing.Bitmap]::new($width,$height,[Drawing.Imaging.PixelFormat]::Format32bppRgb)
    $graphics=[Drawing.Graphics]::FromImage($bitmap)
    $font=[Drawing.Font]::new($family,[float]$px,[Drawing.GraphicsUnit]::Pixel)
    $brush=[Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml($fg))
    try {
        $graphics.Clear([Drawing.ColorTranslator]::FromHtml($bg))
        if($case -eq 'gradient'){
            $gradient=[Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Rectangle]::new(0,0,$width,$height),[Drawing.Color]::Navy,[Drawing.Color]::DarkSlateGray,15)
            try { $graphics.FillRectangle($gradient,0,0,$width,$height) } finally { $gradient.Dispose() }
        }
        $graphics.TextRenderingHint=[Drawing.Text.TextRenderingHint]::AntiAliasGridFit
        $graphics.DrawString($sample,$font,$brush,10,7)
        $graphics.Flush()
        $sw=[Diagnostics.Stopwatch]::StartNew()
        $raw=$read.Invoke($null,@($bitmap,$engine,[Threading.CancellationToken]::None)).GetAwaiter().GetResult()
        $line=($raw -replace '\s+',' ').Trim()
        "$case $($sw.ElapsedMilliseconds)ms [$line]"
        if($line -notmatch $pattern){$script:failures+=$case}
    } finally { $brush.Dispose();$font.Dispose();$graphics.Dispose();$bitmap.Dispose() }
}
try {
    ReadSample 'web' 'The library will open tomorrow morning.' 'Segoe UI' 19 430 49 '#162639' '#FFFFFF' 'library will open tomorrow morning'
    ReadSample 'dark' 'Save changes' 'Segoe UI' 15 155 40 '#EEEEEE' '#212121' '^Save changes'
    ReadSample 'small' 'Network settings' 'Arial' 12 134 33 '#202326' '#F9FAFC' 'Network settings'
    ReadSample 'one word' 'apple' 'Segoe UI' 14 69 36 '#222222' '#ffffff' '^apple$'
    ReadSample 'gradient' 'Where are you going?' 'Arial' 23 285 52 '#ffffff' '#161725' 'Where are you going'
    ReadSample 'low contrast' 'Copy selected text' 'Arial' 20 230 50 '#929292' '#CCCCCC' 'Copy selected text'
    ReadSample 'caption' 'Where are you going?' 'Arial' 25 330 58 '#ffffff' '#161725' 'Where are you going'
    ReadSample 'Chinese' '图书馆明天上午开放。' 'Microsoft YaHei' 24 305 56 '#172735' '#ffffff' '图书馆明天上午开放'
    ReadSample 'small Chinese' '保存设置' 'Microsoft YaHei' 14 85 35 '#ffffff' '#202326' '保存设置'
    ReadSample 'mixed' '打开 Windows 设置' 'Microsoft YaHei' 20 260 52 '#111111' '#f8fafc' '打开\s*Windows\s*设置'
    ReadSample 'block' "Learning a new language`nis easier with practice." 'Arial' 19 314 83 '#131313' '#ffffff' 'Learning a new language is easier with practice'
    ReadSample 'large' 'Open settings' 'Arial' 46 2160 1120 '#222222' '#FFFFFF' 'Open settings'
    ReadSample 'blank' '' 'Arial' 20 220 82 '#eeeeee' '#eeeeee' '^$'
    if($failures.Count){throw "OCR mismatch: $($failures -join ', ')"}
    'PASS generated image samples'
} finally { $engine.Dispose() }
