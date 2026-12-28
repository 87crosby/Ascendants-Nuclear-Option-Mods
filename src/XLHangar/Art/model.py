"""Shape of the XL Hangar, all from code. Metres, x right, y up, z towards the door (the axes of the game).

An arched main hall of 132 x 120 m with lattice trusses, two low side aisles, a portal with four telescoping door leaves per side (eight in all)
that slide into pockets beside the opening, a ridge ventilator, a rear gallery and an apron. Clear opening 120 x 32 m.
build() returns {part name: Mesh}. 'collision' is one closed set of boxes, 'leaf' is one door leaf around its own centre."""
import math
import numpy as np
from textures import CELL,TILE
MATERIALS=['cladding','roof','concrete','sheet','lamp']
HALF,CLEAR,F=60.,32.,.10                                     # half opening, clear height, floor above the origin
WALL,EAVE,CROWN,DEEP=66.,36.5,46.,60.                        # outer wall, eaves, crown of the arch, half depth
RAD=(WALL**2+(CROWN-EAVE)**2)/(2*(CROWN-EAVE));CY=CROWN-RAD   # the arch is one circle through both eaves and the crown
arch=lambda x,down=0.:CY+math.sqrt((RAD-down)**2-x*x)
LEAF,TRACKS=(15.4,31.75,.42),(56.95,57.65,58.35,59.05)        # one leaf, the four rails
class Mesh:
    def __init__(self):self.v=[];self.n=[];self.t=[];self.f={m:[] for m in MATERIALS}
    def quad(self,mat,p,out,uv):
        """Four corners in order around the face; out: the side it is seen from."""
        p=[np.asarray(q,float) for q in p];n=np.cross(p[1]-p[0],p[2]-p[0]);n+=np.cross(p[2]-p[0],p[3]-p[0]);l=np.linalg.norm(n)
        if l<1e-9:return
        n/=l
        if n@np.asarray(out,float)<0:p=p[::-1];uv=uv[::-1];n=-n
        i=len(self.v);self.v+=p;self.n+=[n]*4;self.t+=list(uv);self.f[mat]+=[(i,i+1,i+2),(i,i+2,i+3)]
    def tiled(self,mat,p,out,turn=False,shift=(0,0)):
        """Texture in metres: v along the first edge, u along the second (turn swaps them)."""
        p=[np.asarray(q,float) for q in p];s=TILE[mat];a,b=np.linalg.norm(p[1]-p[0]),np.linalg.norm(p[2]-p[1]);c=np.linalg.norm(p[3]-p[2])
        uv=[(0,0),(0,a),(b,a if turn is None else c),(b,0)];uv=[((x+shift[0])/s,(y+shift[1])/s) for x,y in uv]
        self.quad(mat,p,out,[(y,x) for x,y in uv] if turn else uv)
    def cell(self,name,p,out,part=(0,0,1,1)):
        i,j=CELL[name];m=.012;f=lambda x,y:((i+m+(1-2*m)*x)/4,1-(j+1-m-(1-2*m)*y)/4);x0,y0,x1,y1=part
        self.quad('sheet',p,out,[f(x0,y0),f(x0,y1),f(x1,y1),f(x1,y0)])
    def box(self,name,lo,hi,skip='',tile=None):
        """Axis box; name is a sheet cell, or tile a repeating surface. skip: faces left out, e.g. '-y+z'."""
        a,b=np.minimum(lo,hi),np.maximum(lo,hi)
        for ax in range(3):
            for s in (-1,1):
                if ('+' if s>0 else '-')+'xyz'[ax] in skip:continue
                up=1 if ax!=1 else (2 if b[2]-a[2]>=b[0]-a[0] else 0);side=3-ax-up;c=(b if s>0 else a)[ax];o=np.zeros(3);o[ax]=s
                def P(u,w):
                    q=np.zeros(3);q[ax]=c;q[up]=u;q[side]=w;return q
                p=[P(a[up],a[side]),P(b[up],a[side]),P(b[up],b[side]),P(a[up],b[side])]
                if tile:self.tiled(tile,p,o,shift=(a[side],a[up]))
                else:self.cell(name,p,o)
    def beam(self,name,p,q,w,h=None,ends=False,wide=(0,0,1)):
        """Straight member of w x h from p to q; wide: the direction its width w lies in."""
        p,q=np.asarray(p,float),np.asarray(q,float);h=h or w;d=(q-p)/np.linalg.norm(q-p);s=np.asarray(wide,float);s=s-d*(s@d);s/=np.linalg.norm(s);u=np.cross(d,s)
        c=[(-s*w-u*h)/2,(s*w-u*h)/2,(s*w+u*h)/2,(-s*w+u*h)/2]
        for i in range(4):a,b=c[i],c[(i+1)%4];self.cell(name,[p+a,q+a,q+b,p+b],a+b)
        if ends:self.cell(name,[p+x for x in c],-d);self.cell(name,[q+x for x in c],d)
