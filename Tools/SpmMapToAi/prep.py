# Shared setup: geometry groups, raw textures, crops, helpers.
import os,sys,math,json,pickle,collections,numpy as np,cv2
from PIL import Image
src=open(os.path.join(os.environ['SPM_TOOL'],'elements.py'),encoding='utf-8').read().replace("for cand in reversed(groups[-6:]):","for cand in reversed(groups):").split("if __name__")[0]
exec(src)
exec(open(os.path.join(os.environ['SPM_TOOL'],'grow.py'),encoding='utf-8').read())
VIS=pickle.load(open(os.path.join(os.environ['SPM_WORK'],'vis.pkl'),'rb'))
OUT=os.environ['SPM_OUT']
for sub in ('textures','sheets'): os.makedirs(f'{OUT}/{sub}',exist_ok=True)
GROW=0.5; LIMIT_PT=15000
def key(p): return (round(p[0]*20),round(p[1]*20))
def r3(v): return [round(float(x),3) for x in v]
def ccw(P):
    P=[list(p) for p in P]
    a=sum(P[i][0]*P[(i+1)%len(P)][1]-P[(i+1)%len(P)][0]*P[i][1] for i in range(len(P)))
    return P if a>0 else P[::-1]
# ---- raw textures + derived crops (raw texels, wrapped, no resampling); every crop is regenerated from textures/ by update_textures.py
sheets={}
def crop_file(tex,x0,x1,y0,y1):
    t=(mp.tex[tex]*255+0.5).astype(np.uint8); th,tw=t.shape[:2]
    if not os.path.exists(f'{OUT}/textures/{tex}.png'): Image.fromarray(t,'RGBA').save(f'{OUT}/textures/{tex}.png',dpi=(72,72))
    k=f'{tex}_{x0%tw}_{y0%th}_{x1-x0}x{y1-y0}'
    if k not in sheets:
        arr=np.ascontiguousarray(t[np.arange(y0,y1)%th][:,np.arange(x0,x1)%tw]); fp=f'{OUT}/sheets/{k}.png'
        if not (os.path.exists(fp) and np.array_equal(np.asarray(Image.open(fp).convert('RGBA')),arr)):   # keep unchanged files (no 'links modified' prompts)
            Image.fromarray(arr,'RGBA').save(fp,dpi=(72,72))
        sheets[k]=dict(tex=tex,x=int(x0%tw),y=int(y0%th),w=int(x1-x0),h=int(y1-y0),tw=int(tw),th=int(th))
    return f'sheets/{k}.png'
# ---- per-triangle colour: exact 2-stop linear gradients (vertex colours are collinear in colour space), else subdivide
def tri_grads(P,C,depth=0):
    M=C-C.mean(0); s=np.linalg.svd(M,compute_uv=False)
    if (len(s)>1 and s[1]>=1.2/255) and depth<3:
        m01=(P[0]+P[1])/2; m12=(P[1]+P[2])/2; m20=(P[2]+P[0])/2; c01=(C[0]+C[1])/2; c12=(C[1]+C[2])/2; c20=(C[2]+C[0])/2
        out=[]
        for PP,CC in (([P[0],m01,m20],[C[0],c01,c20]),([m01,P[1],m12],[c01,C[1],c12]),([m20,m12,P[2]],[c20,c12,C[2]]),([m01,m12,m20],[c01,c12,c20])):
            out+=tri_grads(np.array(PP),np.array(CC),depth+1)
        return out
    u,sv,vt=np.linalg.svd(M); d=vt[0]; sp=M@d
    if np.ptp(sp)<0.5/255: return [dict(pts=ccw([r3(p) for p in grow(P,GROW)]),solid=r3(C.mean(0)))]
    i0,i1=int(np.argmin(sp)),int(np.argmax(sp)); ca,cb=C[i0],C[i1]
    s=(sp-sp[i0])/(sp[i1]-sp[i0])  # 0..1 at the vertices
    X=np.c_[P,np.ones(3)]
    gx,gy,h=np.linalg.solve(X,s); g=np.array([gx,gy]); gg=g@g
    c=P.mean(0); sc=g@c+h
    p0=c+(0-sc)*g/gg; p1=c+(1-sc)*g/gg
    return [dict(pts=ccw([r3(p) for p in grow(P,GROW)]),c0=r3(ca),c1=r3(cb),p0=r3(p0),p1=r3(p1))]
