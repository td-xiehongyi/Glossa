param(
    [Parameter(Mandatory=$true)][string]$WixBin,
    [string]$OutputDirectory=(Join-Path $PSScriptRoot 'release\screenshot-preview'),
    [string]$ProductVersion='1.1.2'
)
$ErrorActionPreference='Stop'
$wix=(Resolve-Path -LiteralPath $WixBin).Path
$work=Join-Path $env:TEMP ('GlossaPackage-'+[guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($work)
[void][IO.Directory]::CreateDirectory($OutputDirectory)
$destination=(Resolve-Path -LiteralPath $OutputDirectory).Path
$binary=Join-Path $work '译澈.exe'
& (Join-Path $PSScriptRoot 'build.ps1') -OutputPath $binary
& "$wix\candle.exe" -nologo "-dSourceDir=$PSScriptRoot" "-dProductVersion=$ProductVersion" "-dBinary=$binary" -out "$work\Glossa.wixobj" "$PSScriptRoot\Glossa.wxs"
if($LASTEXITCODE){throw 'WiX candle failed'}
# ProgramsDir is a shared folder. Only the application directory is ours to remove.
& "$wix\light.exe" -nologo -sice:ICE64 -out "$work\Glossa.msi" "$work\Glossa.wixobj"
if($LASTEXITCODE){throw 'WiX light failed'}
Compress-Archive -LiteralPath $binary -DestinationPath "$work\Glossa.zip"
foreach($ext in 'msi','zip'){
    Copy-Item -LiteralPath "$work\Glossa.$ext" -Destination "$destination\Glossa-Screenshot-Preview.$ext"
}
Copy-Item -LiteralPath $binary -Destination "$destination\译澈.exe"
Get-ChildItem -LiteralPath $destination -File | Select-Object FullName,Length
