using System;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace TerrariaRLBridge.Training;

public sealed class TrainingWorldMaintenance : ModSystem
{
    private int ticks, cursor;
    public override void ClearWorld() { ticks = cursor = 0; }
    public override void PostUpdateWorld()
    {
        if (Main.netMode == NetmodeID.SinglePlayer && ModContent.GetInstance<TrainingWorldSystem>().IsTrainingWorld)
        { Main.dayTime = true; Main.time = 27000; }
    }
    public override void PreUpdateWorld()
    {
        var layout = ModContent.GetInstance<TrainingWorldSystem>().Layout;
        if (layout == null || Main.netMode != NetmodeID.SinglePlayer) return;
        Main.dayTime = true;
        Main.time = 27000; // 原版白天 54000 ticks 的中点；每帧固定，无跨昼夜事件。
        // 每帧固定预算扫描全图，远处旧墓碑也会被清除。
        for (int i = 0; i < 8192; i++) {
            int index = cursor++ % (layout.Width * layout.Height);
            int x = index / layout.Height, y = index % layout.Height;
            var tile = Main.tile[x, y];
            if (tile.HasTile && tile.TileType == TileID.Tombstones) { Sign.KillSign(x, y); tile.ClearTile(); }
        }
        if (cursor >= layout.Width * layout.Height) cursor %= layout.Width * layout.Height;
        if (ticks++ % 60 != 0) return;
        // 训练区：中央左右 160 格，地面上方 64 格到下方 32 格。
        // 仅清除墓碑类型，不用 KillTile，避免多格连锁/物品掉落影响其他方块。
        for (int x = Math.Max(1, layout.SpawnX - 160); x <= Math.Min(layout.Width - 2, layout.SpawnX + 160); x++)
            for (int y = Math.Max(1, layout.GroundY - 64); y < Math.Min(layout.Height - 1, layout.GroundY + 32); y++)
            {
                var tile = Main.tile[x, y];
                if (tile.HasTile && tile.TileType == TileID.Tombstones)
                { Sign.KillSign(x, y); tile.ClearTile(); }
            }
    }
}

public sealed class TrainingTombstones : GlobalProjectile
{
    public static bool IsTombstone(int type) => type is ProjectileID.Tombstone or ProjectileID.GraveMarker or
        ProjectileID.CrossGraveMarker or ProjectileID.Headstone or ProjectileID.Gravestone or ProjectileID.Obelisk or
        ProjectileID.RichGravestone1 or ProjectileID.RichGravestone2 or ProjectileID.RichGravestone3 or
        ProjectileID.RichGravestone4 or ProjectileID.RichGravestone5;

    public override void OnSpawn(Projectile projectile, IEntitySource source)
    {
        if (Main.netMode != NetmodeID.SinglePlayer || !IsTombstone(projectile.type) ||
            !ModContent.GetInstance<TrainingWorldSystem>().IsTrainingWorld ||
            projectile.owner != Main.myPlayer) return;
        var player = Main.LocalPlayer;
        if (player.name == "RLTraining" && player.difficulty == 0)
            projectile.active = false; // 禁止落地放置墓碑；不调用 Kill/OnKill。
    }
}
