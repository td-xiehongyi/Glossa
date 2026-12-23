param(
    [string]$WixBin,
    [string]$OutputDirectory = '',
    [string]$ProductVersion = '1.2.0'
)
$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path $PSScriptRoot ("release\v$ProductVersion")
}
$work = Join-Path $env:TEMP ('GlossaPackage-' + [guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($work)
[void][IO.Directory]::CreateDirectory($OutputDirectory)
$destination = (Resolve-Path -LiteralPath $OutputDirectory).Path
$binary = Join-Path $work '译澈.exe'
try {
    & (Join-Path $PSScriptRoot 'build.ps1') -OutputPath $binary -Version $ProductVersion
    $zipPath = Join-Path $destination ("Glossa-v$ProductVersion-Windows.zip")
    if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
    Compress-Archive -LiteralPath $binary -DestinationPath $zipPath
    Copy-Item -LiteralPath $binary -Destination (Join-Path $destination '译澈.exe') -Force
    if (![string]::IsNullOrWhiteSpace($WixBin)) {
        $wix = (Resolve-Path -LiteralPath $WixBin).Path
        & "$wix\candle.exe" -nologo "-dSourceDir=$PSScriptRoot" "-dProductVersion=$ProductVersion" "-dBinary=$binary" -out "$work\Glossa.wixobj" "$PSScriptRoot\Glossa.wxs"
        if ($LASTEXITCODE) { throw 'WiX candle failed' }
        # ProgramsDir is a shared folder. Only the application directory is ours to remove.
        & "$wix\light.exe" -nologo -sice:ICE64 -out "$work\Glossa.msi" "$work\Glossa.wixobj"
        if ($LASTEXITCODE) { throw 'WiX light failed' }
        Copy-Item -LiteralPath "$work\Glossa.msi" -Destination (Join-Path $destination ("Glossa-$ProductVersion-Windows.msi")) -Force
    }
    Get-ChildItem -LiteralPath $destination -File | Select-Object FullName, Length
} finally {
    if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force }
}
