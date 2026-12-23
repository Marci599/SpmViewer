# "Human" Illustrator version: per surface one clean outline, the raw texture tiled in a grid of linked copies,
# one colour overlay (flat colour or one linear/radial gradient).
import os,sys,math,json,collections,re
exec(open(os.path.join(os.environ['SPM_TOOL'],'prep.py'),encoding='utf-8').read())
LIM=15000; TOL=float(os.environ.get('TOL','0.1'))
def fit_affine(tris):
    U=np.array([[v[2][0],v[2][1],1.0] for t in tris for v in t]); S=np.array([scr(v[0]) for t in tris for v in t])
    A,_,_,_=np.linalg.lstsq(U,S,rcond=None); A=A.T
    return A, float(np.abs(U@A.T-S).max())
REL=float(os.environ.get('TEXEL_TOL','0.25'))
def texel_px(A,tex):
    th,tw=mp.tex[tex].shape[:2]
    return min(np.hypot(A[0,0],A[1,0])/tw, np.hypot(A[0,1],A[1,1])/th)
def squashed_uv(tris,tex):
    th,tw=mp.tex[tex].shape[:2]; uv=np.array([v[2] for t in tris for v in t])
    return np.ptp(uv[:,0])*tw<0.75 or np.ptp(uv[:,1])*th<0.75
def clusters(tris_by_group,groups):
    # merge mapping groups that one regular texture grid reproduces to within a quarter texel
    # (the game's UVs drift a little from quad to quad; nobody would see the difference, but a person would lay one grid)
    items=sorted(tris_by_group.items(),key=lambda kv:-len(kv[1])); out=[]
    for gi,tl in items:
        tex=groups[gi]['tex']
        for c in out:
            A,e=fit_affine(c['tris']+tl)
            if e<=max(0.1,min(1.0,REL*texel_px(A,tex))) and not squashed_uv(c['tris']+tl,tex): c['tris']+=tl; c['A']=A; break
        else:
            A,e=fit_affine(tl); out.append(dict(tris=list(tl),A=A))
    return out
def squashed(cl,tex):
    """a texture squashed to (almost) one texel in one direction: the texture is drawn exactly along the other direction,
    and the single texel column/row is stretched across the block; squashed both ways = one colour stretched over the block"""
    t_=mp.tex[tex]; th,tw=t_.shape[:2]; size=(tw,th)
    uv=np.array([v[2] for tt in cl['tris'] for v in tt]); PP=np.array([scr(v[0]) for tt in cl['tris'] for v in tt])
    sq=[np.ptp(uv[:,k])*size[k]<0.75 for k in (0,1)]
    lo=[0,0]; n=[0,0]
    for k in (0,1):
        if sq[k]: lo[k]=int(np.floor(uv[:,k].mean()*size[k])); n[k]=1
        else: lo[k]=int(np.floor(uv[:,k].min()*size[k]+1e-3))-1; n[k]=int(np.ceil(uv[:,k].max()*size[k]-1e-3))+1-lo[k]
    f=crop_file(tex,lo[0],lo[0]+n[0],lo[1],lo[1]+n[1])
    if not sq[0] and not sq[1]:   # just huge tiles: the used texel range as one crop, placed exactly
        A=cl['A']
        M=[A[0,0]/tw,A[0,1]/th,A[0,0]*lo[0]/tw+A[0,1]*lo[1]/th+A[0,2],A[1,0]/tw,A[1,1]/th,A[1,0]*lo[0]/tw+A[1,1]*lo[1]/th+A[1,2]]
        return dict(file=f,iw=n[0],ih=n[1],tiles=[[round(float(x),5) for x in M]])
    if sq[0] and sq[1]:   # one texel: its colour stretched over the block's box
        bx0,by0=PP.min(0)-2; bx1,by1=PP.max(0)+2
        return dict(file=f,iw=n[0],ih=n[1],tiles=[[round(float((bx1-bx0)/n[0]),5),0,round(float(bx0),5),0,round(float((by1-by0)/n[1]),5),round(float(by0),5)]])
    k=0 if sq[0] else 1; o=1-k
    X=np.c_[PP,np.ones(len(PP))]; g,_,_,_=np.linalg.lstsq(X,uv[:,o],rcond=None)                   # t = g . screen + h (the textured axis)
    gg=g[:2]; a_o=gg/max(gg@gg,1e-12)                                                            # screen step per unit of t, along its gradient
    d=np.array([-gg[1],gg[0]])/max(np.hypot(*gg),1e-9)                                           # across: t is constant this way
    ext=np.ptp(PP@d)+4
    A=np.zeros((2,3)); A[:,o]=a_o; A[:,k]=d*ext*size[k]
    uc=(lo[k]+0.5)/size[k]
    # origin: a point where t=0, centred across the block
    p0=-g[2]*a_o; pd=PP@d; p0=p0+d*((pd.min()+pd.max())/2-p0@d)   # centred on the block's extent across (not on the vertex mean, which can leave one end uncovered)
    A[:,2]=p0-A[:,k]*uc
    M=[A[0,0]/tw,A[0,1]/th,A[0,0]*lo[0]/tw+A[0,1]*lo[1]/th+A[0,2],A[1,0]/tw,A[1,1]/th,A[1,0]*lo[0]/tw+A[1,1]*lo[1]/th+A[1,2]]
    return dict(file=f,iw=n[0],ih=n[1],tiles=[[round(float(x),5) for x in M]])
