param(
    [Parameter(Mandatory=$true)][string]$Exe,
    [string]$Packages,
    [string]$Previews,
    [ValidateSet('Recovery','FirstRun','ExistingOllama','Model')][string]$Scenario='Recovery'
)
# Windows PowerShell 5.1, STA. Pass a directory of SHA256-named files for the
# fully offline install test. Otherwise only the skip/error/validation cases run.
$ErrorActionPreference='Stop'
if($Scenario -in 'FirstRun','ExistingOllama' -and !$Packages){throw 'Provide cached packages for install scenarios'}
Add-Type -AssemblyName PresentationFramework,PresentationCore,WindowsBase,System.Net.Http,System.Web.Extensions,System.IO.Compression.FileSystem
$asm=[Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $Exe).Path)
$appType=$asm.GetType('App',$true)
$flags=[Reflection.BindingFlags]'NonPublic,Instance'
$static=[Reflection.BindingFlags]'NonPublic,Static'
$testHome=[IO.Path]::Combine($env:TEMP,('GlossaSetupTest-'+[guid]::NewGuid().ToString('N')))
[void][IO.Directory]::CreateDirectory($testHome)
"Test directory: $testHome"
if($Previews){[void][IO.Directory]::CreateDirectory($Previews)}
$componentType=$asm.GetType('ComponentSetup',$true)
$store=$componentType.GetConstructor($flags,$null,[type[]]@([string]),$null).Invoke(@($testHome))
$local=$asm.GetType('LocalTranslator',$true)
$has=$local.GetMethod('HasModel',$static)
if(!$has.Invoke($null,@('{"models":[{"name":"qwen2.5:7b"}]}')) -or
   $has.Invoke($null,@('{"models":[{"name":"qwen2.5:3b"}]}'))){throw 'Exact model check'}
$pull=$local.GetMethod('PullEvent',$static)
$report=[Action[string,int]]{param($m,$p) $script:percent=$p}
if($pull.Invoke($null,@('{"status":"pulling","total":4000000000,"completed":1000000000}',$report)) -or $script:percent -ne 25){throw 'Model download progress'}
if(!$pull.Invoke($null,@('{"status":"success"}',$report))){throw 'Model pull success'}
$rejected=$false
try {$null=$pull.Invoke($null,@('{"error":"interrupted"}',$report))} catch {$rejected=$true}
if(!$rejected){throw 'Failed model download reported success'}
'PASS model detection, 64-bit progress and error handling'

$reader=New-Object IO.StreamReader($asm.GetManifestResourceStream('components.json'))
try{$files=($reader.ReadToEnd()|ConvertFrom-Json)|Where-Object id -ne 'ollama'}finally{$reader.Dispose()}
if($files.Count -ne 10 -or $componentType.GetProperty('EstimatedDownload',$flags).GetValue($store,$null) -ne ($files|Measure-Object size -Sum).Sum){throw 'Initial download estimate'}
$badZip=[IO.Path]::Combine($testHome,'bad.zip')
Add-Type -AssemblyName System.IO.Compression
$zip=[IO.Compression.ZipFile]::Open($badZip,[IO.Compression.ZipArchiveMode]::Create)
try{$null=$zip.CreateEntry('../escape.txt')}finally{$zip.Dispose()}
$blocked=$false
try{$null=$componentType.GetMethod('Extract',$static).Invoke($null,@($badZip,([IO.Path]::Combine($testHome,'stage')),'', [Threading.CancellationToken]::None))}catch{$blocked=$_.Exception.GetBaseException() -is [IO.InvalidDataException]}
if(!$blocked -or (Test-Path ([IO.Path]::Combine($testHome,'escape.txt')))){throw 'Unsafe zip entry'}
'PASS out-of-directory entry rejected'
$cache=[IO.Path]::Combine($testHome,'downloads')
[void][IO.Directory]::CreateDirectory($cache)
$invalid=[IO.Path]::Combine($cache,$files[0].sha256)
$handle=[IO.File]::Create($invalid)
try{$handle.SetLength($files[0].size)}finally{$handle.Dispose()}
$pkg=$componentType.GetField('basic',$flags).GetValue($store)[0]
if($componentType.GetMethod('Verified',$static).Invoke($null,@($invalid,$pkg,[Threading.CancellationToken]::None))){throw 'Corrupt file accepted'}
'PASS same-size corrupt download rejected'
[IO.File]::Move($invalid,([IO.Path]::Combine($testHome,'bad-hash.bin')))

