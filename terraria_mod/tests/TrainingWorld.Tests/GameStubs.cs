// 只模拟 API 存储与调用，不运行游戏；不证明原生世界生成、帧或保存兼容性。
namespace Terraria {
 public class Player { public string name="RLTraining"; public int difficulty; }
 public static class Sign { public static void KillSign(int x,int y) {} }
 public class Projectile { public int type,owner; public bool active=true; }
 public static class Main {
  public static Terraria.IO.WorldFileData ActiveWorldFileData = new();
  public static int maxTilesX, maxTilesY, spawnTileX, spawnTileY, dungeonX, dungeonY;
  public static int netMode,myPlayer; public static Player LocalPlayer=new(); public static bool dayTime; public static double time; public static bool raining, gameMenu; public static double rainTime; public static float maxRaining;
  public static double worldSurface, rockLayer;
  public static Tilemap tile = new();
  public static void AnglerQuestSwap() { }
 }
 public class Tile {
  public bool HasTile, IsHalfBlock;
  public ushort TileType, WallType;
  public byte LiquidAmount;
  public Terraria.ID.SlopeType Slope;
  public void ClearEverything() { HasTile = IsHalfBlock = false; TileType = WallType = 0; LiquidAmount = 0; Slope = 0; }
  public void ClearTile() { HasTile=false; TileType=0; }
 }
 public class Tilemap {
  // 稀疏模型：地面按 X 存储，上下空域按 Y 共用；不模拟原生 Tilemap 内存/序列化。
  private Tile[] row;
  private readonly Dictionary<int, Tile[]> ground = new();
  public void Reset() { row = Enumerable.Range(0, Main.maxTilesY).Select(_ => new Tile()).ToArray(); ground.Clear(); }
  public Tile this[int x, int y] {
   get {
    if (y >= Main.maxTilesY / 3 && y < Main.maxTilesY / 3 + 32) {
     if (!ground.TryGetValue(x, out var strip)) ground[x] = strip = Enumerable.Range(0,32).Select(_ => new Tile()).ToArray();
     return strip[y-Main.maxTilesY/3];
    }
    return row[y];
   }
  }
 }
 public static class WorldGen {
  public static bool noTileActions, gen, generatingWorld;
  public static IReadOnlyDictionary<string, Terraria.WorldBuilding.GenPass> VanillaGenPasses {get;set;}
  public static bool FailFrame;
  public static void TileFrame(int x,int y,bool reset,bool noBreak) { if (FailFrame) throw new InvalidOperationException("frame_failure"); }
 }
}
namespace Terraria.ID {
 public static class TileID { public const ushort GrayBrick=38,Tombstones=85; }
 public static class NetmodeID { public const int SinglePlayer=0; }
 public static class ProjectileID { public const int Tombstone=43,GraveMarker=201,CrossGraveMarker=202,Headstone=203,Gravestone=204,Obelisk=205,RichGravestone1=527,RichGravestone2=528,RichGravestone3=529,RichGravestone4=530,RichGravestone5=531; }
 public static class WallID { public const ushort None=0; }
 public enum SlopeType { Solid=0 }
}
namespace Terraria.IO { public class WorldFileData { public string SeedText; } public class GameConfiguration { } }
namespace Terraria.ModLoader.IO {
 public class TagCompound : Dictionary<string,object> {
  public bool GetBool(string key) => TryGetValue(key,out var v) && (bool)v;
  public int GetInt(string key) => TryGetValue(key,out var v) ? (int)v : 0;
 }
}
namespace Terraria.ModLoader {
 public class Logger { public void Info(string s) {} public void Error(string s) {} }
 public class Mod { public Logger Logger = new(); }
 public class ModSystem {
  public Mod Mod = new();
  public virtual void ClearWorld() {} public virtual void OnWorldUnload() {} public virtual void PreWorldGen() {}
  public virtual void PreUpdateTime() {} public virtual void PostUpdateTime() {} public virtual void Unload() {}
  public virtual void PreUpdateWorld() {} public virtual void PostUpdateWorld() {}
  public virtual void ModifyWorldGenTasks(List<Terraria.WorldBuilding.GenPass> tasks, ref double weight) {}
  public virtual void PostWorldGen() {} public virtual void SaveWorldData(IO.TagCompound tag) {} public virtual void LoadWorldData(IO.TagCompound tag) {}
 }
 public class GlobalNPC { public virtual void EditSpawnRate(Terraria.Player p,ref int rate,ref int max) {} }
 public class GlobalProjectile { public virtual void OnSpawn(Terraria.Projectile p,Terraria.DataStructures.IEntitySource source) {} }
 public static class ModContent {
  public static T GetInstance<T>() where T:new() => Store<T>.Instance;
  private static class Store<T> where T:new() { public static T Instance=new(); }
 }
}
namespace Terraria.DataStructures { public interface IEntitySource {} }
namespace TerrariaRLBridge.Training { public class BossArenaSystem { public bool Active; } }
namespace Terraria.WorldBuilding {
 public abstract class GenPass(string name, double weight) {
  public string Name=name; public double Weight=weight; public bool Enabled {get;private set;}=true;
  public void Disable()=>Enabled=false; public void Reset()=>Enabled=true;
  public void Apply() { if(Enabled) ApplyPass(new(),new()); }
  protected abstract void ApplyPass(GenerationProgress progress, Terraria.IO.GameConfiguration config);
 }
 public class GenerationProgress { public string Message; public void Set(double v) {} }
 public static class GenVars {
  public static double worldSurface,worldSurfaceLow,worldSurfaceHigh,rockLayer,rockLayerLow,rockLayerHigh;
  public static int waterLine,lavaLine;
 }
}
