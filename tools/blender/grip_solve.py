# Solves the power grip around a lathi: finger joint angles and the shaft axis in the hand frame (Rig.GripBend / GripAxis / GripTilt).
# python3 tools/blender/grip_solve.py
import numpy as np
from scipy.optimize import minimize
from scipy.spatial.transform import Rotation as Rot
# right hand (s = -1) in the hand bone frame: fingers along -Y, curl toward +X (palm side), knuckle row along Z
FB=[(0,-0.0909,0.0202),(0,-0.0867,0),(0,-0.0785,-0.0205),(0,-0.0691,-0.0401)]
SEG=[[.0383,.0249,.0243],[.0423,.0299,.0291],[.0415,.0284,.0268],[.0337,.0205,.0191]]
R=0.014        # lathi radius (2.8 cm across)
T=0.0085       # half-thickness of a finger (flesh around the bone line)
PALM_X=0.016   # palm surface on the curl side
def Rz(a): return Rot.from_euler('z',a,degrees=True).as_matrix()
def finger_pts(f,a):
    p=np.array(FB[f],float); M=np.eye(3); pts=[]
    for j in range(3):
        M=M@Rz(a[j]); d=M@np.array([0,-1,0.])
        for t in np.linspace(0,1,7)[1:]: pts.append((j,t,p+d*SEG[f][j]*t))
        p=p+d*SEG[f][j]
    return pts,p
def axis(x):
    xc,y0,phi=x[0],x[1],x[2]
    c=np.array([xc,y0,0.]); d=np.array([0,-np.sin(np.radians(phi)),np.cos(np.radians(phi))])
    return c,d
def dist_line(p,c,d):
    v=p-c; return np.linalg.norm(v-np.dot(v,d)*d)
def cost(x):
    c,d=axis(x[:3]); e=0
    # the shaft rests on the palm: its surface touches the palm plane at x = PALM_X
    e+=200*(x[0]-R-PALM_X)**2
    for f in range(4):
        a=x[3+3*f:6+3*f]
        pts,tip=finger_pts(f,a)
        for j,t,p in pts:
            r=dist_line(p,c,d)
            if j==0 and t<0.5: 
                if r<R+T: e+=50*(R+T-r)**2
                continue
            e+=(r-(R+T))**2*(3 if r<R+T else 1)
    return e
x0=np.array([PALM_X+R,-0.085,37]+[60,80,50]*4)
bounds=[(PALM_X+R-0.003,PALM_X+R+0.01),(-0.11,-0.06),(0,60)]+[(0,95),(0,110),(0,85)]*4
res=minimize(lambda x: 1e5*cost(x),x0,bounds=bounds,method='L-BFGS-B',options={'maxiter':20000,'ftol':1e-14,'gtol':1e-10})
x=res.x; c,d=axis(x[:3])
print('cost',res.fun)
print('axis centre x=%.4f y=%.4f tilt=%.1f deg'%(x[0],x[1],x[2]))
for f in range(4):
    a=x[3+3*f:6+3*f]; pts,tip=finger_pts(f,a)
    rs=[dist_line(p,c,d)-R for j,t,p in pts if not(j==0 and t<0.5)]
    print('finger',f,'angles',np.round(a,1),'gap to shaft surface (flesh 8.5mm): min %.4f max %.4f'%(min(rs),max(rs)))
# thumb (fist solution, curl = 1)
def thumb(c1=1.0):
    TB=np.array([0.0078,-0.0189,0.0127]); TS=[0.0444,0.0382,0.0346]
    Rx=lambda a: Rot.from_euler('x',a,degrees=True).as_matrix()
    M=Rx(-49+5.7*c1)@Rz(25+2.8*c1); pts=[]; p=TB.copy()
    def seg(M,L,p):
        d=M@np.array([0,-1,0.]); 
        for t in np.linspace(0,1,6)[1:]: pts.append(p+d*L*t)
        return p+d*L
    p=seg(M,TS[0],p); M=M@Rz(40.2*c1)@Rx(60.6*c1); p=seg(M,TS[1],p); M=M@Rz(40.8*c1); p=seg(M,TS[2],p)
    return pts
for c1 in [1.0,0.8,0.6,0.4]:
    rs=[dist_line(p,c,d)-R for p in thumb(c1)]
    print('thumb curl',c1,'min gap to shaft surface %.4f'%min(rs))