$app=[Activator]::CreateInstance($appType)
$app.ShutdownMode='OnExplicitShutdown'
if($Scenario -eq 'Model'){
    Add-Type -Path "$PSScriptRoot\ModelSetupFixture.cs" -ReferencedAssemblies 'System.Net.Http.dll','System.dll','System.Core.dll'
    $fixture=[ModelSetupFixture]::new()
    $client=[Net.Http.HttpClient]::new($fixture)
    $client.BaseAddress=[uri]'http://127.0.0.1:1/'
    $translator=$appType.GetField('translator',$flags).GetValue($app)
    $http=$local.GetField('http',$flags)
    $http.GetValue($translator).Dispose()
    $http.SetValue($translator,$client)
    if(![object]::ReferenceEquals($client,$http.GetValue($translator))){throw 'Failed to isolate Ollama requests'}
}
$appType.GetField('components',$flags).SetValue($app,$store)
$appType.GetField('appearance',$flags).SetValue($app,[Activator]::CreateInstance($asm.GetType('GlassAppearance')))
$appType.GetField('vk',$flags).SetValue($app,[uint32]119)
$appType.GetField('mods',$flags).SetValue($app,[uint32]6)
$setupConfig=[IO.Path]::Combine($testHome,'settings')
$appType.GetField('config',$flags).SetValue($app,([IO.Path]::Combine($setupConfig,'hotkey.txt')))
$argType=$asm.GetType('ArgosTranslator')
$arg=$argType.GetConstructor($flags,$null,[type[]]@([string]),$null).Invoke(@(([IO.Path]::Combine($testHome,'argos'))))
$appType.GetField('argos',$flags).SetValue($app,$arg)
$ps=[Windows.Interop.HwndSourceParameters]::new('Glossa setup test');$ps.WindowStyle=0
$sink=[Windows.Interop.HwndSource]::new($ps)
$appType.GetField('sink',$flags).SetValue($app,$sink)
function Control([string]$name) { $script:w.Content.FindName($name) }
function ClickControl([string]$name) {
    $b=Control $name
    if(!$b.IsEnabled -or !$b.IsVisible){throw "Unavailable: $name"}
    $b.RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Primitives.ButtonBase]::ClickEvent))
}
function Snapshot([string]$name) {
    if(!$Previews){return}
    $w.UpdateLayout()
    $bmp=[Windows.Media.Imaging.RenderTargetBitmap]::new([int]$w.ActualWidth,[int]$w.ActualHeight,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $bmp.Render($w)
    $enc=[Windows.Media.Imaging.PngBitmapEncoder]::new()
    $enc.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bmp))
    $s=[IO.File]::Create((Join-Path $Previews "$name.png"))
    try{$enc.Save($s)}finally{$s.Dispose()}
}
function Welcome { $appType.GetProperty('NeedsWelcome',$flags).GetValue($app,$null) }
function SeedPackages {
    $old=[IO.Path]::Combine($testHome,'argos\packages')
    [void][IO.Directory]::CreateDirectory($old)
    foreach($f in $files) {
        $from=Join-Path $Packages $f.sha256
        if($f.id -in 'en_zh','zh_en'){$to=Join-Path $old ([IO.Path]::GetFileName($f.url))}
        else{$to=Join-Path $cache $f.sha256}
        [IO.File]::Copy($from,$to,$true)
    }
    if($componentType.GetProperty('EstimatedDownload',$flags).GetValue($store,$null) -ne 0){throw 'Package cache not recognized'}
}

