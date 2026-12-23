param([string]$Exe=(Join-Path $PSScriptRoot '..\Glossa.exe'),[string]$Preview,
      [ValidateSet('argos','ollama')][string]$Engine='argos',
      [switch]$TestClipboard)
# Requires the local basic package, an interactive desktop and an available Ctrl+Shift+J.
$ErrorActionPreference='Stop'
if($Engine -eq 'ollama'){
    $models=(Invoke-RestMethod -Uri 'http://127.0.0.1:11434/api/tags' -TimeoutSec 4 -MaximumRedirection 0).models
    if($models.name -notcontains 'qwen2.5:7b'){throw 'This optional test requires the existing local qwen2.5:7b model'}
}
Add-Type -AssemblyName System.Drawing,PresentationCore,PresentationFramework,WindowsBase,System.Xaml,System.Web.Extensions,System.Net.Http
$references=@('System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Xaml.dll',[Windows.Window].Assembly.Location,[Windows.Media.Visual].Assembly.Location,[Windows.Rect].Assembly.Location)
Add-Type -Path "$PSScriptRoot\ScreenshotFixture.cs" -ReferencedAssemblies $references
$dir=[IO.Path]::Combine($env:TEMP,'GlossaShotTest-'+[guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($dir)
try {
    [IO.File]::WriteAllText("$dir\engine.txt",$Engine)
    "Testing screenshot translation with $Engine"
    if($TestClipboard){Write-Warning 'This opt-in test replaces the system clipboard with generated sample text.'}
    [ScreenshotFixture]::Run((Resolve-Path -LiteralPath $Exe).Path,$Preview,"$dir\hotkey.txt",$TestClipboard.IsPresent)
} finally {
    [IO.File]::Delete("$dir\engine.txt")
    [IO.Directory]::Delete($dir)
}
