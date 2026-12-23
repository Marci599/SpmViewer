# Direct generator: ai_h_data.json -> one SVG with layers, linked textures, clips, masks, multiply; Illustrator opens it and saves .ai
import json,os,sys,math,re,numpy as np
from xml.sax.saxutils import escape, quoteattr
OUT=os.environ['SPM_OUT']
TEMP=os.path.dirname(OUT)
CFG=json.load(open(os.environ['SPM_CONFIG'],encoding='utf-8'))
D=json.load(open(f'{OUT}/ai_h_data.json'))
only=os.environ.get('PARTS'); name=os.environ.get('SPM_NAME','stage')
PAD=2; REL=os.path.basename(OUT)+'/'
orig=json.load(open(f'{OUT}/textures_orig.json'))
def key(p): return (round(p[0]*1000),round(p[1]*1000))
def loops(tris,earlier=None,with_flags=False):
    """exact union outline of triangles: cancel opposite directed edges of CCW triangles, chain the rest (nonzero fill).
    with earlier (a set of undirected edge keys) every outline edge also gets a flag: True only if it lies on one of those edges"""
    E={}; pos={}
    for t in tris:
        t=[tuple(map(float,p)) for p in t]
        a=sum(t[i][0]*t[(i+1)%3][1]-t[(i+1)%3][0]*t[i][1] for i in range(3))
        if abs(a)<1e-9: continue
        if a<0: t=t[::-1]
        for i in range(3):
            u,v=key(t[i]),key(t[(i+1)%3]); pos[u]=t[i]; pos[v]=t[(i+1)%3]
            if (v,u) in E:
                E[(v,u)]-=1
                if E[(v,u)]==0: del E[(v,u)]
            else: E[(u,v)]=E.get((u,v),0)+1
    out={}
    for (u,v),c in E.items():
        for _ in range(c): out.setdefault(u,[]).append(v)
    res=[]
    while out:
        s=next(iter(out)); loop=[s]; cur=s
        while True:
            nx=out[cur].pop()
            if not out[cur]: del out[cur]
            if nx==s: break
            loop.append(nx); cur=nx
            if cur not in out: break
        n=len(loop)
        pts=[pos[k] for k in loop]
        fl=[bool(earlier) and tuple(sorted((loop[i],loop[(i+1)%n]))) in earlier for i in range(n)]
        # drop collinear / back-tracking points (only between edges with the same flag)
        changed=True
        while changed and len(pts)>2:
            changed=False; q=[]; qf=[]
            n=len(pts); i=0; skip=set()
            for i in range(n):
                a_,b_,c_=pts[i-1],pts[i],pts[(i+1)%n]
                cr=(b_[0]-a_[0])*(c_[1]-b_[1])-(b_[1]-a_[1])*(c_[0]-b_[0])
                l=math.hypot(c_[0]-a_[0],c_[1]-a_[1])+1e-9
                if abs(cr)/l<1e-4 and fl[i-1]==fl[i] and (i-1)%n not in skip:
                    skip.add(i); changed=True
            if skip:
                q=[pts[i] for i in range(n) if i not in skip]
                # flag of a merged edge = flag of the edge that starts at the kept point
                qf=[]; 
                for i in range(n):
                    if i in skip: continue
                    qf.append(fl[i])
                pts,fl=q,qf
            if len(pts)<3: pts=[]; break
        if len(pts)>=3: res.append((pts,fl) if with_flags else pts)
    return res
def grow_loop(pts,fl,d,lim=1.5):
    """offset the outline edges whose flag is set outward by d (miter, bevelled when sharp)"""
    n=len(pts); N=[]
    for i in range(n):
        x0,y0=pts[i]; x1,y1=pts[(i+1)%n]; L=math.hypot(x1-x0,y1-y0) or 1e-9
        N.append(((y1-y0)/L,-(x1-x0)/L))
    out=[]
    for i in range(n):
        a_=(i-1)%n; n1,n2=N[a_],N[i]; d1=d if fl[a_] else 0.0; d2=d if fl[i] else 0.0; bx,by=pts[i]
        if d1==0 and d2==0: out.append((bx,by)); continue
        det=n1[0]*n2[1]-n1[1]*n2[0]
        if abs(det)>1e-6:
            x=(d1*n2[1]-n1[1]*d2)/det; y=(n1[0]*d2-d1*n2[0])/det
            if math.hypot(x,y)<=lim*max(d1,d2): out.append((bx+x,by+y)); continue
        out.append((bx+n1[0]*d1,by+n1[1]*d1)); out.append((bx+n2[0]*d2,by+n2[1]*d2))
    return out
def edges_of(tris):
    e=set()
    for t in tris:
        k=[key(p) for p in t]
        for i in range(len(t)): e.add(tuple(sorted((k[i],k[(i+1)%len(t)]))))
    return e
