using System;
using Terraria;
using Terraria.ID;

namespace TerrariaRLBridge.Observation;

// 仅适用于已核验原版固定训练场；不调用碰撞/伤害逻辑，也不根据玩家免疫判断安全。
public sealed class EnvironmentObservationSource : IEnvironmentSource
{
	public int Width => Main.maxTilesX;
	public int Height => Main.maxTilesY;
	public EnvironmentObservationResult Capture()
	{
		try
		{
			if (Main.gameMenu || Width <= 0 || Height <= 0 || Main.tile.Width < Width || Main.tile.Height < Height)
				return EnvironmentObservationResult.Invalid("environment_world_unloaded");
			if (Main.myPlayer < 0 || Main.myPlayer >= Main.player.Length || Main.player[Main.myPlayer] is not Player p || !p.active)
				return EnvironmentObservationResult.Invalid("environment_player_missing");
			return EnvironmentObservationMapper.Capture(true, p.Center.X, p.Center.Y, p.breath, p.breathMax, this);
		}
		catch (Exception ex) { return EnvironmentObservationResult.Invalid("environment_read_failed:" + ex.GetType().Name); }
	}
	public EnvironmentCell Read(int x, int y)
	{
		Tile tile = Main.tile[x, y];
		if (!tile.HasTile) return new(true);
		int type = tile.TileType;
		// 未核验类型即使虚化也保持未知，不能借虚化把模组/危险块冒充空气。
		if (type != TileID.Dirt && type != TileID.Stone && type != TileID.GrayBrick && type != TileID.Platforms)
			return new(false, type, "unsupported_tile_type");
		if ((int)tile.Slope > 4) return new(false, type, "invalid_slope");
		// 仅普通木平台样式（frameY=0），沿用第一批的18像素帧对齐保护。
		if (type == TileID.Platforms && (tile.TileFrameY != 0 || tile.TileFrameX < 0 || tile.TileFrameX % 18 != 0))
			return new(false, type, "unsupported_platform_frame");
		return new(true, type);
	}
}
