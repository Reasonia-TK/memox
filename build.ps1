$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$csc = "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /target:winexe /optimize+ /codepage:65001 /win32manifest:app.manifest /win32icon:assets/icon.ico /out:memox.exe /reference:System.Windows.Forms.dll /reference:System.Drawing.dll Memox.cs
if ($LASTEXITCODE) { throw 'Build failed' }
if ($args -contains '-Test') {
    & $csc /nologo /target:exe /optimize+ /codepage:65001 /main:Tests /out:Tests.exe Memox.cs Tests.cs
    if ($LASTEXITCODE) { throw 'Test build failed' }
    & .\Tests.exe
    if ($LASTEXITCODE) { throw 'Test failed' }
}