def pathd(lps): return ' '.join('M'+' L'.join(f'{p[0]:.3f},{p[1]:.3f}' for p in lp)+' Z' for lp in lps)
def mat(M): a,c,tx,b,d,ty=M; return f'matrix({a:.6f} {b:.6f} {c:.6f} {d:.6f} {tx:.4f} {ty:.4f})'
def padM(M):
    a,c,tx,b,d,ty=M; return [a,c,tx-PAD*(a+c),b,d,ty-PAD*(b+d)]
ISO='' if os.environ.get('T_NOISO') else ' style="isolation:isolate"'
uid=[0]
NAMES={}
def nm(n):
    uid[0]+=1; k=f'n{uid[0]}'; NAMES[k]=n; return f'id="{k}"'
def nid(p): uid[0]+=1; return f'{p}{uid[0]}'
sheets=json.load(open(f'{OUT}/sheets.json'))
def sheets_tex(f): return sheets[os.path.basename(f)[:-4]]['tex']
def has_alpha(tex): return os.path.exists(f'{OUT}/textures/_alpha/{tex}.png')
VAR={}
L=[]; defs=[]; stat={'surfaces':0,'tiles':0,'blocks':0,'masks':0}
def texture_blocks(s,alpha):
    """the surface's texture: one group per texture placement ("Textúra 1, 2 ..."), each a grid of tiles cut to its own area.
    An area reaches 0.5 px further only where a later placement joins it, so every join is covered by the later one (no hairlines)
    and its open edges stay exact (growing them would show texels the game never shows there);
    tiles are padded copies that overlap their neighbours with identical pixels"""
    o=[]; bl=s['blocks']
    later=[set() for _ in bl]; acc=set()
    for j in range(len(bl)-1,-1,-1):
        later[j]=set(acc)
        if bl[j]['clip']: acc|=edges_of(bl[j]['clip'])
    for j,b in enumerate(bl):
        f=b['file']; padded=f.startswith('textures/')
        tex=os.path.basename(f)[:-4]
        if padded:
            iw=b['iw']+2*PAD; ih=b['ih']+2*PAD; Ms=[padM(M) for M in b['tiles']]
            # a tile's border repeats the opposite side of the texture, which is right where another tile continues it;
            # on a side with no neighbouring tile the border repeats the tile's own edge instead (clamp), so the 0.5 px the
            # outline reaches past the surface never shows a texel from the far side of the texture as a light/dark hairline
            T=b['tiles']; a0,c0,x0,b0,d0,y0=T[0]; inv=np.linalg.inv(np.array([[a0*b['iw'],c0*b['ih']],[b0*b['iw'],d0*b['ih']]]))
            idx=[tuple(int(round(v)) for v in inv@np.array([M[2]-x0,M[5]-y0])) for M in T]; have=set(idx)
            hrefs=[]
            for (u,v) in idx:
                m=((u-1,v) not in have)*1+((u+1,v) not in have)*2+((u,v-1) not in have)*4+((u,v+1) not in have)*8
                if m: VAR.setdefault(tex,set()).add(m)
                hrefs.append(REL+('textures/_alpha/' if alpha else 'textures/_pad/')+tex+(f'~{m}' if m else '')+'.png')
        else:
            href=REL+f; iw=b['iw']; ih=b['ih']; Ms=b['tiles']
            if alpha: href=REL+'sheets/_alpha/'+os.path.basename(f)
            hrefs=[href]*len(Ms)
        inner=''.join(f'<image {nm(tex)} width="{iw}" height="{ih}" transform="{mat(M)}" xlink:href={quoteattr(h)}/>' for M,h in zip(Ms,hrefs))
        if not alpha: stat['tiles']+=len(Ms)
        if b['clip'] and len(bl)>1:
            lp=[grow_loop(p,fl,0.5) for p,fl in loops(b['clip'],later[j],True)]
            cid=nid('c'); defs.append(f'<clipPath id="{cid}" clipPathUnits="userSpaceOnUse"><path d="{pathd(lp)}"/></clipPath>')
            o.append(f'<g {nm("Textúra "+str(j+1))} clip-path="url(#{cid})">{inner}</g>')
        else: o.append(f'<g {nm("Textúra "+str(j+1))}>{inner}</g>')
    if not alpha: stat['blocks']+=len(bl)
    return ''.join(o)
def colour(s,textured,outline_d):
    C=s['color']
    if not C or os.environ.get('T_NOSHADE'): return ''
    blend=' style="mix-blend-mode:multiply"' if textured else ''
    if C['type']=='img':
        return f'<image {nm("Árnyékolás")} width="{C["iw"]}" height="{C["ih"]}" transform="{mat(C["M"])}" xlink:href={quoteattr(REL+C["file"])}{blend}/>'
    r,g,b_=[int(round(x)) for x in C['rgb']]
    op=f' fill-opacity="{C["op"]/100:.3f}"' if C.get('op',100)<99.5 else ''
    return f'<path {nm("Szín")} d="{outline_d}" fill="rgb({r},{g},{b_})"{op}{blend}/>'
