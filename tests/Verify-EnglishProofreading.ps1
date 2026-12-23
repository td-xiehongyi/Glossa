param([string]$Exe=(Join-Path $PSScriptRoot '..\Glossa.exe'),[switch]$LiveModel)
# Windows PowerShell 5.1. Model-free by default. LiveModel sends these fixtures only to loopback.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Net.Http,System.Web.Extensions
$asm=[Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $Exe).Path)
$private=[Reflection.BindingFlags]'NonPublic,Instance'
$static=[Reflection.BindingFlags]'NonPublic,Static'
$proof=$asm.GetType('EnglishProofreading',$true)
$detect=$proof.GetMethod('Detect',$static)
$constructor=$proof.GetConstructor($private,$null,[type[]]@([string]),$null)
$parse=$proof.GetMethod('Parse',$private)
function Field($item,[string]$name){$item.GetType().GetField($name,$private).GetValue($item)}
function CheckMode([string]$sentence,[string]$expected) {
    $got=$detect.Invoke($null,@($sentence))
    if("$got" -ne $expected){throw "Wrong writing mode for [$sentence] $got"}
}
foreach($s in '我在写代码。','这个 API 返回 404','请检查这个 response','明天和 Nina 见面。'){CheckMode $s Translate}
foreach($s in 'hello','I use 微信 every day.','He go to school yesterday.','She likes 北京烤鸭.',"It doesn't work.",'The API returns 404.'){CheckMode $s Proofread}
foreach($s in '404','!?',' ','https://example.test/abc','a@example.org','foo_bar','API'){CheckMode $s Idle}
CheckMode 'Hello 世界' Choose
'PASS Chinese, English, mixed, ambiguous and non-prose input'

function Review([string]$source,[string]$corrected,[string]$reason='时态需要调整。') {
    $request=$constructor.Invoke(@($source))
    $json=ConvertTo-Json -Compress -InputObject @{corrected=$corrected;explanation=$reason}
    $parse.Invoke($request,@([string]$json))
}
$sample='He go to school yesterday.'
if(Review 'hello' 'Hello'){throw 'A greeting was flagged solely for initial case'}
if(Review 'morning' 'Morning!'){throw 'An isolated fragment was flagged solely for case or punctuation'}
if(!(Review 'helo' 'hello')){throw 'A real spelling correction was lost'}
if(!(Review 'i work here.' 'I work here.')){throw 'Sentence capitalization was ignored'}
$good='He went to school yesterday.'
$market='i go to supermarket yestoday.'
$fixed='I went to the supermarket yesterday.'
$greeting='hello ,i go to supermarket yestodey'
$suggested='Hello, I went to the supermarket yesterday'
$plain='hello yestoday i go to supermarket'
$plainFixed='Hello, yesterday I went to the supermarket'
CheckMode $plain Proofread
$plainReview=Review $plain ($plainFixed+'.')
if(!$plainReview -or (Field $plainReview Text) -cne $plainFixed){throw 'Unpunctuated English lost its correction'}
$whole=Review $greeting ($suggested+'.')
if(!$whole -or (Field $whole Text) -cne $suggested){throw 'A greeting with several case, spacing, grammar and spelling changes was suppressed'}
$marked=@(Field $whole Changes | ForEach-Object {Field $_ After})
if(($marked -join '|') -cne 'Hello, I went|the|yesterday'){throw "Wrong highlight spans for the whole draft [$marked]"}
function CheckGreeting([string]$source,[string]$target){
    $reviewed=Review $source ($suggested+'.')
    if(!$reviewed -or (Field $reviewed Text) -cne $target){throw "Correction dropped or punctuation changed for [$source]"}
    $end=0
    foreach($change in (Field $reviewed Changes)){
        $start=Field $change Start
        $length=Field $change Length
        if($start -lt $end -or $target.Substring($start,$length) -cne (Field $change After)){throw "Highlight drift for [$source]"}
        $end=$start+$length
    }
}
foreach($first in 'hello','Hello'){
    foreach($comma in ' ,',',',', ',' , '){
        foreach($subject in 'i','I'){
            foreach($word in 'yestodey','yestoday','yesterday'){
                $line=$first+$comma+$subject+' go to supermarket '+$word
                CheckGreeting $line $suggested
                CheckGreeting ($line+'.') ($suggested+'.')
            }
        }
    }
}
'PASS 96 fixed-response variants with correct sentence endings and non-overlapping highlight ranges'
$comma=Review 'Hello ,I went to the supermarket yesterday' $suggested
if(!$comma -or (Field $comma Reason) -notmatch '逗号'){throw 'Comma spacing edit lost or mislabelled'}
if(!(Review 'she visit library yestaday' 'She visited the library yesterday')){throw 'Case-only matches did not count toward retained words'}
$correction=Review $market $fixed
if(!$correction -or (Field $correction Text) -cne $fixed){throw 'Several corrections in a short sentence were discarded'}
$marks=@(Field $correction Changes | ForEach-Object {Field $_ After})
if(($marks -join '|') -cne 'I went|the|yesterday'){throw "Missing capital, tense, article or spelling highlight [$marks]"}
$result=Review $sample $good
$changes=@(Field $result Changes)
if((Field $result Text) -cne $good -or $changes.Count -ne 1 -or
   (Field $changes[0] Before) -cne 'go' -or (Field $changes[0] After) -cne 'went' -or
   (Field $changes[0] Start) -ne 3 -or (Field $changes[0] Length) -ne 4) {throw 'Incorrect correction or highlight range'}
