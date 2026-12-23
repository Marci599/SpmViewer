import os,sys
TOOL=os.environ['SPM_TOOL']; MAPDIR=os.environ['SPM_MAPDIR']; OUT=os.environ['SPM_OUT']; WORK=os.environ['SPM_WORK']; CFG=__import__('json').load(open(os.environ['SPM_CONFIG'],encoding='utf-8'))
sys.path.insert(0,TOOL); os.chdir(TOOL)
from mapren import *
mp=Map(MAPDIR)
def path(o):
    p=o; c=[]
    while p: c.append(p['name']); p=mp.by.get(p['parent'])
    return list(reversed(c[:-1]))
NAMES=CFG.get('layer_names',{})
ROOT=CFG.get('root','S'); FLATTEN=CFG.get('flatten',[])
layers={}; sub={}
for o in mp.objs:
    pth=path(o)
    if not o['meshes'] or len(pth)<2 or pth[0]!=ROOT: continue
    key=pth[1]
    if key in FLATTEN and len(pth)>2: key=pth[2]
    tris=mp.triangles(o)
    zs=[v[0][2] for t,_ in tris for v in t]
    side=' (elöl)' if np.mean(zs)>2 else ''
    if key in CFG.get('split_front_back',[]): name=NAMES.get(key,key)+(' (elöl)' if np.mean(zs)>2 else ' (hátul)')
    elif key in CFG.get('special',{}) and CFG['special'][key][0] in pth: name=NAMES.get(key,key)+CFG['special'][key][1]
    else: name=NAMES.get(key,key)
    layers.setdefault(name,[]).extend(tris)
    sub.setdefault(name,{}).setdefault(pth[pth.index(key)+1] if key in pth and pth.index(key)+1<len(pth) else '',[]).extend(tris)

# a top-level group whose parts lie in clearly different depth planes (e.g. back wall + a balcony in front) is split into
# one layer per plane, so the layers can be stacked back to front like the game draws them
def _zmed(tris):
    z=[];a=[]
    for t,_ in tris:
        P=np.array([v[0] for v in t]); a.append(abs((P[1][0]-P[0][0])*(P[2][1]-P[0][1])-(P[2][0]-P[0][0])*(P[1][1]-P[0][1]))/2+1e-9); z.append(P[:,2].mean())
    z=np.array(z); a=np.array(a); o=np.argsort(z); cw=np.cumsum(a[o])/a.sum()
    return float(z[o][min(np.searchsorted(cw,0.5),len(z)-1)]), float(a.sum())
if CFG.get('auto_split',True):
    for name in list(layers):
        T=layers[name]
        if len(T)<2: continue
        za=[]
        for t in T:
            P=np.array([v[0] for v in t[0]]); za.append((float(P[:,2].mean()),abs((P[1][0]-P[0][0])*(P[2][1]-P[0][1])-(P[2][0]-P[0][0])*(P[1][1]-P[0][1]))/2,t))
        za.sort(key=lambda x:x[0])
        planes=[[za[0]]]
        for x in za[1:]:
            if x[0]-planes[-1][-1][0]>1.0: planes.append([x])
            else: planes[-1].append(x)
        areas=[sum(x[1] for x in pl) for pl in planes]; tot=sum(areas)
        if tot<1: continue
        keep=[i for i,a_ in enumerate(areas) if a_>=max(1.0,0.01*tot)]
        if len(keep)<2: continue
        merged={i:[] for i in keep}
        for i,pl in enumerate(planes):
            j=min(keep,key=lambda k:abs(np.mean([x[0] for x in planes[k]])-np.mean([x[0] for x in pl])))
            merged[j]+=pl
        planes=[merged[i] for i in keep]
        suff={2:[' (hátul)',' (elöl)'],3:[' (hátul)',' (középen)',' (elöl)']}.get(len(planes),[f' ({i+1})' for i in range(len(planes))])
        del layers[name]
        for sx,pl in zip(suff,planes): layers[name+sx]=[x[2] for x in pl]
