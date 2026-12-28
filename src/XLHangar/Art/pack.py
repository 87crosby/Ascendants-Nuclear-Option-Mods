"""Pack shapes and surface maps into the one file the plugin reads: python -B pack.py <texture folder> <XLHangar.xlh>
XLH2 | int count | parts: name, points, float3 place, float3 normal, float2 uv, sections: material, triangles | int count | maps: name, width, height, format, levels, bytes. Gzip around it all."""
import gzip,struct,sys,hashlib
from pathlib import Path
import numpy as np
from PIL import Image
sys.path.append('D:/C17-work/lib')
from model import build,MATERIALS
sys.path.insert(0,str(Path(__file__).resolve().parents[3]/'C-17'/'Source'))
from compress_maps import Encoder,levels                       # own block compressor, shared with the aircraft mods
KIND={'':('BC7',0),'_n':('BC5',1),'_m':('BC7L',2)}
text=lambda s:struct.pack('<i',len(s))+s.encode()
folder,out=Path(sys.argv[1]),Path(sys.argv[2]);o=[b'XLH2'];P=build();o.append(struct.pack('<i',len(P)))
for name,m in P.items():
    v,n,t=(np.array(a,'<f4') for a in (m.v,m.n,m.t));f=[(MATERIALS.index(k),np.array(q,'<i4').reshape(-1)) for k,q in m.f.items() if q]
    if name=='collision':                                       # places only, corners shared, one section
        v,ix=np.unique(np.round(v,3),axis=0,return_inverse=True);f=[(3,ix.reshape(-1).astype('<i4')[f[0][1]])];n=np.zeros_like(v);t=np.zeros((len(v),2),'<f4')
    e=v[f[0][1]].reshape(-1,3,3);assert np.isfinite(v).all() and np.isfinite(n).all()
    o+=[text(name),struct.pack('<i',len(v)),np.hstack([v,n,t]).astype('<f4').tobytes(),struct.pack('<i',len(f))]
    for k,q in f:o+=[struct.pack('<ii',k,len(q)),q.astype('<i4').tobytes()]
enc=Encoder();names=[k+s for k in ('cladding','roof','concrete','sheet') for s in KIND];o.append(struct.pack('<i',len(names)))
for name in names:
    kind,code=next(KIND[s] for s in ('_n','_m','') if name.endswith(s));a=np.asarray(Image.open(folder/(name+'.png')).convert('RGBA'))[::-1]
    L=[enc.level(l,kind) for l in levels(a,kind)];raw=b''.join(L);o+=[text(name),struct.pack('<iiii',a.shape[1],a.shape[0],code,len(L)),struct.pack('<i',len(raw)),raw]
data=gzip.compress(b''.join(o),6,mtime=0);out.parent.mkdir(parents=True,exist_ok=True);out.write_bytes(data);print(out,round(len(data)/1e6,1),'MB',hashlib.sha256(data).hexdigest()[:12])
