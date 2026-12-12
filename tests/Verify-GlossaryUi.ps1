param([string]$Exe=(Join-Path $PSScriptRoot '..\译澈-术语版.exe'))
# Windows PowerShell 5.1, STA. Load the embedded page without starting the app, hooks or services.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationFramework,WindowsBase,System.Web.Extensions
$assembly=[Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $Exe).Path)
$flags=[Reflection.BindingFlags]'Instance,NonPublic'
$type=$assembly.GetType('App',$true)
$panelType=$assembly.GetType('App+GlossaryPanel',$true)
$stream=$assembly.GetManifestResourceStream('Settings.xaml')
try { $shell=[Windows.Markup.XamlReader]::Load($stream) } finally { $stream.Dispose() }
function Get-GlossaryControl([string]$Name) {
    $control=$shell.FindName($Name)
    if ($null -eq $control) {throw "Missing control $Name"}
    $control
}
function Invoke-GlossaryButton([string]$Name) {
    $button=Get-GlossaryControl $Name
    if (!$button.IsEnabled -or $button.Visibility -ne 'Visible') { throw "Unavailable button $Name" }
    $button.RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Primitives.ButtonBase]::ClickEvent))
}
$root=[IO.Path]::Combine([IO.Path]::GetTempPath(),'GlossaTermsUi-'+[guid]::NewGuid().ToString('N'))
# No constructor runs. Only the temporary config path is used by the panel.
$app=[Runtime.Serialization.FormatterServices]::GetUninitializedObject($type)
$type.GetField('config',$flags).SetValue($app,[IO.Path]::Combine($root,'hotkey.txt'))
$file=$type.GetProperty('GlossaryPath',$flags).GetValue($app,$null)
if ([IO.Path]::GetFullPath($file) -ne [IO.Path]::Combine($root,'glossary.json')) {throw 'Unisolated glossary path'}
[void][IO.Directory]::CreateDirectory($root)
try {
    $ctor=$panelType.GetConstructor($flags,$null,[type[]]@($type,[Windows.Controls.Border]),$null)
    $panel=$ctor.Invoke([object[]]@($app,$shell))
    $pages=Get-GlossaryControl Pages
    $pages.SelectedIndex=6
    $shell.Measure([Windows.Size]::new(720,760))
    $shell.Arrange([Windows.Rect]::new(0,0,720,760))
    $shell.UpdateLayout()
    $english=Get-GlossaryControl GlossaryEnglish
    $chinese=Get-GlossaryControl GlossaryChinese
    $list=Get-GlossaryControl GlossaryList
    $state=Get-GlossaryControl GlossaryStatus
    if (!(Get-GlossaryControl GlossaryTab).IsSelected -or (Get-GlossaryControl GlossaryEmpty).Visibility -ne 'Visible' -or
        $english.ActualWidth -lt 100 -or $list.Items.Count -ne 0 -or [IO.File]::Exists($file)) {throw 'Initial state'}
    $english.Text='inference'
    $chinese.Text='推理'
    Invoke-GlossaryButton GlossarySave
    if ($list.Items.Count -ne 1 -or ![IO.File]::Exists($file)) {throw "Add failed: $($state.Text)"}
    $before=[IO.File]::ReadAllText($file)
    $english.Text='INFERENCE'
    $chinese.Text='推断'
    Invoke-GlossaryButton GlossarySave
    if ($list.Items.Count -ne 1 -or [IO.File]::ReadAllText($file) -cne $before -or
        $state.Text -notmatch '失败' -or $chinese.Text -ne '推断') {throw 'Duplicate protection'}
    Invoke-GlossaryButton GlossaryCancel
    $list.SelectedIndex=0
    Invoke-GlossaryButton GlossaryEdit
    if ($english.Text -cne 'inference' -or $chinese.Text -ne '推理') {throw 'Editor did not load selected term'}
    $chinese.Text='推断'
    Invoke-GlossaryButton GlossarySave
    $pages.SelectedIndex=3
    $pages.SelectedIndex=6
    if ($list.Items.Count -ne 1 -or $list.Items[0].Chinese -ne '推断') {throw 'Edit persistence'}
    $list.SelectedIndex=0
    $before=[IO.File]::ReadAllText($file)
    Invoke-GlossaryButton GlossaryDelete
    if ((Get-GlossaryControl GlossaryDeleteBox).Visibility -ne 'Visible' -or [IO.File]::ReadAllText($file) -cne $before) {
        throw 'Deletion did not wait for confirmation'
    }
    Invoke-GlossaryButton GlossaryCancelDelete
    if ($list.Items.Count -ne 1 -or [IO.File]::ReadAllText($file) -cne $before) {throw 'Cancelled deletion modified glossary'}
    Invoke-GlossaryButton GlossaryDelete
    Invoke-GlossaryButton GlossaryConfirmDelete
    $pages.SelectedIndex=3
    $pages.SelectedIndex=6
    if ($list.Items.Count -ne 0 -or (Get-GlossaryControl GlossaryEmpty).Visibility -ne 'Visible') {throw 'Confirmed deletion'}
    $pages.SelectedIndex=3
    [IO.File]::WriteAllText($file,'{malformed')
    $pages.SelectedIndex=6
    if ($english.IsEnabled -or (Get-GlossaryControl GlossarySave).IsEnabled -or
        (Get-GlossaryControl GlossaryRetry).Visibility -ne 'Visible' -or [IO.File]::ReadAllText($file) -cne '{malformed') {
        throw 'Unreadable file was not protected'
    }
    [IO.File]::WriteAllText($file,$before)
    Invoke-GlossaryButton GlossaryRetry
    if (!$english.IsEnabled -or $list.Items.Count -ne 1) {throw 'Retry did not recover'}
    'PASS glossary UI: layout, empty state, add, duplicate, edit, reload, cancel/confirm deletion, read error and retry'
} finally {
    if ([IO.File]::Exists($file)) { [IO.File]::Delete($file) }
    [IO.Directory]::Delete($root,$false)
}