# for each surface: the outline edges it shares with surfaces drawn after it
_ord=[s for p in D['parts'] if not (only and p['name'] not in only.split(',')) for s in p['surfaces']]
_acc=set()
for s in reversed(_ord): s['_later']=set(_acc); _acc|=edges_of(s['outline'])
for p in D['parts']:
    if only and p['name'] not in only.split(','): continue
    if not p['surfaces']: continue
    G=[]
    for s in p['surfaces']:
        stat['surfaces']+=1
        # the outline reaches 0.5 px further only where a surface drawn after it borders it: the join is then covered by the
        # later surface (no see-through hairline), while open edges stay exact and never show texels from past the edge
        od=pathd([grow_loop(p,fl,0.5) for p,fl in loops(s['outline'],s['_later'],True)])
        textured=bool(s['blocks'])
        op=f' opacity="{s["opacity"]:.3f}"' if s['opacity']<0.995 else ''
        if not textured:
            if s['color'] and s['color']['type']=='img':
                cid=nid('o'); defs.append(f'<clipPath id="{cid}" clipPathUnits="userSpaceOnUse"><path d="{od}"/></clipPath>')
                G.append(f'<g {nm(s["name"])} clip-path="url(#{cid})"{op}>'+colour(s,False,od)+'</g>')
            else: G.append(f'<g {nm(s["name"])}{op}>'+colour(s,False,od)+'</g>')
            continue
        cid=nid('o'); defs.append(f'<clipPath id="{cid}" clipPathUnits="userSpaceOnUse"><path d="{od}"/></clipPath>')
        body=f'<g {nm("Textúra")}>{texture_blocks(s,False)}</g>'+colour(s,True,od)
        if any(has_alpha(os.path.basename(b['file'])[:-4].split('_',0)[0]) if b['file'].startswith('textures/') else has_alpha(sheets_tex(b['file'])) for b in s['blocks']):
            mid=nid('m'); stat['masks']+=1
            defs.append(f'<mask id="{mid}" maskUnits="userSpaceOnUse" x="0" y="0" width="{D["W"]}" height="{D["H"]}">{texture_blocks(s,True)}</mask>')
            body=f'<g {nm("Textúra × szín")} mask="url(#{mid})"{ISO}>{body}</g>'
        else:
            body=f'<g {nm("Textúra × szín")}{ISO}>{body}</g>'
        G.append(f'<g {nm(s["name"])} clip-path="url(#{cid})"{op}>{body}</g>')
    L.append(f'<g {nm(p["name"])}>'+''.join(G)+'</g>')
# backdrop (bottom layer)
BG=CFG.get('backdrop')
MAP=os.environ.get('SPM_MAP','')
if BG is None and MAP:   # no settings: the map's own backdrop pictures (bg/<map>_NN.tpl), at the size and height that fit mi2_02
    BG={'scale_world':0.0625,'top_world':26.0}
if BG and (not only or 'bg' in only.split(',')):
    ppu=D.get('PPU',48.0)
    BGS=BG['scale'] if 'scale' in BG else BG['scale_world']*ppu
    BGTOP=BG['top'] if 'top' in BG else (D.get('Y1',33.0)-BG['top_world'])*ppu
    if 'layers' in BG: cand=BG['layers']
    else: cand=[(f'{f[:-4]} háttér',f[:-4]) for f in sorted(os.listdir(f'{OUT}/textures')) if re.fullmatch(re.escape(MAP)+r'_\d+(_\d+)?\.png',f)]
    layers_bg=[(n,f) for n,f in cand if os.path.exists(f'{OUT}/textures/{f}.png')]
    bg=''
    for n,f in layers_bg:
        from PIL import Image as _I
        bw,bh=_I.open(f'{OUT}/textures/{f}.png').size; bw0,bh0=orig.get(f,[bw,bh]); nx=int(math.ceil(D['W']/(bw0*BGS)))
        bg+=f'<g {nm(n)}>'+''.join(f'<image {nm(n)} width="{bw0}" height="{bh0}" transform="{mat([BGS,0,i*bw0*BGS,0,BGS,BGTOP])}" xlink:href={quoteattr(REL+"textures/"+f+".png")}/>' for i in range(nx))+'</g>'
    if bg: L.insert(0,f'<g {nm(BG.get("layer_name","Háttér (játék háttér)"))}>{bg}</g>')
svg=(f'<?xml version="1.0" encoding="UTF-8"?>\n<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="{D["W"]}" height="{D["H"]}" viewBox="0 0 {D["W"]} {D["H"]}">'
     f'<defs>{"".join(defs)}</defs>{"".join(L)}</svg>')
open(f'{TEMP}/{name}.svg','w',encoding='utf-8').write(svg)
json.dump(NAMES,open(f'{OUT}/{name}_names.json','w',encoding='utf-8'),ensure_ascii=True)
json.dump({k:sorted(v) for k,v in VAR.items()},open(f'{OUT}/pad_variants.json','w'))
print(stat,'MB',round(len(svg)/1e6,2))
