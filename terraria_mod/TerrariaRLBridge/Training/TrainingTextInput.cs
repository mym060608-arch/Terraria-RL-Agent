using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using ReLogic.OS;
using ReLogic.Localization.IME;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.UI.Elements;
using Terraria.GameInput;
using Terraria.ModLoader;
namespace TerrariaRLBridge.Training;

// 复用 Terraria 的已提交文本队列、剪贴板与 IME 服务；预编辑串只绘制，不写入名称。
public sealed class TrainingTextInput : UIPanel
{
    private const float TextScale = .75f;
    public static TrainingTextInput Active { get; private set; }
    private readonly TrainingTextBuffer buffer = new();
    private bool oldBlock, wasComposing;
    private KeyboardState previous;
    public string Value => buffer.Text;
    public bool Focused => Active == this;
    public bool IsComposing => Focused && !string.IsNullOrEmpty(Platform.Get<IImeService>().CompositionString);
    public Action Confirmed, Cancelled; public Action<string> Feedback;
    public string Hint = "点击输入；Enter 确认 / Esc 取消";
    public Func<bool> CanFocus = () => true;
    public TrainingTextInput() {
        Width.Set(340,0); Height.Set(32,0); SetPadding(6);
        OnLeftClick += (_,_) => { if(CanFocus()) Focus(); else Feedback?.Invoke("训练期间暂不可输入，请先暂停保存"); };
    }
    public void SetValue(string value) => buffer.Set(value);
    public void Focus() {
        if(Focused) return;
        Active?.Blur(); Active=this; oldBlock=Main.blockInput; buffer.Begin(); previous=Main.keyState;
        Main.clrInput(); BlockGameInput();
    }
    public static void BlockGameInput() { if(Active!=null) { Main.blockInput=true; PlayerInput.WritingText=true; } }
    public void Blur() {
        if(!Focused) return;
        Active=null; Main.blockInput=oldBlock; PlayerInput.WritingText=false;
        Main.clrInput(); Main.instance.HandleIME(); wasComposing=false;
    }
    public void Cancel() { buffer.Cancel(); Blur(); Cancelled?.Invoke(); }
    public void Confirm() { if(IsComposing) return; Blur(); Confirmed?.Invoke(); }
    private static int NextElement(string text, int index) {
        if (index >= text.Length) return text.Length;
        return index + Math.Max(1, StringInfo.GetNextTextElementLength(text.AsSpan(index)));
    }
    protected override void DrawSelf(SpriteBatch batch) {
        BorderColor=Focused ? Color.Gold : IsMouseHovering ? Color.LightSkyBlue : new Color(85,100,140);
        BackgroundColor=Focused ? new Color(25,40,70) : new Color(30,38,60);
        base.DrawSelf(batch);
        string composition="";
        bool composing=false;
        if(Focused) {
            BlockGameInput(); Main.instance.HandleIME();
            var ime=Platform.Get<IImeService>(); composing=!string.IsNullOrEmpty(ime.CompositionString);
            string prefix=Main.GetInputText(buffer.Prefix);
            buffer.ReplacePrefix(prefix);
            bool Press(Keys key)=>Main.keyState.IsKeyDown(key)&&!previous.IsKeyDown(key);
            if(composing) {
                // 选字期间不处理光标和提交，避免吞掉输入法回车。
                wasComposing=true;
            } else {
                if(!wasComposing) {
                    if(Press(Keys.Left)) buffer.Move(-1);
                    if(Press(Keys.Right)) buffer.Move(1);
                    if(Press(Keys.Home)) buffer.Home();
                    if(Press(Keys.End)) buffer.End();
                    if(Press(Keys.Delete)) buffer.Delete();
                }
                if(Main.inputTextEscape || Press(Keys.Escape)) Cancel();
                else if(Main.inputTextEnter || Press(Keys.Enter)) Confirm();
                wasComposing=false;
            }
            composition=ime.CompositionString ?? "";
            previous=Main.keyState;
            if(Main.mouseLeft && !IsMouseHovering) Blur();
        }
        if(!Focused) { composition=""; composing=false; }
        var inner=GetInnerDimensions(); Vector2 pos=inner.Position();
        var font=FontAssets.MouseText.Value;
        float width=Math.Max(24, inner.Width-10);
        string left, right="";
        if(Focused) {
            // 视口跟随光标：左侧按字符元素裁剪，右侧按元素边界收缩，避免半个代理对。
            left=buffer.Prefix; right=buffer.Suffix;
            int start=0;
            while(start<left.Length && font.MeasureString(left[start..]+composition).X*TextScale>width)
                start=NextElement(left,start);
            left=left[start..];
            int end=right.Length;
            while(end>0 && font.MeasureString(left+composition+right[..end]).X*TextScale>width) {
                end--;
                if(end>0 && char.IsLowSurrogate(right[end])) end--;
            }
            right=right[..end];
        } else {
            // 未聚焦时显示开头而不是末尾。
            int end=Value.Length;
            while(end>0 && font.MeasureString(Value[..end]).X*TextScale>width) {
                end--;
                if(end>0 && char.IsLowSurrogate(Value[end])) end--;
            }
            left=Value[..end];
        }
        if(Value.Length==0 && !Focused) Utils.DrawBorderString(batch,Hint,pos,Color.Gray,TextScale);
        else {
            Utils.DrawBorderString(batch,left,pos,Color.White,TextScale);
            float x=font.MeasureString(left).X*TextScale;
            if(composition.Length>0) {
                Utils.DrawBorderString(batch,composition,pos+new Vector2(x,0),Color.Yellow,TextScale);
                x+=font.MeasureString(composition).X*TextScale;
            }
            Utils.DrawBorderString(batch,right,pos+new Vector2(x,0),Color.White,TextScale);
            if(Focused && !composing && DateTime.UtcNow.Millisecond<550) {
                float caret=Math.Min(x,width-2);
                batch.Draw(TextureAssets.MagicPixel.Value,new Rectangle((int)(pos.X+caret),(int)pos.Y,2,20),Color.Gold);
            }
        }
    }
    // 在整个面板绘制完成后绘制候选面板；位置按输入框和窗口边界钳制。
    public static void DrawCandidates() {
        var active=Active;
        if(active==null) return;
        var ime=Platform.Get<IImeService>();
        if(!ime.IsCandidateListVisible || ime.CandidateCount==0) return;
        int count=(int)Math.Min(ime.CandidateCount,9);
        var font=FontAssets.MouseText.Value;
        var candidates=new List<string>();
        for(int i=0;i<count;i++) candidates.Add($"{i+1}. {ime.GetCandidate((uint)i)}");
        float scale=.78f, padding=8f;
        // DrawInterface 已执行 SetZoom_UI，screenWidth/Height 即 UI 坐标。
        float screenW=Math.Max(1,Main.screenWidth), screenH=Math.Max(1,Main.screenHeight);
        float maxWidth=Math.Max(160,screenW-12);
        float TotalWidth() { float total=padding*2; for(int i=0;i<candidates.Count;i++) total+=font.MeasureString(candidates[i]).X*scale+(i==candidates.Count-1?0:12); return total; }
        // 候选过多时先缩字号，仍超出窗口则按窗口宽度裁剪绘制。
        while(scale>.55f && TotalWidth()>maxWidth) scale-=.05f;
        float width=Math.Min(TotalWidth(),maxWidth), height=28;
        var dims=active.GetDimensions();
        float x=Math.Clamp(dims.X,4,Math.Max(4,screenW-width-4));
        float y=dims.Y+dims.Height+4;
        if(y+height>screenH-4) y=dims.Y-height-4;
        y=Math.Clamp(y,4,Math.Max(4,screenH-height-4));
        var rect=new Rectangle((int)x,(int)y,(int)width,(int)height);
        var batch=Main.spriteBatch;
        batch.Draw(TextureAssets.MagicPixel.Value,rect,new Color(63,65,151)*.92f);
        batch.Draw(TextureAssets.MagicPixel.Value,new Rectangle(rect.X,rect.Y,rect.Width,1),new Color(120,140,200));
        batch.Draw(TextureAssets.MagicPixel.Value,new Rectangle(rect.X,rect.Bottom-1,rect.Width,1),new Color(40,45,90));
        float tx=x+padding, ty=y+6;
        uint selected=ime.SelectedCandidate;
        for(int i=0;i<candidates.Count;i++) {
            string text=candidates[i];
            if(tx+font.MeasureString(text).X*scale>rect.Right-2) break;
            Utils.DrawBorderString(batch,text,new Vector2(tx,ty),(uint)i==selected?Color.White:new Color(200,205,220),scale);
            tx+=font.MeasureString(text).X*scale+12;
        }
    }
}

public sealed class TrainingInputPlayer : ModPlayer
{
    public override void SetControls() {
        if(TrainingTextInput.Active==null || Player.whoAmI!=Main.myPlayer) return;
        Player.controlLeft=Player.controlRight=Player.controlUp=Player.controlDown=Player.controlJump=false;
        Player.controlUseItem=Player.controlUseTile=Player.controlThrow=Player.controlHook=Player.controlMount=false;
    }
}
