using System;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using TerrariaRLBridge.Players;
using TerrariaRLBridge.Transport;

namespace TerrariaRLBridge.Training;

public sealed class BossArenaSystem : ModSystem
{
    public BossEpisode Episode { get; private set; } = new();
    public bool Active => Episode.Active;
    public ArenaNpcRegistry Npcs { get; } = new();
    private Player trainee;
    private BossWeaponPreset loadout = BossLoadout.Musket;
    private IBossScenario scenario = new KingSlimeScenario();
    private Vector2 origin;
    private Vector2 bossBottom;
    private bool markedArena;
    private NPC boss;
    private bool killed;
    private bool synchronized;
    private int minLife, maxLife, initialLife, remainingLife, hpPercent = 100, playerLifeLost;
    public int InitialLife => initialLife;
    public int MaxLife => maxLife;
    public Vector2 AimTarget => boss != null ? boss.Center : Main.LocalPlayer.Center + new Vector2(100, 0);
    private long revocation;
    private int delay;
    private long armedAt;
    private string session = "";
    private RemoteActions Actions => ModContent.GetInstance<BridgeSystem>().Actions;

    public string Start(int seconds, bool training = false, string loadoutId = "musket", string bossId = "king_slime", string timeOfDay = "day", string weather = "clear", int bossInitialHpPercent = 100)
    {
        if (Active) return "already_active";
        if (bossInitialHpPercent < 1 || bossInitialHpPercent > 100) return "invalid_boss_initial_hp_percent";
        hpPercent = bossInitialHpPercent;
        if (timeOfDay is not ("day" or "night") || weather is not ("clear" or "rain")) return "invalid_training_environment";
        if (bossId != scenario.Id) return "boss_unavailable";
        if (loadoutId is not ("musket" or "undertaker")) return "loadout_unavailable";
        loadout = loadoutId == "undertaker" ? BossLoadout.Undertaker : BossLoadout.Musket;
        var p = Main.LocalPlayer;
        // 世界名称不限；仅允许指定的可丢弃软核角色，确认后会替换物品及基础属性。
        if (Main.netMode != NetmodeID.SinglePlayer || Main.gameMenu ||
            !string.Equals(p.name, "RLTraining", StringComparison.Ordinal) || p.difficulty != 0)
            return "requires_single_player_softcore_character_named_RLTraining";
        if (p.dead || p.ghost || p.GetModPlayer<RLControlPlayer>().AutoActive ||
            !Main.mouseItem.IsAir || Main.npc.Any(n => n.active && n.boss)) return "player_or_boss_conflict";
        if (training && !ModContent.GetInstance<TrainingWorldSystem>().IsTrainingWorld) return "requires_training_world";
        synchronized = training;
        var layout = ModContent.GetInstance<TrainingWorldSystem>().Layout;
        markedArena = layout != null;
        var resetPosition = markedArena
            ? new Vector2(layout.SpawnX * 16 + 8 - p.width / 2, layout.GroundY * 16 - p.height)
            : p.position;
        bossBottom = markedArena
            ? new Vector2(layout.BossX * 16 + 8, layout.GroundY * 16)
            : p.Center + new Vector2(480, 0);
        if (!ClearSpace(resetPosition, p.width, p.height) || !BossSpaceClear() ||
            (markedArena && !Collision.SolidCollision(resetPosition + new Vector2(0, p.height), p.width, 2)))
            return "requires_open_arena_with_400px_clearance_to_right";
        trainee = p; origin = resetPosition; boss = null; killed = false;
        Mod.Logger.Info($"[BossArena] position_source={(markedArena ? "training_world_v1" : "player_position")} reset=({origin.X},{origin.Y}) boss_bottom=({bossBottom.X},{bossBottom.Y})");
        Episode = new BossEpisode(); Episode.Arm(seconds * 60);
        revocation = Actions.Revocation; session = Guid.NewGuid().ToString("N");
        armedAt = Stopwatch.GetTimestamp(); delay = 180;
        if (training) ModContent.GetInstance<TrainingEnvironmentSystem>().Begin(timeOfDay, weather);
        Publish("armed");
        return "armed_close_chat_within_15s_fixed_loadout_replaces_test_character_items";
    }

    private static bool ClearSpace(Vector2 position, int width, int height) =>
        position.X > 32 && position.Y > 32 && position.X + width < Main.maxTilesX * 16 - 32 &&
        position.Y + height < Main.maxTilesY * 16 - 32 && !Collision.SolidCollision(position, width, height);

    private bool BossSpaceClear() => markedArena
        ? ClearSpace(bossBottom - new Vector2(160, 256), 320, 256) &&
          Collision.SolidCollision(bossBottom + new Vector2(-80, 0), 160, 2)
        : ClearSpace(bossBottom + new Vector2(-80, -120), 160, 120);

