using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using MonoMod.Cil;
using Mono.Cecil.Cil;
using Terraria;
using Terraria.ID;
using Terraria.GameInput;
using System.Diagnostics;
using Terraria.ModLoader;
using Terraria.UI;
using Terraria.GameContent.UI.Elements;
using TerrariaRLBridge.Transport;

namespace TerrariaRLBridge.Training;

public sealed partial class TrainingPanelSystem : ModSystem
{
    private ModKeybind key;
    private const string PanelKeyName = "TerrariaRLBridge/TrainingPanel";
    private bool? panelInputReady;
    private UserInterface ui;
    private UIState state;
    private UIText statusText, settingsText, messageText, archiveText;
    private UIElement newTab, archiveTab, statusTab;
    private TrainingTextInput nameInput, filterInput;
    private readonly List<JsonElement> archives = new();
    private string selectedId, activeId, loadoutId = "musket";
    private string activeLoadout = "musket", activeBoss = "king_slime";
    private int activeSeconds = 30;
    private bool refreshArchives = true;
    private readonly PanelIntentQueue intents = new();
    private DateTime noticeUntil;
    private void Notice(string text) { message=text; noticeUntil=DateTime.UtcNow.AddSeconds(8); }
    private void ShowTab(UIElement tab) { TrainingTextInput.Active?.Blur(); newTab.Remove(); archiveTab.Remove(); statusTab.Remove(); detailTab?.Remove(); renameTab?.Remove(); analyticsTab?.Remove(); content.Append(tab); }
    private UIElement content;
    private Task<JsonElement> pending;
    private DateTime nextPoll;
    private Task<ServiceRecoveryResult> recovery;
    private readonly ServiceStartupWait startupWait = new();
    private readonly ServiceRecoveryGate recoveryGate = new();
    private string serviceInfo = "服务尚未连接", serviceBlock;

    private string status = "unknown", message = "等待连接本地 Python 服务";
    private int activeHpPercent = 100;
    private string HealthStatus() {
        var arena = ModContent.GetInstance<BossArenaSystem>();
        return $"{activeHpPercent}%" + (owned && authorized && arena.Active && arena.Episode.Round > 0 && arena.MaxLife > 0
            ? $" · {arena.InitialLife}/{arena.MaxLife}" : " · 实际 HP 待生成");
    }
    private bool rewardV2Available, environmentAvailable;
    private string timeOfDay = "day", weather = "clear", branchTime = "day", branchWeather = "clear";
    private string activeTime = "day", activeWeather = "clear";
    private bool visible, owned, authorized, hookReady, inputHookReady, oldPause;
    private TimeSpan oldSleep;
    private string pendingCommand;
    private readonly TrainingKeyDefaults keyDefaults = new();
    private long lastInput;
    private string windowState;
    private string queuedReason;
    public bool BackgroundAllowed => owned && authorized && hookReady && inputHookReady &&
        !Main.gameMenu && Main.netMode == NetmodeID.SinglePlayer &&
        ModContent.GetInstance<TrainingWorldSystem>().IsTrainingWorld;

    public override void Load()
    {
        if (Main.dedServ) return;
        panelInputReady = null;
        key = KeybindLoader.RegisterKeybind(Mod, "TrainingPanel", Keys.P);
        Players.RLControlPlayer.BackgroundPermission = () => BackgroundAllowed;
        IL_Main.DoUpdate += AllowBackground;
        IL_Player.Update += BackgroundControls;
    }

    private void BackgroundControls(ILContext il)
    {
        var cursor = new ILCursor(il);
        if (!cursor.TryGotoNext(MoveType.After, i => i.MatchCall<Player>("ResetControls")))
        { inputHookReady = false; Mod.Logger.Error("Background controls hook unavailable"); return; }
        // 原生失焦路径跳过 PlayerLoader.SetControls；只补本 Mod 输入，不进入原生键鼠读取分支。
        cursor.Emit(OpCodes.Ldarg_0);
        cursor.EmitDelegate<Action<Player>>(player => {
            if (!Main.hasFocus && BackgroundAllowed && player.whoAmI == Main.myPlayer)
                player.GetModPlayer<Players.RLControlPlayer>().SetControls();
        });
        inputHookReady = true;
        Mod.Logger.Info("[TrainingControl] input_hook_ready");
    }

