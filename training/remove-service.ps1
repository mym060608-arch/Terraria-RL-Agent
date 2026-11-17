$ErrorActionPreference = 'Stop'
$taskName = 'TerrariaRLBridge-TrainingService'
$task = Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
if (-not $task) { Write-Host '未安装自动启动任务。'; exit 0 }
$answer = Read-Host '请先在游戏停止并保存。输入 REMOVE 停止服务并卸载自动启动任务（保留环境和模型）'
if ($answer -cne 'REMOVE') { exit 0 }
Stop-ScheduledTask -TaskName $taskName
Unregister-ScheduledTask -TaskName $taskName -Confirm:$false
Write-Host '自动启动任务已卸载，仓库、环境和模型保留。'