def tiles_for(cl,tex):
    t=mp.tex[tex]; th,tw=t.shape[:2]; A=cl['A']
    uv=np.array([v[2] for tt in cl['tris'] for v in tt])
    iu0,iv0=np.floor(uv.min(0)+1e-4).astype(int); iu1,iv1=np.ceil(uv.max(0)-1e-4).astype(int)
    iu1=max(iu1,iu0+1); iv1=max(iv1,iv0+1)
    # tile size on screen
    corners=np.array([[0,0,1],[1,0,1],[1,1,1],[0,1,1]],float); Pc=(A@corners.T).T
    if np.ptp(Pc[:,0])*(iu1-iu0)>LIM or np.ptp(Pc[:,1])*(iv1-iv0)>LIM or np.ptp(Pc[:,0])>LIM or np.ptp(Pc[:,1])>LIM: return None
    polys=[np.array([scr(v[0]) for v in tt],np.float32) for tt in cl['tris']]
    out=[]
    for iu in range(iu0,iu1):
        for iv in range(iv0,iv1):
            q=(A@np.array([[iu,iv,1],[iu+1,iv,1],[iu+1,iv+1,1],[iu,iv+1,1]],float).T).T.astype(np.float32)
            # keep tiles that touch the surface
            hit=False
            for p in polys:
                r,_=cv2.intersectConvexConvex(q,p)
                if r>0.01: hit=True; break
            if not hit: continue
            M=[A[0,0]/tw,A[0,1]/th,A[0,0]*iu+A[0,1]*iv+A[0,2],A[1,0]/tw,A[1,1]/th,A[1,0]*iu+A[1,1]*iv+A[1,2]]
            out.append([round(float(x),5) for x in M])
    return out
