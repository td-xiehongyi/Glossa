param([string]$Python = 'python')
$ErrorActionPreference = 'Stop'
$root = Join-Path $env:LOCALAPPDATA 'Glossa\argos'
$venv = Join-Path $root 'venv'
$runner = Join-Path $venv 'Scripts\python.exe'
$cache = Join-Path $root 'packages'
$models = Join-Path $root 'models'
foreach ($dir in $cache, $models) { [void][IO.Directory]::CreateDirectory($dir) }
if (!(Test-Path -LiteralPath $runner)) {
    & $Python -m venv $venv
    if ($LASTEXITCODE) { throw 'Could not create the Glossa Python environment.' }
}
& $runner -m pip --disable-pip-version-check install --only-binary=:all: ctranslate2==4.9.1 sentencepiece==0.2.1
if ($LASTEXITCODE) { throw 'Could not install the CPU translation runtime.' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$hashes = [ordered]@{
    en_zh = '433e7c4f034d87fbe2353161e05f18646d7999452f801a4e1f0378522b9850ab'
    zh_en = '62e7af5a3a48b530e47b7b3e5c78c2de79073ecd815750d2bf3ab35b4a67da2d'
}
foreach ($direction in $hashes.Keys) {
    $name = "translate-$direction-1_9"
    $archive = Join-Path $cache "$name.argosmodel"
    $installed = Join-Path $models $direction
    $required = 'model\model.bin','model\config.json','model\shared_vocabulary.json','sentencepiece.model','metadata.json'
    if (Test-Path -LiteralPath $installed) {
        $missing = @($required | Where-Object { !(Test-Path -LiteralPath (Join-Path $installed $_) -PathType Leaf) })
        if (!$missing.Count) { Write-Output "$direction installed"; continue }
        throw "Incomplete installation in $installed. Move it aside and rerun setup."
    }
    if (!(Test-Path -LiteralPath $archive)) {
        $part = "$archive.$([Guid]::NewGuid().ToString('N')).part"
        Invoke-WebRequest -UseBasicParsing -Uri "https://data.argosopentech.com/argospm/v1/$name.argosmodel" -OutFile $part
        if ((Get-FileHash -LiteralPath $part).Hash -ne $hashes[$direction]) { throw "Download checksum mismatch: $part" }
        [IO.File]::Move($part, $archive)
    }
    if ((Get-FileHash -LiteralPath $archive).Hash -ne $hashes[$direction]) { throw "Checksum mismatch: $archive" }
    $stage = Join-Path $models ([Guid]::NewGuid().ToString('N'))
    [IO.Compression.ZipFile]::ExtractToDirectory($archive, $stage)
    $contents = Join-Path $stage $name
    foreach ($item in $required) {
        if (!(Test-Path -LiteralPath (Join-Path $contents $item) -PathType Leaf)) { throw "Missing $item in $archive" }
    }
    $metadata = Get-Content -Raw -LiteralPath (Join-Path $contents 'metadata.json') | ConvertFrom-Json
    if (("$($metadata.from_code)_$($metadata.to_code)" -ne $direction) -or ($metadata.package_version -ne '1.9')) {
        throw "Unexpected direction or version in $archive"
    }
    [IO.Directory]::Move($contents, $installed)
    [IO.Directory]::Delete($stage)
    Write-Output "$direction ready in $installed"
}
