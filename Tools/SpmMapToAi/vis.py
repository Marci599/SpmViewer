import os,sys,math,numpy as np,cv2
src=open(os.path.join(os.environ['SPM_TOOL'],'elements.py'),encoding='utf-8').read().replace("for cand in reversed(groups[-6:]):","for cand in reversed(groups):").split("if __name__")[0]
exec(src)
SS=2
def opaque(g):
    C=np.array([v[1] for t in g['tris'] for v in t])
    if C[:,3].min()<0.99: return False
    if g['tex'] is None: return True
    t=mp.tex[g['tex']]; th,tw=t.shape[:2]
    uv=np.array([v[2] for tt in g['tris'] for v in tt])
    x0=int(np.floor(uv[:,0].min()*tw))-1; x1=int(np.ceil(uv[:,0].max()*tw))+1
    y0=int(np.floor(uv[:,1].min()*th))-1; y1=int(np.ceil(uv[:,1].max()*th))+1
    if (x1-x0)*(y1-y0)>4e6: return t[...,3].min()>0.99
    a=t[np.arange(y0,y1)%th][:,np.arange(x0,x1)%tw][...,3]
    return a.min()>0.99
def tri_area(S): return abs((S[1][0]-S[0][0])*(S[2][1]-S[0][1])-(S[2][0]-S[0][0])*(S[1][1]-S[0][1]))/2
# triangle-level painter order inside each part (parts themselves stack in ORDER); a mapping group is kept if any of its triangles shows
order=[]
for pi,(pname,groups) in enumerate(parts):
    tl=[]
    for gi,g in enumerate(groups):
        for t in g['tris']: tl.append((sum(v[0][2] for v in t)/3,gi,t))
    tl.sort(key=lambda x:x[0])
    for z,gi,t in tl: order.append((pi,gi,t))
OPQ={}
cov=np.zeros((H*SS,W*SS),bool)
res={}
for pi,gi,t in reversed(order):
    g=parts[pi][1][gi]
    if (pi,gi) not in OPQ: OPQ[(pi,gi)]=opaque(g)
    p=np.array([scr(v[0]) for v in t])
    bx0=max(0,int(p[:,0].min()*SS)-1); by0=max(0,int(p[:,1].min()*SS)-1); bx1=min(W*SS,int(p[:,0].max()*SS)+2); by1=min(H*SS,int(p[:,1].max()*SS)+2)
    v0=res.get((pi,gi),(0,0,OPQ[(pi,gi)]))
    if bx1<=bx0 or by1<=by0: res[(pi,gi)]=v0; continue
    m=np.zeros((by1-by0,bx1-bx0),np.uint8); cv2.fillPoly(m,[np.round((p*SS-[bx0,by0])*16).astype(np.int32)],1,shift=4)
    m=m.astype(bool); sub=cov[by0:by1,bx0:bx1]
    vis=(m&~sub).sum()/SS/SS
    if OPQ[(pi,gi)]: sub|=m
    res[(pi,gi)]=(v0[0]+vis,v0[1]+tri_area(p),OPQ[(pi,gi)])
for pi,(pname,groups) in enumerate(parts):
    for gi in range(len(groups)): res.setdefault((pi,gi),(0,0,False))
import pickle; pickle.dump(res,open(os.path.join(os.environ['SPM_WORK'],'vis.pkl'),'wb'))
v=np.array([r[0] for r in res.values()]); a=np.array([r[1] for r in res.values()])
print('elements',len(v),'visible>=1px',(v>=1).sum(),'vis 0',(v==0).sum(),'0<vis<1',((v>0)&(v<1)).sum(),'opaque',sum(r[2] for r in res.values()))
for t in (1,5,20,100,1000,5000): print(t,(v>=t).sum())
