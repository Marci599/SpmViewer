import struct
class MapDat:
    def __init__(s,path):
        s.d=open(path,'rb').read(); d=s.d
        fsz,dsz,nrel,nchunk,nunused=struct.unpack_from('>5I',d,0)
        s.B=0x20; chunks=0x20+dsz+nrel*4; strt=chunks+nchunk*8+nunused*8
        s.tables={}
        for i in range(nchunk):
            off,no=struct.unpack_from('>II',d,chunks+i*8)
            s.tables[d[strt+no:d.index(b'\0',strt+no)].decode()]=off
    def u(s,o): return struct.unpack_from('>I',s.d,s.B+o)[0]
    def f(s,o): return struct.unpack_from('>f',s.d,s.B+o)[0]
    def str(s,o):
        try: return s.d[s.B+o:s.d.index(b'\0',s.B+o)].decode('latin1')
        except Exception: return '?'
    def material(s,m):
        name=s.str(s.u(m)); color=s.u(m+4); flags=s.u(m+8); n=flags&0xff
        texs=[]
        for k in range(n):
            smp=s.u(m+12+4*k); tex=s.u(smp)
            texs.append(s.str(s.u(tex)))
        return name,color,flags,texs
    def objects(s):
        info=s.tables['information']; root=s.u(info+4)
        out=[]
        def walk(o,depth):
            while o:
                name=s.str(s.u(o)); typ=s.str(s.u(o+4))
                scale=[s.f(o+0x18+4*i) for i in range(3)]; rot=[s.f(o+0x24+4*i) for i in range(3)]; tr=[s.f(o+0x30+4*i) for i in range(3)]
                bmin=[s.f(o+0x3c+4*i) for i in range(3)]; bmax=[s.f(o+0x48+4*i) for i in range(3)]
                nmesh=s.u(o+0x5c); meshes=[(s.u(o+0x60+8*k),s.u(o+0x64+8*k)) for k in range(nmesh)]
                out.append(dict(addr=o,name=name,type=typ,depth=depth,scale=scale,rot=rot,tr=tr,bmin=bmin,bmax=bmax,meshes=meshes,parent=s.u(o+8)))
                walk(s.u(o+0xc),depth+1)
                o=s.u(o+0x10)
        walk(root,0)
        return out
