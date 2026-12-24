from pathlib import Path
from tempfile import TemporaryDirectory
import json, subprocess, sys, math
from PIL import Image, ImageDraw, ImageFont
ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT))
OUT=ROOT/'docs'
def font(size,bold=False):
    for p in ([Path('C:/Windows/Fonts/segoeuib.ttf'),Path('/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf')] if bold else [Path('C:/Windows/Fonts/segoeui.ttf'),Path('/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf')]):
        if p.exists():return ImageFont.truetype(str(p),size)
    return ImageFont.load_default()
def render(title,description,stages,foot,series=None):
    """Generate a visual report from computed values. No invented measurements."""
    OUT.mkdir(exist_ok=True)
    W,H=1280,720
    def card(stage,idx,progress):
        im=Image.new('RGB',(W,H),'#101c25');d=ImageDraw.Draw(im)
        def tx(x,y,s,size=22,color='#dce9ed',bold=False):d.text((x,y),str(s),font=font(size,bold),fill=color)
        d.rectangle((0,0,W,8),fill='#59c9b0');tx(44,34,'BEGOVIC  /  REPRODUCIBLE EXAMPLE',18,'#87a8ad',True)
        tx(44,76,title,44,'#eaf5f4',True);tx(46,138,description,20,'#aac2c7')
        d.line((44,183,1236,183),fill='#344b54',width=2)
        label,metrics=stage
        tx(44,207,f'{idx+1:02d} / {len(stages):02d}   {label}',25,'#70dfc1',True)
        if series:
            left,top,right,bottom=55,285,825,566
            d.rounded_rectangle((44,263,839,594),12,fill='#162b36',outline='#35515a')
            allv=[v for _,vs,_ in series for v in vs];lo=min(0,min(allv));hi=max(allv+[1])
            for j in range(5):
                y=bottom-j*(bottom-top)/4
                d.line((left,y,right,y),fill='#30454e',width=1)
                tx(left+5,y-22,f'{lo+(hi-lo)*j/4:.2g}',15,'#a5bcc2')
            for n,(name,values,col) in enumerate(series):
                count=max(1,min(len(values),int(len(values)*progress)))
                points=[(left+30+(right-left-40)*i/max(1,len(values)-1),bottom-(bottom-top)*(v-lo)/(hi-lo)) for i,v in enumerate(values[:count])]
                if len(points)>1:d.line(points,fill=col,width=3)
                if points:d.ellipse((points[-1][0]-4,points[-1][1]-4,points[-1][0]+4,points[-1][1]+4),fill=col)
                tx(64+240*n,600,name,18,col)
            x=864;y=265;rowh=82;width=372
        else:x=44;y=265;rowh=82;width=1192
        for k,(name,value) in enumerate(metrics):
            yy=y+k*rowh
            if yy+70>635:break
            d.rounded_rectangle((x,yy,x+width,yy+70),10,fill='#1b303a',outline='#34515c')
            if series:tx(x+16,yy+8,name,16,'#a7c1c6');tx(x+16,yy+29,value,25,'#e9f5f2',True)
            else:tx(x+22,yy+21,name,23,'#a7c1c6');tx(x+width*0.45,yy+18,value,27,'#e9f5f2',True)
        tx(44,656,foot,17,'#a7c1c6')
        d.rectangle((44,695,1236,700),fill='#30454e')
        d.rectangle((44,695,44+1192*(idx+1)/len(stages),700),fill='#70dfc1')
        return im
    with TemporaryDirectory() as td:
        path=Path(td);n=0
        for i,stage in enumerate(stages):
            for k in range(16):
                im=card(stage,i,(i+(k+1)/16)/len(stages))
                im.save(path/f'{n:04d}.png');n+=1
        card(stages[-1],len(stages)-1,1).save(OUT/'visual-report.png')
        base=['ffmpeg','-hide_banner','-loglevel','error','-y','-framerate','8','-i',str(path/'%04d.png')]
        subprocess.run(base+['-c:v','libx264','-crf','20','-pix_fmt','yuv420p','-movflags','+faststart',str(OUT/'analysis-demo.mp4')],check=True)
        subprocess.run(base+['-filter_complex','scale=960:-2,split[a][b];[a]palettegen=max_colors=128[p];[b][p]paletteuse=dither=bayer','-loop','0',str(OUT/'analysis-demo.gif')],check=True)
    print('Rendered actual computed values:',title,len(stages),'stages',n,'frames')
def run(args,codes=(0,)):
    p=subprocess.run(args,cwd=ROOT,capture_output=True,text=True,encoding='utf-8')
    if p.returncode not in codes:raise RuntimeError(p.stderr[:500])
    return json.loads(p.stdout)


def main():
    subprocess.run(['dotnet','build','-c','Release'],cwd=ROOT,check=True,capture_output=True)
    subprocess.run([sys.executable,'tools/benchmark_sampling.py'],cwd=ROOT,check=True,capture_output=True)
    r=json.loads((OUT/'sampling-benchmark.json').read_text(encoding='utf-8'))
    assert r['equal_groups']
    render('Duplicate scan efficiency','Same matching groups on fabricated files',[
     ('Full-hash baseline',[('Content read',f"{r['baseline_full_hash_bytes']/1048576:.2f} MiB"),('Corpus','34 generated 4 MiB files')]),
     ('Sample then full hash',[('Sample bytes',f"{r['sample_bytes']/1048576:.2f} MiB"),('Full-hash bytes',f"{r['sampled_full_hash_bytes']/1048576:.2f} MiB"),('Total',f"{r['sampled_total_bytes']/1048576:.2f} MiB")]),
     ('Exact match verification',[('Logical read reduction',f"{r['read_reduction_percent']:.2f}%"),('Matching groups','Identical')])],
     'Fresh benchmark / logical stream bytes, not physical disk throughput or elapsed-time speedup')
if __name__=='__main__':main()
