"""Optional source for the original Tingyue illustration. Python + Pillow + numpy."""
from pathlib import Path
from math import sin,cos,pi,exp
from random import Random
import argparse
import numpy as np
from PIL import Image,ImageDraw,ImageFont

fonts=Path(__file__).resolve().parents[2]/"src/Game.Godot/Resources/Fonts/Bundled"
rng=Random(109)
rand=rng.uniform
unit=2
def pen(im):
    d=ImageDraw.Draw(im,'RGBA')
    xy=lambda points:[(round(x*unit),round(y*unit)) for x,y in points]
    def stroke(points,color,w=1):d.line(xy(points),fill=color,width=max(1,int(unit*w)),joint='curve')
    def fill(points,color):d.polygon(xy(points),fill=color)
    def dot(x,y,r,color,ratio=1):
        d.ellipse(xy([(x-r,y-r*ratio),(x+r,y+r*ratio)]),fill=color)
    return stroke,fill,dot

def edge(im,w,h):
    line,shape,circle=pen(im)
    for gap in [6,10]:
        line([(gap,gap),(w-gap,gap),(w-gap,h-gap),(gap,h-gap),(gap,gap)],'#B79B65',1 if gap==10 else 2)
    for x,dx in [(10,1),(w-10,-1)]:
        for y,dy in [(10,1),(h-10,-1)]:
            line([(x+dx*i,y+dy*k) for i,k in [(0,27),(18,27),(18,18),(9,18),(9,9),(30,9),(30,0)]],'#EAD19A',2)

