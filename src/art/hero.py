# Original scene for the launcher: a tropical bay frozen over, ice monoliths on the horizon, aurora.
import numpy as np, cv2, cairocffi as cairo, math, random
W,H=1680,1020; HZ=640
rng=np.random.default_rng(16); random.seed(16)
def lerp(a,b,t): return a+(b-a)*t
def noise(w,h,cells,seed):
    r=np.random.default_rng(seed); out=np.zeros((h,w),np.float32); amp=1
    for o in range(5):
        c=max(2,int(cells*2**o)); g=r.random((max(2,int(c*h/w))+1,c+1)).astype(np.float32)
        out+=amp*cv2.resize(g,(w,h),interpolation=cv2.INTER_CUBIC); amp*=.5
    return (out-out.min())/(out.max()-out.min())
# sky
y=np.linspace(0,1,HZ)[:,None]
stops=[(0,(7,12,24)),(.45,(12,32,54)),(.78,(28,84,108)),(.93,(120,168,172)),(1,(236,196,160))]
sky=np.zeros((HZ,W,3),np.float32)
for (a,ca),(b,cb) in zip(stops,stops[1:]):
    m=(y>=a)&(y<=b); t=(y-a)/(b-a)
    for k in range(3): sky[...,k]=np.where(m,lerp(ca[k],cb[k],t),sky[...,k])
# warm glow sits on the right, behind the ice
xx=np.linspace(0,1,W)[None,:]
g=np.exp(-(((xx-.70)/.26)**2+((y-1.0)/.20)**2))[...,None]
sky=sky*(1-.35*(1-np.exp(-((xx-.70)/.45)**2))[...,None]*(y[...,None]**3))+g*np.array([92,58,30])
# aurora curtains
aur=np.zeros((HZ,W),np.float32); X=np.arange(W)
for i,(base,amp,ph,st) in enumerate([(250,70,.3,1.0),(330,50,2.1,.7),(180,46,4.0,.55)]):
    line=base+amp*np.sin(X/W*5.2+ph)+.5*amp*np.sin(X/W*11+ph*2.3)
    rays=.45+.55*noise(W,4,70,50+i)[1]; fade=.25+.75*noise(W,4,5,80+i)[1]
    d=line[None,:]-np.arange(HZ)[:,None]
    v=np.where(d>0,np.exp(-d/(110+70*rays[None,:])),np.exp(d/13.))
    aur+=st*v*rays[None,:]*fade[None,:]
aur=cv2.GaussianBlur(aur,(0,0),2.2)
hy=np.arange(HZ)[:,None]/HZ
sky+=aur[...,None]*(np.array([60,205,200])*(.5+.5*hy[...,None])+np.array([70,40,130])*(1-hy[...,None])*.75)*.62
# stars
for _ in range(420):
    sx,sy=rng.integers(0,W),int(rng.random()**1.6*HZ*.72); b=rng.random()**3*190+30
    sky[sy,sx]+=b
    if b>150: sky[max(0,sy-1):sy+2,sx]+=b*.25; sky[sy,max(0,sx-1):sx+2]+=b*.25
# clouds band
cl=noise(W,HZ,4,7); band=np.exp(-((y-.86)/.07)**2)
sky=sky*(1-.30*(band*np.clip(cl*2-.8,0,1))[...,None])+(band*np.clip(cl*2-.8,0,1))[...,None]*np.array([44,62,78])*.5
img=np.zeros((H,W,3),np.float32); img[:HZ]=sky
surf=cairo.ImageSurface(cairo.FORMAT_ARGB32,W,HZ+4); c=cairo.Context(surf)
def poly(p,fill):
    c.move_to(*p[0]); [c.line_to(*q) for q in p[1:]]; c.close_path(); c.set_source(fill); c.fill()
def grad(x0,y0,x1,y1,*st):
    g=cairo.LinearGradient(x0,y0,x1,y1)
    for t,(r,gg,b,a) in st: g.add_color_stop_rgba(t,r/255,gg/255,b/255,a)
    return g
