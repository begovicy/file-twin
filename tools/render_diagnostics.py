"""Reproduce scientific demonstration media from bundled synthetic model inputs."""
from pathlib import Path
import sys, tempfile, subprocess, math
from PIL import Image, ImageDraw, ImageFont
ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT))
OUT=ROOT/"docs"
def font(n,bold=False):
    for p in (Path("C:/Windows/Fonts/"+("segoeuib.ttf" if bold else "segoeui.ttf")),Path("/usr/share/fonts/truetype/dejavu/"+("DejaVuSans-Bold.ttf" if bold else "DejaVuSans.ttf"))):
        if p.exists():return ImageFont.truetype(str(p),n)
    return ImageFont.load_default()
def canvas(title,subtitle,footer):
    im=Image.new("RGB",(1440,900),"#101c25");d=ImageDraw.Draw(im)
    def text(x,y,s,n=23,c="#dce9ed",bold=False):
        d.text((x,y),str(s),font=font(n,bold),fill=c)
    d.rectangle((0,0,1440,8),fill="#60d1b6")
    text(40,30,"BEGOVIC / NUMERICAL EXPERIMENT",19,"#80a9b2",True)
    text(40,70,title,43,bold=True)
    text(42,135,subtitle,22,"#a7bcc6")
    text(42,852,footer,18,"#a7bcc6")
    return im,d,text
def axes(d,text,rect,xlim,ylim,xlabel,ylabel):
    l,t,r,b=rect
    d.rounded_rectangle((l-72,t-56,r+25,b+66),12,fill="#192d38",outline="#3c5662")
    text(l-56,t-42,ylabel,20,"#aac5cb",True)
    def xy(x,y):
        return (l+(r-l)*(x-xlim[0])/(xlim[1]-xlim[0]), b-(b-t)*(y-ylim[0])/(ylim[1]-ylim[0]))
    for i in range(5):
        v=ylim[0]+(ylim[1]-ylim[0])*i/4
        _,y=xy(xlim[0],v);d.line((l,y,r,y),fill="#304854",width=1)
        text(l-65,y-11,f"{v:.3g}",17,"#aac5cb")
        v=xlim[0]+(xlim[1]-xlim[0])*i/4
        x,_=xy(v,ylim[0]);text(x-12,b+8,f"{v:.3g}",17,"#aac5cb")
    text((l+r)//2-65,b+36,xlabel,17,"#aac5cb")
    return xy
def line(d,xy,points,color,width=4):
    points=[xy(x,y) for x,y in points]
    if len(points)>1:d.line(points,fill=color,width=width)
def card(d,text,x,y,label,value,width=306):
    d.rounded_rectangle((x,y,x+width,y+92),10,fill="#1a303b",outline="#3c5662")
    text(x+16,y+12,label,18,"#aac5cb")
    text(x+16,y+43,value,27,"#eaf5f4",True)
def media(images,stem):
    OUT.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory() as td:
        td=Path(td);count=0
        for im in images:
            for _ in range(12):
                im.save(td/f"{count:04d}.png");count+=1
        images[-1].save(OUT/(stem+".png"))
        cmd=["ffmpeg","-hide_banner","-loglevel","error","-y","-framerate","8","-i",str(td/"%04d.png")]
        subprocess.run(cmd+["-vf","scale=1200:-2","-c:v","libx264","-crf","20","-pix_fmt","yuv420p","-movflags","+faststart",str(OUT/(stem+".mp4"))],check=True)
        subprocess.run(cmd+["-filter_complex","scale=1000:-2,split[a][b];[a]palettegen=max_colors=128[p];[b][p]paletteuse=dither=bayer","-loop","0",str(OUT/(stem+".gif"))],check=True)
        print("Generated",count,"frames from computed model results.")


def main():
    import json
    dll=ROOT/"bin/Release/net10.0/file-twin.dll"
    with tempfile.TemporaryDirectory() as td:
        root=Path(td)/"files";root.mkdir()
        for name,data in {"notes.txt":b"A"*1024,"notes-copy.TXT":b"A"*1024,"notes.bin":b"A"*1024,"picture.jpg":b"B"*4096,"picture-copy.jpg":b"B"*4096,"unique.dat":b"C"*2048}.items():
            (root/name).write_bytes(data)
        r=json.loads(subprocess.check_output(["dotnet",str(dll),str(root)],text=True))
        assert r["matching_paths"]==5
        images=[];rows=r["extension_inventory"]
        for i,row in enumerate(rows):
            im,d,tx=canvas("Matching path inventory","Read-only duplicate scan / generated example files","All matching paths include original files; bytes are not guaranteed reclaimable space.")
            xy=axes(d,tx,(114,270,1020,650),(0,len(rows)+1),(0,max(x["path_bytes"] for x in rows)*1.1),"","Matching path bytes")
            for j,v in enumerate(rows[:i+1],1):
                x,y=xy(j,v["path_bytes"]);_,bottom=xy(j,0)
                d.rectangle((x-44,y,x+44,bottom),fill="#62d3b7")
                tx(x-30,y-26,f"{v['path_bytes']:,}",18);tx(x-20,bottom+34,v["extension"] or "(none)",18)
            card(d,tx,1090,210,"Matching paths",r["matching_paths"])
            card(d,tx,1090,319,"Total path bytes",f"{r['matching_path_bytes']:,}")
            card(d,tx,1090,428,"Current extension",row["extension"] or "(none)")
            card(d,tx,1090,537,"Paths in extension",row["paths"])
            tx(110,766,"No source files removed or modified.",24,bold=True)
            images.append(im)
        media(images,"diagnostics")
if __name__=="__main__":main()