$oldProxy=[Net.WebRequest]::DefaultWebProxy
[Net.WebRequest]::DefaultWebProxy=[Net.WebProxy]::new('http://127.0.0.1:1')
$timer=[Windows.Threading.DispatcherTimer]::new()
$timer.Interval=[TimeSpan]::FromMilliseconds(160)
$clock=[Diagnostics.Stopwatch]::StartNew()
$timer.Add_Tick({
    $timer.Stop()
    try {
        $script:w=$appType.GetField('settingsWindow',$flags).GetValue($app)
        if($clock.Elapsed.TotalSeconds -gt 75){throw "Timeout in $phase"}
        $msg=(Control EngineStatus).Text
        $busy=(Control SetupProgress).Visibility -eq 'Visible'
        switch($phase) {
            'model-skip' {
                if(!(Control InstallModel).IsEnabled){break}
                if((Control ModelStatus).Text -notmatch '4.68 GB.*6 GB' -or $fixture.Pulls){throw 'Incorrect estimate or automatic download'}
                Snapshot 'missing-model'
                $fixture.Answer($false)
                ClickControl InstallModel
                $script:phase='model-fail'
            }
            'model-fail' {
                if($busy){break}
                if($fixture.DialogResult -ne 2 -or $fixture.Pulls -ne 0 -or $msg -notmatch '已跳过'){throw "Download not skipped: $msg"}
                Write-Host 'PASS explicit decline did not download anything'
                $fixture.Answer($true)
                ClickControl InstallModel
                $script:phase='model-retry'
            }
            'model-retry' {
                if($busy){break}
                if($fixture.DialogResult -ne 1 -or !$fixture.BodyChecked -or $fixture.Pulls -ne 1 -or $msg -notmatch 'fixture interruption'){throw "Expected download error: $msg"}
                Write-Host 'PASS confirmed request and interrupted download'
                $fixture.Answer($true)
                ClickControl InstallModel
                $script:phase='model-done'
            }
            'model-done' {
                if($busy){break}
                if($fixture.Pulls -ne 2 -or (Control ModelStatus).Text -notmatch '已就绪' -or (Test-Path "$setupConfig\engine.txt")){throw "Retry did not validate model: $msg"}
                (Control OllamaChoice).IsChecked=$true
                ClickControl SaveEngine
                if([IO.File]::ReadAllText("$setupConfig\engine.txt") -ne 'ollama'){throw 'Model choice not saved'}
                Write-Host 'PASS model retry, fresh list check and explicit engine selection (mock transport)'
                $script:phase='done';return
            }
            'welcome' {
                if(!(Welcome) -or !(Control EngineTab).IsSelected -or !(Control ArgosChoice).IsChecked -or (Control SaveEngine).IsEnabled){throw 'Incorrect initial state'}
                if(!(Control InstallModel).IsEnabled){break}
                Snapshot 'welcome'
                Write-Host ('Detected: '+(Control ModelStatus).Text)
                if($Scenario -eq 'FirstRun'){
                    SeedPackages
                    ClickControl InstallBasic
                    $script:phase='install'
                    break
                }
                ClickControl SkipSetup
                $script:phase='skipped'
                return
            }
            'broken' {
                if((Welcome) -or (Control SkipSetup).IsVisible){throw 'Skip not remembered'}
                [IO.File]::Copy(([IO.Path]::Combine($testHome,'bad-hash.bin')),$invalid)
                ClickControl InstallBasic
                $script:phase='error'
            }
            'upgrade' {
                if((Welcome) -or (Control SkipSetup).IsVisible -or !(Control OllamaChoice).IsChecked){throw 'Existing engine ignored'}
                SeedPackages
                ClickControl InstallBasic
                $script:phase='install'
            }
            'error' {
                if($busy){break}
                if((Control InstallBasic).Content -ne '重试安装' -or (Test-Path "$testHome\basic.txt") -or (Test-Path "$setupConfig\engine.txt")){throw "Error marked ready $msg"}
                Write-Host "PASS failed download left settings unchanged. $msg"
                Snapshot 'retry'
                if(!$Packages){$script:phase='done';$w.Close();return}
                SeedPackages
                ClickControl InstallBasic
                ClickControl CancelSetup
                $script:phase='cancel'
            }
            'cancel' {
                if($busy){break}
                if($msg -notmatch '取消' -or (Test-Path "$testHome\basic.txt")){throw "Cancel failed: $msg"}
                Write-Host 'PASS cancelled install and no publication'
                ClickControl InstallBasic
                $script:phase='install'
            }
            'install' {
                if($busy){if((Control SetupProgress).Value -gt 5 -and !$script:captured){Snapshot 'installing';$script:captured=$true};break}
                if(!(Test-Path "$testHome\basic.txt") -or !(Control InstallBasic).IsEnabled){throw "Install failed: $msg"}
                $engine=[IO.File]::ReadAllText("$setupConfig\engine.txt")
                if($Scenario -eq 'ExistingOllama'){
                    if($engine -ne 'ollama' -or !(Control OllamaChoice).IsChecked -or $appType.GetField('useArgos',$flags).GetValue($app)){throw 'Engine preference overwritten'}
                    Write-Host 'PASS installed without changing existing Ollama selection'
                    $script:phase='done';$w.Close();return
                }
                if(!(Control TryEngine).IsEnabled -or $engine -ne 'argos'){throw "Install failed: $msg"}
                if((Control SkipSetup).IsVisible){throw 'Skip offered after configuration'}
                if((Get-ChildItem "$testHome\argos\packages").Count -ne 2){throw 'Existing packages damaged'}
                if(!(Control ArgosChoice).IsChecked -or !(Control SaveEngine).IsEnabled){throw 'Engine not active'}
                Write-Host "PASS cached installation and automatic activation. $msg"
                ClickControl TryEngine
                $script:phase='translate'
            }
            'translate' {
                if($busy){break}
                $text=(Control TestResult).Text
                if($text -notmatch '图书馆'){throw "Preview failed: $text $msg"}
                Write-Host "PASS offline translation: $text"
                Snapshot 'ready'
                $script:active=[IO.File]::ReadAllText("$testHome\basic.txt")
                ClickControl InstallBasic
                $script:phase='recheck'
            }
            'recheck' {
                if($busy){break}
                if($msg -notmatch '自检通过' -or [IO.File]::ReadAllText("$testHome\basic.txt") -ne $active){throw "Unexpected reinstallation: $msg"}
                Write-Host 'PASS offline recheck without download or replacement'
                ClickControl SaveEngine
                $script:phase='done';if($w.IsVisible){$w.Close()};return
            }
            default {throw "Unexpected $phase"}
        }
        $timer.Start()
    } catch { $script:failure=$_; if($w){$w.Close()} }
})
try {
    $phase='welcome'
    if($Scenario -eq 'Model'){$phase='model-skip'}
    if($Scenario -eq 'ExistingOllama'){
        [void][IO.Directory]::CreateDirectory($setupConfig)
        [IO.File]::WriteAllText("$setupConfig\engine.txt",'ollama')
        $phase='upgrade'
    }
    $timer.Start()
    $appType.GetMethod('ShowSettingsPage',$flags).Invoke($app,@($true))
    if($failure){throw $failure}
    if($Scenario -eq 'Recovery'){
        if($phase -ne 'skipped' -or (Welcome)){throw 'Welcome skip failed'}
        'PASS first run, manual skip and reopen'
        $phase='broken'
        $timer.Start()
        $appType.GetMethod('ShowSettingsPage',$flags).Invoke($app,@($true))
        if($failure){throw $failure}
    }
    if($phase -ne 'done'){throw "Test stopped in $phase"}
}finally{
    [Net.WebRequest]::DefaultWebProxy=$oldProxy
    $timer.Stop()
    $appType.GetField('argos',$flags).GetValue($app).Dispose()
    $appType.GetField('translator',$flags).GetValue($app).Dispose()
    $sink.Dispose()
    # Only the unique scratch directory created by this test. Packages and previews live outside it.
    $parent=[IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($testHome))
    if($parent -eq [IO.Path]::GetFullPath($env:TEMP).TrimEnd('\') -and [IO.Path]::GetFileName($testHome) -match '^GlossaSetupTest-[0-9a-f]{32}$'){
        [IO.Directory]::Delete($testHome,$true)
    }
}
