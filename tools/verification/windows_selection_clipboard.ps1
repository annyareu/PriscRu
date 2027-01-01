# Invoke only on a disposable Windows Actions runner with this checkout, before unrelated clipboard work.
# Runs the synthetic writer test, then checks the two public formats from this independent process.
$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT' -or $env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') { throw 'Disposable Windows Actions runner required.' }
$env:PRISC_DISPOSABLE_CLIPBOARD_TEST = '1'
$project = Join-Path $PSScriptRoot '../../ui/Prisc.Drawing.Tests/Prisc.Drawing.Tests.csproj'
$results = Join-Path (Get-Location) 'test-results'
New-Item $results -ItemType Directory -Force | Out-Null
$trxName = 'external-selection-writer-' + [Guid]::NewGuid().ToString('N') + '.trx'
dotnet test $project -c Release --no-build --no-restore --filter FullyQualifiedName~WindowsClipboardSelectionFixture --logger "trx;LogFileName=$trxName" --results-directory $results
if ($LASTEXITCODE -ne 0) { throw 'Synthetic writer failed; refusing to inspect unrelated clipboard data.' }

# dotnet test can exit 0 on zero tests or a skip. Do not open the system clipboard then.
[xml]$result = Get-Content -Raw (Join-Path $results $trxName)
$written = @($result.SelectNodes("//*[local-name()='UnitTestResult']"))
if ($written.Count -ne 1 -or $written[0].outcome -ne 'Passed' -or $written[0].testName -notlike '*PublishSyntheticSelectedArrowToExternalReader*') { throw 'Synthetic writer did not run and pass exactly once.' }

Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class PriscExternalClipboardReader {
    [DllImport("user32.dll")] public static extern bool OpenClipboard(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool CloseClipboard();
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern uint RegisterClipboardFormat(string format);
    [DllImport("user32.dll")] public static extern IntPtr GetClipboardData(uint format);
    [DllImport("kernel32.dll")] public static extern IntPtr GlobalLock(IntPtr handle);
    [DllImport("kernel32.dll")] public static extern bool GlobalUnlock(IntPtr handle);
    [DllImport("kernel32.dll")] public static extern UIntPtr GlobalSize(IntPtr handle);
    public static byte[] Read(uint format) {
        IntPtr h=GetClipboardData(format);
        if(h==IntPtr.Zero) throw new Exception("Missing standard format "+format);
        ulong size=GlobalSize(h).ToUInt64();
        if(size<12 || size>1000000) throw new Exception("Unexpected synthetic format size: "+size);
        IntPtr ptr=GlobalLock(h);
        if(ptr==IntPtr.Zero) throw new Exception("Cannot lock public format.");
        try { var a=new byte[(int)size]; Marshal.Copy(ptr,a,0,a.Length); return a; }
        finally { GlobalUnlock(h); }
    }
}
'@
$opened = $false
for ($i=0; $i -lt 10 -and !$opened; $i++) {
    $opened = [PriscExternalClipboardReader]::OpenClipboard([IntPtr]::Zero)
    if (!$opened) { Start-Sleep -Milliseconds 100 }
}
if (!$opened) { throw 'Clipboard remained busy.' }
try {
    $png = [PriscExternalClipboardReader]::Read([PriscExternalClipboardReader]::RegisterClipboardFormat('PNG'))
    $dib = [PriscExternalClipboardReader]::Read(8) # CF_DIB
} finally { [void][PriscExternalClipboardReader]::CloseClipboard() }
$stream = [System.IO.MemoryStream]::new($png)
try {
    $im = [System.Drawing.Bitmap]::new($stream)
    try {
        $w=$im.Width; $h=$im.Height
        if ($w -ge 180 -or $h -ge 120 -or $w -lt 5 -or $h -lt 5) { throw "Wrong selection size: $w x $h" }
        $dw=[BitConverter]::ToInt32($dib,4); $dh=[Math]::Abs([BitConverter]::ToInt32($dib,8))
        if($w -ne $dw -or $h -ne $dh){ throw 'CF_DIB includes different content bounds.' }
        $alpha=0; $green=0; $magenta=0
        for($y=0;$y -lt $h;$y++){for($x=0;$x -lt $w;$x++){
            $c=$im.GetPixel($x,$y)
            if($c.A -eq 0){$alpha++}
            if($c.A -gt 220 -and $c.G -gt 220 -and $c.R -lt 20){$green++}
            if($c.A -gt 200 -and $c.R -gt 200 -and $c.B -gt 200 -and $c.G -lt 20){$magenta++}
        }}
        if(!$alpha -or !$green -or $magenta){throw "Wrong PNG alpha/ink/background: $alpha/$green/$magenta"}
        [ordered]@{ status='PASS'; formats=@('PNG','CF_DIB'); width=$w; height=$h; pngTransparentPixels=$alpha; pngGreenPixels=$green; pngBackgroundPixels=$magenta; dibWidth=$dw; dibHeight=$dh } | ConvertTo-Json | Set-Content -Encoding utf8 -Path (Join-Path $results 'external-selection-clipboard.json')
        Write-Output "PASS external Win32: PNG and CF_DIB $w x $h; transparent=$alpha green=$green background=$magenta"
    } finally { $im.Dispose() }
} finally { $stream.Dispose() }
