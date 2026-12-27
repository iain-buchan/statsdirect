# Installs the package that this job has built, without a window, and removes it again: a silent installation must show nothing at all.
# It changes the computer it runs on, so it runs on GitHub's computers only.
param([Parameter(Mandatory)][string]$Msi)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This check installs and removes StatsDirect. It runs on GitHub only.' }

Add-Type -TypeDefinition @'
using System; using System.Collections.Generic; using System.Diagnostics; using System.Linq; using System.Runtime.InteropServices; using System.Text; using System.Threading;
public static class NewWindows
{
    struct Rect { public int Left, Top, Right, Bottom; }
    delegate bool Each(IntPtr window, IntPtr data);
    [DllImport("user32")] static extern bool EnumWindows(Each each, IntPtr data);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int size);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr window, out Rect rect);
    static readonly HashSet<string> seen = new HashSet<string>(); static HashSet<IntPtr> before; static Thread thread; static volatile bool on;
    public static int Looks;
    static Dictionary<IntPtr, string> Now()
    {
        var windows = new Dictionary<IntPtr, string>();
        EnumWindows((window, data) =>
        {
            if (!IsWindowVisible(window) || !GetWindowRect(window, out Rect r) || r.Right <= r.Left || r.Bottom <= r.Top) return true;
            var title = new StringBuilder(200); GetWindowText(window, title, 200); GetWindowThreadProcessId(window, out uint id);
            string process = "?"; try { process = Process.GetProcessById((int)id).ProcessName; } catch (Exception) { }
            windows[window] = process + " \"" + title + "\" " + (r.Right - r.Left) + "x" + (r.Bottom - r.Top);
            return true;
        }, IntPtr.Zero);
        return windows;
    }
    public static void Start()
    {
        seen.Clear(); before = new HashSet<IntPtr>(Now().Keys); Looks = 0; on = true;
        thread = new Thread(() => { while (on) { foreach (var w in Now()) if (!before.Contains(w.Key)) seen.Add(w.Value); Looks++; Thread.Sleep(30); } }) { IsBackground = true };
        thread.Start();
    }
    public static string[] Stop() { on = false; thread.Join(); return seen.ToArray(); }
}
'@

function Invoke-Package([string]$What, [string]$Arguments) {
    $log = Join-Path $env:RUNNER_TEMP "silent-$What.log"
    [NewWindows]::Start()
    $process = Start-Process msiexec.exe "$Arguments /qn /norestart /l*v `"$log`"" -PassThru; $null = $process.Handle
    $ended = $process.WaitForExit(600000); Start-Sleep 2; $windows = [NewWindows]::Stop()
    if (-not $ended -or $process.ExitCode -ne 0) {
        Get-Content -LiteralPath $log -Tail 60 | Write-Host
        throw "The silent $What $(if ($ended) { "ended with $($process.ExitCode)" } else { 'did not end' })."
    }
    if ($windows) { throw "The silent $What showed a window: $($windows -join '; ')" }
    Write-Host "The silent $What showed no window ($([NewWindows]::Looks) looks)."
    $log
}

# The watch itself: a console program started in the ordinary way must be seen, or "no window" proves nothing.
[NewWindows]::Start(); Start-Process cmd.exe '/c ping -n 3 127.0.0.1' -Wait; $control = [NewWindows]::Stop()
if (-not $control) { throw 'The watch did not see an ordinary console window.' }
Write-Host "The watch sees an ordinary console window: $($control -join '; ')"

# The installer's last step retires StatsDirect's old Excel link by its file name. A stand-in file shows that the step ran.
$excel = "$env:ProgramFiles\Microsoft Office\Office16\XLSTART"; $link = "$excel\StatsDirect4ExcelLink.xlam"
$null = New-Item -ItemType Directory -Force $excel; Set-Content -LiteralPath $link 'stand-in'
$folder = "$env:ProgramFiles\StatsDirect"; $Msi = (Resolve-Path $Msi).Path

$log = Invoke-Package 'installation' "/i `"$Msi`""
if (-not (Test-Path "$folder\StatsDirect.exe")) { throw 'StatsDirect.exe was not installed.' }
if (Test-Path $link) { Select-String -LiteralPath $log -Pattern 'Retire' | Select-Object -First 20 | Write-Host; throw 'The last step did not run: the stand-in for the old Excel link is still there.' }
Write-Host 'StatsDirect is installed, and the last step has run.'

$null = Invoke-Package 'removal' "/x `"$Msi`""
if (Test-Path $folder) { throw "The removal left $folder behind." }
Write-Host 'StatsDirect is removed.'
