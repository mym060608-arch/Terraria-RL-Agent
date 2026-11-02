using Terraria;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.ModLoader;

namespace TerrariaRLBridge.Players
{
	public class RLControlPlayer : ModPlayer
	{
		private enum MoveMode { None, Left, Right }

		private MoveMode mode;
		private bool receivedGameplayInput;

		private bool CanControl() =>
			Main.netMode == NetmodeID.SinglePlayer && Player.whoAmI == Main.myPlayer &&
			Player.active && !Player.dead && !Player.ghost && Main.hasFocus &&
			!Main.gameMenu && !Main.gamePaused && !Main.ingameOptionsWindow &&
			!Main.inFancyUI && !Main.mapFullscreen && !Main.playerInventory &&
			!Main.drawingPlayerChat && !Main.editSign && !Main.editChest &&
			!Main.blockInput && !PlayerInput.WritingText && Main.CurrentInputTextTakerOverride == null &&
			Player.talkNPC < 0;

		private void CancelControl()
		{
			mode = MoveMode.None;
			receivedGameplayInput = false;
		}

		public override void OnEnterWorld() => CancelControl();
		public override void UpdateDead() => CancelControl();
		public override void UpdateAutopause() => CancelControl();

		public override void ProcessTriggers(TriggersSet triggersSet)
		{
			if (!CanControl())
			{
				CancelControl();
				return;
			}

			receivedGameplayInput = true;
			// 同时按键时优先停止，重复选择当前方向不刷屏。
			MoveMode next = mode;
			if (TerrariaRLBridge.StopAutoMove.JustPressed)
				next = MoveMode.None;
			else if (TerrariaRLBridge.AutoLeft.JustPressed)
				next = MoveMode.Left;
			else if (TerrariaRLBridge.AutoRight.JustPressed)
				next = MoveMode.Right;

			if (mode == next)
				return;

			mode = next;
			Main.NewText(mode switch
			{
				MoveMode.Left => "[RLBridge] 自动向左",
				MoveMode.Right => "[RLBridge] 自动向右",
				_ => "[RLBridge] 已恢复手动控制"
			});
		}

		public override void SetControls()
		{
			// 文本输入可跳过 ProcessTriggers 直接进入此处，每次只使用一次正常输入信号。
			if (!receivedGameplayInput || !CanControl())
			{
				CancelControl();
				return;
			}

			receivedGameplayInput = false;
			if (mode == MoveMode.None)
				return;

			Player.controlLeft = mode == MoveMode.Left;
			Player.controlRight = mode == MoveMode.Right;
		}
	}
}
