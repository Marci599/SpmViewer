import struct, numpy as np
BLK={0:(8,8,4),1:(8,4,8),2:(8,4,8),3:(4,4,16),4:(4,4,16),5:(4,4,16),6:(4,4,32),8:(8,8,4),9:(8,4,8),10:(4,4,16),14:(8,8,4)}
def c565(v):
    r=((v>>11)&31)*255//31; g=((v>>5)&63)*255//63; b=(v&31)*255//31
    return r,g,b
def rgb5a3(v):
    v=v.astype(np.uint32)
    op=(v&0x8000)!=0
    r=np.where(op,((v>>10)&31)*255//31,((v>>8)&15)*17)
    g=np.where(op,((v>>5)&31)*255//31,((v>>4)&15)*17)
    b=np.where(op,(v&31)*255//31,(v&15)*17)
    a=np.where(op,255,((v>>12)&7)*255//7)
    return np.stack([r,g,b,a],-1).astype(np.uint8)
def untile(vals,w,h,bw,bh):
    # vals: array of texels in block order, shape (nb*bw*bh, C)
    W=(w+bw-1)//bw*bw; H=(h+bh-1)//bh*bh
    v=vals[:W*H].reshape(H//bh,W//bw,bh,bw,-1).transpose(0,2,1,3,4).reshape(H,W,-1)
    return v[:h,:w]
def pal_decode(t,po,pc,pf):
    p=np.frombuffer(t[po:po+pc*2],'>u2')
    if pf==0: # IA8
        a=(p>>8).astype(np.uint8); i=(p&255).astype(np.uint8); return np.stack([i,i,i,a],-1)
    if pf==1:
        r,g,b=c565(p.astype(np.uint32)); return np.stack([r,g,b,np.full_like(r,255)],-1).astype(np.uint8)
    return rgb5a3(p)
def decode(t,i):
    n=struct.unpack_from('>I',t,4)[0]; off=struct.unpack_from('>I',t,8)[0]
    ih,ph=struct.unpack_from('>II',t,off+i*8)
    h,w,f,d=struct.unpack_from('>HHII',t,ih)
    bw,bh,bpp=BLK[f]; W=(w+bw-1)//bw*bw; H=(h+bh-1)//bh*bh
    size=W*H*bpp//8; raw=np.frombuffer(t[d:d+size],np.uint8)
    if f==0:
        v=np.stack([raw>>4,raw&15],-1).reshape(-1)*17; v=v.astype(np.uint8)[:,None]
        img=untile(v,w,h,8,8); g=img[...,0]; return np.stack([g,g,g,g],-1)
    if f==1:
        img=untile(raw[:,None],w,h,8,4)[...,0]; return np.stack([img,img,img,img],-1)
    if f==2:
        a=(raw>>4)*17; i_=(raw&15)*17; v=np.stack([i_,i_,i_,a],-1).astype(np.uint8); return untile(v,w,h,8,4)
    if f==3:
        v=raw.reshape(-1,2); a=v[:,0]; i_=v[:,1]; return untile(np.stack([i_,i_,i_,a],-1),w,h,4,4)
    if f==4:
        v=np.frombuffer(raw.tobytes(),'>u2').astype(np.uint32); r,g,b=c565(v)
        return untile(np.stack([r,g,b,np.full_like(r,255)],-1).astype(np.uint8),w,h,4,4)
    if f==5:
        return untile(rgb5a3(np.frombuffer(raw.tobytes(),'>u2')),w,h,4,4)
    if f==6:
        blk=raw.reshape(-1,64); ar=blk[:,:32].reshape(-1,16,2); gb=blk[:,32:].reshape(-1,16,2)
        v=np.stack([ar[...,1],gb[...,0],gb[...,1],ar[...,0]],-1).reshape(-1,4); return untile(v,w,h,4,4)
    if f in (8,9,10):
        pc,pu,pf,po=struct.unpack_from('>HHII',t,ph)
        pal=pal_decode(t,po,pc,pf)
        if f==8: idx=np.stack([raw>>4,raw&15],-1).reshape(-1); img=untile(idx[:,None],w,h,8,8)
        elif f==9: img=untile(raw[:,None],w,h,8,4)
        else: img=untile((np.frombuffer(raw.tobytes(),'>u2')&0x3fff)[:,None],w,h,4,4)
        return pal[np.clip(img[...,0],0,len(pal)-1)]
    if f==14:
        out=np.zeros((H,W,4),np.uint8); p=0
        for by in range(0,H,8):
            for bx in range(0,W,8):
                for sy in (0,4):
                    for sx in (0,4):
                        c0,c1=struct.unpack_from('>HH',raw,p); bits=struct.unpack_from('>I',raw,p+4)[0]; p+=8
                        a0=np.array(c565(c0)+(255,)); a1=np.array(c565(c1)+(255,))
                        if c0>c1: pal=[a0,a1,(2*a0+a1)//3,(a0+2*a1)//3]
                        else: pal=[a0,a1,(a0+a1)//2,np.array([0,0,0,0])]
                        pal=np.array(pal,np.uint8)
                        idx=np.array([(bits>>(30-2*k))&3 for k in range(16)]).reshape(4,4)
                        out[by+sy:by+sy+4,bx+sx:bx+sx+4]=pal[idx]
        return out[:h,:w]
    raise ValueError('fmt %d'%f)
def count(t): return struct.unpack_from('>I',t,4)[0]
def info(t,i):
    off=struct.unpack_from('>I',t,8)[0]; ih=struct.unpack_from('>I',t,off+i*8)[0]
    h,w,f=struct.unpack_from('>HHI',t,ih); return w,h,f

def _cmpr_fast(raw,w,h):
    W=(w+7)//8*8; H=(h+7)//8*8
    b=np.frombuffer(raw[:W*H//2].tobytes(),np.uint8).reshape(-1,8)
    c0=(b[:,0].astype(np.uint32)<<8)|b[:,1]; c1=(b[:,2].astype(np.uint32)<<8)|b[:,3]
    def rgb(c): return np.stack([((c>>11)&31)*255//31,((c>>5)&63)*255//63,(c&31)*255//31],-1).astype(np.int32)
    p0=rgb(c0); p1=rgb(c1)
    gt=(c0>c1)[:,None]
    p2=np.where(gt,(2*p0+p1)//3,(p0+p1)//2); p3=np.where(gt,(p0+2*p1)//3,0)
    a3=np.where(gt[:,0],255,0)
    pal=np.zeros((len(b),4,4),np.uint8)
    pal[:,0,:3]=p0; pal[:,1,:3]=p1; pal[:,2,:3]=p2; pal[:,3,:3]=p3
    pal[:,0,3]=255; pal[:,1,3]=255; pal[:,2,3]=255; pal[:,3,3]=a3
    bits=b[:,4:8]
    idx=np.stack([(bits>>s)&3 for s in (6,4,2,0)],-1).reshape(-1,16)
    tex=pal[np.arange(len(b))[:,None],idx].reshape(-1,4,4,4)  # sub, y, x, c
    tex=tex.reshape(H//8,W//8,2,2,4,4,4).transpose(0,2,4,1,3,5,6).reshape(H,W,4)
    return tex[:h,:w]
_old_decode=decode
def decode(t,i):
    off=struct.unpack_from('>I',t,8)[0]; ih=struct.unpack_from('>I',t,off+i*8)[0]
    h,w,f,d=struct.unpack_from('>HHII',t,ih)
    if f==14:
        W=(w+7)//8*8; H=(h+7)//8*8
        return _cmpr_fast(np.frombuffer(t[d:d+W*H//2],np.uint8),w,h)
    return _old_decode(t,i)