    private void AllowBackground(ILContext il)
    {
        // 只修改 hasFocus 赋值后的失焦早退判断；不改焦点值和系统输入。
        var cursor = new ILCursor(il);
        if (!cursor.TryGotoNext(MoveType.After,
            i => i.MatchStsfld<Main>(nameof(Main.hasFocus)),
            i => i.MatchLdsfld<Main>(nameof(Main.hasFocus))))
        { hookReady = false; Mod.Logger.Error("Background hook unavailable; training UI disabled"); return; }
        cursor.EmitDelegate<Func<bool, bool>>(focused => focused || BackgroundAllowed);
        hookReady = true;
        Mod.Logger.Info("[TrainingControl] update_hook_ready");
    }

    public override void PostSetupContent() { if (!Main.dedServ) BuildPanel(); }

    private string StartReason(string command, string id, bool current=false) =>
        intents.Pending!=null || queuedStop!=null ? "操作已排队，请稍候" :
        serviceBlock ?? TrainingPanelLogic.StartReason(status,owned,pending!=null ? pendingCommand : null,command,id,archives,current);
    private void QueueStart(string command, string id=null, bool current=false, string name=null) {
        string reason=StartReason(command,id,current);
        if(reason!=null) { Notice(reason); return; }
        var budgetInput = command is "branch" or "evaluate" ? branchSteps : stepInput;
        if(!TrainingPanelLogic.TrySteps(budgetInput.Value, out int steps)) { Notice("新增步数须为 1 至 10000000 的整数"); return; }
        if(command == "evaluate" && steps > 10000) { Notice("评估回合数须为 1 至 10000"); return; }
        string checkpoint = command is "branch" or "evaluate" ? TrainingPanelLogic.Text(checkpoints[checkpointIndex], "key") : "last.zip";
        int? hp = null;
        if (command != "resume") {
            if (!int.TryParse((command is "branch" or "evaluate" ? branchHpInput : hpInput).Value, out int value) || value < 1 || value > 100)
            { Notice("Boss 初始血量须为 1–100 的整数百分比"); return; }
            hp = value;
        }
        int? requestedSeconds = null;
        if(command != "resume") {
            if(!TrainingPanelLogic.TrySeconds((command == "new" ? secondsInput : branchSecondsInput).Value,out int duration))
            { Notice("回合时限须为 10–600 的整数秒"); return; }
            requestedSeconds=duration;
        }
        string rewardVersion = command is "branch" or "evaluate" ? branchReward : command == "new" ? newReward : null;
        if(rewardVersion == "boss-v2" && !rewardV2Available) { Notice("奖励 V2 需要重启新版训练服务，连接后再试"); return; }
        if(!environmentAvailable) { Notice("请重启新版 Python 训练服务以支持时间和天气配置"); return; }
        if(!intents.Enqueue(new PanelIntent(command,id,name ?? nameInput.Value,current,steps,checkpoint,rewardVersion, command == "resume" ? null : command is "branch" or "evaluate" ? branchTime : timeOfDay, command == "resume" ? null : command is "branch" or "evaluate" ? branchWeather : weather, hp, requestedSeconds))) { Notice("已有操作排队"); return; }
        TrainingTextInput.Active?.Blur(); Notice("请求已排队：" + (command=="resume" ? "继续训练" : command=="branch" ? "创建分支" : command=="evaluate" ? "模型评估" : "新建训练"));
    }
    private bool QueueEdit(string command,string id,string name="") {
        if(BusyReason()!=null) { Notice(BusyReason()); return false; }
        if(string.IsNullOrEmpty(id)) { Notice("请选择档案"); return false; }
        if(!intents.Enqueue(new PanelIntent(command,id,name))) { Notice("已有请求排队"); return false; }
        Notice("正在处理" + (command=="rename" ? "重命名" : "收藏"));
        return true;
    }
    private void ExecuteIntent(PanelIntent intent) {
        if(intent.Command is "new" or "resume" or "branch" or "evaluate") Start(intent.Command,intent.ArchiveId,intent.Current,intent.Name,intent.Steps,intent.Checkpoint,intent.RewardVersion,intent.TimeOfDay,intent.Weather,intent.BossInitialHpPercent,intent.Seconds);
        else if(BusyReason()==null) Send(intent.Command,archiveId:intent.ArchiveId,archiveName:intent.Name);
        else {
            Notice(BusyReason());
            // 排队期间状态变化导致请求被丢弃时，回滚已提前显示到列表的收藏状态。
            if(intent.Command=="favorite") RevertFavorite(intent.ArchiveId);
        }
    }
    private void Start(string command, string archiveId, bool current, string archiveName, int steps, string checkpoint, string rewardVersion, string selectedTime, string selectedWeather, int? hpPercent, int? requestedSeconds)
    {
        string blocked=StartReason(command,archiveId,current);
        if(blocked!=null) { Notice(blocked); return; }
        if (!hookReady || !inputHookReady) { message = "hook_unavailable：当前版本无法安装后台更新 Hook"; Mod.Logger.Error(message); return; }
        if (Main.netMode != NetmodeID.SinglePlayer || !ModContent.GetInstance<TrainingWorldSystem>().IsTrainingWorld ||
            Main.LocalPlayer.name != "RLTraining" || Main.LocalPlayer.difficulty != 0)
        { message = "需要专用训练世界和软核 RLTraining 角色"; return; }
        if (Main.autoPause) { message = "请在游戏设置关闭自动暂停，然后开始训练"; return; }
        if (ModContent.GetInstance<BossArenaSystem>().Active || Main.LocalPlayer.GetModPlayer<Players.RLControlPlayer>().AutoActive)
        { message = "请先停止已有竞技场或自动移动"; return; }
        try {
            ModContent.GetInstance<BridgeSystem>().StartServer();
            oldPause = Main.autoPause; oldSleep = Main.instance.InactiveSleepTime;
            owned = true; authorized = false;
            Send(command,archiveId:archiveId,archiveName:archiveName,steps:steps,checkpoint:checkpoint,rewardVersion:rewardVersion,selectedTime:selectedTime,selectedWeather:selectedWeather,hpPercent:hpPercent,requestedSeconds:requestedSeconds);
            ShowTab(statusTab);
        } catch (Exception ex) { message = ex.Message; Restore(); }
    }

