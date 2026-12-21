@echo off
setlocal EnableExtensions DisableDelayedExpansion
title Revelation
if not exist "%~dp0Source\Run.csx" (
  echo Missing Source\Run.csx. Keep Revelation.bat next to the Source folder.
  pause
  exit /b 1
)
pushd "%~dp0Source" || exit /b 1
set "CSI="
for %%D in ("%ProgramFiles%\Microsoft Visual Studio" "%ProgramFiles(x86)%\Microsoft Visual Studio") do (
  for /d %%V in ("%%~D\*") do for /d %%P in ("%%~fV\*") do (
    if not defined CSI if exist "%%~fP\MSBuild\Current\Bin\Roslyn\csi.exe" set "CSI=%%~fP\MSBuild\Current\Bin\Roslyn\csi.exe"
  )
)
if defined CSI goto run
if not exist "%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" goto run
pushd "%ProgramFiles(x86)%\Microsoft Visual Studio\Installer" || goto run
for /f "delims=" %%C in ('vswhere.exe -products * -prerelease -find MSBuild\Current\Bin\Roslyn\csi.exe') do if not defined CSI set "CSI=%%C"
popd
:run
if not defined CSI (
  echo C# Interactive was not found. Visual Studio or Build Tools with Roslyn is required.
  popd
  pause
  exit /b 1
)
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -NonInteractive -Command "$ErrorActionPreference='Stop'; Start-Process -FilePath $env:CSI -ArgumentList @(('/lib:'+$env:SystemRoot+'\Microsoft.NET\Framework64\v4.0.30319\WPF'),'Run.csx') -WorkingDirectory (Get-Location).Path -WindowStyle Hidden"
set "result=%errorlevel%"
popd
if not "%result%"=="0" pause
exit /b %result%
