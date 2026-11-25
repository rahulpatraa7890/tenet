# T0.6: time N launches of an executable the way an AI tool runs a hook: new process, JSON on stdin, wait for exit.
param(
    [Parameter(Mandatory)] [string] $Exe,
    [string[]] $Arguments = @(),
    [int] $Runs = 100,
    [string] $Payload = ''
)

function Invoke-Once {
    $psi = [System.Diagnostics.ProcessStartInfo]::new($Exe)
    # Windows PowerShell 5.1 has no ArgumentList; the spike's arguments contain no spaces.
    $psi.Arguments = $Arguments -join ' '
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.UseShellExecute = $false
    $watch = [System.Diagnostics.Stopwatch]::StartNew()
    $p = [System.Diagnostics.Process]::Start($psi)
    $p.StandardInput.Write($Payload)
    $p.StandardInput.Close()
    $null = $p.StandardOutput.ReadToEnd()
    $p.WaitForExit()
    $watch.Stop()
    if ($p.ExitCode -ne 0) { throw "exit code $($p.ExitCode)" }
    return $watch.Elapsed.TotalMilliseconds
}

$first = Invoke-Once
$times = 1..$Runs | ForEach-Object { Invoke-Once } | Sort-Object
$p50 = $times[[int][math]::Floor($Runs * 0.50)]
$p95 = $times[[int][math]::Ceiling($Runs * 0.95) - 1]
"{0}: first {1:N1} ms; n={2} median {3:N1} ms, p95 {4:N1} ms, max {5:N1} ms" -f (Split-Path $Exe -Leaf), $first, $Runs, $p50, $p95, $times[-1]
