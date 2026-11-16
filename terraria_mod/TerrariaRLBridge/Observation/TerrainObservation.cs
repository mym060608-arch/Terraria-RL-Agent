using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;

namespace TerrariaRLBridge.Observation;

// P03-T04：逐格读取状态。Known 表示几何与液体字段均可信；Unknown 表示越界/几何未核验；
// Error 表示读取异常，或几何可信但液体字段非法。V1 的 Valid/字段数组/未知列表语义保持不变。
public enum TerrainCellStatus : byte { Known = 0, Unknown = 1, Error = 2 }

// 数组仅属本次采样，绝不持有 Tile 或回写世界；未作模型拼接/归一化。
public sealed class TerrainObservationFields
{
	public bool[,] terrain_solid { get; } = new bool[17, 17];
	public bool[,] terrain_platform { get; } = new bool[17, 17];
	public float[,,] terrain_liquid { get; } = new float[4, 17, 17];
	public bool[,] terrain_known { get; } = new bool[17, 17];
	public float[] terrain_center_offset { get; } = new float[2];
	public float[] terrain_support_drop { get; } = new float[17];
	public bool[] terrain_support_found { get; } = new bool[17];
	public bool[] terrain_support_known { get; } = new bool[17];
}

// 原始数据只供诊断，不进入八字段；可空表示越界/读取失败，不能伪造零值。
public readonly record struct TerrainRawTile(int TileType, bool HasTile, bool IsActuated,
	int TileFrameX, int TileFrameY, int Slope, int LiquidType, int LiquidAmount);
public readonly record struct TerrainCell(bool GeometryKnown, bool Solid, bool Platform, int LiquidType, int LiquidAmount,
	string GeometryFailure = "", TerrainRawTile? Raw = null);
public readonly record struct TerrainUnknownCell(int Row, int Column, int X, int Y, string Reason, TerrainRawTile? Raw);
public interface ITerrainSource
{
	int Width { get; }
	int Height { get; }
	TerrainCell Read(int x, int y);
}

public sealed record TerrainObservationResult(TerrainObservationFields Fields, bool Valid,
	string InvalidReason, int CenterTileX, int CenterTileY)
{
	public IReadOnlyList<TerrainUnknownCell> UnknownCells { get; init; } = Array.Empty<TerrainUnknownCell>();
	// 17x17 恒非 null；整组无效（未读取世界）时全部为 Unknown，绝不冒充已知空气。
	public TerrainCellStatus[,] CellStatus { get; init; } = UnknownCellStatus();
	internal static TerrainCellStatus[,] UnknownCellStatus()
	{
		var grid = new TerrainCellStatus[17, 17];
		for (int r = 0; r < 17; r++) for (int c = 0; c < 17; c++) grid[r, c] = TerrainCellStatus.Unknown;
		return grid;
	}
	// 仅在现有节流入口格式化。最多一条汇总和四条代表格，分页轮换类型与格子。
	public IEnumerable<string> DescribeUnknowns(ulong sequence)
	{
		if (UnknownCells.Count == 0) yield break;
		var groups = UnknownCells.GroupBy(c => (c.Reason, Type: c.Raw?.TileType))
			.OrderBy(g => g.Key.Reason, StringComparer.Ordinal).ThenBy(g => g.Key.Type).ToArray();
		int outside = UnknownCells.Count(c => c.Reason == "out_of_bounds");
		yield return $"unknown_total={UnknownCells.Count} out_of_bounds={outside} internal_unknown={UnknownCells.Count - outside} reason_type_groups={groups.Length} shown_groups={Math.Min(4, groups.Length)}";
		ulong page = sequence / 60;
		int start = (int)((page * 4) % (ulong)groups.Length);
		for (int i = 0; i < Math.Min(4, groups.Length); i++)
		{
			var group = groups[(start + i) % groups.Length].ToArray();
			var c = group[(int)((page / (ulong)groups.Length) % (ulong)group.Length)];
			string raw = c.Raw is TerrainRawTile t
				? $"TileType={t.TileType} HasTile={t.HasTile} IsActuated={t.IsActuated} TileFrameX={t.TileFrameX} TileFrameY={t.TileFrameY} Slope={t.Slope} LiquidType={t.LiquidType} LiquidAmount={t.LiquidAmount}"
				: "TileType=unavailable HasTile=unavailable IsActuated=unavailable TileFrameX=unavailable TileFrameY=unavailable Slope=unavailable LiquidType=unavailable LiquidAmount=unavailable";
			yield return $"reason={c.Reason} group_count={group.Length} cell=[{c.Row},{c.Column}] tile=({c.X},{c.Y}) {raw}";
		}
	}
	public static TerrainObservationResult Invalid(string reason) => new(new(), false, reason, 0, 0);
	// 指定格子的简短诊断，既可日志使用，也可供后续调试调用；不重新读取世界。
	public string DescribeCell(int row, int column)
	{
		if (row < 0 || row >= 17 || column < 0 || column >= 17) return "outside_window";
		var f = Fields;
		return string.Create(CultureInfo.InvariantCulture,
			$"cell=[{row},{column}] tile=({CenterTileX + column - 8},{CenterTileY + row - 6}) known={f.terrain_known[row,column]} solid={f.terrain_solid[row,column]} platform={f.terrain_platform[row,column]} liquid=({f.terrain_liquid[0,row,column]:R},{f.terrain_liquid[1,row,column]:R},{f.terrain_liquid[2,row,column]:R},{f.terrain_liquid[3,row,column]:R})");
	}
	public string Summary()
	{
		int solid = 0, platform = 0, known = 0;
		int[] liquids = new int[4];
		for (int r = 0; r < 17; r++) for (int c = 0; c < 17; c++)
		{
			if (Fields.terrain_solid[r,c]) solid++;
			if (Fields.terrain_platform[r,c]) platform++;
			if (Fields.terrain_known[r,c]) known++;
			for (int k = 0; k < 4; k++) if (Fields.terrain_liquid[k,r,c] > 0) liquids[k]++;
		}
		return $"solid={solid} platform={platform} known={known} liquid_cells_water_lava_honey_shimmer={string.Join(",", liquids)}";
	}
}

