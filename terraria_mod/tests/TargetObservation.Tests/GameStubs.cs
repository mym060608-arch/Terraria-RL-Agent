// 仅用于执行正式适配器/生命周期的合成测试；不代表 Terraria 引擎行为。
namespace Terraria
{
    public record struct Vector(float X, float Y);
    public class Player
    {
        public bool active = true, dead, controlLeft, controlRight;
        public int statLife = 100, statLifeMax2 = 100, direction = 1;
        public float gravDir = 1;
        public Vector Center, velocity;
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
        public static bool dedServ, gameMenu, gamePaused;
        public static int netMode, myPlayer, maxNPCs;
        public static uint GameUpdateCount;
        public static Player[] player = { new() };
        public static NPC[] npc = Array.Empty<NPC>();
    }
}
namespace Terraria.DataStructures { public interface IEntitySource { } }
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
    public class Mod { public Logger Logger { get; } = new(); }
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
