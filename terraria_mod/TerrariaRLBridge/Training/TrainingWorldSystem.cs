using System;
using System.Collections.Generic;
using System.Linq;
using Terraria;
using Terraria.ID;
using Terraria.IO;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using Terraria.WorldBuilding;

namespace TerrariaRLBridge.Training;

public sealed class TrainingWorldSystem : ModSystem
{
    public TrainingWorldLayout Layout { get; private set; }
    public bool IsTrainingWorld => Layout != null;
    private bool generatingTraining;

    public override void ClearWorld() { Layout = null; generatingTraining = false; }
    public override void OnWorldUnload() => ClearWorld();
    public override void PreWorldGen()
    {
        // 仅重置本模组临时状态；普通种子不写任何引擎状态。
        ClearWorld();
        generatingTraining = TrainingWorldLayout.Matches(Main.ActiveWorldFileData?.SeedText);
        Mod.Logger.Info($"[TrainingWorldGen] seed_match={generatingTraining}");
    }

    public override void ModifyWorldGenTasks(List<GenPass> tasks, ref double totalWeight)
    {
        if (!generatingTraining || !TrainingWorldLayout.Matches(Main.ActiveWorldFileData?.SeedText)) return;
        try
        {
            var layout = TrainingWorldLayout.Create(Main.maxTilesX, Main.maxTilesY);
            // 本机 2026.09 的 Reset 初始化 ID、天气、矿种与生成器；必须保留原实例。
            var vanilla = WorldGen.VanillaGenPasses;
            if (!vanilla.TryGetValue("Reset", out var reset) || tasks.Count(p => ReferenceEquals(p, reset)) != 1 ||
                tasks[0] != reset || !reset.Enabled || tasks.Any(p => !vanilla.Values.Contains(p)))
                throw new InvalidOperationException("unsupported_pass_pipeline_requires_vanilla_Reset_and_no_foreign_passes");
            foreach (var pass in tasks)
                if (!ReferenceEquals(pass, reset)) pass.Disable();
            tasks.Add(new ArenaPass(this, layout));
            totalWeight = tasks.Where(p => p.Enabled).Sum(p => p.Weight);
            Mod.Logger.Info("[TrainingWorldGen] passes=Reset,RLTraining Flat Arena; native_terrain_and_cleanup_disabled");
        }
        catch (Exception ex) { Fail(ex); throw; }
    }

    private sealed class ArenaPass(TrainingWorldSystem owner, TrainingWorldLayout layout) : GenPass("RLTraining Flat Arena", 100)
    {
        protected override void ApplyPass(GenerationProgress progress, GameConfiguration configuration)
        {
            try { owner.Generate(layout, progress); }
            catch (Exception ex)
            {
                // 失败不能让生成模式泄漏到菜单/下一世界；异常交给原生生成错误路径，禁止成功保存。
                FinishFlags(); owner.Fail(ex); throw;
            }
        }
    }

    private void Generate(TrainingWorldLayout layout, GenerationProgress progress)
    {
        if (!generatingTraining) throw new InvalidOperationException("generation_not_armed");
        progress.Message = "RLTraining: flat arena";
        for (int x = 0; x < layout.Width; x++)
        {
            for (int y = 0; y < layout.Height; y++)
            {
                var tile = Main.tile[x, y];
                tile.ClearEverything();
                if (layout.IsGround(x, y)) { tile.HasTile = true; tile.TileType = TileID.GrayBrick; }
            }
            progress.Set((double)x / layout.Width);
        }
        Main.worldSurface = layout.GroundY + 16;
        Main.rockLayer = layout.Height * 2 / 3;
        GenVars.worldSurface = GenVars.worldSurfaceLow = GenVars.worldSurfaceHigh = Main.worldSurface;
        GenVars.rockLayer = GenVars.rockLayerLow = GenVars.rockLayerHigh = Main.rockLayer;
        GenVars.waterLine = layout.GroundY + 100;
        GenVars.lavaLine = layout.Height - 200;
        Main.spawnTileX = layout.SpawnX; Main.spawnTileY = layout.GroundY;
        // 只有元数据占位，没有地牢结构；坐标必须在界内。
        Main.dungeonX = 100; Main.dungeonY = layout.GroundY;
        // 本机 getter 为 generatingWorld && private skipFramingDuringGen。
        // 仅在原生 TileFrame 调用期间解除公开生成标志，finally 恢复；不反射私有字段。
        bool wasGenerating = WorldGen.generatingWorld;
        try
        {
            WorldGen.generatingWorld = false;
            for (int x = 1; x < layout.Width - 1; x++)
                for (int y = layout.GroundY; y < layout.GroundY + TrainingWorldLayout.GroundThickness; y++)
                    WorldGen.TileFrame(x, y, true, false);
        }
        finally { WorldGen.generatingWorld = wasGenerating; }
        // 等价实现 Final Cleanup 的通用收尾，不执行其 Shimmer/地牢/彩蛋地形逻辑。
        Main.AnglerQuestSwap();
        FinishFlags();
        Layout = layout;
        progress.Set(1);
        LogLayout("generated");
    }

