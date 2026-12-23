import sys,os,math,numpy as np
exec(open(os.path.join(os.environ['SPM_TOOL'],'layers.py'),encoding='utf-8').read())
PPU=float(CFG.get('ppu',48.0))
if 'bounds' in CFG: X0,X1,Y0,Y1=CFG['bounds']
else:
    _P=np.array([v[0] for k,L in layers.items() if k not in CFG.get('skip_layers',[]) for t,_ in L for v in t])
    X0,Y0=_P[:,0].min()-1,_P[:,1].min()-1; X1,Y1=_P[:,0].max()+1,_P[:,1].max()+1
W=int(round((X1-X0)*PPU)); H=int(round((Y1-Y0)*PPU))
def scr(p): return np.array([(p[0]-X0)*PPU,(Y1-p[1])*PPU])
def tri_affine(tri):
    # screen = A @ [u,v,1]
    U=np.array([[v[2][0],v[2][1],1.0] for v in tri]); S=np.array([scr(v[0]) for v in tri])
    if abs(np.linalg.det(U))<1e-9:   # texture squashed to a line/point on this triangle: least-squares mapping (still drawn)
        return np.linalg.lstsq(U,S,rcond=None)[0].T
    return np.linalg.solve(U,S).T  # 2x3
def _auto_order(names):
    # back to front: area-weighted median depth; layers within 0.25 units of each other are one "plane", bigger ones go below
    st=[]
    for n in names:
        z=[];a=[]
        for t,_ in layers[n]:
            P=np.array([v[0] for v in t]); a.append(abs((P[1,0]-P[0,0])*(P[2,1]-P[0,1])-(P[2,0]-P[0,0])*(P[1,1]-P[0,1]))/2); z.append(P[:,2].mean())
        z=np.array(z); a=np.array(a)+1e-9; o=np.argsort(z); cw=np.cumsum(a[o])/a.sum()
        st.append((float(z[o][min(np.searchsorted(cw,0.5),len(z)-1)]),float(a.sum()),n))
    st.sort(); groups=[]
    for zm,ar,n in st:
        if groups and zm-groups[-1][-1][0]<=0.25: groups[-1].append((zm,ar,n))
        else: groups.append([(zm,ar,n)])
    return [n for g in groups for zm,ar,n in sorted(g,key=lambda x:-x[1])]
_names=[n for n in layers if n not in CFG.get('skip_layers',[])]
if CFG.get('order') and all(n in CFG['order'] for n in _names): ORDER=[n for n in CFG['order'] if n in _names]
else: ORDER=_auto_order(_names)
parts=[]
for pname in ORDER:
    groups=[]  # each: dict(tex, A, tris, z)
    for tri,tex in layers[pname]:
        S=[scr(v[0]) for v in tri]
        area=abs((S[1][0]-S[0][0])*(S[2][1]-S[0][1])-(S[2][0]-S[0][0])*(S[1][1]-S[0][1]))/2
        if area<0.5: continue
        z=sum(v[0][2] for v in tri)/3
        A=tri_affine(tri) if tex else None
        if tex and A is None: continue
        g=None
        for cand in reversed(groups[-6:]):
            if cand['tex']!=tex: continue
            if tex is None or max(np.abs(cand['A']@np.array([v[2][0],v[2][1],1.0])-scr(v[0])).max() for v in tri)<0.05:
                g=cand; break
        if g is None:
            g=dict(tex=tex,A=A,tris=[],z=[]); groups.append(g)
        g['tris'].append(tri); g['z'].append(z)
    parts.append((pname,groups))
if __name__=='__main__':
    tot=0
    for pname,groups in parts:
        print(pname,len(groups),[ (g['tex'],len(g['tris'])) for g in groups][:12])
        tot+=len(groups)
    print('total elements',tot)
