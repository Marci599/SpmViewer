def grow(P,d):
    # offset every edge of a triangle outward by d (miter, clamped)
    if (P[1][0]-P[0][0])*(P[2][1]-P[0][1])-(P[2][0]-P[0][0])*(P[1][1]-P[0][1])<0: P=P[::-1]; rev=True
    else: rev=False
    n=len(P); out=[]
    for i in range(n):
        a,b,c=P[i-1],P[i],P[(i+1)%n]
        e1=b-a; e2=c-b
        n1=np.array([e1[1],-e1[0]])/max(np.linalg.norm(e1),1e-9); n2=np.array([e2[1],-e2[0]])/max(np.linalg.norm(e2),1e-9)
        m=n1+n2; ml=np.linalg.norm(m)
        if ml<1e-9: out.append(b-n1*d); continue
        m=m/ml; cosh=max(np.dot(m,n1),1e-3)
        if 1/cosh>4: out.append(b+n1*d); out.append(b+n2*d)   # bevel: keep both edges offset by exactly d
        else: out.append(b+m*d/cosh)
    out=np.array(out)
    return out[::-1] if rev else out
