using System;
using System.Collections.Generic;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;

namespace TerrariaRLBridge.Training;

public static class BossArchiveIcon
{
    // 官方映射：NPC type -> Boss 小地图头索引，不能把 NPCID 当纹理下标。
    // https://docs.tmodloader.net/docs/stable/class_n_p_c_i_d_1_1_sets.html
    public static int NpcType(string bossId) => bossId switch { "king_slime" => NPCID.KingSlime, _ => -1 };
    private static readonly Dictionary<Texture2D, Color[]> pixels = new();
    public static void Clear() => pixels.Clear();
    public static void Draw(SpriteBatch batch, JsonElement row, Vector2 position)
    {
        string id = TrainingPanelLogic.Text(TrainingPanelLogic.Child(row, "config"), "boss_id");
        if (id == "" && TrainingPanelLogic.Child(row, "config").ValueKind == JsonValueKind.Object) id = "king_slime";
        int type = NpcType(id);
        int index = type >= 0 && type < NPCID.Sets.BossHeadTextures.Length ? NPCID.Sets.BossHeadTextures[type] : -1;
        var asset = index >= 0 && index < TextureAssets.NpcHeadBoss.Length ? TextureAssets.NpcHeadBoss[index] : null;
        if (asset == null || !asset.IsLoaded) {
            batch.Draw(TextureAssets.MagicPixel.Value, new Rectangle((int)position.X + 2, (int)position.Y + 2, 20, 20), new Color(70, 80, 105));
            Utils.DrawBorderString(batch, "?", position + new Vector2(6, 2), Color.White, .8f);
            return;
        }
        var texture = asset.Value;
        if (!pixels.TryGetValue(texture, out var data)) {
            data = new Color[texture.Width * texture.Height]; texture.GetData(data); pixels[texture] = data;
        }
        float scale = Math.Min(24f / texture.Width, 24f / texture.Height);
        int w = Math.Max(1, (int)MathF.Round(texture.Width * scale)), h = Math.Max(1, (int)MathF.Round(texture.Height * scale));
        // 最近邻采样为 UI 像素，保持像素边缘且不切换共享 SpriteBatch 的裁剪/采样状态。
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) {
            Color color = data[Math.Min(texture.Height - 1, y * texture.Height / h) * texture.Width + Math.Min(texture.Width - 1, x * texture.Width / w)];
            if (color.A != 0) batch.Draw(TextureAssets.MagicPixel.Value,
                new Rectangle((int)position.X + (24-w)/2 + x, (int)position.Y + (24-h)/2 + y, 1, 1), color);
        }
    }
}