    private static void FinishFlags()
    { WorldGen.noTileActions = false; WorldGen.gen = false; }

    public override void PostWorldGen()
    {
        if (!generatingTraining) return;
        try
        {
            if (Layout == null) throw new InvalidOperationException("arena_pass_did_not_complete");
            // 后续模组若重新添加地形则明确失败，不把混合地图标成纯训练场。
            for (int x = 0; x < Layout.Width; x++)
                for (int y = 0; y < Layout.Height; y++)
                {
                    var tile = Main.tile[x, y];
                    if (tile.HasTile != Layout.IsGround(x, y) || tile.WallType != WallID.None || tile.LiquidAmount != 0 ||
                        (tile.HasTile && (tile.TileType != TileID.GrayBrick || tile.IsHalfBlock || tile.Slope != SlopeType.Solid)))
                        throw new InvalidOperationException("unexpected_terrain_after_generation");
                }
            if (Main.spawnTileX != Layout.SpawnX || Main.spawnTileY != Layout.GroundY)
                throw new InvalidOperationException("spawn_changed_after_generation");
            LogLayout("verified_before_native_save");
        }
        catch (Exception ex) { Fail(ex); throw; }
        finally { generatingTraining = false; }
    }

    public override void SaveWorldData(TagCompound tag)
    {
        if (!IsTrainingWorld) return;
        tag["is_training_world"] = true; tag["training_world_version"] = TrainingWorldLayout.Version;
        tag["width"] = Layout.Width; tag["height"] = Layout.Height;
        tag["ground_y"] = Layout.GroundY; tag["spawn_x"] = Layout.SpawnX; tag["boss_x"] = Layout.BossX;
    }
    public override void LoadWorldData(TagCompound tag)
    {
        ClearWorld();
        if (!tag.GetBool("is_training_world")) { Mod.Logger.Info("[TrainingWorldGen] loaded marked=false"); return; }
        try
        {
            var expected = TrainingWorldLayout.Create(Main.maxTilesX, Main.maxTilesY);
            if (tag.GetInt("training_world_version") != TrainingWorldLayout.Version ||
                new TrainingWorldLayout(tag.GetInt("width"), tag.GetInt("height"), tag.GetInt("ground_y"),
                    tag.GetInt("spawn_x"), tag.GetInt("boss_x")) != expected)
                throw new InvalidOperationException("invalid_training_world_marker_or_coordinates");
            Layout = expected; LogLayout("loaded");
        }
        catch (Exception ex) { Fail(ex); }
        // 载入只读取标记；绝不重建地形或写出生点。
    }
    private void LogLayout(string evt) => Mod.Logger.Info($"[TrainingWorldGen] {evt} version=1 size={Layout.Width}x{Layout.Height} ground_y={Layout.GroundY} spawn=({Layout.SpawnX},{Layout.GroundY}) boss_bottom_px=({Layout.BossX * 16 + 8},{Layout.GroundY * 16})");
    private void Fail(Exception ex)
    {
        Layout = null; generatingTraining = false;
        Mod.Logger.Error($"[TrainingWorldGen] failed type={ex.GetType().Name} reason={ex.Message}");
    }
}

public sealed class TrainingWorldSpawns : GlobalNPC
{
    public override void EditSpawnRate(Player player, ref int spawnRate, ref int maxSpawns)
    {
        if (!ModContent.GetInstance<TrainingWorldSystem>().IsTrainingWorld) return;
        spawnRate = int.MaxValue; maxSpawns = 0;
        // 仅自然刷怪入口；不拦截 NPC.NewNPC、Boss 召唤或 Boss 机制实体。
    }
}
