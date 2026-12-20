[CmdletBinding()]
param([switch]$RunTests)

$ErrorActionPreference = 'Stop'

$compilerPaths = @(
    (Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe')
    (Join-Path $env:WINDIR 'Microsoft.NET/Framework/v4.0.30319/csc.exe')
)
$compiler = $compilerPaths | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
if (-not $compiler) {
    throw 'Could not find the Windows .NET Framework C# compiler.'
}

$sources = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' -File |
    Sort-Object Name | ForEach-Object { $_.FullName })
$manifest = Join-Path $PSScriptRoot 'assets/EdgeMemo.manifest'
$icon = Join-Path $PSScriptRoot 'assets/EdgeMemo-Gold.ico'
$compilerArgs = @(
    '/nologo', '/optimize+', '/warnaserror+', '/codepage:65001',
    "/win32manifest:$manifest", "/win32icon:$icon",
    '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll',
    '/r:System.Runtime.Serialization.dll', '/r:System.Windows.Forms.dll', '/r:System.Xml.dll'
)

$outputFolder = Join-Path $PSScriptRoot 'dist'
New-Item -Path $outputFolder -ItemType Directory -Force | Out-Null
$app = Join-Path $outputFolder 'EdgeMemo.exe'
& $compiler @compilerArgs /target:winexe /main:EdgeMemo.Program "/out:$app" @sources
if ($LASTEXITCODE -ne 0) {
    throw "EdgeMemo compilation failed (exit code $LASTEXITCODE)."
}
Write-Host "Built $app"

if ($RunTests) {
    $validation = Join-Path ([IO.Path]::GetTempPath()) ('EdgeMemo-tests-' + [Guid]::NewGuid().ToString('N'))
    New-Item -Path $validation -ItemType Directory | Out-Null
    Write-Host "Test files: $validation"

    $suites = @(
        @{ Class = 'VerifyMemo2'; Modes = @('exercise', 'reopen', 'message-loop') }
        @{ Class = 'VerifyMemo3'; Modes = @('exercise', 'reopen') }
        @{ Class = 'VerifyMemo4'; Modes = @('exercise', 'restore', 'final') }
        @{ Class = 'VerifyMemo5'; Modes = @('exercise', 'reopen') }
        @{ Class = 'VerifyMemo6'; Modes = @('exercise', 'reopen', 'empty') }
        @{ Class = 'VerifyMemo7'; Modes = @('exercise', 'reopen') }
        @{ Class = 'VerifyMemo8'; Modes = @('exercise', 'reopen') }
    )
    foreach ($suite in $suites) {
        $className = $suite.Class
        $testPath = Join-Path $PSScriptRoot "tests/$className.cs"
        $testFolder = Join-Path $validation $className
        New-Item -Path $testFolder -ItemType Directory | Out-Null
        $testApp = Join-Path $testFolder "$className.exe"
        & $compiler @compilerArgs /target:exe "/main:EdgeMemo.$className" "/out:$testApp" @sources $testPath
        if ($LASTEXITCODE -ne 0) {
            throw "Compilation failed for $className (exit code $LASTEXITCODE)."
        }
        foreach ($mode in $suite.Modes) {
            & $testApp $mode $testFolder
            if ($LASTEXITCODE -ne 0) {
                throw "$className $mode failed (exit code $LASTEXITCODE)."
            }
        }
    }
}
