import struct, os, sys
def u8(d):
    assert d[:4] == b'\x55\xaa\x38\x2d'
    root, hsize, dataoff = struct.unpack_from('>III', d, 4)
    total = struct.unpack_from('>I', d, root + 8)[0]
    strtab = root + total * 12
    def name(o): return d[strtab+o:d.index(b'\0', strtab+o)].decode()
    files = {}; stack = [(total, '')]; i = 1
    path = ['']
    ends = [total]
    while i < total:
        while i >= ends[-1]: ends.pop(); path.pop()
        t = d[root + i*12]; no = struct.unpack_from('>I', d, root + i*12)[0] & 0xFFFFFF
        a, b = struct.unpack_from('>II', d, root + i*12 + 4)
        n = name(no)
        if t == 1:
            path.append(path[-1] + n + '/'); ends.append(b)
        else:
            files[path[-1] + n] = d[a:a+b]
        i += 1
    return files
if __name__ == '__main__':
    fs = u8(open(sys.argv[1], 'rb').read())
    for k, v in fs.items():
        print(len(v), k)
        if len(sys.argv) > 2:
            p = os.path.join(sys.argv[2], k); os.makedirs(os.path.dirname(p), exist_ok=True); open(p, 'wb').write(v)
