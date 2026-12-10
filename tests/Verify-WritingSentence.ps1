param([string]$Exe=(Join-Path $PSScriptRoot '../译澈.exe'))
$ErrorActionPreference='Stop'
$type=[Reflection.Assembly]::LoadFrom((Resolve-Path $Exe)).GetType('DraftSentence')
$at=$type.GetMethod('At',[Reflection.BindingFlags]'Static,NonPublic')
$fields=[Reflection.BindingFlags]'Instance,NonPublic'
function At([string]$text,[int]$offset){$at.Invoke($null,@($text,$offset))}
function Expect([string]$text,[int]$offset,[string]$part,[int]$start) {
    $got=At $text $offset
    if ($start -lt 0) {if ($null -ne $got) {throw 'Expected empty sentence'};return}
    if (!$got -or $type.GetField('Text',$fields).GetValue($got) -cne $part -or $type.GetField('Start',$fields).GetValue($got) -ne $start) {
        throw "Sentence mismatch at $offset (expected $part at $start)"
    }
}
Expect '我下课了。你在哪儿？' 10 '你在哪儿？' 5
Expect '我下课了。你在哪儿？' 5 '我下课了。' 0
Expect '我周五到。我周五到。' 7 '我周五到。' 5
Expect '他说“好！”我同意。' 5 '他说“好！”' 0
Expect "上一行。`r`n 下一行  " 9 '下一行' 7
Expect "上一行。`r`n" 6 '' -1
Expect '票价3.5元。好了。' 5 '票价3.5元。' 0
Expect '去 qq.com 看看。' 6 '去 qq.com 看看。' 0
Expect '   ' 1 '' -1
Expect '' 0 '' -1
$first=At '我周五到。' 5
$matches=$type.GetMethod('Matches',$fields)
if ($matches.Invoke($first,@((At '我周六到。' 5)))) {throw 'Stale text accepted'}
if ($matches.Invoke((At '好。好。' 2),@((At '好。好。' 4)))) {throw 'Repeated sentence at another offset accepted'}
if (!$matches.Invoke($first,@((At '我周五到。' 3)))) {throw 'Movement within the same sentence invalidated it'}
'Sentence boundaries, caret movement, repeated text and stale preview: PASS'

# Replay editor-local UIA observations against the classifier in the built EXE.
# Range text and event payloads are independent. A soft wrap inserts no newline.
$imeType=$type.Assembly.GetType('QqComposition',$true)
$changed=$imeType.GetMethod('Changed',$fields)
$isActive=$imeType.GetMethod('IsActive',$fields)
$state=[Activator]::CreateInstance($imeType,$true)
$ticks=[long]0
$frequency=[Diagnostics.Stopwatch]::Frequency
$draft=('今天讨论这个安排，' * 32)+'明天再确认'
$readDraft=[Func[string]]{ $draft }
$readRange=[Func[string]]{ $range }
function Notice([bool]$pending,[string]$payload) {
    [void]$changed.Invoke($state,@($pending,$payload,$ticks,$readRange,$readDraft))
}
function CheckIme([AllowNull()][string]$sample,[bool]$expected,[string]$case) {
    $sampleRange=[Func[string]]{ $sample }
    $actual=$isActive.Invoke($state,@($sampleRange,$ticks,$readDraft))
    if($actual -ne $expected) {throw "IME mismatch ($case): expected $expected, got $actual"}
}

CheckIme '明天' $false 'open on a wrapped committed draft'
CheckIme 'Q群' $false 'whole residual range matters'
CheckIme '。' $false 'committed punctuation'
CheckIme '' $false 'collapsed range'
CheckIme 'ni' $true 'open during pinyin with displaced range endpoints'
CheckIme "xi'an" $true 'separated pinyin syllables'
CheckIme 'nǐ' $true 'tone-marked pinyin'
$range='旧'
Notice $true 'ni'
CheckIme $range $true 'event arrives before updated range'
$ticks+=$frequency*60
CheckIme 'ni' $true 'candidate held for a minute'
CheckIme '你' $false 'pinyin committed with finalization event omitted'
$range='拟'
Notice $true '拟'
$ticks+=$frequency*60
CheckIme $range $true 'uncommitted Han candidate'
Notice $false '拟'
CheckIme $range $false 'same Han text after explicit commit'
'IME preedit, delayed range, held candidate and wrapped committed text: PASS'

# A finalized range can point at an older Latin fragment in a mixed draft.
$draft+='，交给 Nina。'
$range='Nina'
Notice $false '。'
CheckIme $range $false 'phonetic-looking residue from a known commit'
CheckIme 'ni' $true 'a new preedit changes the range before its event'
CheckIme $range $true 'previous range cannot reuse an invalidated finalization'
Notice $false '。'
$draft+='Nina'
CheckIme $range $true 'changed draft invalidates the commit observation'
Notice $true $range
CheckIme $range $true 'new preedit reuses the same text'
Notice $true ''
CheckIme $range $false 'empty update cancels preedit with residual range'
$freshState=[Activator]::CreateInstance($imeType,$true)
if(!$isActive.Invoke($freshState,@($readRange,$ticks,$readDraft))) {throw 'Commit evidence leaked across editors'}
'IME finalization, cancellation, stale Latin range and editor isolation: PASS'

$racingRange=[Func[string]]{ Notice $true 'ni'; return '旧' }
if(!$isActive.Invoke($state,@($racingRange,$ticks,$readDraft))) {throw 'Accepted a range sampled across an IME event'}
'IME event arriving during a range read: PASS'

Add-Type -Path (Join-Path $PSScriptRoot 'WritingEditorFixture.cs')
[WritingEditorFixture]::Verify($type.Assembly)
'QQ editor Read/Replace with displaced preedit and wrapped residue (simulated UIA): PASS'