def tex_gradient(gt,A,tex):
    # texture squashed to (almost) a line: sample it along the direction where the texture changes -> multi-stop linear gradient
    t=mp.tex[tex]
    J=np.linalg.inv(A[:,:2])                       # screen -> uv
    u_,sv,vt=np.linalg.svd(J); d=vt[0]            # screen direction of fastest uv change
    P=np.array([scr(v[0]) for tt in gt for v in tt]); c=P.mean(0)
    pr=(P-c)@d; a,b=pr.min()-1,pr.max()+1
    n=max(2,min(256,int((b-a)*2)+2))
    ts=np.linspace(0,1,n); pts=c+np.outer(a+(b-a)*ts,d)
    uv=(J@(pts-A[:,2]).T).T
    col=sample(t,uv[:,0],uv[:,1])
    keep=[0]
    for i in range(1,n-1):   # drop stops that linear interpolation reproduces
        j=keep[-1]; k=i+1
        f=(ts[i]-ts[j])/(ts[k]-ts[j]); 
        if np.abs(col[j]+(col[k]-col[j])*f-col[i]).max()>0.6/255: keep.append(i)
    keep.append(n-1)
    stops=[[round(float(ts[i])*100,3)]+[round(float(x)*255,2) for x in col[i][:3]]+[round(float(col[i][3])*100,1)] for i in keep]
    if all(st[1:]==stops[0][1:] for st in stops): return dict(kind='flat',rgba=stops[0][1:])
    return dict(kind='grad',p0=r3(c+a*d),p1=r3(c+b*d),stops=stops)
def alpha_contours(im):
    # outline of the texture's opaque part (alpha >= 0.5 after bilinear filtering), in document coordinates
    a=np.asarray(Image.open(f"{OUT}/{im['file']}"))[...,3].astype(np.float32)/255
    if a.min()>=0.5: return None
    U=4
    big=cv2.resize(np.pad(a,1,mode='edge'),None,fx=U,fy=U,interpolation=cv2.INTER_LINEAR)
    m=(big>=0.5).astype(np.uint8)
    cs,hier=cv2.findContours(m,cv2.RETR_CCOMP,cv2.CHAIN_APPROX_SIMPLE)
    M=im['M']; out=[]
    for c in cs:
        c=cv2.approxPolyDP(c,0.6,True).reshape(-1,2).astype(float)
        if len(c)<3: continue
        p=(c+0.5)/U-1   # back to image pixels
        x=M[0]*p[:,0]+M[1]*p[:,1]+M[2]; y=M[3]*p[:,0]+M[4]*p[:,1]+M[5]
        out.append([[round(float(u),3),round(float(v),3)] for u,v in zip(x,y)])
    return out
def poly_area(a): return 0.5*sum(a[i][0]*a[(i+1)%len(a)][1]-a[(i+1)%len(a)][0]*a[i][1] for i in range(len(a)))
def bridge_poly(outer,holes):
    # one polygon: holes joined to the outline by zero-width cuts (renders and clips like a shape with holes)
    cur=list(outer); so=poly_area(cur)>0
    for h in sorted(holes,key=lambda h:-abs(poly_area(h))):
        h=list(h)
        if (poly_area(h)>0)==so: h.reverse()
        A=np.array(cur); B=np.array(h)
        d=((A[:,None,:]-B[None,:,:])**2).sum(-1); i,j=np.unravel_index(np.argmin(d),d.shape)
        cur=cur[:i+1]+[h[(j+k)%len(h)] for k in range(len(h)+1)]+cur[i:]
    return cur
def tex_has_alpha(tex): return mp.tex[tex][...,3].min()<0.999
def grown_tris(tris,tex,d):
    rt=[]
    for t in tris:
        S=np.array([scr(v[0]) for v in t]); (ax,ay),(bx,by),(cx_,cy_)=S; den=(by-cy_)*(ax-cx_)+(cx_-bx)*(ay-cy_)
        if abs(den)<1e-9: continue
        nv=[]
        for (px,py) in grow(S,d):
            w0=((by-cy_)*(px-cx_)+(cx_-bx)*(py-cy_))/den; w1=((cy_-ay)*(px-cx_)+(ax-cx_)*(py-cy_))/den; w2=1-w0-w1
            pos=(X0+px/PPU,Y1-py/PPU,sum(w*v[0][2] for w,v in zip((w0,w1,w2),t)))
            nv.append((pos,np.ones(4),sum(w*np.array(v[2]) for w,v in zip((w0,w1,w2),t))))
        for i in range(1,len(nv)-1): rt.append(((nv[0],nv[i],nv[i+1]),tex))
    return rt
