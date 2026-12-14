$exe = 'C:\Users\LOQ\.kiro\crew\workspace\knobmapper\bin\Release\net10.0-windows\KnobAssist.exe'
$out = 'C:\Users\LOQ\.kiro\crew\workspace\knobmapper\shots'
New-Item -ItemType Directory $out -Force | Out-Null
Remove-Item "$out\*" -ErrorAction SilentlyContinue
$runs = @(
  @('mode', 'dark', ''), @('mode', 'light', ''), @('combo-top', 'light', ''), @('combo', 'dark', ''),
  @('macro', 'dark', ''), @('macro', 'light', '720x560'), @('knob', 'light', ''), @('general', 'dark', ''),
  @('mode', 'light', '720x560'),
  @('lights-custom', 'dark', ''), @('lights-custom', 'light', ''), @('lights-sound', 'dark', ''),
  @('lights-effect', 'light', ''), @('lights-sound', 'light', '720x560'),
  @('lights-starry', 'dark', ''), @('lights-modekeys', 'light', ''), @('lights-modekeys-bottom', 'dark', '')
)
foreach ($r in $runs) {
  $name = "$($r[0])-$($r[1])" + $(if ($r[2]) { "-$($r[2])" } else { '' })
  $png = Join-Path $out "$name.png"
  $a = @('--shot', $png, '--theme', $r[1], '--page', $r[0])
  if ($r[2]) { $a += @('--size', $r[2]) }
  $p = Start-Process $exe -ArgumentList $a -PassThru
  if (-not $p.WaitForExit(25000)) { $p.Kill(); "timeout $name"; continue }
  $err = if (Test-Path "$png.txt") { ((Get-Content "$png.txt") -replace '.*\\"err\\":', '') -replace '}"$', '' } else { 'no-diag' }
  "$name png=$(Test-Path $png) err=$err"
}
$hud = Join-Path $out 'hud-slide.png'
$p = Start-Process $exe -ArgumentList '--hudshot', $hud -PassThru
$p.WaitForExit(10000) | Out-Null
"hud png=$(Test-Path $hud)"
Remove-Item "$out\*.txt" -ErrorAction SilentlyContinue