def xs(a,b,step):n=max(1,math.ceil(abs(b-a)/step-1e-6));return [a+(b-a)*i/n for i in range(n+1)]
SIDES=(-1,1)
def shell(m):
    """What is also seen from far away: ground, walls, roofs, portal."""
    # ground: one hall slab, one apron, a ramp in front; skirts reach 5 m down for uneven sites
    for x0,x1,z0,z1 in ((-WALL,WALL,-DEEP,DEEP),(-65,65,DEEP,120)):
        m.quad('concrete',[(x0,F,z0),(x0,F,z1),(x1,F,z1),(x1,F,z0)],(0,1,0),[(x/20,z/20) for x,z in ((x0,z0),(x0,z1),(x1,z1),(x1,z0))])
    m.quad('concrete',[(-65,F,120),(-65,F-.30,124),(65,F-.30,124),(65,F,120)],(0,1,0),[(-3.25,6),(-3.25,6.2),(3.25,6.2),(3.25,6)])
    for s in SIDES:
        m.tiled('concrete',[(65*s,-5,60),(65*s,F,60),(65*s,F,120),(65*s,-5,120)],(s,0,0));m.quad('concrete',[(65*s,-5,120),(65*s,F,120),(65*s,F-.3,124),(65*s,-5,124)],(s,0,0),[(0,0),(0,.25),(.2,.24),(.2,0)])
        m.quad('concrete',[(66*s,F,-56),(66*s,F,60),(78*s,F,60),(78*s,F,-56)],(0,1,0),[(3.3,-2.8),(3.3,3),(3.9,3),(3.9,-2.8)])
        m.tiled('concrete',[(78.4*s,-5,-56.4),(78.4*s,.5,-56.4),(78.4*s,.5,60.4),(78.4*s,-5,60.4)],(s,0,0));m.tiled('concrete',[(78.4*s,-5,-56.4),(78.4*s,.5,-56.4),(66*s,.5,-56.4),(66*s,-5,-56.4)],(0,0,-1))
        m.tiled('concrete',[(65*s,-5,60.4),(65*s,.5,60.4),(78.4*s,.5,60.4),(78.4*s,-5,60.4)],(0,0,1));m.tiled('concrete',[(65*s,F,60),(65*s,.5,60),(65*s,.5,60.4),(65*s,F,60.4)],(-s,0,0))
        m.quad('concrete',[(65*s,.5,60),(65*s,.5,60.4),(78.4*s,.5,60.4),(78.4*s,.5,60)],(0,1,0),[(0,0),(0,.02),(.67,.02),(.67,0)])
    for s in SIDES:m.tiled('concrete',[(66*s,-5,-60),(66*s,.5,-60),(66*s,.5,-56.4),(66*s,-5,-56.4)],(s,0,0))
    m.tiled('concrete',[(-66,-5,-60),(-66,.5,-60),(66,.5,-60),(66,-5,-60)],(0,0,-1));m.tiled('concrete',[(-65,-5,124),(-65,F-.3,124),(65,F-.3,124),(65,-5,124)],(0,0,1))
    # long walls: outside above the aisles, inside with a concrete base
    for s in SIDES:
        for z0,z1 in zip(xs(-60,56.3,12)[:-1],xs(-60,56.3,12)[1:]):
            m.tiled('cladding',[(66*s,0,z0),(66*s,EAVE+.2,z0),(66*s,EAVE+.2,z1),(66*s,0,z1)],(s,0,0),shift=(z0,0))
            m.tiled('cladding',[(65.6*s,3,z0),(65.6*s,EAVE-.2,z0),(65.6*s,EAVE-.2,z1),(65.6*s,3,z1)],(-s,0,0),shift=(z0,3))
        m.tiled('concrete',[(65.35*s,F,-59.6),(65.35*s,3,-59.6),(65.35*s,3,56.3),(65.35*s,F,56.3)],(-s,0,0));m.quad('concrete',[(65.35*s,3,-59.6),(65.35*s,3,56.3),(65.6*s,3,56.3),(65.6*s,3,-59.6)],(0,1,0),[(0,0),(5.8,0),(5.8,.02),(0,.02)])
    # arched roof, 26 facets, outside and inside, with verges
    a=xs(-67.4,67.4,5.2);r=lambda x,d:arch(x,d)
    for x0,x1 in zip(a[:-1],a[1:]):
        for z0,z1 in ((-61,-20),(-20,20),(20,60.9)):
            m.tiled('roof',[(x0,r(x0,0),z0),(x1,r(x1,0),z0),(x1,r(x1,0),z1),(x0,r(x0,0),z1)],(0,1,0),shift=(z0,x0*1.02))
            m.tiled('cladding',[(x0,r(x0,.45),z0),(x1,r(x1,.45),z0),(x1,r(x1,.45),z1),(x0,r(x0,.45),z1)],(0,-1,0),shift=(z0,x0*1.02))
        for z,o in ((-61,-1),(60.9,1)):m.cell('dark',[(x0,r(x0,.55),z),(x0,r(x0,-.12),z),(x1,r(x1,-.12),z),(x1,r(x1,.55),z)],(0,0,o))
    for s in SIDES:m.cell('zinc',[(67.4*s,r(67.4,.55),-61),(67.4*s,r(67.4,-.1),-61),(67.4*s,r(67.4,-.1),60.9),(67.4*s,r(67.4,.55),60.9)],(s,0,0))
    # gables: the back wall full height, the front above the door girder
    g=xs(-66,66,5.5)
    for x0,x1 in zip(g[:-1],g[1:]):
        for z,o,base,mat in ((-60,-1,0,'cladding'),(-59.6,1,3,'cladding'),(60,1,EAVE-.6,'cladding'),(56.3,-1,EAVE-1.2,'cladding')):
            m.quad(mat,[(x0,base,z),(x0,arch(x0,.44),z),(x1,arch(x1,.44),z),(x1,base,z)],(0,0,o),[(x0/6,base/6),(x0/6,arch(x0)/6),(x1/6,arch(x1)/6),(x1/6,base/6)])
        m.tiled('concrete',[(x0,F,-59.35),(x0,3,-59.35),(x1,3,-59.35),(x1,F,-59.35)],(0,0,1),shift=(x0,0));m.quad('concrete',[(x0,3,-59.6),(x0,3,-59.35),(x1,3,-59.35),(x1,3,-59.6)],(0,1,0),[(0,0),(0,.02),(.27,.02),(.27,0)])
    # daylight bands: back gable, front gable, roof
    for x in range(-48,48,6):
        for z,o in ((-60.07,-1),(-59.53,1)):m.cell('daylight',[(x+.15,23,z),(x+.15,29,z),(x+5.85,29,z),(x+5.85,23,z)],(0,0,o))
    for s in SIDES:
        for x0,x1 in ((16,21),(38,43)):
            for z in range(-54,54,12):
                for d,o in ((-.07,1),(.50,-1)):m.cell('daylight',[(x0*s,r(x0,d),z),(x1*s,r(x1,d),z),(x1*s,r(x1,d),z+10),(x0*s,r(x0,d),z+10)],(0,o,0))
    # ridge ventilator
    for s in SIDES:
        for z0,z1 in zip(xs(-50,50,5)[:-1],xs(-50,50,5)[1:]):m.cell('louvre',[(3*s,45.7,z0),(3*s,47.8,z0),(3*s,47.8,z1),(3*s,45.7,z1)],(s,0,0))
        m.tiled('roof',[(0,49.0,-50.6),(3.7*s,47.75,-50.6),(3.7*s,47.75,50.6),(0,49.0,50.6)],(0,1,0));m.tiled('roof',[(0,48.9,-50.6),(3.7*s,47.65,-50.6),(3.7*s,47.65,50.6),(0,48.9,50.6)],(0,-1,0))
        m.quad('cladding',[(-3,45.6,50*s),(-3,47.9,50*s),(3,47.9,50*s),(3,45.6,50*s)],(0,0,s),[(0,0),(0,.4),(1,.4),(1,0)]);m.quad('cladding',[(-3,47.9,50*s),(0,48.95,50*s),(0,48.95,50*s),(3,47.9,50*s)],(0,0,s),[(0,0),(.5,.2),(.5,.2),(1,0)])
    # portal: girder over the door, pockets beside it
    m.box('steel',(-HALF,CLEAR+.15,56.3),(HALF,EAVE-.5,60.25),'-x+x-y')
    for z0,z1 in ((56.3,56.65),(57.25,57.4),(57.95,58.1),(58.65,58.8),(59.35,60.25)):m.box('dark',(-HALF,CLEAR,z0),(HALF,CLEAR+.4,z1),'+y-x+x')
    m.cell('dark',[(-HALF,CLEAR+.38,56.3),(HALF,CLEAR+.38,56.3),(HALF,CLEAR+.38,60.2),(-HALF,CLEAR+.38,60.2)],(0,-1,0))
    for s in SIDES:
        for z,o,x0,x1,y0 in ((60,1,60.6,78,F),(59.75,-1,60.6,77.7,F),(56.3,-1,60.6,66,3),(56.3,-1,66,78,8),(56.6,1,60.6,77.7,F)):
            m.quad('cladding',[(x0*s,y0,z),(x0*s,EAVE+.3,z),(x1*s,EAVE+.3,z),(x1*s,y0,z)],(0,0,o),[(x0/6,y0/6),(x0/6,EAVE/6),(x1/6,EAVE/6),(x1/6,y0/6)])
        for x,o in ((78,s),(77.7,-s)):m.quad('cladding',[(x*s,0,56.3),(x*s,EAVE+.3,56.3),(x*s,EAVE+.3,60),(x*s,0,60)],(o,0,0),[(0,0),(0,6),(.62,6),(.62,0)])
        m.tiled('concrete',[(60.6*s,F,56.05),(60.6*s,3,56.05),(65.5*s,3,56.05),(65.5*s,F,56.05)],(0,0,-1))
        m.box('zinc',(60*s,EAVE+.25,56.0),(78.3*s,EAVE+.55,60.3),'')
        for z0,z1 in ((56.05,56.65),(59.70,60.3)):m.box('steel',(60*s,F,z0),(60.75*s,CLEAR+.2,z1),'-y+y')     # jambs
        for y in range(0,3):m.box('hazard',(59.97*s,F+2*y,59.68),(60.78*s,F+2*y+2,60.33),'-y+y-z'+('+x' if s>0 else '-x'))
