param([string]$Exe=(Join-Path $PSScriptRoot '../译澈-术语版.exe'))
# Windows PowerShell 5.1. The only file written here is a unique temporary glossary.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Web.Extensions
[void][Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $Exe).Path)
$path=[IO.Path]::Combine($env:TEMP,('GlossaTerms-'+[guid]::NewGuid().ToString('N')+'.json'))

function Check-Term($source, $expected, $context=$null, $target='中文', $entries=$null) {
    $found=[Glossary]::Match($source, $target, $context, $entries)
    if ($null -eq $expected) {
        if ($found.Length -ne 0) {throw "Unexpected match for $source ($context)"}
        return
    }
    if ($found.Length -ne 1 -or $found[0].Translation -cne $expected) {
        throw "Expected $source -> $expected ($context), got $($found.Translation)"
    }
    $hit=$found[0]
    if ($source.Substring($hit.Start,$hit.Length) -cne $hit.Original) {throw "Bad source span for $source"}
}
function Require-Rejection([scriptblock]$action) {
    try {& $action} catch {
        if ($_.Exception.GetBaseException() -is [IO.InvalidDataException] -or
            $_.Exception.InnerException -is [IO.InvalidDataException]) {return}
        throw
    }
    throw 'Invalid glossary was accepted'
}
function New-Entry([string]$english,[string]$chinese) {
    [GlossaryEntry]@{English=$english;Chinese=$chinese}
}

Check-Term 'Machine Learning' '机器学习'
Check-Term '大语言模型' 'large language model' $null '英文'
Check-Term 'Multi-head attention' '多头注意力'
Check-Term 'thread pool' '线程池'
Check-Term 'tokenizer' '分词器'
Check-Term 'trainAI AI2 my_API πAI _llm_ AI模型2x' '人工智能'
Check-Term 'trainAI AI2 my_API πAI _llm_ mytokenizer' $null
Check-Term 'unknown text' $null 'The LLM API uses a neural network.'
Check-Term 'token' '词元' 'The LLM processes each token.'
Check-Term 'token' '令牌' 'The API requires a bearer token.'
Check-Term 'token' '令牌' 'The LLM requires an access token for authentication.'
Check-Term 'thread' '线程' 'This thread is running on a different CPU.'
Check-Term 'attention' '注意力' 'The transformer computes attention scores.'
Check-Term 'inference' '推理' 'Run inference on the neural network.'
Check-Term '注意力' 'attention' '神经网络如何分配注意力？' '英文'
Check-Term '推理小说' $null '人工智能' '英文'
Check-Term 'thread' $null 'The forum thread mentions CPU performance.'
Check-Term 'attention' $null 'Pay close attention when using AI.'
Check-Term 'token' $null 'A small token of gratitude.'
foreach($term in 'token','attention','thread','inference') {Check-Term $term $null}
$hits=[Glossary]::Match("A machine  learning algorithm for LLM inference.",'中文',$null,$null)
if($hits.Length -ne 4 -or ($hits.Translation -join '/') -cne '机器学习/算法/大语言模型/推理' -or
   $hits[0].Start -ne 2 -or $hits[0].Original -cne 'machine  learning' -or $hits[0].Length -ne 17) {
    throw 'Selection cues, source offsets or ordering failed'
}
$terms=[Glossary]::Match('Process one LLM token. Refresh the API token. A token of gratitude.','中文',$null,$null)
if (($terms.Where({$_.Original -eq 'token'}).Translation -join '/') -cne '词元/令牌') {
    throw 'Unrelated sentences affected the sense of a repeated term'
}
'PASS bilingual phrases, boundaries, offsets, ambiguity and context isolation'

try {
    $items=[Glossary]::Load($path)
    if ($items.Count -ne 0 -or (Test-Path -LiteralPath $path)) {throw 'Missing file must open as an empty glossary'}
    $items.Add((New-Entry 'Token' '字元'))
    $items.Add((New-Entry 'Machine' '设备'))
    $items.Add((New-Entry ' Machine   Learning ' '机器研习'))
    $items.Add((New-Entry 'C++' '加加语言'))
    $items.Add((New-Entry '.NET' '点网平台'))
    $items.Add((New-Entry 'C#' '井号语言'))
    [Glossary]::Save($path,$items)
    $items=[Glossary]::Load($path)
    if ($items.Count -ne 6 -or $items[2].English -cne 'Machine Learning') {throw 'Round trip failed'}
    Check-Term 'TOKEN' '字元' 'API bearer token' '中文' $items
    Check-Term '字元' 'Token' $null '英文' $items
    Check-Term 'machine learning' '机器研习' $null '中文' $items
    Check-Term 'C++17 C#Script ASP.NET C+++ C##' $null $null '中文' $items
    $hits=[Glossary]::Match('Use C++, .NET, C# and AI.','中文',$null,$items)
    if ($hits.Length -ne 4 -or ($hits.Translation -join '/') -cne '加加语言/点网平台/井号语言/人工智能' -or
        !$hits[0].Personal -or $hits[3].Personal) {throw 'Literal matching or attribution failed'}
    $items.Add((New-Entry 'System' '操作系统'))
    $items.Add((New-Entry 'OS' '操作系统'))
    [Glossary]::Save($path,$items)
    Check-Term '操作系统' $null $null '英文' $items
    $saved=[IO.File]::ReadAllText($path)
    foreach($bad in @(
        (New-Entry 'token' '符号'), (New-Entry '机器' '设备'), (New-Entry 'abc' '123'),
        (New-Entry 'multi' "不`n允许"), (New-Entry ('a'*81) '超长'), (New-Entry 'long' ('超'*81))
    )) {
        $items.Add($bad)
        Require-Rejection {[Glossary]::Save($path,$items)}
        $items.RemoveAt($items.Count-1)
        if ([IO.File]::ReadAllText($path) -cne $saved) {throw 'Validation failure changed file'}
    }
    $items.Clear()
    [Glossary]::Save($path,$items)
    if ([Glossary]::Load($path).Count -ne 0) {throw 'Deleting all entries failed'}
    foreach ($broken in 'null','[{','[{"English":"only"}]') {
        [IO.File]::WriteAllText($path,$broken)
        Require-Rejection {[Glossary]::Load($path)}
        Require-Rejection {[Glossary]::Save($path,$items)}
        if ([IO.File]::ReadAllText($path) -cne $broken) {throw 'Corrupt data was overwritten'}
    }
    'PASS personal precedence, homonyms, JSON persistence, validation and damaged-file protection'
} finally {
    if ([IO.File]::Exists($path)) { [IO.File]::Delete($path) }
}
