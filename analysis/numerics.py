"""Numerical checks on the 2005 scheme: stability, first step, Karp-Flatt metric, order of the exchanges."""
import numpy as np
pi=np.pi
def run(beta,N=100,steps=None,first='copy',dtype=np.float32):
    vel=np.sqrt(2);dx=2/N;dt=beta*dx/vel;lam2=dtype(beta**2)
    x=np.arange(N+1)*dx;S=np.outer(np.sin(pi*x),np.sin(pi*x)).astype(dtype)
    S[0]=S[-1]=0;S[:,0]=S[:,-1]=0
    L=lambda u:u[2:,1:-1]+u[:-2,1:-1]+u[1:-1,2:]+u[1:-1,:-2]-4*u[1:-1,1:-1]
    p=S.copy();c=S.copy()
    if first=='taylor': c[1:-1,1:-1]+=lam2/2*L(p)
    steps=steps or round(1/dt);out={};E=S.astype(float)
    for l in range(2,steps+1):
        n=np.zeros_like(c);n[1:-1,1:-1]=2*c[1:-1,1:-1]-p[1:-1,1:-1]+lam2*L(c)
        p,c=c,n
        out[l]=(float(c[25,25]) if N==100 else 0,np.cos(2*pi*l*dt),np.abs(c-E*np.cos(2*pi*l*dt)).max(),np.abs(c).max())
    return dt,out
print('STABILITY max|u| at t~1, float32')
with np.errstate(all='ignore'):
  for b in (.6,.70,.7071,.72,.75,.8,.9,1.):
    dt,o=run(b);k=max(o);print(b,k,o[k][3])
dt,o=run(.6);print('dt',dt)
for s in (14,27,40,53,66):print(s,round(s*dt,3),[round(v,4) for v in o[s]])
for f in('copy','taylor'):
  for N in(50,100,200,400):
    dt,o=run(.6,N,first=f,dtype=np.float64);print(f,N,'max err over t in[0,1]',max(v[2] for v in o.values()))
print('KARP-FLATT')
D={'fig5':(.81,.76,.49,.27),'fig6':(.83,.60,.44,.23),'fig7':(.70,.50,.36,.21)}
for k,v in D.items():
  for P,e in zip((2,4,8,16),v):
    S=P*e;print(k,P,'S=%.2f'%S,'e=%.3f'%((1/S-1/P)/(1-1/P)))
# halo exchange chain: rendezvous, each pair exchange (2 msgs) costs 1
def chain(P,order):
    ops=[]
    for r in range(P):
        L=r-1 if r>0 else None;R=r+1 if r<P-1 else None
        seq=(L,R) if order=='tesina' or r%2 else (R,L)
        ops.append([q for q in seq if q is not None])
    t=[0]*P
    while any(ops):
        go=[(r,ops[r][0]) for r in range(P) if ops[r] and r<ops[r][0] and ops[ops[r][0]] and ops[ops[r][0]][0]==r]
        assert go
        for a,b in go:
            m=max(t[a],t[b])+1;t[a]=t[b]=m;ops[a].pop(0);ops[b].pop(0)
    return max(t)
for P in(2,4,8,16):print('chain',P,chain(P,'tesina'),chain(P,'redblack'))
# eager variant: send free, message latency 1
def eager(P):
    # program per rank per code listing
    prog=[]
    for r in range(P):
        q=[]
        for n in (r-1,r+1):
            if 0<=n<P: q+= [('s',n),('r',n)] if r%2 else [('r',n),('s',n)]
        prog.append(q)
    t=[0]*P;msg={};ch=True
    while any(prog):
        for r in range(P):
            while prog[r]:
                k,n=prog[r][0]
                if k=='s':msg[(r,n)]=t[r]+1
                elif (n,r) in msg:t[r]=max(t[r],msg[(n,r)])
                else:break
                prog[r].pop(0)
    return max(t)
print('eager latency depth',[eager(P) for P in(2,4,8,16)])
print(repr(chr(16+48)))
