using System;
using Terraria;
using Terraria.ID;

namespace TerrariaRLBridge.Observation;

public sealed class TerrainObservationSource : ITerrainSource
{
	public int Width => Main.maxTilesX;
	public int Height => Main.maxTilesY;
	public TerrainObservationResult Capture()
	{
		try
		{
			if (Main.gameMenu || Main.tile.Width < Width || Main.tile.Height < Height || Width <= 0 || Height <= 0)
				return TerrainObservationResult.Invalid("terrain_world_unloaded");
			if (Main.myPlayer < 0 || Main.myPlayer >= Main.player.Length || Main.player[Main.myPlayer] is not Player p || !p.active)
				return TerrainObservationResult.Invalid("terrain_player_missing");
			return TerrainObservationMapper.Capture(true, p.Center.X, p.Center.Y, p.Bottom.Y, this);
		}
		catch (Exception ex) { return TerrainObservationResult.Invalid("terrain_read_failed:" + ex.GetType().Name); }
	}
	public TerrainCell Read(int x, int y)
	{
		// Tile 是引用底层数据的值类型；只读属性，不调用任何 setter/世界碰撞更新。
		Tile tile = Main.tile[x, y];
		bool known = true, solid = false, platform = false;
		string failure = "";
		if (tile.HasUnactuatedTile)
		{
			int type = tile.TileType;
			known = type < TileID.Count && (int)tile.Slope <= 4;
			if (!known) failure = type >= TileID.Count ? "unsupported_tile_type" : "invalid_slope";
			if (known && (type == TileID.Platforms || type == TileID.ClosedDoor || type == TileID.OpenDoor))
			{
				known = tile.TileFrameX >= 0 && tile.TileFrameY >= 0 && tile.TileFrameX % 18 == 0 && tile.TileFrameY % 18 == 0;
				if (!known) failure = "invalid_frame";
			}
			if (known)
			{
				// 仅绑定已核验的原版平台/门、无特殊帧的实心砖与少数装饰。
				// solidTop 家具和未知帧不能因 flags=false 而当作空气。
				if (type == TileID.Platforms && TileID.Sets.Platforms[type]) platform = true;
				else if (type == TileID.ClosedDoor) solid = Main.tileSolid[type] && !Main.tileSolidTop[type];
				else if (type == TileID.OpenDoor || type == TileID.Plants || type == TileID.Torches)
				{
					known = !Main.tileSolid[type] && !Main.tileSolidTop[type];
					if (!known) failure = "unexpected_collision_flags";
				}
				else if (!Main.tileFrameImportant[type] && Main.tileSolid[type] && !Main.tileSolidTop[type]) solid = true;
				else { known = false; failure = "unsupported_tile"; }
				if (type == TileID.ClosedDoor && !solid) { known = false; failure = "unexpected_collision_flags"; }
			}
		}
		int liquidType = tile.LiquidType, amount = tile.LiquidAmount;
		TerrainRawTile? raw = null;
		// 附加诊断读取独立保护，不能因诊断属性失败改变原分类结果。
		try { raw = new(tile.TileType, tile.HasTile, tile.IsActuated, tile.TileFrameX, tile.TileFrameY,
			(int)tile.Slope, liquidType, amount); }
		catch (Exception) { /* 原始诊断不可用；不重读世界、不改变字段。 */ }
		return new(known, solid, platform, liquidType, amount, failure, raw);
	}
}
