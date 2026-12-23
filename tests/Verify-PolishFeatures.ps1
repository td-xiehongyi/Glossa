param([string]$Exe=(Join-Path $PSScriptRoot '..\Glossa.exe'),[switch]$Argos)
# Windows PowerShell 5.1, STA. Verifies Phase 1 + Phase 2 polish features in isolation.
$ErrorActionPreference='Stop'
[Console]::OutputEncoding=[Text.Encoding]::UTF8
Add-Type -AssemblyName PresentationFramework,PresentationCore,WindowsBase,System.Windows.Forms,System.Web.Extensions
$asm=[Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $Exe).Path)
$inst=[Reflection.BindingFlags]'Instance,NonPublic,Public'
$stat=[Reflection.BindingFlags]'Static,NonPublic,Public'

function Assert($ok,[string]$msg) { if(!$ok) { throw $msg } }

# 1. Build version metadata
$ver=$asm.GetName().Version
Assert ($ver.Major -eq 1 -and $ver.Minor -eq 2 -and $ver.Build -eq 0) "Unexpected assembly version: $ver"
'PASS assembly version metadata'

# 2. Terminal copy safety & excluded app parsing
$desktop=$asm.GetType('Desktop',$true)
$fallback=$desktop.GetMethod('FallbackCopyShortcut',$stat)
$ownerless=$desktop.GetMethod('AllowsOwnerlessPlainClipboard',$stat)
foreach($p in 'pebrel','windowsterminal','alacritty','wezterm-gui','warp') {
    Assert ("$($fallback.Invoke($null,@($p)))" -eq 'CtrlShiftC') "Expected CtrlShiftC for $p"
    Assert ($ownerless.Invoke($null,@($p))) "Expected ownerless plain clipboard for $p"
}
foreach($p in 'conhost','cmd','powershell','pwsh','mintty','openconsole') {
    Assert ("$($fallback.Invoke($null,@($p)))" -eq 'CtrlInsert') "Expected CtrlInsert for $p"
    Assert ($ownerless.Invoke($null,@($p))) "Expected ownerless plain clipboard for $p"
}
foreach($p in 'notepad','chrome','wps','code',$null) {
    Assert ("$($fallback.Invoke($null,@($p)))" -eq 'CtrlC') "Expected CtrlC for $p"
    Assert (!$ownerless.Invoke($null,@($p))) "Unexpected ownerless plain clipboard for $p"
}
$parseApps=$desktop.GetMethod('ParseExcludedApps',$stat)
$formatApps=$desktop.GetMethod('FormatExcludedApps',$stat)
$parsed=$parseApps.Invoke($null,@("Chrome.exe, msedge; EXPLORER.EXE`r`nchrome"))
Assert ($parsed.Count -eq 3 -and $parsed.Contains('chrome') -and $parsed.Contains('msedge') -and $parsed.Contains('explorer')) 'ParseExcludedApps failed'
Assert ($formatApps.Invoke($null,[object[]]@(,$parsed)) -ceq "chrome`r`nexplorer`r`nmsedge") 'FormatExcludedApps failed'
'PASS terminal copy shortcuts and excluded app normalization'

