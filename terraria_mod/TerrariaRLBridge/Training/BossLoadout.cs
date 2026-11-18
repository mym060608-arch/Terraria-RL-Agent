using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace TerrariaRLBridge.Training;

public sealed record BossWeaponPreset(string Id, int WeaponType, int AmmoType, int AmmoCount);

// 两种枪械共用原生弹药与瞄准动作。
public static class BossLoadout
{
    public const int Life = 100, Mana = 20;
    public static readonly BossWeaponPreset Musket = new("musket", ItemID.Musket, ItemID.MusketBall, 999);
    public static readonly BossWeaponPreset Undertaker = new("undertaker", ItemID.TheUndertaker, ItemID.MusketBall, 999);
    public static readonly BossWeaponPreset IceBlade = new("ice_blade", ItemID.IceBlade, ItemID.None, 0);
    public static BossWeaponPreset Current => Musket;

    public static void Apply(Player player, BossWeaponPreset selected = null)
    {
        // 清零永久增益来源，通过原生 API 重算，避免下一帧恢复角色原来的上限。
        player.ConsumedLifeCrystals = player.ConsumedLifeFruit = player.ConsumedManaCrystals = 0;
        PlayerLoader.ResetMaxStatsToVanilla(player);
        player.statLife = player.statLifeMax2 = Life;
        player.statMana = player.statManaMax2 = Mana;

        // 固定槽位覆盖，永不 QuickSpawnItem；不逐轮叠加武器或弹药。
        foreach (var item in player.inventory) item.TurnToAir();
        foreach (var item in player.armor) item.TurnToAir();
        foreach (var item in player.dye) item.TurnToAir();
        foreach (var item in player.miscEquips) item.TurnToAir();
        foreach (var item in player.miscDyes) item.TurnToAir();
        var preset = selected ?? Current;
        player.inventory[0].SetDefaults(preset.WeaponType);
        if (preset.AmmoType != ItemID.None)
        {
            player.inventory[54].SetDefaults(preset.AmmoType);
            player.inventory[54].stack = preset.AmmoCount;
        }
        player.armor[0].SetDefaults(ItemID.GoldHelmet);
        player.armor[1].SetDefaults(ItemID.GoldChainmail);
        player.armor[2].SetDefaults(ItemID.GoldGreaves);
        player.armor[3].SetDefaults(ItemID.HermesBoots);
        player.armor[4].SetDefaults(ItemID.ShinyRedBalloon);
        player.armor[5].SetDefaults(ItemID.FrogLeg);
        player.armor[6].SetDefaults(ItemID.EoCShield);
        player.armor[7].SetDefaults(ItemID.SandstorminaBottle);
        // 不随机生成词条；包括活动装备与火枪都保持原版普通品质。
        foreach (var item in player.armor) item.prefix = 0;
        player.inventory[0].prefix = 0;
        player.selectedItem = 0;
    }
}
