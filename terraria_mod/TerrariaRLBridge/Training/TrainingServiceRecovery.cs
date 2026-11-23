using System;
using System.Diagnostics;
using System.Text;
using System.Threading.Tasks;

namespace TerrariaRLBridge.Training;

// 只启动用户已经注册的固定登录任务；不安装环境、不注册任务、不结束进程。
public sealed record ServiceRecoveryResult(bool WaitingForService, string Message, string Details);

public static class TrainingServiceRecovery
{
    public static Task<ServiceRecoveryResult> Ensure() => Task.Run(EnsureCore);

    private static async Task<ServiceRecoveryResult> EnsureCore()
    {
        const string script = """
            $ErrorActionPreference='Stop'
            [Console]::OutputEncoding=[System.Text.Encoding]::UTF8
            try {
                $t=Get-ScheduledTask -TaskName 'TerrariaRLBridge-TrainingService' -ErrorAction SilentlyContinue
                if (!$t) { Write-Output '尚未初始化：请在本地仓库双击 training/install-service.cmd'; exit 2 }
                $a=@($t.Actions)
                $u=[System.Security.Principal.WindowsIdentity]::GetCurrent()
                if ($a.Count -ne 1 -or $a[0].Arguments -ne '-m training.service') { throw '任务配置不匹配，请运行安装入口检查' }
                # 任务计划会将本地账户存为短名；统一解析 SID，不能比较显示名称。
                $owner=[string]$t.Principal.UserId
                $sid=if ($owner -match '^S-1-') { ([System.Security.Principal.SecurityIdentifier]::new($owner)).Value }
                     else { ([System.Security.Principal.NTAccount]::new($owner)).Translate([System.Security.Principal.SecurityIdentifier]).Value }
                Write-Output "task_state=$($t.State) owner=$owner resolved_sid=$sid current_sid=$($u.User.Value)"
                if ($sid -ne $u.User.Value) { throw '任务所属用户不匹配，请运行安装入口检查' }
                $root=$a[0].WorkingDirectory
                if (!$root -or $a[0].Execute -ne (Join-Path $root '.venv-train\Scripts\pythonw.exe') -or
                    !(Test-Path -LiteralPath $a[0].Execute) -or !(Test-Path -LiteralPath (Join-Path $root 'training\service.py'))) {
                    throw '本地仓库或 Python 环境已移动/缺失，请运行安装入口修复'
                }
                if ($t.State -eq 'Disabled') { throw '登录任务已禁用，请确认后手动启用' }
                if ($t.State -eq 'Running') { Write-Output '服务进程仍在运行，等待就绪；不会强制重启'; exit 0 }
                Write-Output 'stage=start_scheduled_task'
                Start-ScheduledTask -TaskName $t.TaskName -ErrorAction Stop
                Write-Output '已请求恢复后台服务，等待连接'
            } catch { Write-Output ('服务恢复失败：'+$_.Exception.GetType().Name+': '+$_.Exception.Message); exit 1 }
            """;
        var info = new ProcessStartInfo("powershell.exe") {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        info.ArgumentList.Add("-NoLogo"); info.ArgumentList.Add("-NoProfile");
        info.ArgumentList.Add("-NonInteractive"); info.ArgumentList.Add("-EncodedCommand");
        info.ArgumentList.Add(Convert.ToBase64String(Encoding.Unicode.GetBytes(script)));
        return await RunHelper(info).ConfigureAwait(false);
    }

    // Process.Start 也在线程池执行，且所有等待都不捕获游戏的 SynchronizationContext。
    public static Task<ServiceRecoveryResult> RunHelper(ProcessStartInfo info, int timeoutMs = 60000) =>
        Task.Run(async () => {
            var watch = Stopwatch.StartNew();
            using var process = Process.Start(info) ?? throw new InvalidOperationException("helper_start_returned_null");
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            var exited = process.WaitForExitAsync();
            bool timedOut = await Task.WhenAny(exited, Task.Delay(timeoutMs)).ConfigureAwait(false) != exited;
            if (timedOut && !process.HasExited) process.Kill(); // 只结束查询辅助进程，不碰 Python 服务。
            await exited.ConfigureAwait(false);
            string output = (await stdout.ConfigureAwait(false)).Trim();
            string error = (await stderr.ConfigureAwait(false)).Trim();
            string details = $"helper_pid={process.Id} exit={process.ExitCode} timeout={timedOut} elapsed_ms={watch.ElapsedMilliseconds} stdout={output} stderr={error}";
            if (timedOut) return new ServiceRecoveryResult(false, "任务恢复查询超时；请查看 client.log", details);
            if (process.ExitCode != 0) return new ServiceRecoveryResult(false,
                "任务恢复失败：" + (output.Length > 0 ? output.Split('\n')[^1].Trim() : error), details);
            return new ServiceRecoveryResult(true, "已检查登录任务，等待服务就绪（最多 60 秒）", details);
        });
}
