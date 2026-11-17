// 仅用于执行正式适配器/生命周期的合成测试；不代表 Terraria 引擎行为。
namespace Terraria
{
    public record struct Vector(float X, float Y);
    public class Player
    {
        public bool ghost, mouseInterface, controlHook;
        public int grapCount;
        public int breath = 200, breathMax = 200;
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
        public Vector Bottom => new(Center.X, Center.Y + height / 2f);
        // P02-T06 移动能力所读取的状态；默认值对应“无额外跳跃、无冲刺、无翅膀”。
        public int dashType, dashDelay, wings, wingsLogic, wingTimeMax, rocketBoots, rocketTime;
        // 真实 Player 无装备时也有默认资源上限，不能用它推断火箭靴能力。
        public int rocketTimeMax = 7;
        public float wingTime;
        public bool empressBrooch, blockExtraJumps;
        // P02-T06 v2 运动参数；jumpSpeed/jumpHeight 在真实 Player 中为静态字段。
        public float maxRunSpeed, accRunSpeed, runAcceleration, jumpSpeedBoost;
        public bool autoJump, jumpBoost, frogLegJumpBoost, desertBoots, runningOnSand;
        public static float jumpSpeed;
        public static int jumpHeight;
        // P03-T04 Buff 观测只读字段（仅追加；默认值与真实 Player 一致，不改变既有成员语义）。
        public int[] buffTime = Array.Empty<int>();
        public int statDefense;
        public float moveSpeed = 1f;
        public float endurance;
        public Terraria.DataStructures.ExtraJumpState[] extraJumps = new Terraria.DataStructures.ExtraJumpState[10];
        public Span<Terraria.DataStructures.ExtraJumpState> ExtraJumps => extraJumps;
        public ref Terraria.DataStructures.ExtraJumpState GetJumpState(Terraria.ModLoader.ExtraJump jump) =>
            ref extraJumps[jump.Type];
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
        public static int maxTilesX = 100, maxTilesY = 100;
        public static Tilemap tile = new();
        public static bool[] tileSolid = new bool[1000], tileSolidTop = new bool[1000], tileFrameImportant = new bool[1000];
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
namespace Terraria
{
    public record struct Box(int X, int Y, int Width, int Height);
    public class Projectile
    {
        public bool active, hostile, friendly;
        public int owner, type, aiStyle, whoAmI, identity, extraUpdates, width, height;
        public float[] ai = new float[3];
        public Vector velocity, Center, position;
        public object ModProjectile;
        public ModLoader.GlobalProjectile[] Globals = Array.Empty<ModLoader.GlobalProjectile>();
        public Action OnReadHitbox;
        public Box Hitbox { get { OnReadHitbox?.Invoke(); return new((int)position.X, (int)position.Y, width, height); } }
    }
}
namespace Terraria.ID
{
    public static class ProjAIStyleID { public const int Arrow = 1, Hook = 7; }
    public static class ProjectileID
    {
        public const int Hook = 13, IceSpike = 174, SpikedSlimeSpike = 605;
        public static class Sets { public static bool[] IsAWhip = new bool[1024]; }
    }
    public static class ItemID { public const int GrapplingHook = 84, IceBlade = 724, Musket = 96, TheUndertaker = 800, MusketBall = 97; }
    public static class AmmoID { public const int Bullet = 97; }
    public static class ItemUseStyleID { public const int Shoot = 5; }
}
namespace Terraria.DataStructures
{
    public interface IEntitySource { }

    // 仅模拟与 P02-T06 读取相关的公开成员形状；Enabled/Available 为只读语义，修改走 Enable/Start 等方法。
    public struct ExtraJumpState
    {
        private bool enabled, available, active, disabled;
        public bool Enabled => enabled && !disabled;
        public bool Available { get => Enabled && available; set => available = value; }
        public bool Active => Enabled && active;
        public void Enable() => enabled = true;
        public void Disable() => disabled = true;
        public void ResetEnabled() { enabled = false; disabled = false; }
        public void Start() { available = false; active = true; }
        public void Stop() => active = false;
    }
}
namespace Terraria.GameInput { public static class PlayerInput { public static bool WritingText; } }
namespace Terraria.ID { public static class NetmodeID { public const int SinglePlayer = 0; } }
namespace Terraria.ModLoader
{
    public class GlobalProjectile
    {
        public virtual bool PreAI(Projectile p) => true;
        public virtual void AI(Projectile p) { }
        public virtual void PostAI(Projectile p) { }
        public virtual bool? Colliding(Projectile p, Box mine, Box target) => null;
        public virtual void ModifyDamageHitbox(Projectile p, ref Box box) { }
        public virtual bool ShouldUpdatePosition(Projectile p) => true;
    }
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
    // 与真实 ExtraJump 静态注册项同名，Type 对应 Player.extraJumps 下标。
    public class ExtraJump
    {
        public int Type { get; set; }
        public static ExtraJump Flipper { get; set; } = new() { Type = 0 };
        public static ExtraJump BasiliskMount { get; set; } = new() { Type = 1 };
        public static ExtraJump GoatMount { get; set; } = new() { Type = 2 };
        public static ExtraJump SantankMount { get; set; } = new() { Type = 3 };
        public static ExtraJump UnicornMount { get; set; } = new() { Type = 4 };
        public static ExtraJump SandstormInABottle { get; set; } = new() { Type = 5 };
        public static ExtraJump BlizzardInABottle { get; set; } = new() { Type = 6 };
        public static ExtraJump FartInAJar { get; set; } = new() { Type = 7 };
        public static ExtraJump TsunamiInABottle { get; set; } = new() { Type = 8 };
        public static ExtraJump CloudInABottle { get; set; } = new() { Type = 9 };
    }
}

namespace Terraria
{
    public struct Tile
    {
        public ushort TileType, WallType;
        public short TileFrameX, TileFrameY;
        public bool HasTile, IsActuated, IsHalfBlock;
        public bool HasUnactuatedTile => HasTile && !IsActuated;
        public int Slope, LiquidType;
        public byte LiquidAmount;
    }
    public class Tilemap
    {
        public int Width => Cells.GetLength(0);
        public int Height => Cells.GetLength(1);
        public Tile[,] Cells = new Tile[100,100];
        public (int,int)? ThrowAt;
        public Tile this[int x,int y] { get { if (ThrowAt == (x,y)) throw new InvalidOperationException(); return Cells[x,y]; } }
    }
}
namespace Terraria.ID
{
    public static class TileID
    {
        public const ushort Dirt=0, Stone=1, GrayBrick=38, Plants=3, Torches=4, ClosedDoor=10, OpenDoor=11, Platforms=19, Count=693;
        public static class Sets { public static bool[] Platforms = new bool[1000]; }
    }
}

namespace Terraria.ID
{
    // P03-T04 §4.6：Buff 分类使用的原版 BuffID 命名常量（数值同 Terraria 1.4.4；仅追加）。
    public static class BuffID
    {
        public const int ObsidianSkin = 1, Regeneration = 2, Swiftness = 3, Ironskin = 5, MagicPower = 7,
            Featherfall = 8, Archery = 16, Honey = 48, Campfire = 87, HeartLamp = 89, Mining = 104,
            Summoning = 110, Lifeforce = 113, Endurance = 114, Rage = 115, Wrath = 116, Warmth = 124,
            Bewitched = 150, Sharpened = 159, SugarRush = 192;
    }
}