    private void Halt(string command, string reason = null)
    {
        // 若状态请求在途，排队到其完成后发送，避免吞掉停止按钮。
        intents.Clear();
        Notice(command == "pause" ? "正在暂停并保存，请稍候" : "正在停止并保存，请稍候");
        queuedStop = command;
        queuedReason ??= reason ?? (command == "pause" ? "user_pause" : "user_stop");
        Mod.Logger.Info($"[TrainingControl] stop_requested command={command} reason={queuedReason}");
    }
    private string queuedStop;
    private void Restore()
    {
        if (owned) { Main.autoPause = oldPause; Main.instance.InactiveSleepTime = oldSleep; }
        owned = authorized = false;
    }
    private void Send(string command, string reason = null, string archiveId = null, string archiveName = null, int steps = 0, string checkpoint = "last.zip", string rewardVersion = null, string selectedTime = null, string selectedWeather = null, int? hpPercent = null, int? requestedSeconds = null)
    {
        pendingCommand = command;
        pending = TrainingServiceClient.Request(new { command, client_version = TrainingPanelLogic.ServiceVersion, steps, seconds = requestedSeconds, checkpoint, reason, evaluation_episodes = steps, deterministic = evaluationDeterministic, boss_initial_hp_percent = hpPercent, time_of_day = selectedTime, weather = selectedWeather, reward_version = rewardVersion, archive_id = archiveId, name = archiveName ?? "", loadout_id = command == "evaluate" ? evaluationLoadout : loadoutId, boss_id = "king_slime" });
    }
    private void UpdatePanelKeybind()
    {
        if (key == null || Main.gameMenu) return;
        bool ready = TrainingKeyDefaults.CanRead(Main.gameMenu, PlayerInput.Triggers.JustPressed.KeyStatus, PanelKeyName);
        if (panelInputReady != ready) {
            panelInputReady = ready;
            Mod.Logger.Info("[TrainingKeybind] " + (ready ? "native_triggers_ready" : "waiting_for_native_triggers"));
        }
        if (!ready) return;
        // 只在原生输入就绪后补缺省值；不触碰已有自定义键或本次会话的解绑。
        foreach (var profile in PlayerInput.Profiles.Values)
            if (keyDefaults.Apply(profile.InputModes[InputMode.Keyboard].KeyStatus, PanelKeyName))
                Mod.Logger.Info("[TrainingKeybind] initialized_missing_panel_binding=P");
        if (TrainingTextInput.Active == null && key.JustPressed) {
            visible = !visible;
            if (visible) nextPoll = DateTime.MinValue;
        }
    }