# distant frozen shoreline
pts=[(0,HZ+2)]; x=0
while x<W: pts.append((x,HZ-6-10*random.random()-14*max(0,math.sin(x/210.)))); x+=random.randint(14,40)
pts+=[(W,HZ+2)]; poly(pts,grad(0,HZ-40,0,HZ,(0,(40,84,104,1)),(1,(86,124,134,1))))
def shard(cx,w,h,lean,lit):
    """One ice monolith: three faces seen from slightly left, lit from behind right."""
    b=HZ+3; top=(cx+lean,b-h); l=(cx-w*.5,b); r=(cx+w*.5,b); ls=(cx-w*.46+lean*.62,b-h*.70); rs=(cx+w*.42+lean*.8,b-h*.80); mid=(cx-w*.06,b); ms=(cx-w*.02+lean*.75,b-h*.74)
    poly([l,ls,ms,mid],grad(0,b-h,0,b,(0,(54,120,150,.98)),(.6,(24,66,94,.98)),(1,(40,92,112,.98))))
    poly([mid,ms,rs,r],grad(cx-w*.1,0,cx+w*.5,0,(0,(96,186,206,.97)),(.55,(150,222,232,.97)),(1,(250,214,178,.97*lit+.0))))
    poly([ls,top,ms],grad(ls[0],top[1],ms[0],ls[1],(0,(128,206,222,1)),(1,(52,120,150,1))))
    poly([top,rs,ms],grad(ms[0],0,rs[0],0,(0,(206,244,248,1)),(1,(255,236,206,1))))
    poly([mid,ms,rs,r],grad(0,b-h*.8,0,b,(0,(255,255,255,.10)),(.5,(10,50,78,.10)),(1,(14,54,80,.62))))
    c.set_line_width(1.1)
    for a,d,al in((ls,top,.55),(top,rs,.9),(ms,top,.7),(mid,ms,.35),(ls,ms,.3),(ms,rs,.45)):
        c.move_to(*a); c.line_to(*d); c.set_source_rgba(.88,.98,1,al); c.stroke()
    # cracks and trapped light
    for _ in range(int(5+w/18)):
        t=random.random(); s=random.random(); x0=lerp(mid[0],r[0],s)*(1-t)+lerp(ms[0],rs[0],s)*t; y0=lerp(b,lerp(ms[1],rs[1],s),t)
        ln=random.uniform(.05,.2)*h; an=random.uniform(-.5,.5)
        c.move_to(x0,y0); c.line_to(x0+ln*math.sin(an)*.6,min(b,y0+ln*.5)); c.line_to(x0+ln*math.sin(an+.5)*.9,min(b,y0+ln)); c.set_source_rgba(1,1,1,random.uniform(.05,.22)); c.set_line_width(random.uniform(.6,1.6)); c.stroke()