def landscape(w,h,small):
    npg=np.random.default_rng(109+h)
    y,x=np.ogrid[:h*unit,:w*unit]
    x=x/unit;y=y/unit
    moon=(w*.76 if small else 303,h*.30)
    warmth=np.exp(-((x-moon[0])**2+(y-moon[1])**2)/(.4*h)**2)
    grad=(1-np.abs(y/h-.66))**3
    colors=[np.clip(base+light*grad+warmth*glow,0,255) for base,light,glow in [(18,125,100),(41,129,63),(48,107,29)]]
    im=Image.fromarray(np.stack(colors,axis=-1).astype('uint8'))
    line,shape,circle=pen(im)
    cx,cy=moon
    circle(cx,cy,h*.126,'#FCE2A2')
    circle(cx,cy,h*.121,'#FCEABB')
    # Five independent, jagged ink washes divided by ribbons of fog.
    for layer,c in enumerate(['#78948C','#527875','#315556','#183E43','#0D2C32']):
        ridge=np.interp(np.arange(w),np.linspace(0,w,17),[rand(0,1) for _ in range(17)])
        rough=sum(np.interp(np.arange(w),np.linspace(0,w,n),npg.normal(0,1,n))*scale
                  for n,scale in [(26,.047),(78,.031),(180,.012),(500,.006),(w,.003)])
        points=[]
        for i in range(w):
            z=(.52+layer*.077-ridge[i]*.206+rough[i])+exp(-((i-cx)/(h*.26))**2)*.15
            z-=.15*exp(-((i-w*.79)/(h*.45))**2)
            if not small:z-=.14*exp(-((i-44)/101)**2)
            points.append((i,h*z))
        shape([(0,h),*points,(w,h)],c)
        for i in range(0,w,3):
            yy=points[i][1]
            line([(i,yy),(i+rand(-28,12),yy+rand(7,60))],(8,29,38,rng.randrange(9,49)),rand(1,4))
        for k in range(60):
            f=1-k/60
            yy=h*(.56+layer*.073-.16*f)
            line([(0,yy),(w,yy)],(195,202,173,int((1-f)**2*100)),h/320)
    water=.77*h
    for k in range(int(h-water)+2):
        m=k/(h-water)
        line([(0,water+k),(w,water+k)],(int(71-52*m),int(107-66*m),int(102-55*m),255),1.5)
    for i in range(w//2):
        xx=rand(0,w);yy=rand(water,h)
        line([(xx,yy),(xx+rand(8,95),yy)],(166,203,176,rng.randrange(10,65)),rand(.4,1.5))
    for i in range(98):
        yy=rand(water,h);xx=rand(-1,1)*(.18*h-(yy-water)*.45)
        line([(cx+xx,yy),(cx+xx+rand(1,h*.09),yy)],(255,222,158,rng.randrange(55,182)),rand(.5,1.65))
    for i in range(9):
        xx=cx+rand(-.22,.24)*h;yy=cy+rand(-.03,.16)*h;r=rand(2,10)*min(1,h/350)
        line([(xx-r,yy-r*.6),(xx-r*.3,yy-r*.4),(xx,yy),(xx+r*.3,yy-r*.4),(xx+r,yy-r*.55)],'#203B40',1.25)
    # Low sailing boat, pole, cabin and lantern.
    x0=cx-28;y0=water+h*.074
    def points(coords):return [(x0+i*h/536,y0+k*h/536) for i,k in coords]
    shape(points([(-69,-13),(-27,-6),(34,-6),(64,-15),(46,1),(-42,1)]),'#142326')
    line(points([(-68,-12),(-31,-5),(40,-5),(64,-15)]),'#C9A971',1.5)
    shape(points([(-31,-6),(-24,-23),(-14,-28),(9,-28),(22,-7)]),'#142C30')
    for i in [-23,-15,-7,1]:
        line(points([(i,-23),(i-3,-8)]),'#B38B5A',1)
    line(points([(33,-8),(19,-71)]),'#101E20',2)
    line(points([(26,-37),(51,-44)]),'#142326',1.5)
    px,py=points([(45,-36)])[0]
    circle(px,py,h*.007,'#FF9E4E',1.4)
    circle(px,py,h*.004,'#FFE7AE',1.3)
    # Foreground leaves and reed heads drawn with tapered strokes.
    for anchor,direction in [(0,1),(w,-1)]:
        for _ in range(65):
            x0=anchor+rand(0,180)*direction
            y0=h;length=rand(.06,.41)*h;step=rand(-.36,.42)
            branch=[(x0+direction*length*(step*s+.2*s*s),y0-length*s) for s in np.linspace(0,1,10)]
            line(branch,'#0E2427',1.8)
            xx,yy=branch[-1]
            for s in [-1,1]:
                shape([(xx,yy+length*.38),(xx+s*length*.21,yy+length*.18),(xx+s*length*.44,yy+length*.09),(xx+s*length*.21,yy+length*.22)],'#0C272A')
            if rng.random()<.42:
                shape([(xx,yy),(xx+2,yy-length*.14),(xx+8,yy-length*.22),(xx+5,yy-length*.09)],'#BF995F')
    if not small:
        # Backing plates for the actor and public fields; actual values are not baked in.
        for i in range(42):
            k=i/42
            circle(643,266,216-i*1.4,(12,32,34,int(3+20*k)),1.08)
        for r in [201,195]:
            circle(635,268,r,'#CEAB70',1.09)
            circle(635,268,r-1.5,'#1B3638',1.09)
        for i in range(75):
            a=rand(0,2*pi)
            xx=635+cos(a)*rand(164,190); yy=268+sin(a)*rand(166,205)
            circle(xx,yy,rand(.5,1.6),(249,219,122,105))
        shape([(810,152),(1077,152),(1090,163),(1090,354),(1078,368),(810,368)],(7,29,34,202))
        line([(806,151),(1078,151),(1091,164),(1091,354),(1078,368),(805,368)],'#B9975B',1.5)
        line([(830,264),(1061,264)],'#B9975B',1)
        shape([(948,257),(954,264),(948,271),(942,264)],'#E8C892')
    else:
        shape([(20,20),(525,20),(630,h/2),(525,h-20),(20,h-20)],(9,29,32,172))
        line([(46,33),(46,138)],'#E4C398',2)
        shape([(45,78),(52,86),(45,94),(38,86)],'#E4C398')
    for _ in range(145):
        xx=rand(10,w-10);yy=rand(12,h*.26)
        circle(xx,yy,rand(.3,1.6),(236,197,115,rng.randrange(35,144)))
    edge(im,w,h)
    arr=np.asarray(im,dtype='float32')
    grain=npg.normal(0,4,arr.shape[:2])
    grain+=npg.normal(0,1.4,(1,w*unit))
    grain+=npg.normal(0,1.4,(h*unit,1))
    return Image.fromarray(np.clip(arr+grain[:,:,None],0,255).astype('uint8')).resize((w,h),Image.Resampling.LANCZOS)

def badge(coat,trad):
    im=Image.new('RGBA',(186*unit,212*unit))
    line,shape,circle=pen(im)
    for pad,col in [(0,'#DFBD82'),(2,'#14292C'),(7,'#D6B881'),(8.5,'#913E2C' if coat else '#175052')]:
        pts=[(12+pad,27+pad),(33+pad,27+pad),(93,4+pad),(153-pad,27+pad),(174-pad,27+pad),
             (174-pad,166-pad),(93,207-pad),(12+pad,166-pad)]
        shape(pts,col)
    gold='#F9DD9D'
    circle(93,84,44,gold)
    circle(93,84,42,'#642E23' if coat else '#133539')
    if coat:
        shape([(80,53),(62,66),(60,107),(83,115),(101,115),(126,107),(123,66),(106,53),(93,69)],gold)
        shape([(78,56),(93,73),(108,56),(106,67),(91,86)],'#642E23')
        for i in [-1,1]:
            line([(93+i*12,58),(93+i*19,76),(93+i*15,110)],'#642E23',2)
        line([(65,91),(121,91)],'#642E23',4)
        line([(65,99),(121,99)],'#642E23',2)
    else:
        shape([(118,57),(111,75),(84,100),(78,93),(105,65)],gold)
        line([(114,62),(80,97)],'#175052',1.8)
        line([(68,86),(95,113)],gold,5)
        line([(67,110),(83,94)],gold,5)
        circle(67,110,4,gold)
        line([(65,109),(53,99),(60,89)],'#D2674A',4)
    label=('裝備' if trad else '装备') if coat else ('武學' if trad else '武学')
    face='Kai/LXGWWenKai-Regular.ttf' if trad else 'Brush/MaShanZheng-Regular.ttf'
    font=ImageFont.truetype(str(fonts/face),38*unit)
    if any(bytes(font.getmask(c))==bytes(font.getmask(chr(65535))) for c in label):
        raise ValueError('missing glyph: '+label)
    ImageDraw.Draw(im).text((93*unit,151*unit),label,font=font,anchor='mm',fill='#FFF0C4')
    return im.resize((186,212),Image.Resampling.LANCZOS)

if __name__=='__main__':
    cli=argparse.ArgumentParser(description=__doc__)
    cli.add_argument('output',type=Path)
    folder=cli.parse_args().output
    folder.mkdir(parents=True,exist_ok=False)
    landscape(1580,536,False).save(folder/'river.png')
    landscape(1780,172,True).save(folder/'reeds.png')
    for k in ('coat','sword'):
        for tc in (False,True):
            badge(k=='coat',tc).save(folder/(k+('_hant' if tc else '')+'.png'))
