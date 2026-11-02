using Microsoft.Xna.Framework.Input;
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
			AutoLeft = KeybindLoader.RegisterKeybind(this, "AutoLeft", Keys.NumPad1);
			AutoRight = KeybindLoader.RegisterKeybind(this, "AutoRight", Keys.NumPad2);
			StopAutoMove = KeybindLoader.RegisterKeybind(this, "StopAutoMove", Keys.NumPad3);
		}

		public override void Unload()
		{
			AutoLeft = null;
			AutoRight = null;
			StopAutoMove = null;
		}
	}
}
