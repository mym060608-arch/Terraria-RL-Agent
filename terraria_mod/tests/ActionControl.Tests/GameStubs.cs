using TerrariaRLBridge.Players;
namespace Terraria {
 public class NPC { public int whoAmI; public bool active=true, friendly, townNPC; public object Globals=new(); }
 public class Player {
  public int whoAmI, talkNPC=-1; public bool active=true, dead, ghost, controlLeft, controlRight, controlJump, controlUseItem;
  public int ConsumedLifeCrystals, ConsumedLifeFruit, ConsumedManaCrystals;
  public bool mouseInterface, delayUseItem;
  // 本机 tML Player.Update：SetControls 后执行输入防连点门，再由 UI 悬停设置下一帧门锁。
  // 仅模拟这段原生输入逻辑，不模拟弹药、射弹或战斗物理。
  public void ApplyNativeItemInputGate() {
   if (delayUseItem) {
    if (!controlUseItem) delayUseItem = false;
    controlUseItem = false;
   }
   if (mouseInterface) delayUseItem = true;
  }
  public int statLife, statLifeMax, statLifeMax2, statMana, statManaMax, statManaMax2, selectedItem;
  public Item[] inventory = Items(59), armor = Items(20), dye = Items(10), miscEquips = Items(5), miscDyes = Items(5);
  private static Item[] Items(int count) => System.Linq.Enumerable.Range(0, count).Select(_ => new Item()).ToArray();
 }
 public class Item {
  public int type, stack, prefix;
  public void TurnToAir() { type = stack = 0; }
  public void SetDefaults(int id) { type = id; stack = 1; }
 }
 public static class Main { public static int netMode, myPlayer; public static bool hasFocus=true, gameMenu, gamePaused, ingameOptionsWindow, inFancyUI, mapFullscreen, playerInventory, drawingPlayerChat, editSign, editChest, blockInput; public static object CurrentInputTextTakerOverride; public static void NewText(string s) {} }
}
namespace Terraria.ID { public static class NetmodeID { public const int SinglePlayer=0; } }
namespace Terraria.ID { public static class ItemID {
 public const int None=0, Musket=96, MusketBall=97, TheUndertaker=800, IceBlade=724,
  GoldHelmet=92, GoldChainmail=83, GoldGreaves=79, HermesBoots=54, ShinyRedBalloon=159, FrogLeg=2423, EoCShield=3097, SandstorminaBottle=857;
} }
namespace Terraria.GameInput { public class TriggersSet {} public static class PlayerInput { public static bool WritingText; } }
namespace Terraria.ModLoader {
 public static class PlayerLoader {
  public static void ResetMaxStatsToVanilla(Terraria.Player p) {
   p.statLifeMax = 100 + 20 * p.ConsumedLifeCrystals + 5 * p.ConsumedLifeFruit;
   p.statManaMax = 20 + 20 * p.ConsumedManaCrystals;
  }
 }
 public class ModPlayer { public Terraria.Player Player = new(); public virtual void OnEnterWorld() {} public virtual void UpdateDead() {} public virtual void UpdateAutopause() {} public virtual void ProcessTriggers(Terraria.GameInput.TriggersSet t) {} public virtual void SetControls() {} }
 public static class ModContent { public static T GetInstance<T>() where T:new() => Holder<T>.Value; private static class Holder<T> where T:new() { public static T Value=new(); } }
}
namespace TerrariaRLBridge.Transport { public class BridgeSystem { public RemoteActions Actions {get;} = new(); } }
namespace TerrariaRLBridge { public class Key { public bool JustPressed; } public static class TerrariaRLBridge { public static Key StopAutoMove=new(), AutoLeft=new(), AutoRight=new(); } }
