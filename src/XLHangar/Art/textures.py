"""Surface maps of the XL Hangar, all drawn by this script from noise and simple shapes (no photo, no game art).
python -B textures.py <folder>   writes <name>.png (colour), <name>_n.png (normals, x red, y green), <name>_m.png (metal in red, smoothness in alpha)
Tile sizes in metres are in TILE; the sheet is a 4 x 4 board of small motifs, see CELL."""
import sys
from pathlib import Path
import numpy as np
from PIL import Image
TILE={'cladding':6.,'roof':6.,'concrete':20.,'sheet':1.}
CELL={'steel':(0,0),'dark':(1,0),'hazard':(2,0),'white':(3,0),'yellow':(0,1),'red':(1,1),'louvre':(2,1),'daylight':(3,1),
      'window':(0,2),'door':(1,2),'shutter':(2,2),'rubber':(3,2),'cabinet':(0,3),'grate':(1,3),'blue':(2,3),'zinc':(3,3)}
rng=np.random.default_rng(2027)
def noise(n,cells,octaves=4,stretch=(1,1)):
    """Tileable smooth noise, 0..1. stretch: how much slower it changes along (y, x)."""
    out=np.zeros((n,n));amp=1.;total=0.
    for o in range(octaves):
        cy,cx=max(1,round(cells*2**o/stretch[0])),max(1,round(cells*2**o/stretch[1]))
        if max(cy,cx)>n//2:break
        g=rng.random((cy,cx));y=np.arange(n)*cy/n;x=np.arange(n)*cx/n;iy,ix=y.astype(int),x.astype(int);fy,fx=y-iy,x-ix
        fy,fx=(fy*fy*(3-2*fy))[:,None],(fx*fx*(3-2*fx))[None]
        a=g[iy%cy][:,ix%cx];b=g[iy%cy][:,(ix+1)%cx];c=g[(iy+1)%cy][:,ix%cx];d=g[(iy+1)%cy][:,(ix+1)%cx]
        out+=amp*((a*(1-fx)+b*fx)*(1-fy)+(c*(1-fx)+d*fx)*fy);total+=amp;amp*=.5
    out/=total;return (out-out.min())/(out.max()-out.min())
def normals(h,px_per_m,strength=1.):
    """h: height in metres, row 0 at the top of the picture."""
    dx=(np.roll(h,-1,1)-np.roll(h,1,1))*.5*px_per_m*strength;dy=(np.roll(h,1,0)-np.roll(h,-1,0))*.5*px_per_m*strength
    n=np.stack([-dx,-dy,np.ones_like(h)],2);return n/np.linalg.norm(n,axis=2,keepdims=True)
def save(folder,name,rgb,n,metal,smooth):
    b=lambda a:np.round(np.clip(a,0,1)*255).astype('u1')
    Image.fromarray(b(rgb)).save(folder/(name+'.png'));Image.fromarray(b(n*.5+.5)).save(folder/(name+'_n.png'))
    m=np.zeros(rgb.shape[:2]+(4,));m[...,0]=metal;m[...,3]=smooth;Image.fromarray(b(m),'RGBA').save(folder/(name+'_m.png'))
col=lambda c:np.array(c)[None,None]
def cladding(n=1024):
    ppm=n/TILE['cladding'];x=np.arange(n)/ppm;y=np.arange(n)/ppm
    t=(x%.25)/.25;rib=np.clip((np.abs(t-.5)-.17)/.09,0,1);h=np.tile((1-rib)*.035,(n,1))                      # trapezoid ribs, 25 cm apart
    lap=np.exp(-((y-3.)/.012)**2)[:,None];h=h-.004*lap
    screw=np.zeros((n,n))
    for row in (.35,1.7,2.85,3.2,4.6,5.75):
        for k in range(24):
            r2=((x[None]-(k*.25+.0))%TILE['cladding'])**2+(y[:,None]-row)**2;screw=np.maximum(screw,np.exp(-r2/.00018))
    h=h+screw*.006
    streak=noise(n,48,3,(24,1));patch=noise(n,5,4);dirt=np.clip(streak*1.3-.62,0,1)*(.4+.6*patch)
    shade=.93+.09*patch-.32*dirt-.10*lap-.05*rib[None]
    rgb=col((.66,.68,.69))*shade[...,None];rust=np.clip(streak*1.5-1.18,0,1)*np.exp(-((y%2.9)/.9))[:,None];rgb=rgb*(1-rust[...,None]*.6)+col((.36,.22,.13))*rust[...,None]*.6
    return rgb,normals(h,ppm,.8),np.full((n,n),.15),.34-.16*dirt+.05*patch-.1*screw
