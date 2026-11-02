using Terraria.ModLoader;

namespace TerrariaRLBridge
{
	public class TerrariaRLBridge : Mod
	{
		internal static ModKeybind AutoLeft { get; private set; }
		internal static ModKeybind AutoRight { get; private set; }
		internal static ModKeybind StopAutoMove { get; private set; }

		public override void Load()
		{
			AutoLeft = KeybindLoader.RegisterKeybind(this, "AutoLeft", "F6");
			AutoRight = KeybindLoader.RegisterKeybind(this, "AutoRight", "F7");
			StopAutoMove = KeybindLoader.RegisterKeybind(this, "StopAutoMove", "F8");
		}

		public override void Unload()
		{
			AutoLeft = null;
			AutoRight = null;
			StopAutoMove = null;
		}
	}
}
