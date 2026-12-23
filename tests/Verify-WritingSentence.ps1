param([string]$Exe=(Join-Path $PSScriptRoot '..\Glossa.exe'))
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
Expect 'He go to school yesterday.  ' 28 'He go to school yesterday.' 0
Expect 'One. Dr. Lee has 3.5 hours. Next.' 18 'Dr. Lee has 3.5 hours.' 5
Expect 'She said "Hi!" They waved.' 13 'She said "Hi!"' 0
Expect 'One. He go now. Next.' 9 'He go now.' 5
Expect 'I use 微信 every day.' 6 'I use 微信 every day.' 0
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

[WritingEditorFixture]::VerifyGeneric($type.Assembly)
'Generic UIA focus, read-only/password guards, TextEdit/IMM, single English edit, repeated and stale suggestions: PASS'

Add-Type -AssemblyName WindowsBase
$layout=$type.Assembly.GetType('WritingPlacement',$true)
$static=[Reflection.BindingFlags]'NonPublic, Static'
$calculate=$layout.GetMethod('Calculate',$static)
$moved=$layout.GetMethod('CaretMoved',$static)
$area=[Windows.Rect]::new(0,0,1000,800)
$empty=[Windows.Rect]::Empty
function CheckPlacement($case,[Windows.Rect]$bounds,[Windows.Rect]$caret,$left,$top,$below,$tip) {
    $result=$calculate.Invoke($null,@($bounds,$caret,$area,300.0,100.0))
    foreach($field in 'Left','Top','Below','TipLeft') {
        $expected=@{Left=$left;Top=$top;Below=$below;TipLeft=$tip}[$field]
        $actual=$layout.GetField($field,$fields).GetValue($result)
        if($actual -ne $expected) {throw "$case $field expected $expected, got $actual"}
    }
}
CheckPlacement 'small editor above the insertion point' '300,300,200,80' '340,320,2,20' 191 214 $false 142
CheckPlacement 'wide shallow composer with a short draft' '40,600,900,55' '246,603,1,26' 40 497 $false 198.5
CheckPlacement 'following a wrapped line' '40,600,900,90' '620,635,2,26' 396 529 $false 217
CheckPlacement 'first character at left edge' '40,600,900,55' '40,603,1,26' 40 497 $false 12
CheckPlacement 'no caret in wide composer' '40,600,900,55' $empty 40 494 $false 14
CheckPlacement 'top editor below' '300,12,200,40' $empty 250 58 $true 142
CheckPlacement 'large follows caret' '50,30,900,730' '650,500,2,18' 426 394 $false 217
CheckPlacement 'large follows first line below' '50,30,900,730' '650,40,2,18' 426 64 $true 217
CheckPlacement 'caret outside editor' '100,200,600,400' '750,450,2,18' 100 94 $false 14
CheckPlacement 'caret outside screen' '100,-200,600,600' '300,-100,2,18' 100 406 $true 14
CheckPlacement 'left edge' '0,300,20,40' $empty 0 194 $false 12
CheckPlacement 'right edge' '980,300,20,40' $empty 700 194 $false 262
$area=[Windows.Rect]::new(-1000,-200,1000,800)
CheckPlacement 'secondary monitor' '-990,-190,20,40' $empty -1000 -144 $true 12
$last=[Windows.Rect]::new(300,100,2,18)
foreach($sample in @(@('309,100,2,18',$false),@('316,100,2,18',$true),@('302,118,2,18',$true))) {
    if($moved.Invoke($null,@($last,[Windows.Rect]::Parse($sample[0]))) -ne $sample[1]) {throw "Unstable caret placement $sample"}
}
'Writing placement above/below, caret tracking, work-area edges, arrow clamps and jitter threshold: PASS'
