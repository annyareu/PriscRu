# Synthetic test scene for an isolated Windows CI runner only, never on a user's desktop.
param([Parameter(Mandatory=$true)][string]$ReadyPath,
      [string]$WavePath)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
[System.Windows.Forms.Application]::EnableVisualStyles()
$screen = [System.Windows.Forms.Screen]::PrimaryScreen
if ($null -eq $screen -or $screen.Bounds.Width -lt 640 -or $screen.Bounds.Height -lt 480) {
    throw 'Windows CI has no usable 640x480 interactive display; recording acceptance cannot run.'
}
$form = [System.Windows.Forms.Form]::new()
$form.FormBorderStyle = [System.Windows.Forms.FormBorderStyle]::None
$form.StartPosition = [System.Windows.Forms.FormStartPosition]::Manual
$form.SetBounds($screen.Bounds.X, $screen.Bounds.Y, 640, 480)
$form.AutoScaleMode = [System.Windows.Forms.AutoScaleMode]::None
$form.TopMost = $true
$form.ShowInTaskbar = $false
$form.BackColor = [System.Drawing.Color]::Red
$label = [System.Windows.Forms.Label]::new()
$label.AutoSize = $true
$label.ForeColor = [System.Drawing.Color]::White
$label.Font = [System.Drawing.Font]::new('Segoe UI', 24)
$label.Text = 'PriscRu synthetic recording acceptance'
$label.Location = [System.Drawing.Point]::new(16, 16)
$form.Controls.Add($label)
$player = $null
if ($WavePath) {
    $player = [System.Media.SoundPlayer]::new($WavePath)
    $player.Load()
}
$timer = [System.Windows.Forms.Timer]::new()
$timer.Interval = 250
$timer.Add_Tick({
    if ($form.BackColor -eq [System.Drawing.Color]::Red) {
        $form.BackColor = [System.Drawing.Color]::Blue
    } else {
        $form.BackColor = [System.Drawing.Color]::Red
    }
})
$form.Add_Shown({
    if ($null -ne $player) { $player.PlayLooping() }
    $timer.Start()
    # The source window fills the exact region. Write only once it has been shown.
    $b = $form.Bounds
    @{'x'=$b.X; 'y'=$b.Y; 'width'=$b.Width; 'height'=$b.Height} | ConvertTo-Json -Compress | Set-Content -LiteralPath $ReadyPath -Encoding ascii
})
try {
    [System.Windows.Forms.Application]::Run($form)
} finally {
    $timer.Stop()
    $timer.Dispose()
    if ($null -ne $player) { $player.Stop(); $player.Dispose() }
    $form.Dispose()
}