    public override void PostUpdateInput()
    {
        if (Main.dedServ || ui == null) return;
        if (owned) {
            double gap = lastInput == 0 ? 0 : Stopwatch.GetElapsedTime(lastInput).TotalSeconds;
            var graphics = Main.instance.GraphicsDevice;
            string currentWindow = $"focus={Main.hasFocus} active={Main.instance.IsActive} paused={Main.gamePaused} " +
                $"adapter={graphics.Adapter.DeviceName} bounds={Main.instance.Window.ClientBounds} " +
                $"hooks={hookReady}/{inputHookReady}";
            if (gap > .5 || currentWindow != windowState)
                Mod.Logger.Info($"[TrainingControl] update_gap_s={gap:F3} {currentWindow}");
            windowState = currentWindow;
        }
        lastInput = Stopwatch.GetTimestamp();
        TrainingTextInput.BlockGameInput();
        UpdatePanelKeybind();
        if (owned && TrainingKeyDefaults.CanRead(Main.gameMenu, PlayerInput.Triggers.JustPressed.KeyStatus,
                "TerrariaRLBridge/StopAutoMove") && TerrariaRLBridge.StopAutoMove?.JustPressed == true)
            Halt("stop", "emergency_stop");
        if (pending?.IsCompleted == true) {
            try {
                var data = pending.GetAwaiter().GetResult();
                if (status == "offline") {
                    startupWait.Connected(); refreshArchives = true;
                    Notice("训练服务已连接");
                    Mod.Logger.Info("[TrainingService] reconnected command=" + pendingCommand);
                }
                if(data.TryGetProperty("service_version", out var serviceVersion)) {
                    int version = serviceVersion.GetInt32();
                    rewardV2Available = version >= 3; environmentAvailable = version >= 4;
                    string updateState = TrainingPanelLogic.Text(data,"update_state");
                    serviceBlock = TrainingPanelLogic.ServiceBlock(version,updateState);
                    string build = TrainingPanelLogic.Text(data,"service_build");
                    serviceInfo = $"服务 v{version} · {(build.Length > 8 ? build[..8] : build)}";
                    string updateReason = TrainingPanelLogic.Text(data,"update_reason");
                    if (!string.IsNullOrEmpty(updateReason)) serviceInfo += " · " + updateReason;
                    else if (serviceBlock != null) serviceInfo += " · " + serviceBlock;
                }
                ReceiveAnalytics(data);
                if (data.TryGetProperty("archives", out var list)) {
                    archives.Clear(); archives.AddRange(list.EnumerateArray().Select(a => a.Clone()));
                    listDirty=true;
                }
                if (data.TryGetProperty("archive_id", out var id)) activeId = id.GetString();
                if (data.TryGetProperty("config", out var cfg)) {
                    activeSeconds = cfg.GetProperty("seconds").GetInt32();
                    activeHpPercent = cfg.TryGetProperty("boss_initial_hp_percent", out var hp) ? hp.GetInt32() : 100;
                    activeLoadout = cfg.GetProperty("loadout_id").GetString();
                    activeBoss = cfg.GetProperty("boss_id").GetString();
                    activeTime = cfg.TryGetProperty("time_of_day", out var tod) ? tod.GetString() : "day";
                    activeWeather = cfg.TryGetProperty("weather", out var wet) ? wet.GetString() : "clear";
                }
                string previousState=status;
                status = data.GetProperty("state").GetString();
                string error=TrainingPanelLogic.Text(data,"error");
                if(!string.IsNullOrEmpty(error)) {
                    Notice(error);
                    if(pendingCommand=="favorite") RevertFavorite(lastFavoriteId);
                }
                else if(pendingCommand is "rename" or "favorite") {
                    Notice(pendingCommand=="rename" ? "重命名成功" : "收藏状态已更新");
                    if(pendingCommand=="rename") ShowTab(archiveTab);
                } else if(pendingCommand is "new" or "resume" or "branch") Notice("训练请求已接受，正在连接游戏");
                else if(DateTime.UtcNow>noticeUntil) message=TrainingPanelLogic.Text(data,"reason");
                if(previousState!=status && status is "paused" or "stopped" or "completed" or "error") { refreshArchives=true; listDirty=true; }

                if (pendingCommand is "pause" or "stop") {
                    ModContent.GetInstance<BossArenaSystem>().Stop(pendingCommand);
                    ModContent.GetInstance<BridgeSystem>().Actions.Disable(pendingCommand);
                    Restore();
                }
                if (data.TryGetProperty("steps", out var count))
                    SetWrapped(statusText,$"当前档案：{(data.TryGetProperty("archive_name", out var an) ? an.GetString() : "无")}\n{Fit(serviceInfo, contentW, .85f)}\n{(evaluationMode && status == "running" ? "独立评估中" : TrainingPanelLogic.StateName(status))}\n{(evaluationMode ? "仅推理 · 模型步数 " + TrainingPanelLogic.Text(data,"model_steps") : "本次新增 " + count + "/" + TrainingPanelLogic.Text(data,"additional_steps") + " · 累计目标 " + TrainingPanelLogic.Text(data,"target_steps"))}\nBoss 初始 HP：{HealthStatus()}\n   {(evaluationMode ? "独立评估回合 " + TrainingPanelLogic.Text(data,"episodes") + "/" + TrainingPanelLogic.Text(data,"evaluation_episodes") : "累计步数 " + TrainingPanelLogic.Text(data,"model_steps"))}",.85f);
                if (owned && !authorized && status == "awaiting_authorization") {
                    var bridge = ModContent.GetInstance<BridgeSystem>();
                    bridge.Actions.Enable();
                    string result = ModContent.GetInstance<BossArenaSystem>().Start(activeSeconds, true, activeLoadout, activeBoss, activeTime, activeWeather, activeHpPercent);
                    if (!result.StartsWith("armed_")) { message = result; Halt("stop"); }
                    else { authorized = true; Main.autoPause = false; Main.instance.InactiveSleepTime = TimeSpan.Zero; }
                }
                if (status is "completed" or "stopped" or "paused" or "error" or "rejected") {
                    if (owned) {
                        refreshArchives = true;
                        Mod.Logger.Info($"[TrainingControl] service_terminal state={status} reason={message}");
                        ModContent.GetInstance<BossArenaSystem>().Stop("service_" + status); Restore();
                    }
                }
            } catch (Exception ex) {
                status = "offline"; rewardV2Available = environmentAvailable = false;
                bool starting = recovery != null || startupWait.Waiting(DateTime.UtcNow);
                Notice(starting ? "正在等待服务启动，稍后自动重连" : "服务未连接：" + ex.Message);
                intents.Clear();
                if(pendingCommand=="favorite") RevertFavorite(lastFavoriteId);
                serviceBlock = "服务未连接，请查看训练状态页";
                SetWrapped(statusText,"Python 服务未连接\n" + Fit(serviceInfo,contentW,.85f),.85f);
                Mod.Logger.Warn($"[TrainingService] request_failed command={pendingCommand} starting={starting} " + ex);
                if (owned) {
                    ModContent.GetInstance<BossArenaSystem>().Stop("service_unavailable");
                    Restore();
                }
            }
            pending = null; nextPoll = DateTime.UtcNow.AddMilliseconds(owned || TrainingPanelLogic.Busy(status) ? 500 : visible ? 5000 : 30000);
        }
        if (recovery?.IsCompleted == true) {
            try {
                var result = recovery.GetAwaiter().GetResult();
                Mod.Logger.Info("[TrainingService] recovery_result " + result.Details);
                if (status == "offline") {
                    serviceInfo = result.Message;
                    if (result.WaitingForService) startupWait.Begin(DateTime.UtcNow);
                    else startupWait.Connected();
                    Notice(serviceInfo);
                }
            } catch (Exception ex) {
                Mod.Logger.Error("[TrainingService] recovery_failed " + ex);
                if (status == "offline") { serviceInfo = "服务恢复失败：" + ex.Message; Notice(serviceInfo); }
            }
            recovery = null;
            if (status == "offline") {
                SetWrapped(statusText,"Python 服务未连接\n" + Fit(serviceInfo,contentW,.85f),.85f);
                nextPoll = DateTime.MinValue; // 任务启动返回后立即重试，而不是等待旧轮询期限。
            }
        }
        if (startupWait.Expire(DateTime.UtcNow)) {
            serviceInfo = "服务在 60 秒内未就绪，请查看 client.log 和训练服务日志";
            Notice(serviceInfo); Mod.Logger.Warn("[TrainingService] startup_wait_expired");
        }
        if (!Main.gameMenu && recoveryGate.TryBegin(DateTime.UtcNow, visible, status == "offline",
                recovery != null || startupWait.Waiting(DateTime.UtcNow))) {
            serviceInfo = "正在检查并启动已注册的训练服务";
            Notice(serviceInfo);
            Mod.Logger.Info("[TrainingService] recovery_begin");
            recovery = TrainingServiceRecovery.Ensure();
        }
        if (owned && authorized && LiveTraining && queuedStop == null && pendingCommand is not ("stop" or "pause") && !ModContent.GetInstance<BossArenaSystem>().Active)
            Halt("stop", "arena_" + ModContent.GetInstance<BossArenaSystem>().Episode.Result);
        if (pending == null && queuedStop != null) { Send(queuedStop, queuedReason); queuedStop = queuedReason = null; }
        else if (!Main.gameMenu && pending == null && intents.Pending != null) ExecuteIntent(intents.Take());
        else if (!Main.gameMenu && pending == null && DateTime.UtcNow >= nextPoll) {
            if (status != "offline" && refreshArchives && !owned && !TrainingPanelLogic.Busy(status)) { refreshArchives = false; Send("archives"); }
            else Send("status");
        }
    }
    public override void UpdateUI(GameTime gameTime)
    {
        if (!visible || Main.gameMenu || ui == null) return;
        EnsureLayout();
        UpdateChrome();
        UpdateArchiveView();
        ui.Update(gameTime);
        // UIState 覆盖整个屏幕，只拦截实际面板区域的手动点击。
        if (panel.IsMouseHovering) Main.LocalPlayer.mouseInterface = true;
    }
    public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
    {
        int index = layers.FindIndex(l => l.Name == "Vanilla: Mouse Text");
        if (index >= 0) layers.Insert(index, new LegacyGameInterfaceLayer("RL: Training", () => {
            if (visible && !Main.gameMenu) {
                ArchiveRow.BeginTooltipFrame();
                ui?.Draw(Main.spriteBatch, new GameTime());
                TrainingTextInput.DrawCandidates();
                ArchiveRow.DrawTooltip();
            }
            return true;
        }, InterfaceScaleType.UI));
    }
    public override void OnWorldUnload() { if (owned) Halt("stop", "world_unloaded"); Restore(); TrainingTextInput.Active?.Blur(); intents.Clear(); visible = false; }
    public override void Unload() { BossArchiveIcon.Clear(); TrainingTextInput.Active?.Blur(); Restore(); Players.RLControlPlayer.BackgroundPermission = () => false; IL_Main.DoUpdate -= AllowBackground; IL_Player.Update -= BackgroundControls; ui = null; key = null; }
}