for s in [(860,70,86,8,.6),(1010,96,170,-14,.7),(1560,120,210,20,.7),(1640,90,120,-8,.7),(1100,130,300,10,.8),(1430,170,330,26,.8),(1330,150,250,-30,.8),(1235,220,500,-18,1),(1170,90,150,-26,.8),(1375,80,120,18,.9),(1500,70,96,10,.8)]: shard(*s)
a=np.frombuffer(surf.get_data(),np.uint8).reshape(HZ+4,W,4).astype(np.float32)[:HZ]
al=a[...,3:]/255; img[:HZ]=img[:HZ]*(1-al)+a[...,2::-1]
# glow around the cluster
bright=cv2.GaussianBlur(np.clip(img[:HZ]-150,0,255),(0,0),26); img[:HZ]+=bright*.55
# haze over the waterline
hz=np.exp(-((np.arange(HZ)[:,None]-HZ)/46.)**2)[...,None]*(.35+.65*np.exp(-((xx-.72)/.35)**2))[...,None]
img[:HZ]=img[:HZ]*(1-.42*hz)+hz*.42*np.array([196,206,200])
# frozen water: mirrored, stretched, broken by ice plates
n=H-HZ; yy,xg=np.mgrid[0:n,0:W].astype(np.float32); dep=yy/n
rip=(noise(W,n,26,21)-.5); rip2=cv2.resize(noise(W//4,n,60,22),(W,n))-.5
mx=xg+(rip*46+rip2*22)*(.25+dep*1.6); my=HZ-2-(yy*1.28+rip*34*dep)
ref=cv2.remap(img[:HZ],mx,np.clip(my,0,HZ-1),cv2.INTER_LINEAR,borderMode=cv2.BORDER_REFLECT)
ref=cv2.GaussianBlur(ref,(0,0),1.6)
water=ref*(.66-.40*dep[...,None])+np.array([6,20,34])*(.4+.5*dep[...,None])
s2=cairo.ImageSurface(cairo.FORMAT_ARGB32,W,n); c=cairo.Context(s2)
# plates laid on a ground plane, then projected: small at the horizon, large in front
GW,GD=2600,2600; sub=cv2.Subdiv2D((0,0,GW,GD))
for _ in range(900): sub.insert((float(rng.random()*(GW-4)+2),float(rng.random()*(GD-4)+2)))
fac,_=sub.getVoronoiFacetList([])
def proj(p):
    z=1.0+p[1]/150.; return (W*.60+(p[0]-GW/2)*2.35/z, n*1.16/z)
for f in fac:
    f=np.clip(f,0,GW); m=f.mean(0)
    if random.random()<.22: continue
    q=[proj((v-m)*.93+m) for v in f]; d=min(1,max(0,sum(v[1] for v in q)/len(q)/n))
    if max(v[1] for v in q)<5: continue
    c.move_to(*q[0]); [c.line_to(*p) for p in q[1:]]; c.close_path()
    t=random.random(); c.set_source_rgba(.62,.86,.93,(.04+.15*t)*(.6+.6*d)); c.fill_preserve(); c.set_source_rgba(.86,.97,1,(.08+.20*t)*min(1,.25+d*1.5)); c.set_line_width(.4+d*1.3); c.stroke()
a=np.frombuffer(s2.get_data(),np.uint8).reshape(n,W,4).astype(np.float32); al=a[...,3:]/255
img[HZ:]=water*(1-al)+a[...,2::-1]
# palms, black against the light, frost on the windward edge
s3=cairo.ImageSurface(cairo.FORMAT_ARGB32,W,H); c=cairo.Context(s3)
def palm(x,y,h,lean,n,size,seed,flip=1):
    R=random.Random(seed); pts=[(x+lean*(t**1.7),y-h*t) for t in np.linspace(0,1,40)]
    for i,(p,q) in enumerate(zip(pts,pts[1:])):
        wd=size*.12*(1.25-.6*i/40)+(size*.014 if i%3==0 else 0)
        c.move_to(*p); c.line_to(*q); c.set_line_width(wd); c.set_source_rgba(8/255,16/255,26/255,1); c.set_line_cap(cairo.LINE_CAP_ROUND); c.stroke()
    c.set_line_cap(cairo.LINE_CAP_BUTT); c.set_line_join(cairo.LINE_JOIN_ROUND)
    for w,al in((.030,.10),(.016,.22),(.007,.5)):
        for i,p in enumerate(pts):
            e=(p[0]-flip*size*.056*(1.25-.6*i/40),p[1]); (c.move_to if i==0 else c.line_to)(*e)
        c.set_line_width(size*w); c.set_source_rgba(.62,.86,.93,al); c.stroke()
    tx,ty=pts[-1]
    for i in range(n):
        an=-math.pi*(.02+.96*(i+.5*R.random())/n); L=size*R.uniform(.85,1.12); droop=size*R.uniform(.55,.85)*(.35+abs(math.cos(an)))
        rib=[(tx+L*t*math.cos(an),ty+L*t*math.sin(an)*.82+droop*t*t) for t in np.linspace(0,1,30)]
        c.set_source_rgba(8/255,16/255,26/255,1); c.set_line_width(size*.020); c.move_to(*rib[0]); [c.line_to(*p) for p in rib]; c.stroke()
        for j in range(2,29):
            p=rib[j]; q=rib[j+1]; dx,dy=q[0]-p[0],q[1]-p[1]; m=math.hypot(dx,dy) or 1; dx/=m;dy/=m
            ll=size*.30*math.sin(math.pi*min(1,(j/30)*.92+.10))*R.uniform(.8,1.1)
            for sd in(-1,1):
                ex=p[0]+ll*(dx*.62-sd*dy*.62); ey=p[1]+ll*(dy*.62+sd*dx*.62)+ll*.34
                c.move_to(p[0]-dx*2,p[1]-dy*2); c.curve_to(lerp(p[0],ex,.5),lerp(p[1],ey,.4),ex,ey,ex,ey); c.line_to(p[0]+dx*size*.018,p[1]+dy*size*.018); c.close_path(); c.set_source_rgba(8/255,16/255,26/255,1); c.fill()
                if R.random()<.5: c.move_to(lerp(p[0],ex,.55),lerp(p[1],ey,.48)); c.line_to(ex,ey); c.set_line_width(size*.0045); c.set_source_rgba(.62,.86,.93,.28); c.stroke()
palm(1600,H+30,560,-90,15,250,5); palm(1700,H+20,420,-30,14,210,9)
a=np.frombuffer(s3.get_data(),np.uint8).reshape(H,W,4).astype(np.float32); al=a[...,3:]/255
img=img*(1-al)+a[...,2::-1]
img*= (1-.0*xx[...,None]); img+=rng.normal(0,1.5,(H,W,1))
cv2.imwrite('hero.png',np.clip(img[...,::-1],0,255).astype(np.uint8)); cv2.imwrite('hero.jpg',np.clip(img[...,::-1],0,255).astype(np.uint8),[cv2.IMWRITE_JPEG_QUALITY,90])