def roof(n=1024):
    ppm=n/TILE['roof'];x=np.arange(n)/ppm;y=np.arange(n)/ppm
    d=np.abs((x%.6)-.3);seam=np.exp(-(d/.022)**4);h=np.tile(seam*.045,(n,1));cross=np.exp(-((y-2.)/.02)**2)[:,None];h=h-.005*cross
    blot=noise(n,4,5);streak=noise(n,40,3,(16,1))
    shade=.90+.16*blot-.12*np.clip(streak-.55,0,1)-.09*cross-.13*np.exp(-((d-.05)/.03)**2)[None]
    rgb=col((.50,.53,.55))*shade[...,None];moss=np.clip(blot*streak*2.2-1.05,0,1)[...,None];rgb=rgb*(1-moss*.4)+col((.30,.31,.25))*moss*.4
    return rgb,normals(h,ppm,.9),np.full((n,n),.35),.36+.12*blot-.12*np.clip(streak-.5,0,1)
def concrete(n=2048):
    ppm=n/TILE['concrete'];p=np.arange(n)/ppm;slab=(p//5).astype(int);tone=(rng.random((4,4))-.5)[slab][:,slab]
    e=np.abs((p+2.5)%5-2.5);j=np.minimum(e[None],e[:,None]);joint=np.exp(-(j/.018)**4);edge=np.exp(-j/.22)
    big=noise(n,6,5);fine=noise(n,220,2);broom=noise(n,400,1,(40,1))
    crack=np.abs(noise(n,7,5)-.5);crack=np.exp(-(crack/.0022)**2)*np.clip(noise(n,5,2)*2.4-1.45,0,1)
    oil=np.clip(noise(n,9,3)*2.6-1.95,0,1)
    shade=.90+.13*tone+.17*(big-.5)+.10*(fine-.5)-.10*edge-.55*joint-.42*crack-.30*oil
    warm=(big-.5)[...,None]*np.array([.03,.01,-.03]);rgb=col((.55,.545,.525))*shade[...,None]+warm
    h=-.012*joint-.004*crack+.0022*fine+.0012*broom
    return rgb,normals(h,ppm,.7),np.zeros((n,n)),.16+.10*fine+.24*oil-.06*joint
def sheet(n=2048):
    c=n//4;rgb=np.zeros((n,n,3));nor=np.zeros((n,n,3));nor[...,2]=1;metal=np.zeros((n,n));smooth=np.zeros((n,n))
    u=(np.arange(c)+.5)/c;X,Y=np.meshgrid(u,u[::-1])                        # X to the right, Y upwards, 0..1 inside a cell
    a,b,f=noise(c,6,5),noise(c,30,3,(10,1)),noise(c,90,2)
    def put(name,colour,h=None,m=.0,s=.3,wear=.12,ppm=c/2.):
        i,j=CELL[name];sl=(slice(j*c,(j+1)*c),slice(i*c,(i+1)*c));colour=np.asarray(colour,float);colour=np.broadcast_to(colour,(c,c,3)) if colour.ndim==1 else colour
        rgb[sl]=colour*(1-wear+wear*1.6*a*(.6+.4*b))[...,None];metal[sl]=m;smooth[sl]=np.clip(s+.10*(f-.5)+.08*(a-.5),0,1)
        if h is not None:
            q=normals(h,ppm);q[[0,-1]]=(0,0,1);q[:,[0,-1]]=(0,0,1);nor[sl]=q
    chips=np.clip(noise(c,40,3)*3-2.25,0,1)[...,None];under=np.array((.30,.30,.31))
    put('steel',np.array((.56,.60,.63))*(1-chips*.35)+under*chips*.35,.0006*f,.1,.38,.14);put('dark',(.17,.18,.20),.0006*f,.3,.36,.25)
    put('zinc',np.array((.60,.62,.64))*(.86+.24*noise(c,14,1))[...,None],None,.75,.52,.10);put('rubber',(.045,.046,.05),.001*f,0,.22,.3)
    stripe=(((X+Y)*4)%1<.5)[...,None];put('hazard',np.where(stripe,(.86,.62,.05),(.06,.06,.065))*(1-chips*.5)+under*chips*.5,None,0,.34,.2)
    for k,v in dict(white=(.82,.82,.79),yellow=(.86,.63,.07),red=(.62,.09,.06),blue=(.10,.24,.42)).items():put(k,np.array(v)*(1-chips*.55)+under*1.3*chips*.55,None,0,.32,.2)
    s=(Y*12)%1;put('louvre',np.array((.42,.45,.47))*(.35+.75*s)[...,None],s*.05,.3,.36,.15)
    r=(X*24)%1;frame=np.maximum(np.abs(X-.5)>.485,np.abs(Y-.5)>.485)|(np.abs((X*4)%1-.5)>.485)
    put('daylight',np.where(frame[...,None],(.45,.48,.50),np.array((.80,.85,.86))*(.90+.10*np.cos(r*6.283))[...,None]),.004*np.cos(r*6.283),0,.62,.10)
    bar=(np.abs((X*4)%1-.5)>.455)|(np.abs(Y-.5)>.455)|(np.abs(Y-.62)<.015);sky=np.array((.10,.14,.17))[None,None]+(.10*Y+.05*np.floor(X*4)%2*.3)[...,None]
    put('window',np.where(bar[...,None],(.66,.69,.70),sky),np.where(bar,.05,0),0,.55,.08);i,j=CELL['window'];smooth[j*c:(j+1)*c,i*c:(i+1)*c]=np.where(bar,.38,.86)
    leaf=(np.abs(X-.5)<.43)&(Y<.93);panel=leaf&(np.abs(X-.5)<.33)&(np.abs(Y-.70)<.13);knob=((X-.84)**2+(Y-.46)**2)<.0007
    put('door',np.where(knob[...,None],(.70,.70,.70),np.where(panel[...,None],(.12,.16,.19),np.where(leaf[...,None],(.13,.29,.45),(.64,.66,.67)))),np.where(leaf,0,.04)-.02*panel+.04*knob,.1,.42,.12)
    s=(Y*22)%1;put('shutter',np.array((.58,.61,.62))*(.72+.30*np.sin(s*3.1416))[...,None],.03*np.sin(s*3.1416),.3,.40,.16)
    box=np.maximum(np.abs(X-.5),np.abs(Y-.5));gap=(np.abs(X-.5)<.006)|(np.abs(box-.44)<.006);lamp=((X-.62)**2+(Y-.80)**2<.0008);put('cabinet',np.where(gap[...,None],(.10,.10,.11),np.where(lamp[...,None],(.10,.55,.20),(.50,.55,.52))),np.where(gap,-.02,0),.2,.42,.15)
    g=((X*16)%1<.62)&((Y*16)%1<.62);put('grate',np.where(g[...,None],(.025,.025,.028),(.36,.37,.38)),np.where(g,-.03,0),.6,.40,.2)
    return rgb,nor,metal,smooth
MAPS={'cladding':cladding,'roof':roof,'concrete':concrete,'sheet':sheet}
if __name__=='__main__':
    folder=Path(sys.argv[1]);folder.mkdir(parents=True,exist_ok=True)
    for name,make in MAPS.items():
        rng=np.random.default_rng(2027+len(name));save(folder,name,*make());print(name)
    Image.fromarray(np.vstack([np.hstack([np.asarray(Image.open(folder/(n+s+'.png')).convert('RGB').resize((512,512))) for s in ('','_n')]) for n in MAPS])).save(folder/'overview.png')
