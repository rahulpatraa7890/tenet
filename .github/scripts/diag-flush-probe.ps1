# TEMPORARY CI diagnostic: times 4 KiB write + FileStream.Flush(true) (FlushFileBuffers) in a folder, logging slow ones.
param([string]$Folder, [string]$Log, [int]$Seconds)
New-Item -ItemType Directory -Force $Folder | Out-Null
$path = Join-Path $Folder ("probe-" + [guid]::NewGuid() + ".bin")
$fs = [System.IO.FileStream]::new($path, 'Create', 'ReadWrite', 'None')
$buf = [byte[]]::new(4096)
$sw = [System.Diagnostics.Stopwatch]::StartNew()
$all = [System.Collections.Generic.List[double]]::new()
while ($sw.Elapsed.TotalSeconds -lt $Seconds) {
  $fs.Position = 0; $fs.Write($buf, 0, $buf.Length)
  $t = [System.Diagnostics.Stopwatch]::StartNew(); $fs.Flush($true); $ms = $t.Elapsed.TotalMilliseconds
  $all.Add($ms)
  if ($ms -gt 50) { Add-Content $Log ("{0} slow flush {1:N0} ms in {2}" -f (Get-Date -Format 'HH:mm:ss.fff'), $ms, $Folder) }
  Start-Sleep -Milliseconds 100
}
$fs.Dispose(); Remove-Item $path
$s = $all | Sort-Object
Add-Content $Log ("{0}: n={1} p50={2:N1} p90={3:N1} p99={4:N1} max={5:N1} ms" -f $Folder, $s.Count, $s[[int]($s.Count*0.5)], $s[[int]($s.Count*0.9)], $s[[int]($s.Count*0.99)], $s[-1])
