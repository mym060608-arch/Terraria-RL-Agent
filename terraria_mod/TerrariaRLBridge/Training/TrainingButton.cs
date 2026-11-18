using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.UI.Elements;
namespace TerrariaRLBridge.Training;

public sealed class TrainingButton : UITextPanel<string>
{
    public Func<string> DisabledReason;
    public Func<bool> Selected;
    private readonly Action<string> feedback;
    private DateTime pressedUntil;
    public TrainingButton(string title, Action action, Action<string> feedback, float scale=.75f) : base(title,scale) {
        this.feedback=feedback;
        OnLeftClick += (_,_) => {
            pressedUntil=DateTime.UtcNow.AddMilliseconds(160);
            string reason=DisabledReason?.Invoke();
            if(reason!=null) { feedback(reason); return; }
            action();
        };
    }
    protected override void DrawSelf(SpriteBatch batch) {
        string reason=DisabledReason?.Invoke();
        BackgroundColor=reason!=null ? new Color(45,48,58) : DateTime.UtcNow<pressedUntil ? new Color(35,90,150) :
            Selected?.Invoke()==true ? new Color(45,85,145) : IsMouseHovering ? new Color(65,100,165) : new Color(40,55,95);
        BorderColor=Selected?.Invoke()==true ? Color.Gold : IsMouseHovering ? Color.LightSkyBlue : new Color(70,85,120);
        TextColor=reason!=null ? Color.Gray : Color.White;
        base.DrawSelf(batch);
        if(IsMouseHovering && reason!=null) Main.instance.MouseText(reason);
    }
}