# 3. AutoStart registry helper (isolated HKCU test key)
$autoStart=$asm.GetType('AutoStart',$true)
$testKey='Software\td-xiehongyi\Glossa\TestRun-' + [guid]::NewGuid().ToString('N')
try {
    Assert (!$autoStart.GetMethod('IsEnabled',$stat).Invoke($null,@($testKey))) 'Fresh test key should be disabled'
    $autoStart.GetMethod('SetEnabled',$stat).Invoke($null,@($true,(Resolve-Path -LiteralPath $Exe).Path,$testKey))
    Assert ($autoStart.GetMethod('IsEnabled',$stat).Invoke($null,@($testKey))) 'AutoStart did not enable'
    $autoStart.GetMethod('SetEnabled',$stat).Invoke($null,@($false,$null,$testKey))
    Assert (!$autoStart.GetMethod('IsEnabled',$stat).Invoke($null,@($testKey))) 'AutoStart did not disable'
} finally {
    [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKeyTree($testKey,$false)
}
'PASS isolated Windows AutoStart registry toggle'

# 4. Hotkey pause/resume + side-button exclusion + card drag state
$appType=$asm.GetType('App',$true)
$app=[Activator]::CreateInstance($appType)
$app.ShutdownMode='OnExplicitShutdown'
$ps=[Windows.Interop.HwndSourceParameters]::new('Glossa polish test'); $ps.WindowStyle=0
$sink=[Windows.Interop.HwndSource]::new($ps)
$scratch=[IO.Path]::Combine($env:TEMP,'GlossaPolish-'+[guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($scratch)
try {
    $appType.GetField('sink',$inst).SetValue($app,$sink)
    $appType.GetField('config',$inst).SetValue($app,(Join-Path $scratch 'hotkey.txt'))
    $appType.GetField('appearance',$inst).SetValue($app,[Activator]::CreateInstance($asm.GetType('GlassAppearance')))
    $mouse=$appType.GetMethod('Mouse',$inst)
    $appType.GetField('mouseFn',$inst).SetValue($app,[Delegate]::CreateDelegate($appType.GetField('mouseFn',$inst).FieldType,$app,$mouse))
    $appType.GetMethod('UpdateMouse',$inst).Invoke($app,@())
    Assert ($appType.GetField('mouseHook',$inst).GetValue($app) -ne [IntPtr]::Zero) 'Expected active mouse hook'
    $appType.GetMethod('SetHotkeysPaused',$inst).Invoke($app,@($true))
    Assert ($appType.GetProperty('HotkeysPaused',$inst).GetValue($app,$null)) 'Expected paused state'
    Assert ($appType.GetField('mouseHook',$inst).GetValue($app) -eq [IntPtr]::Zero) 'Pause should unhook mouse'
    $appType.GetMethod('SetHotkeysPaused',$inst).Invoke($app,@($false))
    Assert (!$appType.GetProperty('HotkeysPaused',$inst).GetValue($app,$null)) 'Expected resumed state'
    Assert ($appType.GetField('mouseHook',$inst).GetValue($app) -ne [IntPtr]::Zero) 'Resume should restore mouse hook'
    $appType.GetField('excludedApps',$inst).SetValue($app,$parsed)
    $isExcl=$appType.GetMethod('IsSideButtonExcluded',$inst)
    Assert ($isExcl.Invoke($app,@('chrome','notepad'))) 'Foreground excluded app missed'
    Assert ($isExcl.Invoke($app,@('notepad','explorer'))) 'Cursor excluded app missed'
    Assert (!$isExcl.Invoke($app,@('notepad','wps'))) 'Unlisted app wrongly excluded'

    # 5. Glossary Upsert, CSV/TSV/JSON import & export, search UI, and popup quick-add
    $glossary=$asm.GetType('Glossary',$true)
    $gPath=[IO.Path]::Combine($scratch,'glossary.json')
    Assert ($glossary.GetMethod('Upsert',$stat).Invoke($null,[object[]]@([string]$gPath,'Glossa','译澈'))) 'Upsert add failed'
    Assert (!$glossary.GetMethod('Upsert',$stat).Invoke($null,[object[]]@([string]$gPath,'glossa','译澈助手'))) 'Upsert update should return false'
    $csvPath=[IO.Path]::Combine($scratch,'terms.csv')
    [IO.File]::WriteAllText($csvPath,"English,Chinese`r`n`"Context Window`",`"上下文窗口`"`r`nGlossa,译澈`r`nPrompt,提示词`r`n")
    $imported=$glossary.GetMethod('ParseImportFile',$stat).Invoke($null,[object[]]@([string]$csvPath))
    Assert ($imported.Count -eq 3) "Expected 3 imported rows, got $($imported.Count)"
    $existing=[Glossary]::Load($gPath)
    $mergeArgs=[object[]]@($existing,$imported,0,0)
    $merged=$glossary.GetMethod('MergeEntries',$stat).Invoke($null,$mergeArgs)
    Assert ($merged.Count -eq 3 -and $mergeArgs[2] -eq 2 -and $mergeArgs[3] -eq 1) "Bad merge counts: added=$($mergeArgs[2]) updated=$($mergeArgs[3])"
    $outCsv=[IO.Path]::Combine($scratch,'export.csv')
    $glossary.GetMethod('ExportCsv',$stat).Invoke($null,[object[]]@([string]$outCsv,$merged))
    $roundTrip=$glossary.GetMethod('ParseImportFile',$stat).Invoke($null,[object[]]@([string]$outCsv))
    Assert ($roundTrip.Count -eq 3 -and $roundTrip[0].Chinese -eq '译澈') 'CSV export round-trip failed'
    $outJson=[IO.Path]::Combine($scratch,'export.json')
    $glossary.GetMethod('ExportJson',$stat).Invoke($null,[object[]]@([string]$outJson,$merged))
    Assert ($glossary.GetMethod('ParseImportFile',$stat).Invoke($null,[object[]]@([string]$outJson)).Count -eq 3) 'JSON export round-trip failed'

    # Popup quick-add + drag state reset
    $appType.GetMethod('BuildCard',$inst).Invoke($app,@())
    $appType.GetField('source',$inst).SetValue($app,'embeddings')
    $appType.GetField('answer',$inst).SetValue($app,'向量嵌入')
    $appType.GetField('target',$inst).SetValue($app,'中文')
    $appType.GetMethod('PresentTranslation',$inst).Invoke($app,@())
    $saveTerm=$appType.GetField('saveTerm',$inst).GetValue($app)
    Assert ($saveTerm.Visibility -eq 'Visible' -and $saveTerm.IsEnabled) 'SaveTerm button should be visible for short term'
    $saveTerm.RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Primitives.ButtonBase]::ClickEvent))
    Assert ($appType.GetField('termSaved',$inst).GetValue($app) -and !$saveTerm.IsEnabled) 'Quick-add term did not mark saved'
    Assert (([Glossary]::Load($gPath) | Where-Object { $_.English -eq 'embeddings' -and $_.Chinese -eq '向量嵌入' }).Count -eq 1) 'Quick-add term not persisted'
    $appType.GetField('dragged',$inst).SetValue($app,$true)
    $appType.GetMethod('ResetPopup',$inst).Invoke($app,@())
    Assert (!$appType.GetField('dragged',$inst).GetValue($app) -and $appType.GetField('tip',$inst).GetValue($app).Visibility -eq 'Visible') 'ResetPopup did not clear drag state'
    $appType.GetField('card',$inst).GetValue($app).Close()

    # Glossary UI search filter
    $stream=$asm.GetManifestResourceStream('Settings.xaml')
    try { $shell=[Windows.Markup.XamlReader]::Load($stream) } finally { $stream.Dispose() }
    $panelType=$asm.GetType('App+GlossaryPanel',$true)
    $null=$panelType.GetConstructor($inst,$null,[type[]]@($appType,[Windows.Controls.Border]),$null).Invoke([object[]]@($app,$shell))
    $shell.FindName('Pages').SelectedIndex=6
    $list=$shell.FindName('GlossaryList')
    $search=$shell.FindName('GlossarySearch')
    Assert ($list.Items.Count -eq 2) "Expected 2 terms loaded, got $($list.Items.Count)"
    $search.Text='embed'
    Assert ($list.Items.Count -eq 1 -and $list.Items[0].English -eq 'embeddings') 'Glossary search filter failed'
    $search.Text=''
    Assert ($list.Items.Count -eq 2) 'Glossary search clear failed'
    'PASS hotkey pause, side-button exclusion, glossary import/export/search and popup quick-add'

    # 6. Component storage inspection & reclaimable cleanup (active generation preserved)
    $compHome=[IO.Path]::Combine($scratch,'comp-home')
    $activeId=[guid]::NewGuid().ToString('N')
    $staleId=[guid]::NewGuid().ToString('N')
    $activeRoot=Join-Path $compHome "basic\$activeId"
    $staleRoot=Join-Path $compHome "basic\$staleId"
    $legacyRoot=Join-Path $compHome 'argos'
    $dlRoot=Join-Path $compHome 'downloads'
    foreach($dir in "$activeRoot\runtime\ctranslate2","$activeRoot\runtime\sentencepiece","$activeRoot\models\en_zh\model","$activeRoot\models\zh_en\model","$activeRoot\tessdata",$staleRoot,$legacyRoot,$dlRoot) {
        [void][IO.Directory]::CreateDirectory($dir)
    }
    $reader=New-Object IO.StreamReader($asm.GetManifestResourceStream('components.json'))
    try { $manifest=$reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
    foreach($name in 'python.exe','python313.dll','python313.zip','msvcp140.dll','tesseract50.dll','leptonica-1.82.0.dll','ctranslate2\ctranslate2.dll','sentencepiece\__init__.py') {
        [IO.File]::WriteAllBytes((Join-Path "$activeRoot\runtime" $name),[byte[]](1..16))
    }
    foreach($dir in 'en_zh','zh_en') {
        foreach($f in 'model\model.bin','model\config.json','model\shared_vocabulary.json','sentencepiece.model') {
            [IO.File]::WriteAllBytes((Join-Path "$activeRoot\models\$dir" $f),[byte[]](1..16))
        }
    }
    foreach($id in 'eng','chi_sim') {
        $sz=($manifest | Where-Object id -eq $id).size
        $fs=[IO.File]::Create((Join-Path "$activeRoot\tessdata" "$id.traineddata"))
        try { $fs.SetLength($sz) } finally { $fs.Dispose() }
    }
    [IO.File]::WriteAllText((Join-Path $compHome 'basic.txt'),$activeId)
    [IO.File]::WriteAllBytes((Join-Path $staleRoot 'old.bin'),(New-Object byte[] 4096))
    [IO.File]::WriteAllBytes((Join-Path $legacyRoot 'legacy.bin'),(New-Object byte[] 8192))
    [IO.File]::WriteAllBytes((Join-Path $dlRoot 'cache.part'),(New-Object byte[] 2048))
    $compType=$asm.GetType('ComponentSetup',$true)
    $store=$compType.GetConstructor($inst,$null,[type[]]@([string]),$null).Invoke([object[]]@([string]$compHome))
    Assert ($compType.GetProperty('BasicReady',$inst).GetValue($store,$null)) 'Synthetic basic install should be ready'
    $info=$compType.GetMethod('InspectStorage',$inst).Invoke($store,@())
    $infoType=$info.GetType()
    $unused=$infoType.GetField('UnusedBasicBytes',$inst).GetValue($info)
    $legacy=$infoType.GetField('LegacyArgosBytes',$inst).GetValue($info)
    $cacheB=$infoType.GetField('CacheBytes',$inst).GetValue($info)
    Assert ($unused -eq 4096 -and $legacy -eq 8192 -and $cacheB -eq 2048) "Wrong storage breakdown: unused=$unused legacy=$legacy cache=$cacheB"
    $freed=$compType.GetMethod('CleanReclaimable',$inst).Invoke($store,@())
    Assert ($freed -eq (4096+8192+2048)) "Expected 14336 freed, got $freed"
    Assert ((Test-Path $activeRoot) -and !(Test-Path $staleRoot) -and !(Test-Path $legacyRoot) -and $compType.GetProperty('BasicReady',$inst).GetValue($store,$null)) 'Cleanup damaged active install or missed stale dirs'
    'PASS component storage inspection and safe cleanup'

    # 7. Optional live Argos idle worker auto-exit
    if($Argos) {
        $argType=$asm.GetType('ArgosTranslator',$true)
        $defRoot=$compType.GetField('Default',$stat).GetValue($null)
        $trRoot=$compType.GetProperty('TranslationRoot',$inst).GetValue($defRoot,$null)
        $ctor=$argType.GetConstructor($inst,$null,[type[]]@([string],[TimeSpan]),$null)
        $arg=$ctor.Invoke([object[]]@([string]$trRoot,[TimeSpan]::FromMilliseconds(1200)))
        try {
            $first=$arg.Translate('apple','中文',[Threading.CancellationToken]::None).GetAwaiter().GetResult()
            Assert (![string]::IsNullOrWhiteSpace($first) -and $argType.GetProperty('WorkerRunning',$inst).GetValue($arg,$null)) 'Worker should be running right after translation'
            Start-Sleep -Milliseconds 1800
            Assert (!$argType.GetProperty('WorkerRunning',$inst).GetValue($arg,$null)) 'Idle worker did not auto-exit'
            $second=$arg.Translate('library','中文',[Threading.CancellationToken]::None).GetAwaiter().GetResult()
            Assert (![string]::IsNullOrWhiteSpace($second) -and $argType.GetProperty('WorkerRunning',$inst).GetValue($arg,$null)) 'Worker did not cleanly restart after idle exit'
            "PASS Argos idle auto-exit and clean restart ($first / $second)"
        } finally { $arg.Dispose() }
    }
} finally {
    $appType.GetMethod('StopHotkeys',$inst).Invoke($app,@())
    $sink.Dispose()
    if(Test-Path -LiteralPath $scratch) { [IO.Directory]::Delete($scratch,$true) }
}
