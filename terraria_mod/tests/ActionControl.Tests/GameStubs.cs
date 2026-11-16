using TerrariaRLBridge.Players;
namespace Terraria {
 public class Player { public int whoAmI, talkNPC=-1; public bool active=true, dead, ghost, controlLeft, controlRight, controlJump; }
 public static class Main { public static int netMode, myPlayer; public static bool hasFocus=true, gameMenu, gamePaused, ingameOptionsWindow, inFancyUI, mapFullscreen, playerInventory, drawingPlayerChat, editSign, editChest, blockInput; public static object CurrentInputTextTakerOverride; public static void NewText(string s) {} }
}
namespace Terraria.ID { public static class NetmodeID { public const int SinglePlayer=0; } }
namespace Terraria.GameInput { public class TriggersSet {} public static class PlayerInput { public static bool WritingText; } }
namespace Terraria.ModLoader {
 public class ModPlayer { public Terraria.Player Player = new(); public virtual void OnEnterWorld() {} public virtual void UpdateDead() {} public virtual void UpdateAutopause() {} public virtual void ProcessTriggers(Terraria.GameInput.TriggersSet t) {} public virtual void SetControls() {} }
 public static class ModContent { public static T GetInstance<T>() where T:new() => Holder<T>.Value; private static class Holder<T> where T:new() { public static T Value=new(); } }
}
namespace TerrariaRLBridge.Transport { public class BridgeSystem { public RemoteActions Actions {get;} = new(); } }
namespace TerrariaRLBridge { public class Key { public bool JustPressed; } public static class TerrariaRLBridge { public static Key StopAutoMove=new(), AutoLeft=new(), AutoRight=new(); } }
