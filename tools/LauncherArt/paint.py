"""JYXR launcher art. Generate from geometry and noise only, without game files or fonts.
Usage: python paint.py NEW_EMPTY_OUTPUT_DIRECTORY
"""
from pathlib import Path
import math
import random
import sys
import numpy as np
from PIL import Image, ImageDraw

out=Path(sys.argv[1])
out.mkdir(parents=True,exist_ok=False)
r=random.Random(10425)
rng=np.random.default_rng(10425)
W,H=1920,1080
y,x=np.mgrid[:H,:W].astype('f')
def fade(t):
    return np.clip(t,0,1)
def noise(dx,dy):
    f=Image.fromarray(rng.normal(size=(1+H//dy,1+W//dx)).astype('f'))
    return np.array(f.resize((W,H),Image.Resampling.BICUBIC))
def rgb(hex):
    return np.array(list(bytes.fromhex(hex)),dtype='f')
def blend(a,b,t):
    m=fade(t)[:,:,None]
    return a*(1-m)+b*m
def im(a):
    return Image.fromarray(np.clip(a,0,255).astype('uint8'))
def clouds(stretch=1):
    return sum(noise(s*stretch,s)*k for s,k in [(104,.48),(48,.26),(22,.14),(9,.08),(4,.04),(2,.02)])
mist=clouds(4)
rock=clouds()
grain=noise(1,1)
sky=blend(rgb("274149"),rgb("f4ddb3"),y/615+mist*.24)
d=np.hypot(x-1368,y-340)
sky=blend(sky,rgb("ffdaa0"),.75*np.exp(-d/203))
sky=blend(sky,rgb("fff0be"),fade(99-d)*fade(1.1-mist*.32))
sky=blend(sky,rgb('f2dfb9'),.6*fade(noise(190,6)*.22+mist)*fade((y-280)/170))
def ridge(xs,ys,fill,amp,fog):
    global sky
    # Fractal edges and streaks on the rock face, with mist between ridges.
    edge=np.interp(np.arange(W),xs,ys).astype('f')
    for n,a in [(23,.23),(9,.09),(4,.052),(2,.021),(1,.012)]:
        edge+=np.interp(np.arange(W),np.arange(0,W+n,n),rng.normal(size=len(range(0,W+n,n))))*amp*a
    height=y-edge
    side=np.roll(edge,11)-np.roll(edge,-8)
    strokes=noise(9,76)*.38+noise(2,33)*.22+rock*.6
    stone=blend(rgb(fill),rgb('d4c194'),fade(side/amp+strokes*.57)*.24*fade(1-height/400))
    stone=blend(stone,rgb("e3d6b7"),fade((y-fog)/230+mist*.37)*.90)
    sky=blend(sky,stone,height+rock*5)
ridge([0,715,905,1140,1290,1390,1530,1680,1920],[290,330,114,482,400,547,451,245,483],"a7a68e",70,368)
ridge([0,670,822,959,1055,1130,1240,1370,1440,1580,1800,1920],
      [300,110,378,312,215,428,490,580,560,425,370,392],"71817b",56,407)
ridge([0,746,809,913,1112,1179,1290,1420,1515,1620,1670,1760,1835,1920],
      [180,255,132,389,574,579,642,678,556,435,290,399,155,112],"3e5857",60,487)
ridge([0,520,686,755,875,940,988,1080,1155,1330,1460,1530,1760,1843,1920],
      [167,275,62,105,356,294,423,452,634,721,697,683,523,518,310],"1d3739",58,537)
ridge([0,559,733,854,930,994,1034,1127,1206,1371,1490,1570,1700,1840,1920],
      [302,660,477,310,487,552,603,650,688,736,770,736,698,590,432],"142d31",36,658)

water=blend(rgb('a8b19f'),rgb('1b3b40'),(y-738)/239+noise(74,3)*.085)
water=blend(water,rgb('ffe1a1'),np.exp(-abs(x-1368)/(42+fade((y-750)/180)*138))*fade(.7+noise(30,1)*.45))
sky=blend(sky,water,y-751+noise(180,2))
photo=im(sky)
p=ImageDraw.Draw(photo,'RGBA')
def polygon(coords,tone):
    p.polygon(coords,fill=tone)
def pine(cx,cy,size,tone):
    prev=(cx,cy)
    for i in range(11):
        px=cx+math.sin(i*.55)*size*.04
        py=cy-(i+1)*size/11
        p.line([prev,(px,py)],fill=tone,width=max(1,int(size*(12-i)/360)))
        if i>=3:
            for sign in [-1,1]:
                limit=r.uniform(.045,.17)*size*(12-i)/7
                end=px+sign*limit
                p.line([(px,py),(end,py-limit*.28)],tone,max(1,int(size/95)))
                for k in range(13):
                    a=end+r.gauss(0,size*.031)
                    b=py-limit*.28+r.gauss(0,size*.012)
                    f=r.uniform(.009,.031)*size
                    p.ellipse((a-f,b-f*.42,a+f,b+f*.42),tone)
        prev=(px,py)
for sx,sy,sz in [(927,749,135),(1000,758,95),(1120,758,50),(1590,764,61),(1802,780,151)]:
    for k in range(25):
        pine(sx+r.gauss(0,42),sy,r.uniform(.24,1.14)*sz,'#233d3e')
def bank(tx,ty,half,tone):
    polygon([(tx-half,ty)]+[(i,ty-int(math.sin((i-tx+half)/half*1.57)*r.uniform(7,16))) for i in range(tx-half,tx+half,6)]+[(tx+half,ty)],tone)
    for i in range(25):
        q=tx+r.randint(-half,half)
        h=ty+r.randint(1,9)
        p.line((q,h,q+r.randrange(10,110),h),tone,1)
bank(818,765,410,'#243b3b')
bank(1840,775,343,'#172e30')
def pagoda(cx,sy,w,floors):
    for i in range(floors):
        b=int(w*(1-i*.092))
        k=int(b*.59)
        t=sy-k
        p.rectangle((cx-int(.5*b),t,cx+int(.5*b),sy),'#192c2b')
        for q in range(-3,4):
            left=cx+int(b*q*.122)
            p.rectangle((left,t+.43*k,left+max(1,b//18),sy-.1*k),'#dca967')
        for sign in [-1,1]:
            polygon([(cx,t-k*.75),(cx+sign*b*.56,t-k*.1),(cx+sign*b*.88,t),
                     (cx+sign*b,t-k*.19),(cx+sign*b*.91,t+k*.08),(cx+sign*b*.46,t+k*.3),(cx,t+k*.34)],'#13292b')
            p.line([(cx,t-k*.75),(cx+sign*b*.56,t-k*.1),(cx+sign*b*.88,t),(cx+sign*b,t-k*.19)],'#efc989',width=1)
        sy=t
    p.line((cx,sy,cx,sy-k*1.39),'#14262a',width=3)
pagoda(1597,762,57,5)
for tx,ty,w in [(1655,763,35),(1064,757,46),(1119,758,26)]:
    pagoda(tx,ty,w,1)

for sx,sy,s in [(1221,398,19),(1256,380,13),(1189,373,8),(1165,389,8),(1133,422,8),(1314,426,7)]:
    polygon([(sx-s,sy-s*.39),(sx-s*.4,sy-s*.36),(sx,sy),(sx+s*.4,sy-s*.55),
             (sx+s,sy-s*.6),(sx+s*.48,sy-s*.37),(sx,sy+s*.26)],'#142627')
for i in range(200):
    ax=r.randint(1175,1500)
    ay=r.randint(778,941)
    p.line((ax,ay,ax+r.randint(1,23),ay),(240,201,126,r.randrange(85,201)),r.randint(1,2))
# A river ferry at dusk.
ink='#0e2326'
polygon([(1153,838),(1192,846),(1340,844),(1361,834),(1338,860),(1183,861)],ink)
p.line((1164,844,1354,841),'#d2aa6b',2)
p.pieslice((1197,809,1283,876),180,360,ink)
p.arc((1245,815,1280,870),180,360,'#d1aa72',2)
p.line((1289,839,1289,793),ink,3)
p.line((1289,795,1272,795),ink,3)
p.line((1275,794,1275,807),ink,1)
p.ellipse((1269,802,1281,817),'#ed813b')
for rad in range(32,6,-1):
    p.ellipse((1275-rad,810-rad,1275+rad,810+rad),(255,176,72,5))
p.ellipse((1271,804,1279,815),'#ffdc78')
for n in range(155):
    sy=862+r.randint(0,29)
    sx=r.randint(1188,1341)
    p.line((sx,sy,sx+r.randint(0,24),sy),(14,32,31,r.randint(45,165)),1)
for n in range(23):
    sx=r.randint(1263,1282)
    sy=r.randint(864,908)
    p.line((sx,sy,sx+r.randint(1,14),sy),'#ce9e50')
for i in range(30):
    pine(1875+r.gauss(0,57),882,r.uniform(112,518),'#0e2327')
bank(1850,886,301,'#0e2327')
polygon([(1641,887),(1726,878),(1816,873),(1920,869),(1920,955),(1886,942),(1902,917),(1800,911),(1842,902)],'#0e2327')
buf=np.array(photo).astype('f')
buf=blend(buf,rgb('07151b'),.97*fade((1060-x)/595)**.78)
buf=blend(buf,rgb('061318'),fade((y-841)/235)*.95+fade((210-y)/220)*.8)
buf+=grain[:,:,None]*2.7
im(buf).save(out/'river.jpg',quality=96,subsampling=0)
im(buf*[.89,1,1.08]).resize((1280,720),Image.Resampling.LANCZOS).save(out/'laucher_background.jpg',quality=96)
seal=Image.new('RGB',(42,76),'#aa3025')
ImageDraw.Draw(seal).rectangle((2,2,39,73),outline='#f2d6a0')
seal.save(out/'stamp.png')
gold=im(rgb('dfb87e')+(grain[:84,:660]*5+rock[:84,:660]*6)[:,:,None])
ImageDraw.Draw(gold).rectangle((5,5,654,78),outline='#725532')
gold.save(out/'gold.png')
def make_icon():
    icon=Image.new("RGBA",(512,512))
    draw=ImageDraw.Draw(icon)
    draw.rounded_rectangle((8,8,503,503),radius=78,fill='#10262a',outline='#d1a862',width=15)
    draw.ellipse((268,96,394,222),'#eaac5c')
    draw.polygon([(53,375),(192,136),(319,302),(369,247),(460,375),(358,306),(318,351),(190,230)],'#f7e5be')
    draw.polygon([(80,413),(248,358),(435,396),(248,387)],'#d1a862')
    icon.save(out/'jyx_icon.png')
make_icon()
# Legacy seal slot: keep the middle blank for the launcher's own lettering.
alt=Image.new("RGBA",(84,152))
pen=ImageDraw.Draw(alt)
pen.rounded_rectangle((1,1,82,150),radius=12,fill='#96291e',outline='#d1a862',width=3)
pen.rounded_rectangle((7,7,76,144),radius=7,outline='#eaac5c',width=2)
alt.save(out/'laucher_cross.png')
