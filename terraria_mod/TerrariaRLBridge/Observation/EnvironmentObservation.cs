using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace TerrariaRLBridge.Observation;

// P03-T04：逐格读取状态。Known=白名单已核验；Unknown=未知类型/不支持帧（未异常）；Error=读取异常。
// 未知/错误格不是“安全”，V1 的 Valid/字段数组/未知列表语义保持不变。
public enum EnvironmentCellStatus : byte { Known = 0, Unknown = 1, Error = 2 }

// 严格保留契约的三个字段及顺序；本批安全白名单不会生成 hazard=true。
public sealed class EnvironmentObservationFields
{
	public bool[,] environment_contact_hazard { get; } = new bool[17, 17];
	public bool[,] environment_hazard_known { get; } = new bool[17, 17];
	public float environment_breath_ratio { get; internal set; }
}

public readonly record struct EnvironmentCell(bool Known, int? TileType = null, string Reason = "");
public interface IEnvironmentSource
{
	int Width { get; }
	int Height { get; }
	EnvironmentCell Read(int x, int y);
}

public sealed record EnvironmentObservationResult(EnvironmentObservationFields Fields, bool Valid,
	string InvalidReason, int CenterTileX, int CenterTileY, float Breath, float BreathMax)
{
	public IReadOnlyList<string> UnknownCells { get; init; } = Array.Empty<string>();
	// 17x17 恒非 null；整组无效（未读取世界）时全部为 Unknown，未知格不得当成安全。
	public EnvironmentCellStatus[,] CellStatus { get; init; } = UnknownCellStatus();
	internal static EnvironmentCellStatus[,] UnknownCellStatus()
	{
		var grid = new EnvironmentCellStatus[17, 17];
		for (int r = 0; r < 17; r++) for (int c = 0; c < 17; c++) grid[r, c] = EnvironmentCellStatus.Unknown;
		return grid;
	}
	public static EnvironmentObservationResult Invalid(string reason) => new(new(), false, reason, 0, 0, 0, 0);
	public string Summary() => string.Create(CultureInfo.InvariantCulture,
		$"known={Fields.environment_hazard_known.Cast<bool>().Count(v => v)} hazard=0 breath_ratio={Fields.environment_breath_ratio:R} raw_breath={Breath:R}/{BreathMax:R}");
	public string DescribeCell(int row, int column) =>
		$"cell=[{row},{column}] tile=({CenterTileX + column - 8},{CenterTileY + row - 6}) known={Fields.environment_hazard_known[row,column]} hazard={Fields.environment_contact_hazard[row,column]}";
}

public static class EnvironmentObservationMapper
{
	public static EnvironmentObservationResult Capture(bool present, float centerX, float centerY,
		float breath, float breathMax, IEnvironmentSource source)
	{
		if (!present) return EnvironmentObservationResult.Invalid("environment_player_missing");
		if (!float.IsFinite(centerX) || !float.IsFinite(centerY) || centerX < 0 || centerY < 0)
			return EnvironmentObservationResult.Invalid("environment_coordinates_invalid");
		try
		{
			int width = source.Width, height = source.Height;
			if (width <= 0 || height <= 0) return EnvironmentObservationResult.Invalid("environment_world_unloaded");
			if (centerX >= (double)width * 16 || centerY >= (double)height * 16)
				return EnvironmentObservationResult.Invalid("environment_coordinates_invalid");
			// 与第一批地形同一世界锚点/行列方向，独立判定有效性，不依赖 terrain_known。
			int tx = (int)Math.Floor(centerX / 16d), ty = (int)Math.Floor(centerY / 16d);
			var f = new EnvironmentObservationFields();
			bool breathValid = float.IsFinite(breath) && float.IsFinite(breathMax) && breathMax > 0 && breath >= 0 && breath <= breathMax;
			string reason = breathValid ? "" : "environment_breath_invalid";
			if (breathValid) f.environment_breath_ratio = breath / breathMax;
			var unknown = new List<string>();
			// V2 逐格状态与 V1 字段同一次读取产出；越界格保持 Unknown。
			var cellStatus = EnvironmentObservationResult.UnknownCellStatus();
			for (int r = 0; r < 17; r++) for (int c = 0; c < 17; c++)
			{
				int x = tx + c - 8, y = ty + r - 6;
				if (x < 0 || y < 0 || x >= width || y >= height) continue;
				try
				{
					var cell = source.Read(x, y);
					f.environment_hazard_known[r,c] = cell.Known;
					cellStatus[r, c] = cell.Known ? EnvironmentCellStatus.Known : EnvironmentCellStatus.Unknown;
					if (cell.Known) continue;
					if (reason == "") reason = "environment_cell_unknown";
					unknown.Add($"cell=[{r},{c}] tile=({x},{y}) TileType={cell.TileType?.ToString() ?? "unavailable"} reason={cell.Reason}");
				}
				catch (Exception ex)
				{
					cellStatus[r, c] = EnvironmentCellStatus.Error;
					if (reason == "") reason = "environment_cell_read_failed:" + ex.GetType().Name;
					unknown.Add($"cell=[{r},{c}] tile=({x},{y}) reason=read_exception:{ex.GetType().Name}");
				}
			}
			return new(f, reason == "", reason, tx, ty, breath, breathMax) { UnknownCells = unknown.AsReadOnly(), CellStatus = cellStatus };
		}
		catch (Exception ex) { return EnvironmentObservationResult.Invalid("environment_read_failed:" + ex.GetType().Name); }
	}
}
