param([string]$Exe=(Join-Path $PSScriptRoot '..\Glossa.exe'),[switch]$Argos,[switch]$Ollama)
# Windows PowerShell 5.1. A private fixture glossary; optional engines use synthetic text only.
$ErrorActionPreference='Stop'
[Console]::OutputEncoding=[Text.Encoding]::UTF8
Add-Type -AssemblyName System.Web.Extensions,System.Net.Http,PresentationFramework
$asm=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $Exe).Path))
$type=$asm.GetType('TermTranslation')
$flags=[Reflection.BindingFlags]'Public,NonPublic,Instance'
$token=[Threading.CancellationToken]::None
$path=[IO.Path]::Combine($env:TEMP,'GlossaTerms-'+[Guid]::NewGuid().ToString('N')+'.json')
function New-GlossaRequest([string]$source,[string]$target='中文',$context=$null) {
    $type.GetConstructors()[0].Invoke(@($source,$target,$path,$context))
}
function Test-GlossaCondition($ok,$message) { if(!$ok) {throw $message} }
try {
    [IO.File]::WriteAllText($path,'[{"English":"Glossa","Chinese":"译澈"},{"English":"QuickPair","Chinese":"快配"},{"English":"BlueIce","Chinese":"冰蓝"}]')
    $simple=New-GlossaRequest 'glossa'
    Test-GlossaCondition ($simple.Exact -ceq '译澈' -and $simple.Label -eq '个人术语') 'Missing personal term'
    Test-GlossaCondition ((New-GlossaRequest '译澈' '英文').Exact -ceq 'Glossa') 'Reverse lookup failed'
    $plain=New-GlossaRequest 'token'
    $model=New-GlossaRequest 'token' '中文' 'The LLM processes each token.'
    $api=New-GlossaRequest 'token' '中文' 'The API requires a bearer token.'
    Test-GlossaCondition (!$plain.Exact -and $model.Exact -eq '词元' -and $api.Exact -eq '令牌' -and $api.HasNewTerms($plain)) 'Disambiguation failed'
    $multi=New-GlossaRequest 'Restart Glossa and QuickPair.'
    $mask=$type.GetMethod('Mask',$flags)
    $restore=$type.GetMethod('Restore',$flags)
    Test-GlossaCondition ($mask.Invoke($multi,@()) -ceq 'Restart ZX501 and ZX502.') 'Wrong mask'
    Test-GlossaCondition ($restore.Invoke($multi,@('重启ZX502和ZX501。')) -ceq '重启快配和译澈。') 'Reordered terminology lost'
    foreach($bad in @('ZX501','ZX501 ZX501','ZX501 ZX503','ZX501 ZX502 ZX503','ZX501 ZY502')) {
        Test-GlossaCondition ($null -eq $restore.Invoke($multi,@($bad))) "Corrupt placeholders accepted $bad"
    }
    Test-GlossaCondition ($null -eq $mask.Invoke((New-GlossaRequest 'Glossa ZX501'),@())) 'Existing identifier was masked'
    Test-GlossaCondition ($multi.Details -notmatch '冰蓝') 'Unmatched personal term in suggestions'
    'PASS isolated personal glossary, two senses of token, safe placeholder fallback and reordering'
    $english=New-GlossaRequest 'We can use Glossa to translate this page.'
    $chinese=New-GlossaRequest '请打开译澈并清空缓存。' '英文'
    if($Argos) {
        $basic=[Activator]::CreateInstance($asm.GetType('ArgosTranslator'),$true)
        try {
            $zh=$english.Basic($basic,$token).GetAwaiter().GetResult()
            $en=$chinese.Basic($basic,$token).GetAwaiter().GetResult()
            "Argos  $zh  /  $en"
            Test-GlossaCondition ($zh.Contains('译澈') -and $en.Contains('Glossa') -and ($zh+$en) -notmatch 'ZX\d') 'Argos terminology'
        } finally { $basic.Dispose() }
    }
    if($Ollama) {
        $local=[Activator]::CreateInstance($asm.GetType('LocalTranslator'),$true)
        try {
            $state=$local.GetType().GetMethod('Detect',$flags).Invoke($local,@($token)).GetAwaiter().GetResult()
            Test-GlossaCondition ("$state" -eq 'Ready') 'Requires an already-running local qwen2.5:7b'
            $zh=$english.Enhanced($local,$null,$null,$token).GetAwaiter().GetResult()
            $river=New-GlossaRequest 'bank' '中文' 'We sat on the bank of a river.'
            $word=$river.Enhanced($local,'We sat on the bank of a river.',$null,$token).GetAwaiter().GetResult()
            "Ollama  $zh  /  bank = $word"
            Test-GlossaCondition ($zh.Contains('译澈') -and $word -match '岸' -and $word.Length -le 8) 'Context or glossary lost in local model'
        } finally { $local.Dispose() }
    }
    [IO.File]::WriteAllText($path,'{broken')
    $fault=New-GlossaRequest 'token' '中文' 'The LLM processes each token.'
    Test-GlossaCondition ($fault.Warning -and $fault.Exact -eq '词元' -and [IO.File]::ReadAllText($path) -ceq '{broken') 'Damaged glossary fallback'
    'PASS damaged glossary preserved and built-ins still available'
} finally {
    [IO.File]::Delete($path)
}
