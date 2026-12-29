<#
.SYNOPSIS
  Builds Side-Compare.exe with the C# compiler that ships with Windows. Nothing needs installing.
.PARAMETER Test
  Also builds and runs the test suite.
.PARAMETER Platform
  anycpu makes one Side-Compare.exe for every kind of Windows. x64 and x86 make one for 64-bit or 32-bit Windows only.
#>
param([switch]$Test, [ValidateSet('anycpu', 'x64', 'x86')][string]$Platform = 'anycpu')
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fx 'csc.exe'
if (-not (Test-Path $csc)) { throw 'The .NET Framework 4.8 compiler was not found. It is part of Windows 10 and 11.' }

$dist = Join-Path $root 'dist'
$name = if ($Platform -eq 'anycpu') { 'Side-Compare' } else { "Side-Compare-windows-$Platform" }
$bin = Join-Path $root $(if ($Platform -eq 'anycpu') { 'bin' } else { "bin\$Platform" })
New-Item -ItemType Directory -Force $dist, $bin | Out-Null

$refs = @('System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Xml.dll', 'System.Xml.Linq.dll',
    'System.IO.Compression.dll', 'System.Xaml.dll', 'WPF\WindowsBase.dll', 'WPF\PresentationCore.dll') | ForEach-Object { "/r:$(Join-Path $fx $_)" }
$common = @('/nologo', '/optimize+', '/highentropyva+', "/platform:$Platform", '/warn:4', '/warnaserror+', '/codepage:65001', '/utf8output') + $refs
$sources = (Get-ChildItem (Join-Path $root 'src') -Recurse -Filter *.cs).FullName

function Start-Tool([string]$File, [string]$Arguments, [string]$Name) {
    $p = Start-Process $File $Arguments -PassThru -NoNewWindow -RedirectStandardOutput "$bin\$Name.log" -RedirectStandardError "$bin\$Name.err.log"
    [void]$p.Handle   # keeps ExitCode readable after the process ends
    $p | Add-Member Log $Name -PassThru
}

# Waits for every process, prints what each one wrote, and stops the script if any failed.
function Wait-Tools($Processes, [string]$Failure) {
    $bad = $false
    foreach ($p in $Processes) {
        $p.WaitForExit()
        foreach ($log in "$bin\$($p.Log).log", "$bin\$($p.Log).err.log") { Get-Content $log -Encoding UTF8 | ForEach-Object { Write-Host "$_" } }
        if ($p.ExitCode -ne 0) { $bad = $true }
    }
    if ($bad) { throw $Failure }
}

function Start-Compiler([string[]]$Arguments, [string]$Name) {
    # A response file avoids the command line length limit and quoting problems.
    $rsp = Join-Path $bin "$Name.rsp"
    [IO.File]::WriteAllLines($rsp, ($Arguments | ForEach-Object { if ($_ -match '\s') { $_ -replace '^(/[a-z0-9]+:)?(.*)$', '$1"$2"' } else { $_ } }))
    Start-Tool $csc "/noconfig `"@$rsp`"" $Name
}

$exe = Join-Path $dist "$name.exe"
$testExe = Join-Path $bin 'Side-Compare.Tests.exe'
$jobs = @(Start-Compiler ($common + @('/target:winexe', "/out:$exe", "/win32manifest:$root\src\app.manifest", "/win32icon:$root\src\app.ico", '/main:SideCompare.Program') + $sources) 'app')
if ($Test) {
    $tests = (Get-ChildItem (Join-Path $root 'tests') -Filter *.cs).FullName
    $jobs += Start-Compiler ($common + @('/target:exe', "/out:$testExe", "/win32manifest:$root\src\app.manifest", '/main:SideCompare.Tests.Runner') + $sources + $tests) 'tests'
}
Wait-Tools $jobs 'Compilation failed.'
Write-Host ("Built {0} ({1:N0} KB)" -f $exe, ((Get-Item $exe).Length / 1KB))

# Tests share nothing, because each process has its own temporary folder and settings, so they run in five processes at once.
if ($Test) {
    $runs = @(Start-Tool $testExe 'CoreTests.' 'core')
    foreach ($i in 1..4) { $runs += Start-Tool $testExe "UiTests. $i/4" "ui$i" }
    Wait-Tools $runs 'Tests failed.'
}
