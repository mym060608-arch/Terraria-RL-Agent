using Terraria;
using TerrariaRLBridge.Transport;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.ModLoader;

namespace TerrariaRLBridge.Players
{
	public class RLControlPlayer : ModPlayer
	{
        public static System.Func<bool> BackgroundPermission = () => false;
		private enum MoveMode { None, Left, Right }

		private MoveMode mode;
		private bool receivedGameplayInput;
        private bool remoteWritten;
        public bool CombatActive { get; private set; }
        public int AimOffset { get; private set; }
        private RemoteActions Remote => ModContent.GetInstance<BridgeSystem>().Actions;
        public bool AutoActive => mode != MoveMode.None;
        public bool CanRemoteControl() => CanControl() && !AutoActive;
        public bool CanArenaUpdate() => CanControl(allowDead: true) && !AutoActive;
        public void ReleaseRemote()
        {
            if (!remoteWritten) return;
            Player.controlLeft = Player.controlRight = Player.controlJump = false;
            if (CombatActive) Player.controlUseItem = false;
            CombatActive = false;
            remoteWritten = false;
        }

		private bool CanControl(bool allowDead = false) =>
			Main.netMode == NetmodeID.SinglePlayer && Player.whoAmI == Main.myPlayer &&
			Player.active && (allowDead || !Player.dead) && !Player.ghost && (Main.hasFocus || (!AutoActive && BackgroundPermission())) &&
			!Main.gameMenu && !Main.gamePaused && !Main.ingameOptionsWindow &&
			!Main.inFancyUI && !Main.mapFullscreen && !Main.playerInventory &&
			!Main.drawingPlayerChat && !Main.editSign && !Main.editChest &&
			!Main.blockInput && !PlayerInput.WritingText && Main.CurrentInputTextTakerOverride == null &&
			Player.talkNPC < 0;

		private void CancelControl()
		{
			mode = MoveMode.None;
            ReleaseRemote();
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
            { Remote.Disable("emergency_stop"); ReleaseRemote(); next = MoveMode.None; }
			else if (!Remote.Enabled && TerrariaRLBridge.AutoLeft.JustPressed)
				next = MoveMode.Left;
			else if (!Remote.Enabled && TerrariaRLBridge.AutoRight.JustPressed)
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
			if (Player.whoAmI != Main.myPlayer) return;
            Remote.Safety(CanRemoteControl());
            if (Remote.Tick(out _, out _, (x, jump) =>
            {
                Player.controlLeft = x < 0; Player.controlRight = x > 0; Player.controlJump = jump;
            }))
            {
                remoteWritten = true;
                CombatActive = Remote.CombatTick(out bool fire, out int aim, out bool dash, out int tick);
                if (CombatActive) {
                    AimOffset = aim;
                    // 原生 Update 在 SetControls 后用 delayUseItem 清除射击，UI 悬停又每帧置位。
                    // 已通过安全检查的远程动作不依赖鼠标松开；保留 mouseInterface 保护手动 UI 操作。
                    Player.delayUseItem = false;
                    Player.controlUseItem = fire;
                    // 双击由原生方向输入序列触发，不改坐标、速度或冲刺冷却。
                    if (dash && (tick == 1 || tick == 3)) Player.controlLeft = Player.controlRight = false;
                }
                receivedGameplayInput = false; return;
            }
            ReleaseRemote();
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
