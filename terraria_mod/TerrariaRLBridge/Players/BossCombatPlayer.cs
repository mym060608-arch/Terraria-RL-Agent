using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using TerrariaRLBridge.Training;

namespace TerrariaRLBridge.Players;

// 官方射击钩子保留原生弹药、伤害和冷却，仅替换瞄准方向。
public sealed class BossCombatPlayer : ModPlayer
{
    private RLControlPlayer Control => Player.GetModPlayer<RLControlPlayer>();
    private bool Active => Control.CombatActive && Control.CanRemoteControl();
    public Vector2 Direction => (ModContent.GetInstance<BossArenaSystem>().AimTarget - Player.Center)
        .SafeNormalize(Vector2.UnitX).RotatedBy(Control.AimOffset * 0.15f);
    public override bool? CanAutoReuseItem(Item item) => Active ? true : null;
    public override void ModifyShootStats(Item item, ref Vector2 position, ref Vector2 velocity,
        ref int type, ref int damage, ref float knockback)
    {
        if (!Active) return;
        position = Player.Center;
        velocity = Direction * velocity.Length();
        Player.direction = Direction.X >= 0 ? 1 : -1;
    }
}