public static class TerrainObservationMapper
{
	public static TerrainObservationResult Capture(bool present, float centerX, float centerY, float bottomY, ITerrainSource source)
	{
		if (!present) return TerrainObservationResult.Invalid("terrain_player_missing");
		if (!float.IsFinite(centerX) || !float.IsFinite(centerY) || !float.IsFinite(bottomY) ||
			centerX < 0 || centerY < 0 || bottomY < centerY)
			return TerrainObservationResult.Invalid("terrain_coordinates_invalid");
		try
		{
			int width = source.Width, height = source.Height;
			if (width <= 0 || height <= 0) return TerrainObservationResult.Invalid("terrain_world_unloaded");
			if (centerX >= (double)width * 16 || centerY >= (double)height * 16)
				return TerrainObservationResult.Invalid("terrain_coordinates_invalid");
			int tx = (int)Math.Floor(centerX / 16d), ty = (int)Math.Floor(centerY / 16d);
			double startRow = Math.Floor(bottomY / 16d) - (ty - 6);
			if (startRow < 0 || startRow >= 17) return TerrainObservationResult.Invalid("terrain_feet_outside_window");
			int start = (int)startRow;
			var f = new TerrainObservationFields();
			f.terrain_center_offset[0] = centerX - (tx * 16f + 8);
			f.terrain_center_offset[1] = centerY - (ty * 16f + 8);
			string reason = "";
			var unknown = new List<TerrainUnknownCell>();
			// V2 逐格状态与 V1 字段同一次读取产出；越界格保持 Unknown。
			var cellStatus = TerrainObservationResult.UnknownCellStatus();
			for (int r = 0; r < 17; r++) for (int c = 0; c < 17; c++)
			{
				int x = tx + c - 8, y = ty + r - 6;
				if (x < 0 || y < 0 || x >= width || y >= height)
				{
					unknown.Add(new(r, c, x, y, "out_of_bounds", null));
					continue;
				}
				try
				{
					var cell = source.Read(x, y);
					if (!cell.GeometryKnown || cell.LiquidAmount < 0 || cell.LiquidAmount > 255 ||
						(cell.LiquidAmount > 0 && (cell.LiquidType < 0 || cell.LiquidType > 3)))
					{
						// 几何未核验 -> Unknown；几何可信但液体字段非法 -> Error（§4.5）。
						cellStatus[r, c] = cell.GeometryKnown ? TerrainCellStatus.Error : TerrainCellStatus.Unknown;
						if (reason == "") reason = "terrain_cell_unknown";
						string failure = cell.GeometryKnown ? "" :
							(string.IsNullOrEmpty(cell.GeometryFailure) ? "unsupported_geometry" : cell.GeometryFailure);
						string liquidFailure = cell.LiquidAmount < 0 || cell.LiquidAmount > 255 ? "invalid_liquid_amount" :
							cell.LiquidAmount > 0 && (cell.LiquidType < 0 || cell.LiquidType > 3) ? "invalid_liquid_type" : "";
						if (liquidFailure != "") failure = failure == "" ? liquidFailure : failure + "+" + liquidFailure;
						unknown.Add(new(r, c, x, y, failure, cell.Raw));
						continue;
					}
					cellStatus[r, c] = TerrainCellStatus.Known;
					f.terrain_known[r,c] = true;
					f.terrain_platform[r,c] = cell.Platform;
					f.terrain_solid[r,c] = cell.Solid && !cell.Platform;
					if (cell.LiquidAmount > 0) f.terrain_liquid[cell.LiquidType,r,c] = cell.LiquidAmount / 255f;
				}
				catch (Exception ex)
				{
					cellStatus[r, c] = TerrainCellStatus.Error;
					if (reason == "") reason = "terrain_cell_read_failed:" + ex.GetType().Name;
					unknown.Add(new(r, c, x, y, "read_exception:" + ex.GetType().Name, null));
				}
			}
			for (int c = 0; c < 17; c++)
			{
				for (int r = start; r < 17; r++)
				{
					if (!f.terrain_known[r,c]) break;
					if (f.terrain_solid[r,c] || f.terrain_platform[r,c])
					{
						f.terrain_support_known[c] = f.terrain_support_found[c] = true;
						f.terrain_support_drop[c] = Math.Max(0, (ty + r - 6) * 16f - bottomY);
						break;
					}
					if (r == 16) { f.terrain_support_known[c] = true; f.terrain_support_drop[c] = 272; }
				}
			}
			return new(f, reason == "", reason, tx, ty) { UnknownCells = unknown.AsReadOnly(), CellStatus = cellStatus };
		}
		catch (Exception ex) { return TerrainObservationResult.Invalid("terrain_read_failed:" + ex.GetType().Name); }
	}
}
