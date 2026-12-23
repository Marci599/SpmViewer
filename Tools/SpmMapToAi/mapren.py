import sys,os,struct,math,numpy as np
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from mapdat import MapDat
import tpl

def euler(rx,ry,rz):
    rx,ry,rz=[math.radians(a) for a in (rx,ry,rz)]
    cx,sx,cy,sy,cz,sz=math.cos(rx),math.sin(rx),math.cos(ry),math.sin(ry),math.cos(rz),math.sin(rz)
    Rx=np.array([[1,0,0],[0,cx,-sx],[0,sx,cx]]); Ry=np.array([[cy,0,sy],[0,1,0],[-sy,0,cy]]); Rz=np.array([[cz,-sz,0],[sz,cz,0],[0,0,1]])
    return Rz@Ry@Rx

class Map:
    def __init__(s,folder):
        s.m=m=MapDat(folder+'/map.dat'); s.B=m.B; s.d=m.d
        vt=m.tables['vcd_table']
        s.POS=m.u(vt); s.NRM=m.u(vt+4); s.ncol=m.u(vt+8); s.COL=[m.u(vt+12),m.u(vt+16)]
        s.ntc=m.u(vt+20); s.TC=[m.u(vt+24+4*i) for i in range(8)]
        s.posfrac=m.u(vt+68); s.tcfrac=[m.u(vt+72+4*i) for i in range(8)]
        t=open(folder+'/texture.tpl','rb').read()
        tt=m.tables['texture_table']; names=[m.str(m.u(tt+4+4*i)) for i in range(m.u(tt))]
        s.tex={n:tpl.decode(t,i).astype(np.float32)/255 for i,n in enumerate(names)}
        s.objs=m.objects(); s.by={o['addr']:o for o in s.objs}
    def world(s,o):
        M=np.eye(4)
        chain=[]
        p=o
        while p: chain.append(p); p=s.by.get(p['parent'])
        for q in reversed(chain):
            L=np.eye(4); L[:3,:3]=euler(*q['rot'])@np.diag(q['scale']); L[:3,3]=q['tr']
            M=M@L
        return M
    def triangles(s,o):
        m=s.m; d=s.d; B=s.B; M=s.world(o); out=[]
        for mt,me in o['meshes']:
            mat=m.material(mt) if mt else ('none',0xffffffff,0,[])
            texname=mat[3][0] if mat[3] else None
            mcol=np.array([(mat[1]>>24)&255,(mat[1]>>16)&255,(mat[1]>>8)&255,mat[1]&255],np.float32)/255
            mask=m.u(me+8); bits=[b for b in range(32) if mask>>b&1]; na=len(bits)
            n=m.u(me+4)
            for k in range(n):
                p=m.u(me+16+8*k); prim=d[B+p]; cnt=struct.unpack_from('>H',d,B+p+1)[0]
                vs=[]
                for v in range(cnt):
                    idx=dict(zip(bits,struct.unpack_from('>%dH'%na,d,B+p+3+2*na*v)))
                    pos=np.array(struct.unpack_from('>3h',d,B+s.POS+4+6*idx[0]),np.float64)/(1<<s.posfrac)
                    wp=(M@np.append(pos,1))[:3]
                    col=np.frombuffer(d[B+s.COL[0]+4+4*idx[2]:B+s.COL[0]+8+4*idx[2]],np.uint8).astype(np.float32)/255 if 2 in idx else mcol
                    tc=np.array(struct.unpack_from('>2h',d,B+s.TC[0]+4+4*idx[4]),np.float32)/(1<<s.tcfrac[0]) if 4 in idx else np.zeros(2,np.float32)
                    vs.append((wp,col,tc))
                if prim==0x98:
                    for i in range(cnt-2):
                        tri=(vs[i],vs[i+1],vs[i+2]) if i%2==0 else (vs[i+1],vs[i],vs[i+2])
                        out.append((tri,texname))
                elif prim==0x90:
                    for i in range(0,cnt-2,3): out.append(((vs[i],vs[i+1],vs[i+2]),texname))
                elif prim==0xa0:
                    for i in range(1,cnt-1): out.append(((vs[0],vs[i],vs[i+1]),texname))
        return out

def sample(tex,u,v):
    H,W=tex.shape[:2]
    x=u*W-0.5; y=v*H-0.5
    x0=np.floor(x).astype(int); y0=np.floor(y).astype(int); fx=(x-x0)[...,None]; fy=(y-y0)[...,None]
    x0%=W; y0%=H; x1=(x0+1)%W; y1=(y0+1)%H
    return (tex[y0,x0]*(1-fx)*(1-fy)+tex[y0,x1]*fx*(1-fy)+tex[y1,x0]*(1-fx)*fy+tex[y1,x1]*fx*fy)

def render(mp,tris,W,H,ox,oy,ppu,canvas=None):
    acc=np.zeros((H,W,4),np.float32) if canvas is None else canvas
    tris=sorted(tris,key=lambda t:sum(v[0][2] for v in t[0])/3)  # far (small z) first
    for tri,texname in tris:
        S=[((v[0][0]-ox)*ppu,(oy-v[0][1])*ppu) for v in tri]
        xs=[p[0] for p in S]; ys=[p[1] for p in S]
        x0=max(0,int(math.floor(min(xs)))); x1=min(W-1,int(math.ceil(max(xs)))); y0=max(0,int(math.floor(min(ys)))); y1=min(H-1,int(math.ceil(max(ys))))
        if x0>x1 or y0>y1: continue
        (ax,ay),(bx,by),(cx,cy)=S
        den=(by-cy)*(ax-cx)+(cx-bx)*(ay-cy)
        if abs(den)<1e-9: continue
        Y,X=np.mgrid[y0:y1+1,x0:x1+1]; X=X+0.5; Y=Y+0.5
        w0=((by-cy)*(X-cx)+(cx-bx)*(Y-cy))/den; w1=((cy-ay)*(X-cx)+(ax-cx)*(Y-cy))/den; w2=1-w0-w1
        ins=(w0>=-1e-4)&(w1>=-1e-4)&(w2>=-1e-4)
        if not ins.any(): continue
        w=[w0[ins],w1[ins],w2[ins]]
        col=sum(wi[:,None]*v[1] for wi,v in zip(w,tri))
        if texname and texname in mp.tex:
            tc=sum(wi[:,None]*v[2] for wi,v in zip(w,tri))
            col=col*sample(mp.tex[texname],tc[:,0],tc[:,1])
        sa=col[:,3:4]
        dst=acc[y0:y1+1,x0:x1+1][ins]
        da=dst[:,3:4]; oa=sa+da*(1-sa)
        oc=(col[:,:3]*sa+dst[:,:3]*da*(1-sa))/np.maximum(oa,1e-6)
        blk=acc[y0:y1+1,x0:x1+1]; blk[ins]=np.concatenate([oc,oa],1)
    return acc