def aisles(m):
    for s in SIDES:
        o=(s,0,0);z=xs(-56,56.3,7.02)
        for i,(z0,z1) in enumerate(zip(z[:-1],z[1:])):
            m.tiled('cladding',[(78*s,.4,z0),(78*s,9.3,z0),(78*s,9.3,z1),(78*s,.4,z1)],o,shift=(z0,0))
            m.tiled('roof',[(65.9*s,11.8,z0),(78.6*s,9.2,z0),(78.6*s,9.2,z1),(65.9*s,11.8,z1)],(0,1,0),shift=(z0,0));m.tiled('roof',[(78*s,9.2,z0),(78.6*s,9.08,z0),(78.6*s,9.08,z1),(78*s,9.2,z1)],(0,-1,0))
        m.quad('cladding',[(78*s,.4,-56),(78*s,9.3,-56),(66*s,11.75,-56),(66*s,.4,-56)],(0,0,-1),[(0,.07),(0,1.55),(2,1.95),(2,.07)])
def detail(m):
    """Only drawn from nearby: steelwork, gallery, fittings, floor paint."""
    # lattice trusses every 10 m on box columns
    n=xs(-64.6,64.6,5.0);top=[(x,arch(x,.80)) for x in n];low=[(x*.985,arch(x,3.0)) for x in n]
    for k in range(12):
        z=-55+10*k
        for c,w in ((top,.34),(low,.38)):
            for p,q in zip(c[:-1],c[1:]):m.beam('steel',(*p,z),(*q,z),w)
        for i,(p,q) in enumerate(zip(top,low)):
            m.beam('steel',(*p,z),(*q,z),.17)
            if i<len(top)-1:
                a,b=(q,top[i+1]) if (i<len(top)//2) else (p,low[i+1]);m.beam('steel',(*a,z),(*b,z),.17)
        for s in SIDES:
            for dz in (-.32,.32):m.box('steel',(64.0*s,F,z+dz-.07),(65.3*s,35.4,z+dz+.07),'-y+y')
            m.box('steel',(64.55*s,F,z-.26),(64.75*s,35.4,z+.26),'-y+y-z+z');m.box('hazard',(63.93*s,F,z-.42),(65.32*s,F+1.6,z+.42),'-y'+('+x' if s>0 else '-x'))
    for x in xs(-60,60,8):m.beam('zinc',(x,arch(x,.58),-59.6),(x,arch(x,.58),56.3),.16,.24,wide=(1,0,0))
    for s in SIDES:
        for z in (-55,45):                                     # bracing in the end bays
            for y0,y1 in ((3,18),(18,33)):m.beam('zinc',(64.6*s,y0,z),(64.6*s,y1,z+10),.14,wide=(1,0,0));m.beam('zinc',(64.6*s,y1,z),(64.6*s,y0,z+10),.14,wide=(1,0,0))
        for y in (12,24):m.box('steel',(64.5*s,y,-59.6),(64.8*s,y+.3,56.3),'-z+z')
        for y,w in ((6.2,.22),(6.7,.14),(7.0,.14)):m.box('zinc' if w<.2 else 'red',((65.6-.1)*s,y,-58),((65.6-.1-w)*s,y+w,54),'')
        for z in (-46,-25,-4,17,38):
            m.box('cabinet',(65.3*s,F+.1,z),(64.75*s,F+2.2,z+1.6),'-y');m.box('red',(65.3*s,F+1,z+2.4),(64.95*s,F+1.9,z+3.3),'');m.cell('door',[(65.28*s,F,z+5),(65.28*s,F+2.5,z+5),(65.28*s,F+2.5,z+6.5),(65.28*s,F,z+6.5)],(-s,0,0))
    # rear gallery
    m.box('grate',(-60,11.8,-59.6),(60,12.0,-57.5),'-z-x+x');m.box('steel',(-60,11.4,-57.75),(60,11.85,-57.5),'-x+x')
    for x in xs(-60,60,3):
        m.box('yellow',(x-.03,12,-57.6),(x+.03,13.1,-57.54),'-y')
        if abs(x)%12<.1:m.beam('steel',(x,9.6,-59.5),(x,11.5,-57.7),.18,wide=(1,0,0));m.box('steel',(x-.12,9.4,-59.6),(x+.12,11.8,-59.42),'')
    for y in (12.55,13.08):m.box('yellow',(-60,y,-57.6),(60,y+.05,-57.54),'-x+x')
    for i in range(24):y=F+.5*i;m.box('grate',(52-.55*i,y,-59.3),(52-.55*i+.62,y+.06,-58.0),'')           # stairs up to it
    for z in (-59.3,-58.0):m.beam('yellow',(52.6,.1,z),(39.1,11.9,z),.10,.32,wide=(0,0,1));m.beam('yellow',(52.6,1.2,z),(39.1,13.0,z),.05,wide=(0,0,1))
    # roller gate and doors in the back wall
    for z,o in ((-60.06,-1),(-59.29,1)):
        for x0 in (-9,-3,3):m.cell('shutter',[(x0,F,z),(x0,8,z),(x0+6,8,z),(x0+6,F,z)],(0,0,o))
        for x in (-30,30):m.cell('door',[(x,F,z),(x,2.6,z),(x+1.5,2.6,z),(x+1.5,F,z)],(0,0,o))
    for x in (-9.3,9):m.box('hazard',(x,F,-60.35),(x+.3,8.2,-59.95),'-y+z')
    m.box('steel',(-9.3,8,-60.6),(9.3,8.6,-59.95),'+z')
    # outside of the aisles
    for s in SIDES:
        o=(s,0,0);x=78.05*s
        for i,z in enumerate(xs(-54,51,7)):
            m.cell('window',[(x,5.6,z),(x,7.9,z),(x,7.9,z+4.6),(x,5.6,z+4.6)],o);m.box('zinc',(78*s,5.4,z-.1),(78.2*s,5.6,z+4.7),'')
            if i in (2,6,10,13):m.cell('shutter',[(x,.45,z),(x,4.9,z),(x,4.9,z+4.6),(x,.45,z+4.6)],o);m.box('yellow',(78.4*s,.5,z-.5),(78.75*s,1.6,z-.2),'-y');m.box('yellow',(78.4*s,.5,z+4.8),(78.75*s,1.6,z+5.1),'-y')
            elif i in (1,8,12):m.cell('door',[(x,.5,z+1),(x,2.9,z+1),(x,2.9,z+2.5),(x,.5,z+2.5)],o);m.box('dark',(78*s,3.1,z+.7),(79*s,3.2,z+2.8),'')
            elif i in (4,9):m.cell('louvre',[(x,1.6,z+.8),(x,4.2,z+.8),(x,4.2,z+3.8),(x,1.6,z+3.8)],o)
            if i%3==0:m.box('zinc',(78*s,.5,z-1.2),(78.22*s,9.1,z-.98),'-y+y')
        m.box('zinc',(78.45*s,8.95,-56.3),(78.75*s,9.2,56.3),'')
        for z in (-40,-8,24,44):m.box('zinc',(70*s,10.6,z),(74*s,12.6,z+5),'-y');m.box('louvre',(69.95*s,11.2,z+.4),(74.05*s,12.3,z+4.6),'-y+y-z+z');m.box('dark',(71.2*s,12.6,z+1.4),(72.8*s,12.9,z+3.4),'-y')
        # eaves gutter and downpipes of the hall
        m.box('zinc',(67.35*s,35.5,-61),(67.75*s,35.95,60.9),'')
        for z in xs(-58,54,16):m.box('zinc',(66*s,11.5,z),(66.25*s,35.6,z+.25),'-y')
    # stiffeners, sign and stripe on the portal
    for x in xs(-60,60,6):m.box('steel',(x-.12,CLEAR+.2,60.2),(x+.12,EAVE-.5,60.42),'-z')
    m.box('yellow',(-HALF,33.4,60.24),(HALF,34.0,60.29),'-z-x+x')
    z=60.14
    def bar(p,q,w):m.beam('white',(*p,z),(*q,z),.08,w,True)
    bar((5.4,38.2),(1.6,43.4),1.05);bar((5.4,43.4),(1.6,38.2),1.05);bar((-1.4,37.9),(-1.4,43.7),1.05);bar((-.9,38.4),(-5.2,38.4),1.05)   # read from the apron: left is +x
    for s in SIDES:
        for x in (16,24,32,40):m.cell('daylight',[(x*s,37.4,60.07),(x*s,40.0,60.07),((x+5)*s,40.0,60.07),((x+5)*s,37.4,60.07)],(0,0,1))
        for y in (10,20,30):m.box('steel',(60.75*s,y,60),(78*s,y+.35,60.18),'-z')
        m.cell('door',[(70*s,F,60.08),(70*s,2.7,60.08),(71.6*s,2.7,60.08),(71.6*s,F,60.08)],(0,0,1));m.box('dark',(69.6*s,2.85,60),(72*s,2.95,61),'-z')
        m.box('dark',(63*s,33.2,60.2),(65.6*s,34.4,61.1),'-z')                                                # flood light housing
        for x in (66,68.4):m.box('yellow',(x*s-.12,.5,61.2),(x*s+.12,1.6,61.44),'-y')
    # rails in the threshold and paint on the floor
    P=.012
    def paint(name,x0,x1,z0,z1,y=F+P):m.cell(name,[(x0,y,z0),(x0,y,z1),(x1,y,z1),(x1,y,z0)],(0,1,0))
    for t in TRACKS:paint('dark',-HALF,HALF,t-.09,t+.09)
    paint('grate',-HALF,HALF,60.35,60.95)
    for z0,z1 in zip(xs(-46,120,8)[:-1],xs(-46,120,8)[1:]):paint('yellow',-.15,.15,z0,z1,F+2*P)
    for z in (-46,-36,-26,-16):paint('yellow',-3,3,z-.15,z+.15,F+2*P)
    for s in SIDES:
        for z0,z1 in zip(xs(-56,56,4)[:-1],xs(-56,56,4)[1:]):paint('red' if round(z0/4)%2 else 'white',57.4*s,57.7*s,z0,z1)
        for z0,z1 in zip(xs(62,119,6)[:-1],xs(62,119,6)[1:]):paint('white',63.6*s,63.9*s,z0,z1);paint('yellow',55*s,55.15*s,z0,z1)
        for z in range(-52,52,8):paint('yellow',58.2*s,63.4*s,z,z+.12)
    for x in range(-60,60,4):paint('hazard',x,x+4,55.3,56.0)
def lamps():
    """Glowing faces under the ceiling lamps, on the material of the game's own mesh lights."""
    m,h=Mesh(),[]
    for z in range(-50,51,20):
        for x in (-45,-27,-9,9,27,45):
            y=arch(x,3.55);h.append((x,y,z));m.quad('lamp',[(x-.9,y-.21,z-.3),(x-.9,y-.21,z+.3),(x+.9,y-.21,z+.3),(x+.9,y-.21,z-.3)],(0,-1,0),[(0,0),(0,1),(1,1),(1,0)])
    for s in SIDES:m.quad('lamp',[(63.2*s,33.3,61.12),(63.2*s,34.3,61.12),(65.4*s,34.3,61.12),(65.4*s,33.3,61.12)],(0,0,1),[(0,0),(0,1),(1,1),(1,0)])
    return m,h
def leaf():
    """One door leaf, centre at the origin."""
    m=Mesh();w,h,t=LEAF;x,y,z=w/2,h/2,t/2
    for s in SIDES:
        m.quad('cladding',[(-x,-y+1.3,z*s),(-x,y-1,z*s),(x,y-1,z*s),(x,-y+1.3,z*s)],(0,0,s),[(-x/6,0),(-x/6,h/6),(x/6,h/6),(x/6,0)])
        for a,b in ((-x,-x+.45),(x-.45,x)):m.box('steel',(a,-y,z*s),(b,y,(z+.09)*s),'-z' if s>0 else '+z')
        for b in (-y+1.3,-y+7.2,-y+13.1,-y+19.0,-y+26.9,y-.5):m.box('steel',(-x+.45,b,z*s),(x-.45,b+.32,(z+.07)*s),('-z' if s>0 else '+z')+'-x+x')
        for k in range(4):m.cell('hazard',[(-x+k*w/4,-y,(z+.02)*s),(-x+k*w/4,-y+1.3,(z+.02)*s),(-x+(k+1)*w/4,-y+1.3,(z+.02)*s),(-x+(k+1)*w/4,-y,(z+.02)*s)],(0,0,s))
        for k in range(3):m.cell('daylight',[(-x+.9+k*4.6,-y+19.6,(z+.03)*s),(-x+.9+k*4.6,-y+26.6,(z+.03)*s),(-x+.9+k*4.6+4.4,-y+26.6,(z+.03)*s),(-x+.9+k*4.6+4.4,-y+19.6,(z+.03)*s)],(0,0,s))
        m.cell('steel',[(-x,y-1,(z)*s),(-x,y,z*s),(x,y,z*s),(x,y-1,z*s)],(0,0,s))
    m.box('dark',(-x,-y,-z),(x,y,z),'-z+z');return m
def collision():
    m=Mesh();B=lambda lo,hi:m.box('steel',lo,hi)
    B((-78.4,-5,-60),(78.4,F,60.4));B((-65,-5,60.4),(65,F,120))
    def hexa(a,b,o=None):                                       # two quads of four corners each, joined
        c=(np.mean(a,0)+np.mean(b,0))/2
        for f in (a,b,*[[a[i],a[(i+1)%4],b[(i+1)%4],b[i]] for i in range(4)]):m.cell('steel',f,np.mean(np.asarray(f,float),0)-c)
    hexa([(-65,-5,120),(-65,F,120),(65,F,120),(65,-5,120)],[(-65,-5,124),(-65,F-.3,124),(65,F-.3,124),(65,-5,124)])
    B((-66,F,-60),(66,EAVE,-59.35));a=xs(-67.4,67.4,9.7)
    for x0,x1 in zip(a[:-1],a[1:]):
        hexa([(x0,arch(x0,.45),-61),(x0,arch(x0),-61),(x1,arch(x1),-61),(x1,arch(x1,.45),-61)],[(x0,arch(x0,.45),60.9),(x0,arch(x0),60.9),(x1,arch(x1),60.9),(x1,arch(x1,.45),60.9)])
        for z0,z1 in ((-60,-59.6),(56.3,60)):
            u0,u1=max(-66,x0),min(66,x1);hexa([(u0,EAVE-1,z0),(u0,arch(u0,.4),z0),(u1,arch(u1,.4),z0),(u1,EAVE-1,z0)],[(u0,EAVE-1,z1),(u0,arch(u0,.4),z1),(u1,arch(u1,.4),z1),(u1,EAVE-1,z1)])
    B((-HALF,CLEAR,56.05),(HALF,EAVE,60.3));B((-3.5,45.5,-50.6),(3.5,48.8,50.6))
    for s in SIDES:
        B((64.0*s,F,-59.6),(66*s,EAVE,56.3));B((60*s,F,59.7),(78*s,EAVE+.5,60.3));B((60*s,F,56.05),(78*s,EAVE+.5,56.65));B((77.7*s,F,56.6),(78*s,EAVE,59.8))
        hexa([(66*s,F,-56),(66*s,11.8,-56),(78.3*s,9.25,-56),(78.3*s,F,-56)],[(66*s,F,56.2),(66*s,11.8,56.2),(78.3*s,9.25,56.2),(78.3*s,F,56.2)])
    B((-60,11.4,-59.4),(60,13.1,-57.5));return m
def build():
    out={}
    m=Mesh();shell(m);aisles(m);out['far']=m
    b=Mesh()                                                    # warning lamps beside the door, they blink while it moves
    for s in SIDES:
        for y in (4.5,31):b.box('white',(60.95*s,y,60.3),(61.35*s,y+.4,60.62),'-z')
    b.f['lamp']=b.f.pop('sheet');b.f['sheet']=[];out['beacons']=b
    lamp,where=lamps();n=Mesh();detail(n)
    for x,y,z in where:n.box('zinc',(x-1,y-.2,z-.38),(x+1,y+.12,z+.38),'');n.box('dark',(x-.03,y+.1,z-.03),(x+.03,arch(x,.6),z+.03),'-y+y')
    out['near']=n;out['lamps']=lamp;out['leaf']=leaf();out['collision']=collision();return out
if __name__=='__main__':
    for k,m in build().items():
        v=np.array(m.v);print(f'{k:10} {len(v):6} points {sum(map(len,m.f.values())):6} triangles  x {v[:,0].min():.1f}..{v[:,0].max():.1f}  y {v[:,1].min():.1f}..{v[:,1].max():.1f}  z {v[:,2].min():.1f}..{v[:,2].max():.1f}',{a:len(b) for a,b in m.f.items() if b})
