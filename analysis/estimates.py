"""Where the time went on ziz, 16 CPUs. STREAM figures: ES40-6/667 (the ziz model), 4 CPUs = 2472.8 MB/s, 1 CPU = 1331.2 MB/s."""
T1={'fig5':138,'fig6':127,'fig7':223}   # seconds, read by eye from the 2005 log-log plots (+-10%)
E16={'fig5':.27,'fig6':.23,'fig7':.21}
for f,N in(('fig5',1000),('fig6',1000),('fig7',2000)):
    T16=T1[f]/(16*E16[f]); full=round(1/(.6*(2/N)/2**.5))
    for lev in (500,full):
        st=lev-2; mb=2*(N+1)**2*4*st/1e6     # MB copied by each process
        c16=4*2*mb/2472.8; c1=2*mb/1331.2        # STREAM counts reads and writes
        ns=T1[f]/((N-1)**2*st)*1e9
        print(f"{f} N={N} levels={lev}: T1={T1[f]} T16={T16:.0f}s  ns/point={ns:.0f}  GB copied/proc={mb/1e3:.1f}  copies on 16 CPUs~{c16:.0f}s, on 1 CPU~{c1:.0f}s")
def msg(b): return b/66e6+2.9e-6  # Memory Channel 1; ziz had the faster second generation
print('halo exchange 4x4, N=2000, 498 steps: %.2f s'%(6*2*msg(500*4)*498))
print('halo exchange 1x16, N=1000, 498 steps: %.2f s; 1177 steps %.2f'%(15*2*msg(4000)*498,15*2*msg(4000)*1177))
for n in(1001,2001):
    q=(n-2)//16; print('calc_limit 1x16',n-1,'usual',q,'last',n-2-15*q,'excess %.0f%%'%(100*((n-2-15*q)/((n-2)/16)-1)))
