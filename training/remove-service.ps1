[CmdletBinding(SupportsShouldProcess)]
param([switch]$ConfirmRemoval)
$ErrorActionPreference = 'Stop'
if ($WhatIfPreference) { & (Join-Path $PSScriptRoot 'manage-service.ps1') Uninstall -WhatIf; return }
if (-not $ConfirmRemoval) {
    $answer = Read-Host '输入 REMOVE 安全停止保存并卸载登录任务（保留环境和模型）'
    if ($answer -cne 'REMOVE') { return }
}
& (Join-Path $PSScriptRoot 'manage-service.ps1') Uninstall
