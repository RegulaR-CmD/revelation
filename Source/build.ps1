param([switch]$Test)
$ErrorActionPreference='Stop'
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path $root 'work'
$ref = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8'
if (!(Test-Path -LiteralPath "$ref\mscorlib.dll")) { throw 'Install the .NET Framework 4.8 Developer Pack.' }
$dotnet = (Get-Command dotnet.exe).Source
$sdk = Get-ChildItem (Join-Path (Split-Path -Parent $dotnet) 'sdk') -Directory | Where-Object { $_.Name -match '^\d+\.\d+\.\d+$' -and [version]$_.Name -ge [version]'6.0.0' } | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if (!$sdk) { throw 'Install the .NET SDK 6 or later.' }
$compiler = Join-Path $sdk.FullName 'Roslyn\bincore\csc.dll'
$opts = @('/nologo','/nostdlib+','/noconfig','/target:winexe','/optimize+','/platform:x64','/langversion:10.0','/codepage:65001','/deterministic+')
foreach($assembly in 'mscorlib','System','System.Core','System.Xml','System.Xaml','WindowsBase','PresentationCore','PresentationFramework','System.Windows.Forms','System.Drawing') {
    $opts += "/reference:$ref\$assembly.dll"
}
foreach($file in Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.xaml') { $opts += "/resource:$($file.FullName),$($file.Name)" }
if (Test-Path -LiteralPath "$PSScriptRoot\Revelation.ico") { $opts += "/win32icon:$PSScriptRoot\Revelation.ico" }
if (Test-Path -LiteralPath "$PSScriptRoot\app.manifest") { $opts += "/win32manifest:$PSScriptRoot\app.manifest" }
if ($Test) {
    if (!(Test-Path -LiteralPath $work)) { New-Item -ItemType Directory -Path $work | Out-Null }
    $opts += '/target:exe','/define:TEST;PACKAGED','/main:Revelation.Tests',"/out:$work\Check.exe"
    $opts += (Get-ChildItem -LiteralPath "$PSScriptRoot\Tests" -Filter '*.cs').FullName
} else {
    $opts += '/define:PACKAGED','/main:Revelation.App',"/out:$root\Revelation.exe"
}
foreach($sub in @('.','Core','Services','Rules','Safety','UI')){ $opts += (Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot $sub) -Filter '*.cs').FullName }
& $dotnet $compiler @opts
if ($LASTEXITCODE -ne 0) {throw 'Build failed.'}
