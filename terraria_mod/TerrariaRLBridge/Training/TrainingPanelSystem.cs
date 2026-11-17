using System;
using System.Collections.Generic;
using System.IO;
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

public sealed class TrainingPanelSystem : ModSystem
{
    private ModKeybind key;
    private UserInterface ui;
    private UIState state;
    private UIText statusText, settingsText, messageText;
    private Task<JsonElement> pending;
    private DateTime nextPoll;
    private string status = "unknown", message = "等待连接本地 Python 服务";
    private int steps = 10000, seconds = 30;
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

    public override void PostSetupContent()
    {
        if (Main.dedServ) return;
        ui = new UserInterface(); state = new UIState();
        var panel = new UIPanel();
        panel.Left.Set(30, 0); panel.Top.Set(100, 0);
        panel.Width.Set(650, 0); panel.Height.Set(440, 0);
        state.Append(panel);
        void Label(UIText text, float top) { text.Top.Set(top, 0); panel.Append(text); }
        Label(new UIText("Terraria RL · 本地 PPO 训练"), 4);
        Label(new UIText("仅 RLTraining 软核角色 / 专用世界；开始会替换装备与属性", .8f), 38);
        settingsText = new UIText(""); Label(settingsText, 75);
        void Button(string title, int x, int y, Action action, int width = 190) {
            var button = new UITextPanel<string>(title, .8f);
            button.Left.Set(x, 0); button.Top.Set(y, 0);
            button.Width.Set(width, 0); button.Height.Set(34, 0);
            button.OnLeftClick += (_, _) => action(); panel.Append(button);
        }
        Button("步数 -1000", 0, 105, () => steps = Math.Max(256, steps - 1000));
        Button("步数 +1000", 205, 105, () => steps = Math.Min(10000000, steps + 1000));
        Button("256 步短训设置", 410, 105, () => steps = 256);
        Button("回合 10/20/30/60 秒", 0, 150, () => seconds = seconds == 10 ? 20 : seconds == 20 ? 30 : seconds == 30 ? 60 : 10, 280);
        Button("恢复默认设置", 305, 150, () => { steps = 10000; seconds = 30; }, 295);
        Button("开始新训练", 0, 195, () => Start("new"));
        Button("继续最近模型", 205, 195, () => Start("resume"));
        Button("关闭面板", 410, 195, () => visible = false);
        Button("暂停并保存", 0, 240, () => Halt("pause"));
        Button("继续训练", 205, 240, () => Start("resume"));
        Button("停止并保存", 410, 240, () => Halt("stop"));
        statusText = new UIText("", .8f); Label(statusText, 295);
        messageText = new UIText("", .7f); Label(messageText, 330);
        Label(new UIText("暂停 = 安全停止后续训；未完成 rollout 不恢复。NumPad3 急停", .75f), 385);
        state.Activate(); ui.SetState(state);
    }

