[CmdletBinding(SupportsShouldProcess)]
param([switch]$EnableAutoStart, [switch]$SkipDependencies)
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
$python = Join-Path $repoRoot '.venv-train\Scripts\python.exe'
$pythonw = Join-Path $repoRoot '.venv-train\Scripts\pythonw.exe'
$taskName = 'TerrariaRLBridge-TrainingService'
if ($WhatIfPreference) { Write-Host "预览：检查本仓库环境、安装依赖，经授权后注册/升级当前用户登录任务。"; return }
$existing = Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
if ($existing -and (@($existing.Actions).Count -ne 1 -or $existing.Actions.Execute -ne $pythonw -or $existing.Actions.WorkingDirectory -ne $repoRoot -or $existing.Actions.Arguments -ne '-m training.service')) {
    throw '同名任务指向不同位置；不会覆盖或启动。'
}
# 明确授权之后才安装依赖/注册；-EnableAutoStart 等价于用户显式授权。
if (-not $EnableAutoStart) {
    $answer = Read-Host '允许从官方 PyPI/PyTorch 安装本地依赖，注册/升级当前用户登录任务并启动服务？输入 YES 授权'
    if ($answer -cne 'YES') { Write-Host '已取消，未安装或注册。'; return }
}
if (-not $PSCmdlet.ShouldProcess($repoRoot, '安装依赖并注册/升级训练服务')) { return }
if ($SkipDependencies -and -not (Test-Path -LiteralPath $python)) { throw '缺少 .venv-train，请省略 -SkipDependencies。' }
if (-not (Test-Path -LiteralPath $python)) {
    & py -3.13 -m venv (Join-Path $repoRoot '.venv-train')
    if ($LASTEXITCODE -ne 0) { throw '请先安装 Python 3.13（含 py launcher），然后重试。' }
}
# 即使是手动启动的进程，也必须先确认端口归属并安全退出，避免边训练边替换包。
& $python -X utf8 (Join-Path $PSScriptRoot 'service_control.py') idle-stop
if ($LASTEXITCODE -ne 0) { throw '当前服务不能安全升级；训练/保存失败或端口异常时不会安装依赖。' }
if ($existing) {
    $deadline = (Get-Date).AddSeconds(15)
    while ((Get-ScheduledTask -TaskName $taskName).State -eq 'Running') {
        if ((Get-Date) -ge $deadline) { throw '任务尚未退出；不强杀或安装依赖。' }
        Start-Sleep -Seconds 1
    }
}
& $python -c 'import sys; assert sys.version_info[:2] == (3,13), "requires Python 3.13"'
if ($LASTEXITCODE -ne 0) { throw '现有虚拟环境版本不兼容，不会覆盖。' }
if (-not $SkipDependencies) {
    & $python -c 'import torch'
    if ($LASTEXITCODE -ne 0) {
        & $python -m pip install --index-url https://download.pytorch.org/whl/cpu 'torch==2.10.0+cpu'
        if ($LASTEXITCODE -ne 0) { throw 'CPU PyTorch 安装失败，未注册任务；检查网络及 Python 版本。' }
    }
    & $python -m pip install --index-url https://pypi.org/simple -r (Join-Path $PSScriptRoot 'requirements.txt')
    if ($LASTEXITCODE -ne 0) { throw '依赖安装失败；未注册任务。' }
}
& $python -c 'import torch, gymnasium, stable_baselines3, tensorboard; print(torch.__version__)'
if ($LASTEXITCODE -ne 0) { throw '依赖导入失败；未注册任务。' }
$userId = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name
# 官方 RestartOnFailure：更新退出码 75 和异常退出均延迟恢复，最多 3 次。
# https://learn.microsoft.com/powershell/module/scheduledtasks/new-scheduledtasksettingsset
$settings = New-ScheduledTaskSettingsSet -MultipleInstances IgnoreNew -ExecutionTimeLimit ([TimeSpan]::Zero) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1) -DisallowHardTerminate
if ($existing) {
    Set-ScheduledTask -TaskName $taskName -Settings $settings | Out-Null
} else {
    $action = New-ScheduledTaskAction -Execute $pythonw -Argument '-m training.service' -WorkingDirectory $repoRoot
    $trigger = New-ScheduledTaskTrigger -AtLogOn -User $userId
    $principal = New-ScheduledTaskPrincipal -UserId $userId -LogonType Interactive -RunLevel Limited
    Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $principal -Settings $settings | Out-Null
}
Start-ScheduledTask -TaskName $taskName
Write-Host '已初始化并请求启动。打开游戏训练面板检查状态；训练不会自动开始。日志：logs/training-service.log。'
