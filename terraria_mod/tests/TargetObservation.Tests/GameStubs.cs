// 仅用于执行正式适配器/生命周期的合成测试；不代表 Terraria 引擎行为。
namespace Terraria
{
    public record struct Vector(float X, float Y);
    public class Player
    {
        public bool ghost, mouseInterface, controlHook;
        public int grapCount;
        public int[] grappling = new int[20];
        public int talkNPC = -1, itemAnimation, itemTime, width = 20, height = 42;
        public Item HeldItem = new();
        public Item[] armor = Array.Empty<Item>(), miscEquips = Array.Empty<Item>();
        public int[] buffType = Array.Empty<int>();
        public Mount mount = new();
        public float AttackSpeed = 1;
        public float GetAttackSpeed(object damageType) => AttackSpeed;
        public Item SelectedAmmo;
        public Item ChooseAmmo(Item weapon) => SelectedAmmo;
        public bool active = true, dead, controlLeft, controlRight;
        public int statLife = 100, statLifeMax2 = 100, direction = 1;
        public float gravDir = 1;
        public Vector Center, velocity;
    }
    public class Mount { public bool Active; }
    public class Item
    {
        public int type = ID.ItemID.Musket, prefix, useTime = 20, useAnimation = 20, useStyle = 5, shoot = 10;
        public int useAmmo = ID.AmmoID.Bullet, damage = 20, stack = 1;
        public float shootSpeed = 8, knockBack = 2;
        public bool channel, noMelee = true;
        public float scale = 1;
        public object ModItem, DamageType;
    }
    public class NPC
    {
        public int whoAmI, life = 50, lifeMax = 100, type = 1;
        public bool active = true, friendly, townNPC, Chaseable = true;
        public Vector Center, velocity;
        private readonly ModLoader.GlobalNPC global = new TerrariaRLBridge.Observation.ObservationGlobalNpc();
        public bool CanBeChasedBy() => Chaseable;
        public T GetGlobalNPC<T>() where T : ModLoader.GlobalNPC => (T)global;
    }
    public static class Main
    {
        public static int maxProjectiles;
        public static Projectile[] projectile = Array.Empty<Projectile>();
        public static Vector MouseWorld = new(100, 0);
        public static bool hasFocus = true, ingameOptionsWindow, inFancyUI, mapFullscreen, playerInventory,
            drawingPlayerChat, editSign, editChest, blockInput;
        public static object CurrentInputTextTakerOverride;
        public static bool dedServ, gameMenu, gamePaused;
        public static int netMode, myPlayer, maxNPCs;
        public static uint GameUpdateCount;
        public static Player[] player = { new() };
        public static NPC[] npc = Array.Empty<NPC>();
    }
}
namespace Terraria { public class Projectile { public bool active; public int owner, type, aiStyle, whoAmI, identity; public float[] ai = new float[3]; public Vector velocity, Center; } }
namespace Terraria.ID
{
    public static class ProjAIStyleID { public const int Hook = 7; }
    public static class ProjectileID { public const int Hook = 13; }
    public static class ItemID { public const int GrapplingHook = 84, IceBlade = 724, Musket = 96, TheUndertaker = 800, MusketBall = 97; }
    public static class AmmoID { public const int Bullet = 97; }
    public static class ItemUseStyleID { public const int Shoot = 5; }
}
namespace Terraria.DataStructures { public interface IEntitySource { } }
namespace Terraria.GameInput { public static class PlayerInput { public static bool WritingText; } }
namespace Terraria.ID { public static class NetmodeID { public const int SinglePlayer = 0; } }
namespace Terraria.ModLoader
{
    public class GlobalNPC
    {
        public virtual bool InstancePerEntity => false;
        public virtual void SetDefaults(Terraria.NPC npc) { }
        public virtual void OnSpawn(Terraria.NPC npc, Terraria.DataStructures.IEntitySource source) { }
    }
    public class Logger { public readonly List<string> Lines = new(); public void Info(string value) => Lines.Add(value); }
    public class Mod
    {
        public string Name = "TerrariaRLBridge";
        public byte[] ProfileJson = System.Text.Encoding.UTF8.GetBytes("null");
        public byte[] GetFileBytes(string path) => ProfileJson;
        public Logger Logger { get; } = new();
    }
    public static class ModLoader { public static Mod[] Mods = { new() }; }
    public class ModSystem
    {
        public Mod Mod { get; } = new();
        public virtual void OnWorldLoad() { }
        public virtual void OnWorldUnload() { }
        public virtual void ClearWorld() { }
        public virtual void Unload() { }
        public virtual void PostUpdateEverything() { }
    }
    public static class ModContent
    {
        private static class Holder<T> where T : new() { internal static readonly T Instance = new(); }
        public static T GetInstance<T>() where T : new() => Holder<T>.Instance;
    }
}
