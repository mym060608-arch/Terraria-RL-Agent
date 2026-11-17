using System;

namespace TerrariaRLBridge.Training;

// 所有坐标均由世界尺寸决定；存档时保存并在载入时核对，绝不由世界名推断。
public sealed record TrainingWorldLayout(int Width, int Height, int GroundY, int SpawnX, int BossX)
{
    public const string Seed = "rltraining-arena-v1";
    public const int Version = 1, GroundThickness = 32, BossOffsetPixels = 608;
    public static bool Matches(string seed) => string.Equals(seed?.Trim(), Seed, StringComparison.OrdinalIgnoreCase);
    public static TrainingWorldLayout Create(int width, int height)
    {
        if ((width, height) is not ((4200, 1200) or (6400, 1800) or (8400, 2400)))
            throw new InvalidOperationException("unsupported_world_dimensions");
        return new(width, height, height / 3, width / 2, width / 2 + BossOffsetPixels / 16);
    }
    public bool IsGround(int x, int y) => x >= 0 && x < Width && y >= GroundY && y < GroundY + GroundThickness;
}
