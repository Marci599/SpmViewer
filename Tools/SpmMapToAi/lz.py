import struct, sys
def lz10(d):
    assert d[0] == 0x10
    size = d[1] | d[2] << 8 | d[3] << 16
    out = bytearray(); p = 4
    while len(out) < size:
        flags = d[p]; p += 1
        for b in range(8):
            if len(out) >= size: break
            if flags & (0x80 >> b):
                x = d[p] << 8 | d[p+1]; p += 2
                n = (x >> 12) + 3; disp = (x & 0xFFF) + 1
                for _ in range(n): out.append(out[-disp])
            else:
                out.append(d[p]); p += 1
    return bytes(out)
if __name__ == '__main__':
    open(sys.argv[2], 'wb').write(lz10(open(sys.argv[1], 'rb').read()))