def fit_gradient(tris,use_alpha,SC=0.5):
    rt=[(t,None) for t in tris]
    P=np.array([scr(v[0]) for t in tris for v in t]); x0=int(P[:,0].min())-1; y0=int(P[:,1].min())-1; x1=int(P[:,0].max())+2; y1=int(P[:,1].max())+2
    w=max(2,int((x1-x0)*SC)); h=max(2,int((y1-y0)*SC))
    img=render(mp,rt,w,h,X0+x0/PPU,Y1-y0/PPU,PPU*SC)
    m=img[...,3]>0.05
    if m.sum()<3: return None
    ys,xs=np.nonzero(m); pts=np.c_[(xs+0.5)/SC+x0,(ys+0.5)/SC+y0]
    col=img[ys,xs] if use_alpha else img[ys,xs,:3]
    if np.abs(col-col.mean(0)).max()<2/255:
        c=col.mean(0); return dict(type='solid',rgb=r3(c[:3]*255),op=round(float(c[3])*100 if use_alpha else 100,1))
    def stops_for(t,n=14):
        lo,hi=np.percentile(t,0.5),np.percentile(t,99.5)
        if hi-lo<1e-6: hi=lo+1
        e=np.linspace(lo,hi,n+1); st=[]
        for i in range(n):
            s=(t>=e[i])&(t<=e[i+1])
            if s.sum(): st.append(((e[i]+e[i+1])/2,col[s].mean(0)))
        pos=np.array([s[0] for s in st]); cs=np.array([s[1] for s in st])
        pred=np.stack([np.interp(np.clip(t,pos[0],pos[-1]),pos,cs[:,k]) for k in range(cs.shape[1])],1)
        err=float(np.sqrt(((pred-col)**2).mean()))
        # drop stops that linear interpolation reproduces
        keep=[0]
        for i in range(1,len(pos)-1):
            j=keep[-1]; f=(pos[i]-pos[j])/(pos[i+1]-pos[j])
            if np.abs(cs[j]+(cs[i+1]-cs[j])*f-cs[i]).max()>1.5/255: keep.append(i)
        keep.append(len(pos)-1)
        return pos[keep],cs[keep],err,lo,hi
    X=np.c_[pts,np.ones(len(pts))]; G,_,_,_=np.linalg.lstsq(X,col,rcond=None)
    u,sv,vt=np.linalg.svd(G[:2].T); d=vt[0]   # screen direction of strongest change
    tl=pts@d; pl,cl_,el,lo,hi=stops_for(tl)
    lum=col[:,:3]@[0.3,0.59,0.11]; cen=pts[np.argmax(lum)]
    tr=np.linalg.norm(pts-cen,axis=1); pr,cr,er,lo2,hi2=stops_for(tr)
    def pack(pos,cs,lo,hi):
        return [[round(float((p-lo)/(hi-lo)*100),2)]+[round(float(x)*255,1) for x in c[:3]]+[round(float(c[3])*100 if use_alpha else 100,1)] for p,c in zip(pos,cs)]
    if er<el*0.85:
        return dict(type='rad',c=r3(cen),r=round(float(hi2),3),stops=pack(pr,cr,0.0,hi2),err=round(er*255,1))
    return dict(type='lin',p0=r3(pts.mean(0)+d*(lo-pts.mean(0)@d)),p1=r3(pts.mean(0)+d*(hi-pts.mean(0)@d)),stops=pack(pl,cl_,lo,hi),err=round(el*255,1))
def colour_regions(T,use_alpha,thr=float(os.environ.get('RTHR','8'))/255):
    # region growing over edge-adjacent triangles: a region stays while one linear gradient reproduces its vertex colours
    n=len(T); K=4 if use_alpha else 3
    V=[(np.array([scr(v[0]) for v in t]),np.array([v[1][:K] for v in t],float)) for t in T]
    adj=collections.defaultdict(set); E={}
    for i,t in enumerate(T):
        ks=[key(scr(v[0])) for v in t]
        for a_,b_ in ((0,1),(1,2),(2,0)):
            e=tuple(sorted((ks[a_],ks[b_])))
            if e in E: adj[i].add(E[e]); adj[E[e]].add(i)
            else: E[e]=i
    def ok(ids):
        P=np.concatenate([V[i][0] for i in ids]); C=np.concatenate([V[i][1] for i in ids])
        X=np.c_[P,np.ones(len(P))]; G,_,_,_=np.linalg.lstsq(X,C,rcond=None)
        g=G[:2].T
        if np.abs(g).max()<1e-9: d=np.array([1.0,0])
        else: d=np.linalg.svd(g)[2][0]
        t_=P@d; X1=np.c_[t_,np.ones(len(t_))]; H,_,_,_=np.linalg.lstsq(X1,C,rcond=None)
        return np.abs(X1@H-C).max()<=thr
    area=[abs(cv2.contourArea(V[i][0].astype(np.float32))) for i in range(n)]
    left=set(range(n)); out=[]
    while left:
        seed=max(left,key=lambda i:area[i]); reg=[seed]; left.discard(seed)
        fr=[k for k in adj[seed] if k in left]; tried=set()
        while fr:
            k=fr.pop(0)
            if k not in left or k in tried: continue
            if ok(reg+[k]):
                reg.append(k); left.discard(k); fr+=[q for q in adj[k] if q in left]
            else: tried.add(k)
        out.append([T[i] for i in reg])
    return out
