[CmdletBinding(SupportsShouldProcess)]
param([switch]$EnableAutoStart, [switch]$SkipDependencies)
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
$python = Join-Path $repoRoot '.venv-train\Scripts\python.exe'
if ($WhatIfPreference) { Write-Host "预览：使用 $repoRoot 下 .venv-train 配置当前用户登录任务；不安装依赖或修改任务。"; return }
if ($SkipDependencies -and -not (Test-Path -LiteralPath $python)) { throw '缺少 .venv-train；先安装依赖或省略 -SkipDependencies。' }
if (-not (Test-Path -LiteralPath $python)) {
    & py -3.13 -m venv (Join-Path $repoRoot '.venv-train')
    if ($LASTEXITCODE -ne 0) { throw '需要先安装 Python 3.13（含 py launcher）。' }
}
# CPU 训练沿用 T06；不安装全局包、不修改系统 PATH。
if (-not $SkipDependencies) {
    & $python -m pip install -r (Join-Path $PSScriptRoot 'requirements.txt')
    if ($LASTEXITCODE -ne 0) { throw '依赖安装失败；未注册任务。' }
}
& $python -c 'import torch, gymnasium, stable_baselines3; print(torch.__version__)'
if ($LASTEXITCODE -ne 0) { throw '依赖导入失败；未注册任务。' }
if (-not $EnableAutoStart) {
    $answer = Read-Host '允许注册当前用户登录后自动运行的无窗口训练服务，并现在启动？输入 YES 授权'
    if ($answer -cne 'YES') { Write-Host '环境已配置，未注册或启动服务。'; exit 0 }
}
$pythonw = Join-Path $repoRoot '.venv-train\Scripts\pythonw.exe'
$userId = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name
$taskName = 'TerrariaRLBridge-TrainingService'
$existing = Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
if ($existing) {
    if ($existing.Actions.Execute -ne $pythonw -or $existing.Actions.WorkingDirectory -ne $repoRoot -or $existing.Actions.Arguments -ne '-m training.service') {
        throw '同名任务指向不同位置；请先确认并卸载旧任务，不会自动覆盖。'
    }
    Write-Host '匹配的任务已存在，配置保留。使用 manage-service.ps1 Status / Start / Restart 管理。'
    return
}
if (-not $PSCmdlet.ShouldProcess($taskName, '注册并启动当前用户登录服务')) { return }
$action = New-ScheduledTaskAction -Execute $pythonw -Argument '-m training.service' -WorkingDirectory $repoRoot
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $userId
$principal = New-ScheduledTaskPrincipal -UserId $userId -LogonType Interactive -RunLevel Limited
$settings = New-ScheduledTaskSettingsSet -MultipleInstances IgnoreNew -ExecutionTimeLimit ([TimeSpan]::Zero) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $principal -Settings $settings | Out-Null
Start-ScheduledTask -TaskName $taskName
Write-Host '已请求启动。是否就绪请以游戏面板连接状态为准；错误日志位于 logs/training-service.log。'
