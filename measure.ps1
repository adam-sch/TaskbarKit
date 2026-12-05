# Shows what the installed TaskbarKit costs while it runs: processor time,
# open handles, memory, and which of its threads did the work. Run it with the
# PC left alone for a resting figure, or while doing something to see what
# that costs. It only reads; nothing is sent to the app.
#
#   powershell -ExecutionPolicy Bypass -File measure.ps1 [-Seconds 30]
#
# Wait a couple of minutes after the app starts, so its start-up work and
# first update check are out of the way.
#
# Processor time is worked out from the cycles Windows counts for each thread.
# The times Task Manager and Get-Process show are sampled 64 times a second
# and miss most of the work of threads that wake briefly on a timer, which is
# all of this app's.

param([int]$Seconds = 30)

Add-Type -Namespace TaskbarKitMeasure -Name Cycles -MemberDefinition @'
[DllImport("kernel32.dll")] static extern IntPtr OpenThread(uint access, bool inherit, uint id);
[DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint id);
[DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
[DllImport("kernel32.dll")] static extern int GetThreadDescription(IntPtr h, out IntPtr text);
[DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
[DllImport("kernel32.dll")] static extern bool QueryThreadCycleTime(IntPtr h, out ulong cycles);
[DllImport("kernel32.dll")] static extern bool QueryProcessCycleTime(IntPtr h, out ulong cycles);

public static string ThreadName(uint id) {
    IntPtr h = OpenThread(0x0800, false, id);
    if (h == IntPtr.Zero) return "";
    try {
        IntPtr p;
        if (GetThreadDescription(h, out p) < 0 || p == IntPtr.Zero) return "";
        string s = System.Runtime.InteropServices.Marshal.PtrToStringUni(p);
        LocalFree(p);
        return s ?? "";
    } finally { CloseHandle(h); }
}

public static double OfThread(uint id) {
    IntPtr h = OpenThread(0x0800, false, id);
    if (h == IntPtr.Zero) return -1;
    try { ulong c; return QueryThreadCycleTime(h, out c) ? (double)c : -1; }
    finally { CloseHandle(h); }
}

public static double OfProcess(uint id) {
    IntPtr h = OpenProcess(0x1000, false, id);
    if (h == IntPtr.Zero) return -1;
    try { ulong c; return QueryProcessCycleTime(h, out c) ? (double)c : -1; }
    finally { CloseHandle(h); }
}
'@

# This account's copy of the installed app, not the other account's and not a
# build leftover.
$exe = Join-Path $PSScriptRoot 'TaskbarKit\dist\TaskbarKit.exe'
$session = (Get-Process -Id $PID).SessionId
$app = Get-Process TaskbarKit -ErrorAction SilentlyContinue |
    Where-Object { $_.SessionId -eq $session -and $_.Path -eq $exe } |
    Select-Object -First 1
if (-not $app) {
    Write-Host "TaskbarKit isn't running from $exe in this account."
    exit 1
}

# Cycles are counted at the processor's rated speed, whatever speed it is
# running at, so this turns them into time.
$cyclesPerMs = (Get-CimInstance Win32_Processor | Select-Object -First 1).MaxClockSpeed * 1000.0

function Read-AppCost($id) {
    $process = Get-Process -Id $id
    $threads = @{}
    foreach ($thread in $process.Threads) {
        $cycles = [TaskbarKitMeasure.Cycles]::OfThread([uint32]$thread.Id)
        if ($cycles -ge 0) { $threads[$thread.Id] = $cycles }
    }

    [pscustomobject]@{
        Cycles      = [TaskbarKitMeasure.Cycles]::OfProcess([uint32]$id)
        Handles     = $process.HandleCount
        Private     = $process.PrivateMemorySize64
        Working     = $process.WorkingSet64
        ThreadCount = $process.Threads.Count
        Threads     = $threads
    }
}

$before = Read-AppCost $app.Id
$handles = @()
for ($waited = 0; $waited -lt $Seconds; $waited += 5) {
    Start-Sleep -Seconds ([Math]::Min(5, $Seconds - $waited))
    $handles += (Get-Process -Id $app.Id).HandleCount
}
$after = Read-AppCost $app.Id

$ms = ($after.Cycles - $before.Cycles) / $cyclesPerMs
'version {0}, running for {1:0} min' -f $app.MainModule.FileVersionInfo.ProductVersion, ((Get-Date) - $app.StartTime).TotalMinutes
'processor: {0:0.0} ms in {1} s = {2:0.000}% of one core' -f $ms, $Seconds, ($ms / ($Seconds * 10))
'handles:   {0} at the start, then every 5 s: {1}' -f $before.Handles, ($handles -join ', ')
'memory:    {0:0} MB private, {1:0} MB working set, {2} threads' -f ($after.Private / 1MB), ($after.Working / 1MB), $after.ThreadCount

$busy = foreach ($id in $after.Threads.Keys) {
    $used = ($after.Threads[$id] - [double]$before.Threads[$id]) / $cyclesPerMs
    if ($used -ge 0.05) {
        [pscustomobject]@{
            Ms     = [Math]::Round($used, 1)
            PerSec = '{0:0.00} ms' -f ($used / $Seconds)
            Thread = $id
            Name   = [TaskbarKitMeasure.Cycles]::ThreadName([uint32]$id)
        }
    }
}

'threads that did any work (an unnamed one near the top is usually the main thread):'
$busy | Sort-Object Ms -Descending | Format-Table -AutoSize | Out-String