import unicodedata
from PIL import Image
SSC=float(os.environ.get('SSC','0.5')); SHN=collections.Counter()
def slug(t): return re.sub(r'[^A-Za-z0-9]+','_',unicodedata.normalize('NFKD',t).encode('ascii','ignore').decode()).strip('_')
def shade_png(T,use_alpha,pi,pname,tname):
    if os.environ.get('DRY'): return dict(type='img')
    # the surface's vertex-colour shading as its own image (smooth, so half resolution is plenty), padded past the outline
    P=np.array([scr(v[0]) for t in T for v in t]); x0=math.floor(P[:,0].min())-4; y0=math.floor(P[:,1].min())-4; x1=math.ceil(P[:,0].max())+4; y1=math.ceil(P[:,1].max())+4
    w=max(2,int(math.ceil((x1-x0)*SSC))); h=max(2,int(math.ceil((y1-y0)*SSC)))
    args=(w,h,X0+x0/PPU,Y1-y0/PPU,PPU*SSC)
    cov=render(mp,[([(v[0],np.r_[v[1][:3],1.0],v[2]) for v in t],None) for t in T],*args)[...,3]>0.5
    img=render(mp,[(t,None) for t in T],*args)
    if not cov.any(): return None
    cov=cv2.erode(cov.astype(np.uint8),np.ones((3,3),np.uint8))>0 if cov.sum()>50 else cov
    _,lab=cv2.distanceTransformWithLabels((~cov).astype(np.uint8),cv2.DIST_L2,5,labelType=cv2.DIST_LABEL_PIXEL)
    ys,xs=np.nonzero(cov); src=np.zeros(lab.max()+1,int); src[lab[ys,xs]]=ys*w+xs
    flat=img.reshape(-1,4); out=flat[src[lab.reshape(-1)]].reshape(h,w,4)
    if not use_alpha: out[...,3]=1
    out=np.clip(out*255+0.5,0,255).astype(np.uint8)
    SHN[(pi,tname)]+=1
    rel=f'shading/{pi+1:02d}_{slug(pname)}/{tname}_{SHN[(pi,tname)]}.png'; fp=f'{OUT}/{rel}'; os.makedirs(os.path.dirname(fp),exist_ok=True)
    im=Image.fromarray(out,'RGBA'); import io; bio=io.BytesIO(); im.save(bio,'PNG',dpi=(72*SSC,72*SSC)); data_=bio.getvalue()
    if not (os.path.exists(fp) and open(fp,'rb').read()==data_): open(fp,'wb').write(data_)
    stat['shading png']+=1
    return dict(type='img',file=rel,iw=w,ih=h,M=[1/SSC,0,float(x0),0,1/SSC,float(y0)])
