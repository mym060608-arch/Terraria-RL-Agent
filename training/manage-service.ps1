[CmdletBinding(SupportsShouldProcess)]
param([ValidateSet('Status', 'Start', 'Stop', 'Restart', 'Ensure', 'Uninstall')][string]$Action = 'Status')
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
$python = Join-Path $repoRoot '.venv-train\Scripts\python.exe'
$pythonw = Join-Path $repoRoot '.venv-train\Scripts\pythonw.exe'
$taskName = 'TerrariaRLBridge-TrainingService'
if ($WhatIfPreference) { Write-Host "预览 $Action：仅管理本仓库服务；不执行系统或服务变更。"; return }
$task = Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
if ($task -and (@($task.Actions).Count -ne 1 -or $task.Actions.Execute -ne $pythonw -or $task.Actions.WorkingDirectory -ne $repoRoot -or $task.Actions.Arguments -ne '-m training.service')) {
    throw '同名任务不属于当前仓库，拒绝操作。'
}
if (-not (Test-Path -LiteralPath $python)) { throw '本地 .venv-train 不存在；请先配置环境。' }
function Invoke-ServiceClient([string]$Command) {
    # -m 的导入依赖工作目录，使用明确脚本路径以支持从任意目录调用。
    & $python -X utf8 (Join-Path $PSScriptRoot 'service_control.py') $Command
    if ($LASTEXITCODE -ne 0) { throw '服务操作失败；未强制终止进程。' }
}
if ($Action -eq 'Status') {
    if ($task) { $task | Select-Object TaskName, State } else { Write-Host '未注册登录任务。' }
    Invoke-ServiceClient 'status'
    return
}
if (-not $task) { throw '未注册登录任务；请运行 setup-service.ps1 -EnableAutoStart。' }
if (-not $PSCmdlet.ShouldProcess($taskName, $Action)) { return }
if ($Action -eq 'Ensure') {
    # 恢复仅启动已有任务；运行中（含训练中）绝不重启。
    if ($task.State -eq 'Disabled') { throw '任务已禁用，请确认后手动启用。' }
    if ($task.State -ne 'Running') { Start-ScheduledTask -TaskName $taskName }
    Write-Host '已检查后台任务；不会停止训练或重复创建进程。'
    return
}
if ($Action -in @('Stop', 'Restart', 'Ensure', 'Uninstall') -and $task.State -eq 'Running') {
    Invoke-ServiceClient 'stop'
    $deadline = (Get-Date).AddSeconds(15)
    do {
        Start-Sleep -Milliseconds 250
        $task = Get-ScheduledTask -TaskName $taskName
    } while ($task.State -eq 'Running' -and (Get-Date) -lt $deadline)
    if ($task.State -eq 'Running') { throw '任务尚未退出；不强杀、不启动第二实例。' }
}
if ($Action -eq 'Uninstall') {
    Unregister-ScheduledTask -TaskName $taskName -Confirm:$false
    Write-Host '已卸载登录任务，环境和训练档案保留。'
} elseif ($Action -in @('Start', 'Restart')) {
    Start-ScheduledTask -TaskName $taskName
    Write-Host '已请求启动到待命状态；使用 Status 检查就绪。'
} else { Write-Host '服务已停止，登录自启动配置保留。' }