    private void Start(string command)
    {
        if (pending != null || owned || status is "connecting" or "awaiting_authorization" or "saving") return;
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
            Send(command);
        } catch (Exception ex) { message = ex.Message; Restore(); }
    }

    private void Halt(string command, string reason = null)
    {
        // 若状态请求在途，排队到其完成后发送，避免吞掉停止按钮。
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
    private void Send(string command, string reason = null)
    {
        pendingCommand = command;
        pending = Request(command, steps, seconds, reason);
    }
    private static async Task<JsonElement> Request(string command, int steps, int seconds, string reason)
    {
        using var deadline = new CancellationTokenSource(2000);
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", 7779, deadline.Token);
        using var stream = client.GetStream();
        byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { command, steps, seconds, reason }) + "\n");
        await stream.WriteAsync(bytes, deadline.Token);
        using var reader = new StreamReader(stream);
        string line = await reader.ReadLineAsync(deadline.Token);
        using var doc = JsonDocument.Parse(line ?? throw new IOException("service_closed"));
        return doc.RootElement.Clone();
    }
    public override void PostUpdateInput()
    {
        if (Main.dedServ || ui == null) return;
        // 此处已在 PlayerInput.UpdateInput/ReInitialize 之后；不改有效自定义键。
        foreach (var profile in PlayerInput.Profiles.Values)
            if (keyDefaults.Apply(profile.InputModes[InputMode.Keyboard].KeyStatus, "TerrariaRLBridge/TrainingPanel"))
                Mod.Logger.Info("[TrainingControl] initialized_missing_panel_binding=P");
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
        if (key.JustPressed && !Main.gameMenu) visible = !visible;
        if (TerrariaRLBridge.StopAutoMove?.JustPressed == true && owned) Halt("stop", "emergency_stop");
        if (pending?.IsCompleted == true) {
            try {
                var data = pending.GetAwaiter().GetResult();
                status = data.GetProperty("state").GetString();
                message = data.GetProperty("error").GetString();
                if (string.IsNullOrEmpty(message) && data.TryGetProperty("reason", out var cause)) message = cause.GetString();
                if (pendingCommand is "pause" or "stop") {
                    ModContent.GetInstance<BossArenaSystem>().Stop(pendingCommand);
                    ModContent.GetInstance<BridgeSystem>().Actions.Disable(pendingCommand);
                    Restore();
                }
                if (data.TryGetProperty("steps", out var count))
                    statusText.SetText($"服务已连接 · {status}\n步数 {count}   回合 {data.GetProperty("episodes")}   胜利 {data.GetProperty("wins")}   奖励 {data.GetProperty("reward")}");
                if (owned && !authorized && status == "awaiting_authorization") {
                    var bridge = ModContent.GetInstance<BridgeSystem>();
                    bridge.Actions.Enable();
                    string result = ModContent.GetInstance<BossArenaSystem>().Start(seconds, true);
                    if (!result.StartsWith("armed_")) { message = result; Halt("stop"); }
                    else { authorized = true; Main.autoPause = false; Main.instance.InactiveSleepTime = TimeSpan.Zero; }
                }
                if (status is "completed" or "stopped" or "paused" or "error" or "rejected") {
                    if (owned) {
                        Mod.Logger.Info($"[TrainingControl] service_terminal state={status} reason={message}");
                        ModContent.GetInstance<BossArenaSystem>().Stop("service_" + status); Restore();
                    }
                }
            } catch (Exception ex) {
                status = "offline"; message = "服务不可用：" + ex.Message;
                statusText.SetText("Python 服务未连接");
                Mod.Logger.Warn("[TrainingControl] control_channel_disconnected " + ex);
                if (owned) {
                    ModContent.GetInstance<BossArenaSystem>().Stop("service_unavailable");
                    Restore();
                }
            }
            pending = null; nextPoll = DateTime.UtcNow.AddMilliseconds(500);
        }
        if (owned && authorized && queuedStop == null && pendingCommand is not ("stop" or "pause") && !ModContent.GetInstance<BossArenaSystem>().Active)
            Halt("stop", "arena_" + ModContent.GetInstance<BossArenaSystem>().Episode.Result);
        if (pending == null && queuedStop != null) { Send(queuedStop, queuedReason); queuedStop = queuedReason = null; }
        else if (!Main.gameMenu && pending == null && DateTime.UtcNow >= nextPoll) Send("status");
    }
    public override void UpdateUI(GameTime gameTime)
    {
        if (!visible || Main.gameMenu || ui == null) return;
        settingsText.SetText($"训练步数：{steps}   回合时间：{seconds} 秒（游戏时间）");
        messageText.SetText(message?.Length > 90 ? message[..90] : message ?? "");
        ui.Update(gameTime);
        if (state.IsMouseHovering) Main.LocalPlayer.mouseInterface = true;
    }
    public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
    {
        int index = layers.FindIndex(l => l.Name == "Vanilla: Mouse Text");
        if (index >= 0) layers.Insert(index, new LegacyGameInterfaceLayer("RL: Training", () => {
            if (visible && !Main.gameMenu) ui?.Draw(Main.spriteBatch, new GameTime());
            return true;
        }, InterfaceScaleType.UI));
    }
    public override void OnWorldUnload() { if (owned) Halt("stop", "world_unloaded"); Restore(); visible = false; }
    public override void Unload() { Restore(); Players.RLControlPlayer.BackgroundPermission = () => false; IL_Main.DoUpdate -= AllowBackground; IL_Player.Update -= BackgroundControls; ui = null; key = null; }
}
