param(
    [string]$OutputPath = 'Glossa.exe',
    [string]$Version = '1.2.0'
)
$ErrorActionPreference = 'Stop'
# TypeLibConverter is supplied by desktop .NET Framework.
if ($PSVersionTable.PSEdition -eq 'Core') {
    & "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File $PSCommandPath -OutputPath $OutputPath -Version $Version
    if ($LASTEXITCODE) {throw '编译失败'}
    return
}
$fx = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$refs = 'PresentationCore','PresentationFramework','WindowsBase','UIAutomationClient','UIAutomationTypes' | ForEach-Object { '/r:' + (Join-Path "$fx\WPF" "$_.dll") }
if (-not ('GlossaImport' -as [type])) {
    Add-Type @"
using System;
using System.Reflection;
using System.Runtime.InteropServices;
public sealed class GlossaImport : ITypeLibImporterNotifySink {
    [DllImport("oleaut32.dll", CharSet=CharSet.Unicode, PreserveSig=false)]
    static extern void LoadTypeLibEx(string path, int flags, [MarshalAs(UnmanagedType.Interface)] out object library);
    public Assembly ResolveRef(object library) { throw new NotSupportedException(); }
    public void ReportEvent(ImporterEventKind kind, int code, string message) { }
    public static void Create(string path) {
        object library;
        LoadTypeLibEx(System.IO.Path.Combine(Environment.SystemDirectory,"UIAutomationCore.dll"),2,out library);
        var assembly=new TypeLibConverter().ConvertTypeLibToAssembly(library,path,TypeLibImporterFlags.None,new GlossaImport(),null,null,"QQAutomation",null);
        assembly.Save(System.IO.Path.GetFileName(path));
    }
}
"@
}
$tempDll = Join-Path $env:TEMP ('GlossaUia' + [Guid]::NewGuid().ToString('N') + '.dll')
$tempVer = Join-Path $env:TEMP ('GlossaVer' + [Guid]::NewGuid().ToString('N') + '.cs')
$normalizedVersion = if ($Version -match '^\d+\.\d+\.\d+$') { "$Version.0" } elseif ($Version -match '^\d+\.\d+\.\d+\.\d+$') { $Version } else { throw "无效的版本号：$Version" }
Push-Location $PSScriptRoot
try {
    $requested = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)
    if ($requested -eq (Join-Path $PSScriptRoot 'Glossa.exe') -and (Test-Path -LiteralPath $requested)) {
        try {
            $probe = [IO.File]::Open($requested, 'Open', 'Write', 'ReadWrite, Delete')
            $probe.Dispose()
        } catch [IO.IOException] {
            if (($_.Exception.HResult -band 0xffff) -notin 32,33,1224) {throw}
            $OutputPath = Join-Path $PSScriptRoot 'Glossa-test.exe'
            Write-Output "Glossa.exe 正被占用，测试构建输出到 $OutputPath"
        }
    }
    [GlossaImport]::Create($tempDll)
    [IO.File]::WriteAllText($tempVer, @"
using System.Reflection;
[assembly: AssemblyVersion("$normalizedVersion")]
[assembly: AssemblyFileVersion("$normalizedVersion")]
[assembly: AssemblyInformationalVersion("$Version")]
"@)
    # Only application sources belong in the EXE. Keep resource names independent of subfolders.
    $resources = Get-ChildItem -LiteralPath .\src -Recurse -File -Filter '*.xaml' | ForEach-Object {
        '/resource:' + $_.FullName + ',' + $_.Name
    }
    $refs += 'System.Windows.Forms','System.Drawing','System.Xaml','System.Net.Http',
             'System.Web.Extensions','System.IO.Compression','System.IO.Compression.FileSystem' |
             ForEach-Object { '/r:' + $_ + '.dll' }
    & "$fx\csc.exe" /nologo /utf8output /codepage:65001 /optimize+ /target:winexe /win32icon:app-icon.ico `
        "/out:$OutputPath" "/link:$tempDll" @refs @resources /resource:app-icon.png,app-icon.png `
        /resource:src\Engines\argos_worker.py,argos_worker.py /resource:components.json,components.json $tempVer /recurse:src\*.cs
    if ($LASTEXITCODE) {throw '编译失败'}
} finally {
    Pop-Location
    if (Test-Path -LiteralPath $tempDll) {Remove-Item -LiteralPath $tempDll}
    if (Test-Path -LiteralPath $tempVer) {Remove-Item -LiteralPath $tempVer}
}
