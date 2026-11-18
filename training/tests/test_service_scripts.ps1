# 所有任务操作均为本脚本内模拟，不触碰任务计划程序。
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
foreach ($name in @('setup-service.ps1','manage-service.ps1','remove-service.ps1')) {
    $tokens=$null; $parseErrors=$null
    [System.Management.Automation.Language.Parser]::ParseFile((Join-Path $root "training\$name"),[ref]$tokens,[ref]$parseErrors) | Out-Null
    if ($parseErrors.Count) { throw "$name parse failed: $parseErrors" }
}
$global:t08MockOperations = [System.Collections.Generic.List[string]]::new()
$global:t08MockWrongRepo = $false
function Get-ScheduledTask {
    param($TaskName)
    $working = if ($global:t08MockWrongRepo) { 'X:\OtherRepository' } else { $root }
    [pscustomobject]@{State='Ready';Actions=[pscustomobject]@{Execute=(Join-Path $root '.venv-train\Scripts\pythonw.exe');WorkingDirectory=$working;Arguments='-m training.service'}}
}
function Start-ScheduledTask { param($TaskName); $global:t08MockOperations.Add('start') }
function Unregister-ScheduledTask { param($TaskName,$Confirm); $global:t08MockOperations.Add('uninstall') }
function Stop-ScheduledTask { throw 'Must not force-stop' }
function Register-ScheduledTask { throw 'Must not register in simulation' }
& (Join-Path $root 'training/setup-service.ps1') -EnableAutoStart -SkipDependencies -WhatIf
& (Join-Path $root 'training/manage-service.ps1') Restart -WhatIf
& (Join-Path $root 'training/remove-service.ps1') -WhatIf
if ($global:t08MockOperations.Count -ne 0) { throw 'WhatIf mutated task' }
& (Join-Path $root 'training/manage-service.ps1') Start -Confirm:$false
& (Join-Path $root 'training/manage-service.ps1') Restart -Confirm:$false
& (Join-Path $root 'training/manage-service.ps1') Stop -Confirm:$false
& (Join-Path $root 'training/manage-service.ps1') Uninstall -Confirm:$false
if (($global:t08MockOperations -join ',') -ne 'start,start,uninstall') { throw "unexpected task calls: $global:t08MockOperations" }
$global:t08MockWrongRepo=$true
$rejected=$false
try { & (Join-Path $root 'training/manage-service.ps1') Start -Confirm:$false } catch { $rejected=$true }
if (-not $rejected) { throw 'wrong repository accepted' }
Write-Host 'PASS: 3 script parses; WhatIf; mocked Start/Restart/Stop/Uninstall; foreign task rejection'
