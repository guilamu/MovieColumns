# Runs the tests. Give folders of videos to also compare the DLL with the handlers of Windows.
param([string]$Gxx = 'g++', [string[]]$Videos = @())
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot)
& "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /out:build\nametests.exe /r:System.Core.dll tests\NameTests.cs src\app\Names.cs
if ($LASTEXITCODE) { throw 'NameTests did not compile.' }
& build\nametests.exe
if ($LASTEXITCODE) { throw 'Name tests failed.' }
if ($Videos) {
    $path = (Get-Command $Gxx).Source; $env:PATH = "$(Split-Path $path);$env:PATH"
    & $path -std=c++20 -O2 -Wall -DUNICODE -D_WIN32_WINNT=0x0A00 -static -municode -o build\shelltest.exe tests\shelltest.cpp -lshlwapi -lole32 -luuid -lpropsys -lshell32 -ladvapi32
    if ($LASTEXITCODE) { throw 'shelltest did not compile.' }
    & build\shelltest.exe "$PWD\build\moviecolumns.dll" $Videos
    if ($LASTEXITCODE) { throw 'Shell tests failed.' }
}