data=dict(W=W,H=H,X0=float(X0),Y1=float(Y1),PPU=float(PPU),parts=[]); stat=collections.Counter()
for pi,(pname,groups) in enumerate(parts):
    tris=[]
    for gi,g in enumerate(groups):
        if VIS[(pi,gi)][0]<1 and not (g['tex'] and tex_has_alpha(g['tex'])) and not os.environ.get('NOVIS'): continue   # hidden behind opaque geometry (see-through textures always kept)
        for t in g['tris']: tris.append((t,gi,g['tex']))
    par=list(range(len(tris)))
    def f(i):
        while par[i]!=i: par[i]=par[par[i]]; i=par[i]
        return i
    edges={}
    for i,(t,gi,tex) in enumerate(tris):
        ks=[key(scr(v[0])) for v in t]
        for a,b in ((0,1),(1,2),(2,0)):
            e=(tex,)+tuple(sorted((ks[a],ks[b])))
            if e in edges: par[f(i)]=f(edges[e])
            else: edges[e]=i
    comps=collections.defaultdict(list)
    for i in range(len(tris)): comps[f(i)].append(i)
    surfs=[]
    def overlaps(A,B):
        for t in A:
            pa=np.array([scr(v[0]) for v in t],np.float32)
            for u in B:
                pb=np.array([scr(v[0]) for v in u],np.float32)
                if pa[:,0].max()<pb[:,0].min() or pb[:,0].max()<pa[:,0].min() or pa[:,1].max()<pb[:,1].min() or pb[:,1].max()<pa[:,1].min(): continue
                r,_=cv2.intersectConvexConvex(pa,pb)
                if r>0.5: return True
        return False
    work=[]
    for c in comps.values():
        tex=tris[c[0]][2]
        if not tex: work.append((tex,[tris[i][0] for i in c],None)); continue
        byg=collections.defaultdict(list)
        for i in c: byg[tris[i][1]].append(tris[i][0])
        cls=clusters(byg,groups)
        cls.sort(key=lambda cl:np.mean([v[0][2] for t in cl['tris'] for v in t]))   # far blocks first
        # a mesh that folds over itself becomes separate surfaces (each with its own transparency), stacked far to near
        packs=[[]]; acc=[]
        for cl in cls:
            if packs[-1] and overlaps(cl['tris'],acc): packs.append([]); acc=[]; stat['fold splits']+=1
            packs[-1].append(cl); acc=acc+cl['tris']
        for pk in packs: work.append((tex,[t for cl in pk for t in cl['tris']],pk))
    for tex,TT,cls in work:
        T=sorted(TT,key=lambda t:sum(v[0][2] for v in t))
        z=float(np.mean([v[0][2] for t in T for v in t])); C=np.array([v[1] for t in T for v in t])
        s=dict(tz=[float(np.mean([v[0][2] for v in t])) for t in T],name=tex or 'shape',tex=tex,z=z,outline=[ccw([r3(scr(v[0])) for v in t]) for t in T],blocks=[])
        alpha=C[:,3]; useA=np.ptp(alpha)>=0.02
        s['opacity']=1.0 if useA else float(alpha.mean())
        if tex:
            for cl in cls:
                _uv=np.array([v[2] for tt in cl['tris'] for v in tt]); _th,_tw=mp.tex[tex].shape[:2]
                tl=None if (np.ptp(_uv[:,0])*_tw<0.75 or np.ptp(_uv[:,1])*_th<0.75) else tiles_for(cl,tex)
                b=dict(clip=[ccw([r3(scr(v[0])) for v in t]) for t in cl['tris']] if len(cls)>1 else None)
                if tl is None:   # texture squashed to a line in one direction: exact along the other, one texel row/column across
                    b.update(squashed(cl,tex)); stat['stretched']+=1
                else:
                    th,tw=mp.tex[tex].shape[:2]
                    b.update(file=f'textures/{tex}.png',iw=tw,ih=th,tiles=tl); stat['tiles']+=len(tl)
                s['blocks'].append(b)
            # single-texel pieces of the same colour are one flat piece (like a person would draw one shape)
            mergedb=[]; byf={}
            for b in s['blocks']:
                if b['iw']==1 and b['ih']==1 and b['file'].startswith('sheets/'):
                    if b['file'] in byf:
                        m=byf[b['file']]; m['clip']=(m['clip'] or [])+(b['clip'] or []); continue
                    b=dict(b); byf[b['file']]=b
                mergedb.append(b)
            for b in byf.values():
                P=np.array([q for t in (b['clip'] or s['outline']) for q in t]); bx0,by0=P.min(0)-2; bx1,by1=P.max(0)+2
                b['tiles']=[[round(float(bx1-bx0),5),0,round(float(bx0),5),0,round(float(by1-by0),5),round(float(by0),5)]]
            if len(mergedb)==1: mergedb[0]['clip']=None
            s['blocks']=mergedb
            stat['texture blocks']+=len(mergedb)
        g_=fit_gradient(T,useA and not tex)
        if g_ and g_['type']!='solid':
            g_=shade_png(T,useA and not tex,pi,pname,tex or 'shape')
        if tex and g_ and g_['type']=='solid' and min(g_['rgb'])>254.5: g_=None
        s['color']=g_; s['multiply']=bool(tex); s['alphaTex']=bool(tex and g_ and tex_has_alpha(tex))
        if g_: stat['colour '+g_['type']]+=1
        if g_ and 'err' in g_ and g_['type'] not in('regions','img'): stat['grad err sum']+=g_['err']; stat['grad err max']=max(stat['grad err max'],g_['err'])
        surfs.append(s)
    surfs.sort(key=lambda s:s['z'])
    # merged surfaces can interleave in depth: order them by which one is actually in front where they overlap
    SC=0.5
    zb=[]
    for sf,c in zip(surfs,[None]*len(surfs)):
        P=np.array([p for t in sf['outline'] for p in t])*SC
        x0,y0=np.floor(P.min(0)).astype(int)-1; x1,y1=np.ceil(P.max(0)).astype(int)+2
        buf=np.full((y1-y0,x1-x0),-1e9,np.float32)
        for t,tz in zip(sf['outline'],sf['tz']):
            m=np.zeros(buf.shape,np.uint8); cv2.fillPoly(m,[np.round((np.array(t)*SC-[x0,y0])*16).astype(np.int32)],1,shift=4)
            buf[m>0]=np.maximum(buf[m>0],tz)
        zb.append((x0,y0,x1,y1,buf))
    n=len(surfs); above=collections.defaultdict(set); indeg=[0]*n
    for i in range(n):
        for j in range(i+1,n):
            a=zb[i]; b=zb[j]
            X0_,Y0_=max(a[0],b[0]),max(a[1],b[1]); X1_,Y1_=min(a[2],b[2]),min(a[3],b[3])
            if X1_<=X0_ or Y1_<=Y0_: continue
            A_=a[4][Y0_-a[1]:Y1_-a[1],X0_-a[0]:X1_-a[0]]; B_=b[4][Y0_-b[1]:Y1_-b[1],X0_-b[0]:X1_-b[0]]
            both=(A_>-1e8)&(B_>-1e8)
            if not both.any(): continue
            ia=int((A_[both]>B_[both]+1e-4).sum()); ib=int((B_[both]>A_[both]+1e-4).sum())
            if max(ia,ib)<3: continue
            if ia>ib: above[j].add(i)   # i drawn after j
            else: above[i].add(j)
    for i in range(n):
        for k in above[i]: indeg[k]+=1
    import heapq
    h=[(surfs[i]['z'],i) for i in range(n) if indeg[i]==0]; heapq.heapify(h); order=[]
    while h:
        _,i=heapq.heappop(h); order.append(i)
        for k in above[i]:
            indeg[k]-=1
            if indeg[k]==0: heapq.heappush(h,(surfs[k]['z'],k))
    if len(order)<n:   # cycle: keep remaining in mean-z order
        rest=sorted([i for i in range(n) if i not in order],key=lambda i:surfs[i]['z']); order+=rest; stat['order cycles']+=1
    surfs=[surfs[i] for i in order]
    for sf in surfs: sf.pop('tz',None)
    data['parts'].append(dict(name=pname,surfaces=surfs))
    stat['surfaces']+=len(surfs)
if not os.environ.get('DRY'): _old=json.load(open(f'{OUT}/sheets.json')) if os.path.exists(f'{OUT}/sheets.json') else {}; _old.update(sheets); json.dump(_old,open(f'{OUT}/sheets.json','w'),indent=1)
os.environ.get('DRY') or json.dump(data,open(f'{OUT}/ai_h_data.json','w'),ensure_ascii=True,separators=(',',':'))
print(dict(stat))
