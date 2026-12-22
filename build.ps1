# Builds build\MovieColumns.exe (one file: installer, settings and nightly update).
# Needs g++ for x64 (MSYS2, package mingw-w64-ucrt-x86_64-gcc) and the C# compiler that comes with Windows.
param([string]$Gxx = 'g++')
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
New-Item -ItemType Directory -Force build | Out-Null
$path = (Get-Command $Gxx).Source
$env:PATH = "$(Split-Path $path);$env:PATH"
& $path -std=c++20 -O2 -Wall -Wextra -DUNICODE -D_WIN32_WINNT=0x0A00 -static -shared -s `
    -o build\moviecolumns.dll src\shell\moviecolumns.cpp src\shell\moviecolumns.def -lshlwapi -lole32 -luuid -lpropsys -lshell32 -ladvapi32
if ($LASTEXITCODE) { throw 'The DLL did not compile.' }
$csc = "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /target:winexe /platform:x64 /optimize+ /warn:4 /codepage:65001 /out:build\MovieColumns.exe `
    /win32manifest:src\app\app.manifest /win32icon:src\app\movie-columns.ico `
    /resource:build\moviecolumns.dll,moviecolumns.dll /resource:src\shell\moviecolumns.propdesc,moviecolumns.propdesc `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:Microsoft.CSharp.dll src\app\*.cs
if ($LASTEXITCODE) { throw 'The program did not compile.' }
Get-Item build\MovieColumns.exe | Select-Object Name, Length