    // 输入钩子即使在暂停期间仍会运行；停止不依赖世界继续推进。
    public override void PostUpdateInput()
    {
        if (!Active) return;
        if (TerrariaRLBridge.StopAutoMove?.JustPressed == true) { Stop("emergency_stop"); return; }
        if (Actions.Revocation != revocation || Main.gameMenu || Main.netMode != NetmodeID.SinglePlayer || Main.LocalPlayer != trainee)
        { Stop("authorization_or_world_changed"); return; }
        if (Episode.Phase == "armed")
        {
            if ((!Main.hasFocus && !RLControlPlayer.BackgroundPermission()) || Stopwatch.GetElapsedTime(armedAt).TotalSeconds > 15) Stop("arming_cancelled");
            return;
        }
        if (!trainee.GetModPlayer<RLControlPlayer>().CanArenaUpdate()) Stop("unsafe_context");
    }

    public override void PostUpdateEverything()
    {
        try { UpdateArena(); }
        catch (Exception ex)
        {
            Stop("arena_error");
            Mod.Logger.Error("[BossArena] stopped after update error", ex);
        }
    }

    private void UpdateArena()
    {
        if (!Active) return;
        // 在所有生成/重置前再次检查，避免输入钩子顺序产生一帧迟滞。
        if (Actions.Revocation != revocation) { Stop("authorization_changed"); return; }
        if (!trainee.GetModPlayer<RLControlPlayer>().CanArenaUpdate()) return;
        if (Episode.Phase == "armed") { if (!synchronized || Actions.ConsumeReset()) BeginRound(); return; }
        if (Episode.Phase == "waiting")
        {
            if (synchronized ? Actions.ConsumeReset() : --delay <= 0) BeginRound();
            return;
        }
        bool present = boss != null && boss.active && boss.type == scenario.NpcType &&
            Npcs.Contains(boss);
        if (killed || present) {
            remainingLife = killed ? 0 : Math.Max(0, boss.life);
            minLife = Math.Min(minLife, remainingLife);
        }
        if (scenario.Advance(Episode, trainee.dead, killed, present))
        {
            Actions.CancelPending("arena_round_ended"); trainee.GetModPlayer<RLControlPlayer>().ReleaseRemote();
            Cleanup(); delay = 180; Publish("round_end");
        }
        else Publish();
    }

    private void BeginRound()
    {
        Cleanup();
        if (Main.npc.Any(n => n.active && n.boss)) { Stop("foreign_boss_present"); return; }
        if (!ClearSpace(origin, trainee.width, trainee.height) || !BossSpaceClear() ||
            (markedArena && !Collision.SolidCollision(origin + new Vector2(0, trainee.height), trainee.width, 2)))
        { Stop("arena_obstructed"); return; }
        Actions.CancelPending("arena_reset"); trainee.GetModPlayer<RLControlPlayer>().ReleaseRemote();
        if (trainee.dead) trainee.Spawn(PlayerSpawnContext.ReviveFromDeath);
        trainee.RemoveAllGrapplingHooks(); trainee.mount.Dismount(trainee);
        trainee.Teleport(origin, TeleportationStyleID.RodOfDiscord);
        trainee.velocity = Vector2.Zero; trainee.fallStart = (int)(origin.Y / 16);
        Array.Clear(trainee.buffType); Array.Clear(trainee.buffTime);
        trainee.breath = trainee.breathMax; trainee.lavaTime = trainee.lavaMax;
        trainee.immune = false; trainee.immuneTime = 0; Array.Clear(trainee.hurtCooldowns);
        trainee.itemAnimation = trainee.itemTime = 0;
        trainee.controlUseItem = trainee.controlUseTile = trainee.channel = false;
        trainee.controlLeft = trainee.controlRight = trainee.controlJump = false;
        BossLoadout.Apply(trainee, loadout);
        killed = false;
        int index = scenario.Spawn(bossBottom, trainee.whoAmI);
        if (index < 0 || index >= Main.maxNPCs || !Main.npc[index].active) { Stop("spawn_failed"); return; }
        boss = Main.npc[index]; Npcs.Spawned(boss, true);
        maxLife = boss.lifeMax;
        boss.life = remainingLife = initialLife = minLife = BossEpisode.InitialLife(maxLife, hpPercent);
        playerLifeLost = 0;
        Episode.Begin(); Publish("round_start");
    }

    public void RecordHurt(Player player, int damage)
    {
        if (Episode.Phase == "running" && ReferenceEquals(player, trainee))
            playerLifeLost += Math.Min(Math.Max(0, player.statLife), Math.Max(0, damage));
    }

