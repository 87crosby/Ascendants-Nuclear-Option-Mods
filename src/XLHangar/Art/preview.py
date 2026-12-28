"""Pictures of the hangar without the game: python -B preview.py <texture folder> <out.png> [open 0..1]   (needs moderngl). Back faces are left out, as in the game."""
import sys
from pathlib import Path
import numpy as np
from PIL import Image
sys.path.append('D:/C17-work/lib')
import moderngl as gl
from model import build,LEAF,TRACKS,F,MATERIALS
folder,out=Path(sys.argv[1]),sys.argv[2];opened=float(sys.argv[3]) if len(sys.argv)>3 else .7
TINT={'door':(.62,.74,.86)}
W,H=1280,720
c=gl.create_standalone_context(require=330);c.enable(gl.DEPTH_TEST|gl.CULL_FACE);c.front_face='cw'
pg=c.program(vertex_shader='#version 330\nin vec3 p,n;in vec2 t;uniform mat4 M;uniform vec3 at;out vec3 w,N;out vec2 uv;void main(){w=p+at;N=n;uv=t;gl_Position=M*vec4(w,1);}',
fragment_shader='''#version 330
in vec3 w,N;in vec2 uv;uniform sampler2D A,B,C;uniform vec3 eye,tint;uniform int lamp;out vec4 o;
void main(){if(lamp>0){o=vec4(1,.95,.8,1);return;}
 vec3 dp=dFdx(w),dq=dFdy(w);vec2 du=dFdx(uv),dv=dFdy(uv);vec3 n=normalize(N);vec3 T=normalize(dp*dv.y-dq*du.y+1e-9);if(du.x*dv.y-dv.x*du.y<0.)T=-T;T=normalize(T-n*dot(T,n));vec3 S=cross(n,T);
 if(dot(S,dq*du.x-dp*dv.x)*(du.x*dv.y-dv.x*du.y)<0.)S=-S;
 vec3 m=texture(B,uv).xyz*2.-1.;n=normalize(T*m.x+S*m.y+n*m.z);vec3 a=pow(texture(A,uv).rgb,vec3(2.2))*tint;float s=texture(C,uv).a;
 vec3 L=normalize(vec3(.45,.62,.55)),V=normalize(eye-w),R=normalize(L+V);bool in_=abs(w.x)<65.5&&abs(w.z)<59.5&&w.y<46.&&w.y>.0&&dot(N,vec3(-w.x,0,-w.z))>=0.;
 float sun=in_?.0:max(dot(n,L),0.)*1.9;vec3 amb=mix(vec3(.30,.29,.27),vec3(.50,.58,.70),n.y*.5+.5)*(in_?.62:.75);if(in_)amb+=vec3(1.,.93,.75)*(.25+.35*max(-n.y,0.)*0.+.4*max(n.y,0.))*.6;
 float g=pow(max(dot(n,R),0.),mix(8.,160.,s*s))*s*(in_?.12:.6);vec3 q=a*(amb+sun)+g;q=q/(1.+q*.35)*1.1;float f=1.-exp(-length(eye-w)*.0009);o=vec4(pow(mix(q,vec3(.62,.70,.80),f),vec3(1/2.2)),1);}''')
def tex(n,comp):
    im=np.asarray(Image.open(folder/n).convert('RGBA'))[::-1];t=c.texture(im.shape[1::-1],4,im.tobytes());t.build_mipmaps();t.filter=(gl.LINEAR_MIPMAP_LINEAR,gl.LINEAR);t.anisotropy=8;return t
T={m:[tex(m+s+'.png',0) for s in ('','_n','_m')] for m in ('cladding','roof','concrete','sheet')}
P=build();V={}
for k in ('far','near','lamps','leaf'):
    m=P[k];d=np.hstack([np.array(m.v)*(1,1,1),np.array(m.n),np.array(m.t)]).astype('f4');b=c.buffer(d.tobytes())
    V[k]={mat:c.vertex_array(pg,[(b,'3f 3f 2f','p','n','t')],c.buffer(np.array(f,'i4').tobytes())) for mat,f in m.f.items() if f}
def look(eye,at,fov):
    eye,at=np.array(eye,float),np.array(at,float);f=at-eye;f/=np.linalg.norm(f);r=np.cross((0,1,0),f);r/=np.linalg.norm(r);u=np.cross(f,r)     # left-handed, z forward
    v=np.eye(4);v[0,:3],v[1,:3],v[2,:3]=r,u,f;v[:3,3]=-v[:3,:3]@eye;n,z=.3,3000.;s=1/np.tan(np.radians(fov)/2);p=np.zeros((4,4));p[0,0]=s*H/W;p[1,1]=s;p[2,2]=(z+n)/(z-n);p[2,3]=-2*z*n/(z-n);p[3,2]=1
    return (p@v).T.astype('f4').tobytes()
VIEWS=[((150,42,215),(0,12,40),42),((-170,70,-150),(0,14,0),42),((20,9,150),(-6,17,30),55),((35,7,50),(-20,14,-50),62),((-48,14,-52),(20,14,40),62),((88,5,30),(76,5,-10),60)]
ms=c.framebuffer([c.renderbuffer((W,H),4,samples=4)],c.depth_renderbuffer((W,H),samples=4));fb=c.framebuffer([c.texture((W,H),4)]);pics=[]
def draw(k,at=(0,0,0),tint=None):
    pg['at'].value=at
    for mat,va in V[k].items():
        pg['lamp'].value=int(mat=='lamp');pg['tint'].value=tint if tint and mat=='cladding' else (1,1,1)
        if mat!='lamp':
            for i,t in enumerate(T[mat]):t.use(i)
        va.render()
for eye,at,fov in VIEWS:
    ms.use();c.clear(.62,.70,.80);pg['M'].write(look(eye,at,fov));pg['eye'].value=eye
    for i,n in enumerate('ABC'):pg[n].value=i
    for k in ('far','near','lamps'):draw(k)
    for s in (-1,1):
        for i in range(4):
            x0=15*i+7.5;draw('leaf',(s*(x0+(69.0-x0)*opened),F+.08+LEAF[1]/2,TRACKS[i]),TINT['door'])
    c.copy_framebuffer(fb,ms);pics.append(np.frombuffer(fb.read(components=3),'u1').reshape(H,W,3)[::-1])
Image.fromarray(np.vstack([np.hstack(pics[i:i+2]) for i in (0,2,4)])).save(out);print('ok')
