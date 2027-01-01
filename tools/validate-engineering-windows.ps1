# Manual validation of a reviewed Windows package on a disposable interactive workstation.
# Never run this script from a PR job. This does not provide native driver coverage.
param([Parameter(Mandatory)][string]$Package, [switch]$Interactive)
$ErrorActionPreference = 'Stop'
if (!$Interactive -or $env:CI -or $env:OS -ne 'Windows_NT' -or ![Environment]::UserInteractive -or
    [Diagnostics.Process]::GetCurrentProcess().SessionId -eq 0) {
    throw 'Use a trusted package on a signed-in, unlocked Windows desktop with -Interactive.'
}
$exe = Join-Path (Resolve-Path -LiteralPath $Package).Path 'LlamaTree.exe'
if (!(Test-Path -LiteralPath $exe -PathType Leaf)) { throw 'Select the unpacked Windows build.' }
$previous = $env:LLAMATREE_DATA
$profileRoot = Join-Path ([IO.Path]::GetTempPath()) ('lt-validation-' + [guid]::NewGuid().ToString('N'))
try {
    $env:LLAMATREE_DATA = (New-Item -ItemType Directory -Path $profileRoot).FullName
    Write-Host 'Validate on a disconnected workstation without provider accounts. Close the window when done.'
    $window = Start-Process -FilePath $exe -PassThru
    if (!$window.WaitForInputIdle(30000)) { throw 'No responsive window.' }
    $answer = Read-Host 'Can you use the main window with no optional driver installed, no workflow controls shown and no driver prompt? Type PASS after closing it'
    if ($answer -cne 'PASS' -or !$window.WaitForExit(30000) -or $window.ExitCode -ne 0) {
        throw 'Interactive validation incomplete.'
    }
    Write-Output 'Desktop startup confirmed manually. Run the separate UI Automation fixture lane to check the native driver.'
} finally {
    $env:LLAMATREE_DATA = $previous
    Write-Host 'Keep the isolated profile for local inspection only. Remove it after all owned processes have stopped.'
    Write-Host $profileRoot
}