$multi=Review 'She have two pen.' 'She has two pens.'
if(@(Field $multi Changes).Count -ne 2){throw 'Two changes merged or lost'}
$typo=Review 'I recieve emails.' 'I receive emails.'
if((Field $typo Reason) -notmatch '字母顺序'){throw 'Transposed letters explained as grammar'}
$extra=@(Field (Review 'I have cat.' 'I have a cat.') Changes)[0]
$deleted=@(Field (Review 'It is a a test.' 'It is a test.') Changes)[0]
if((Field $extra Before) -ne '' -or (Field $deleted Length) -ne 0){throw 'Insertion/deletion mismatch'}
$named=Review 'He use 微信 every day.' 'He uses NAME0 every day.'
if((Field $named Text) -cne 'He uses 微信 every day.'){throw 'Chinese name lost'}
$collision=Review 'He use NAME0 and 微信.' 'He uses NAME0 and NAMEX0.'
if((Field $collision Text) -cne 'He uses NAME0 and 微信.'){throw 'Literal name collision'}
foreach($pair in @(
    @($good,''),@($good,$good),@('Good morning','Good morning.'),
    @('He use 微信 every day.','He uses WeChat every day.'),
    @('I use 微信 every day.','我每天使用微信。'),
    @('I use 微信 and QQ.','I use NAME0 and Q.'),
    @('They use 微信 and 微博.','They use NAME1 and NAME0.'),
    @('It return 404.','It returns 403.'),
    @('Where are','Where are you going?'),
    @('I like coffee.','I do not like coffee.'),
    @('I already sent it.','I have already sent it.'),
    @('He read a book.','An entirely different idea.'),
    @($greeting,'Hello, your new computer will arrive shortly.'),
    @($greeting,'Hello, I did not go to the supermarket yesterday.'),
    @($greeting,'Hello, I went to the supermarket yesterday. Please send it.'),
    @('Hello, I went to the supermarket yesterday.','Hello ,I went to the supermarket yesterday.'),
    @($sample,'He went to school yesterday. Send it now.')
)){
    if(Review $pair[0] $pair[1]){throw "Unsafe or unnecessary correction for [$($pair[0])]"}
}
$request=$constructor.Invoke(@($sample))
foreach($json in 'bad json','{}','{"corrected":null,"explanation":""}','{"corrected":"He went\nnow.","explanation":"test"}'){
    $failed=$false
    try{$null=$parse.Invoke($request,@($json))}catch{$failed=$_.Exception.GetBaseException() -is [IO.InvalidDataException]}
    if(!$failed){throw "Bad correction accepted $json"}
}
'PASS changed word ranges, insertions, deletions, placeholders, no-op, malformed and unsafe results'

if($LiveModel) {
    $local=$asm.GetType('LocalTranslator',$true)
    $obj=[Activator]::CreateInstance($local,$true)
    $token=[Threading.CancellationToken]::None
    try {
        $state=$local.GetMethod('Detect',$private).Invoke($obj,@($token)).GetAwaiter().GetResult()
        if("$state" -ne 'Ready'){throw 'Start an existing Ollama with qwen2.5:7b first. This test never installs models.'}
        $method=$local.GetMethod('Proofread',$private)
        foreach($case in @(
            @('hello',''),@($sample,$good),@($good,''),@('I use 微信 every day.',''),
            @($market,$fixed),@($fixed,''),
            @($plain,$plainFixed),
            @($greeting,$suggested),@(($greeting+'.'),($suggested+'.')),
            @('hello, i go to supermarket yestodey',$suggested),
            @('hello ,i go to supermarket yestoday',$suggested),
            @('Hello ,I went to the supermarket yesterday',$suggested),
            @($suggested,''),@(($suggested+'.'),''),
            @('He use 微信 every day.','He uses 微信 every day.'),
            @('I has a book.','I have a book.'),@('I hav a cat.','I have a cat.'),
            @('I already sent it.',''),@('I recieve emails.','I receive emails.'),
            @('How are you?',''),@('I am learning English.',''),@('The API returns 404.','')
        )){
            $result=$method.Invoke($obj,@($case[0],$token)).GetAwaiter().GetResult()
            $actual=if($result){Field $result Text}else{''}
            if($actual -cne $case[1]){throw "Model mismatch for [$($case[0])] received [$actual]"}
            if($result -and (Field $result Reason) -notmatch '[\u4e00-\u9fff]'){throw 'Missing Chinese explanation'}
            "PASS local model [$($case[0])] -> [$actual]"
        }
    } finally {$obj.Dispose()}
}
