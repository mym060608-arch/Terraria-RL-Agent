"""Standalone exports, rendered without the game framebuffer."""
import csv
from datetime import datetime
from pathlib import Path
from evaluation.boss_statistics import chart
from evaluation.chart_axis import axis, markers

def export(root, name, rows, metric, window, kind, evaluation=False):
    if kind not in ('png', 'csv'): raise ValueError('invalid_export_format')
    folder = Path(root) / 'logs' / 'exports'
    folder.mkdir(parents=True, exist_ok=True)
    if folder.resolve() != Path(root).resolve() / 'logs' / 'exports': raise ValueError('invalid_export_directory')
    target = folder / (datetime.now().strftime('%Y%m%d-%H%M%S-%f') + '.' + kind)
    if kind == 'csv':
        keys = sorted(set().union(*(r.keys() for r in rows))) if rows else ['result', 'reward', 'model_steps']
        with target.open('w', encoding='utf-8-sig', newline='') as stream:
            writer = csv.DictWriter(stream, fieldnames=keys); writer.writeheader(); writer.writerows(rows)
    else:
        from PIL import Image, ImageDraw, ImageFont
        data = chart(rows, metric, window, limit=1600, evaluation=evaluation)
        im = Image.new('RGB', (1600, 900), 'white'); draw = ImageDraw.Draw(im)
        font_path = Path('C:/Windows/Fonts/msyh.ttc')
        font = ImageFont.truetype(str(font_path), 24) if font_path.exists() else ImageFont.load_default(size=24)
        title_font = font
        if font_path.exists():
            size = 24
            while draw.textlength(name, font=title_font) > 1420 and size > 12:
                size -= 1
                title_font = ImageFont.truetype(str(font_path), size)
        draw.text((90, 25), name, font=title_font, fill='black')
        unit = {'reward':'奖励', 'win':'胜率（%）', 'damage':'损血比例（%）', 'time':'时间（秒）'}[metric]
        draw.text((90, 70), f'{unit} | 平滑窗口 {window} | 缺失累计步数 {data["missing_steps"]} 回合', font=font, fill='black')
        points = [p for p in data['points'] if p['steps'] is not None]
        values = [p[k] for p in points for k in data['keys'] if p[k] is not None]
        draw.text((600, 815), '评估回合序号（回合）' if evaluation else '累计训练步数（step）', font=font, fill='black')
        if values:
            unit = 'percent' if metric in ('win','damage') else 'seconds' if metric=='time' else ''
            y_axis=axis(values,600,unit=unit)
            left=max(100,max(draw.textlength(t,font=font) for t in y_axis.labels)+20)
            width=1500-left
            x_axis=axis([p['steps'] for p in points],width,integer=True,measure=lambda t: draw.textlength(t,font=font))
            for value,text in zip(y_axis.ticks,y_axis.labels):
                y=750-y_axis.position(value)*600
                draw.line((left,y,1500,y),fill='#dddddd')
                draw.text((left-12-draw.textlength(text,font=font),y-15),text,font=font,fill='black')
            for value,text in zip(x_axis.ticks,x_axis.labels):
                x=left+x_axis.position(value)*width
                draw.line((x,150,x,750),fill='#eeeeee')
                draw.text((x-draw.textlength(text,font=font)/2,765),text,font=font,fill='black')
            if y_axis.lower<=0<=y_axis.upper:
                y=750-y_axis.position(0)*600
                draw.line((left,y,1500,y),fill='#888888',width=2)
            draw.rectangle((left,150,1500,750),outline='black',width=2)
            show_markers=markers(len(points),width)
            for index, key in enumerate(data['keys']):
                color=('#1764c0','#d35400')[index%2]; previous=None; last_marker=None
                for p in points:
                    if p[key] is None: previous=None;continue
                    xy=(left+width*x_axis.position(p['steps']),750-600*y_axis.position(p[key]))
                    if previous: draw.line((previous,xy),fill=color,width=3)
                    if show_markers and (last_marker is None or (xy[0]-last_marker[0])**2+(xy[1]-last_marker[1])**2>=64):
                        draw.ellipse((xy[0]-3,xy[1]-3,xy[0]+3,xy[1]+3),fill=color);last_marker=xy
                    previous=xy
                draw.line((135+index*650,125,168+index*650,125),fill=color,width=3)
                draw.text((180+index*650,110),{'reward':'平均奖励','raw_reward':'单回合奖励','win':'胜率','boss_ratio':'Boss伤害比例','player_ratio':'玩家损血比例','survival_seconds':'存活时间（秒）','kill_seconds':'击杀耗时（秒）'}[key],font=font,fill=color)
        else: draw.text((300,400),'-- 无可绘制的累计步数记录',font=font,fill='black')
        im.save(target)
    return str(target.resolve())