    public void NotifyKilled(NPC npc)
    { if (Active && ReferenceEquals(npc, boss) && Npcs.Contains(npc)) killed = true; }
    private void Cleanup()
    {
        // 直接取消训练实体，避免 Kill 触发掉落、分裂或新的弹幕。
        Npcs.Cleanup(Main.npc);
        foreach (var p in Main.projectile)
            if (p.active && p.GetGlobalProjectile<ArenaProjectile>().Owned) p.active = false;
    }
    public void Stop(string reason)
    {
        if (!Active) return;
        ModContent.GetInstance<TrainingEnvironmentSystem>().End();
        Episode.Stop(reason); Cleanup(); boss = null;
        Actions.Disable(reason);
        trainee?.GetModPlayer<RLControlPlayer>().ReleaseRemote();
        Publish("stopped");
    }
    public object Status() => new { schema = "boss-arena-1", session_id = session, phase = Episode.Phase,
        round = Episode.Round, wins = Episode.Wins, losses = Episode.Losses, timeouts = Episode.Timeouts,
        ticks = Episode.Ticks, limit_ticks = Episode.Limit, result = Episode.Result,
        last_reward = Episode.Reward, total_reward = Episode.TotalReward, synchronized,
        damage = initialLife - minLife, boss_max_life = maxLife, boss_remaining_life = remainingLife,
        boss_initial_life = initialLife, boss_initial_hp_percent = hpPercent,
        player_life_lost = playerLifeLost, player_max_life = trainee?.statLifeMax2 ?? 100,
        observation = trainee == null ? new float[12] : new float[] {
            trainee.statLife / 100f, trainee.velocity.X / 20f, trainee.velocity.Y / 20f,
            (AimTarget.X - trainee.Center.X) / 1000f, (AimTarget.Y - trainee.Center.Y) / 1000f,
            boss == null ? 0 : boss.velocity.X / 20f, boss == null ? 0 : boss.velocity.Y / 20f,
            maxLife == 0 ? 0 : minLife / (float)maxLife,
            trainee.dashDelay / 60f, trainee.itemTime / 60f,
            Episode.Limit == 0 ? 0 : Episode.Ticks / (float)Episode.Limit, trainee.dead ? 1 : 0 } };
    private void Publish(string evt = null)
    {
        Actions.ConfigureRound(session, Episode.Round, synchronized && (Episode.Phase == "armed" || Episode.Phase == "waiting"));
        var status = Status(); Actions.PublishArena(status);
        if (evt != null) Mod.Logger.Info("[BossArena] " + JsonSerializer.Serialize(new { evt, status }));
    }
    public override void OnWorldUnload() => Stop("world_unloaded");
    public override void ClearWorld() { Stop("world_cleared"); Episode = new(); session = ""; Publish(); }
    public override void Unload() => Stop("mod_unloaded");
}

// OnHurt 在扣血前调用，裁掉过量伤害；回血不抵销既有损血。
public sealed class ArenaRewardPlayer : ModPlayer
{
    public override void OnHurt(Player.HurtInfo info) =>
        ModContent.GetInstance<BossArenaSystem>().RecordHurt(Player, info.Damage);
}

public sealed class ArenaNpc : GlobalNPC
{
    public override bool InstancePerEntity => true;
    public override void OnSpawn(NPC npc, IEntitySource source)
    {
        var arena = ModContent.GetInstance<BossArenaSystem>();
        arena.Npcs.Spawned(npc, arena.Active);
    }
    public override bool PreKill(NPC npc)
    {
        if (!ModContent.GetInstance<BossArenaSystem>().Npcs.Contains(npc)) return true;
        ModContent.GetInstance<BossArenaSystem>().NotifyKilled(npc);
        return false; // 官方 PreKill：抑制战利品及 Boss 进度事件，仍允许死亡。
    }
}

public sealed class ArenaProjectile : GlobalProjectile
{
    public override bool InstancePerEntity => true;
    public bool Owned;
    public override void OnSpawn(Projectile projectile, IEntitySource source) =>
        Owned = ModContent.GetInstance<BossArenaSystem>().Active &&
            (projectile.hostile || projectile.owner == Main.myPlayer);
}

public sealed class BossArenaCommand : ModCommand
{
    public override string Command => "rlarena";
    public override CommandType Type => CommandType.Chat;
    public override string Usage => "/rlarena start|train confirm [10..600 seconds]|stop|status";
    public override string Description => "专用测试世界的史莱姆王自动回合（默认关闭）";
    public override void Action(CommandCaller caller, string input, string[] args)
    {
        if (Main.netMode != NetmodeID.SinglePlayer) { caller.Reply("single_player_only"); return; }
        var arena = ModContent.GetInstance<BossArenaSystem>();
        if (args.Length == 1 && args[0] == "stop") { arena.Stop("local_stop"); caller.Reply("stopped"); }
        else if (args.Length == 1 && args[0] == "status") caller.Reply(JsonSerializer.Serialize(arena.Status()));
        else if (args.Length is 2 or 3 && (args[0] == "start" || args[0] == "train") && args[1] == "confirm")
        {
            int seconds = 30;
            if (args.Length == 3 && (!int.TryParse(args[2], out seconds) || seconds < 10 || seconds > 600))
            { caller.Reply(Usage); return; }
            caller.Reply(arena.Start(seconds, args[0] == "train"));
        }
        else caller.Reply(Usage);
    }
}