def surface_alpha(T,tex,U=3,TH=0.2):
    # where the surface's texture is (mostly) opaque: the colour multiply is clipped to this, in document coordinates
    rt=grown_tris(T,tex,1.0)
    P=np.array([scr(v[0]) for t,_ in rt for v in t])
    x0=int(P[:,0].min())-2; x1=int(P[:,0].max())+3; y0=int(P[:,1].min())-2; y1=int(P[:,1].max())+3
    img=render(mp,rt,(x1-x0)*U,(y1-y0)*U,X0+x0/PPU,Y1-y0/PPU,PPU*U)
    m=(img[...,3]>=TH).astype(np.uint8)
    if m.all(): return None
    cs,hier=cv2.findContours(m,cv2.RETR_CCOMP,cv2.CHAIN_APPROX_SIMPLE)
    def conv(c):
        c=cv2.approxPolyDP(c,0.6,True).reshape(-1,2).astype(float)
        return ((c+0.5)/U+[x0,y0]).tolist() if len(c)>=3 else None
    out=[]
    for i,c in enumerate(cs):
        if hier[0][i][3]!=-1: continue          # holes are handled with their outer contour
        outer=conv(c)
        if not outer: continue
        holes=[conv(cs[k]) for k in range(len(cs)) if hier[0][k][3]==i]
        out.append([[round(u,3),round(v,3)] for u,v in bridge_poly(outer,[h for h in holes if h])])
    stat['alpha points']+=sum(len(o) for o in out)
    return out
nras=0
def raster_fallback(tris,tex,name):
    global nras
    rt=[]
    for t in tris:
        S=np.array([scr(v[0]) for v in t]); (ax,ay),(bx,by),(cx_,cy_)=S; den=(by-cy_)*(ax-cx_)+(cx_-bx)*(ay-cy_)
        if abs(den)<1e-9: continue
        nv=[]
        for (px,py) in grow(S,1.0):
            w0=((by-cy_)*(px-cx_)+(cx_-bx)*(py-cy_))/den; w1=((cy_-ay)*(px-cx_)+(ax-cx_)*(py-cy_))/den; w2=1-w0-w1
            pos=(X0+px/PPU,Y1-py/PPU,sum(w*v[0][2] for w,v in zip((w0,w1,w2),t)))
            nv.append((pos,np.ones(4),sum(w*np.array(v[2]) for w,v in zip((w0,w1,w2),t))))
        for i in range(1,len(nv)-1): rt.append(((nv[0],nv[i],nv[i+1]),tex))
    P=np.array([scr(v[0]) for t,_ in rt for v in t])
    x0=int(P[:,0].min())-1; x1=int(P[:,0].max())+2; y0=int(P[:,1].min())-1; y1=int(P[:,1].max())+2
    img=render(mp,rt,x1-x0,y1-y0,X0+x0/PPU,Y1-y0/PPU,PPU)
    nras+=1; fn=f'raster/{name}_{nras:03d}.png'
    Image.fromarray(np.clip(img*255+0.5,0,255).astype(np.uint8),'RGBA').save(f'{OUT}/{fn}',dpi=(72,72))
    return dict(file=fn,iw=x1-x0,ih=y1-y0,M=[1,0,x0,0,1,y0])

# every raw texture as a png (the tiles link to these via textures/_pad, made by update_textures.py)
_orig={}
for _n,_t in mp.tex.items():
    _a=(_t*255+0.5).astype(np.uint8); _orig[_n]=[int(_a.shape[1]),int(_a.shape[0])]
    if not os.path.exists(f'{OUT}/textures/{_n}.png'): Image.fromarray(_a,'RGBA').save(f'{OUT}/textures/{_n}.png',dpi=(72,72))
