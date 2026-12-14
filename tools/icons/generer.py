# Icônes d'asukey (0.1.5.1, logo refait en 0.3.2) : python tools/icons/generer.py (Pillow) régénère toutes les images de
# src/Asukey.App/Assets, asukey.ico, les icônes de l'extension, de macOS et d'iOS à partir du dessin de dessin.py.
import sys, io, struct, os
HERE=os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0,HERE); ROOT=os.path.join(HERE,'..','..')
from dessin import render, mono, onCanvas, macos, ios, taskbar
A=os.path.join(ROOT,'src','Asukey.App','Assets')
from PIL import Image
def sizeof(p): return Image.open(p).size
for f in sorted(os.listdir(A)):
    p=os.path.join(A,f)
    if not f.endswith('.png'): continue
    w,h=sizeof(p)
    if f.startswith('LockScreenLogo'): img=mono(w)
    elif f.startswith('Square150x150Logo'): img=onCanvas(w,h,round(w*0.66))
    elif f.startswith('Wide310x150Logo'): img=onCanvas(w,h,round(h*0.66))
    elif f.startswith('SplashScreen'): img=onCanvas(w,h,round(h*0.5))
    elif 'altform-unplated' in f: img=taskbar(w)   # barre des tâches, Alt+Tab, Démarrer (0.3.2)
    else: img=render(w)   # Square44x44Logo plaqué, StoreLogo
    img.save(p)
# asukey.ico (icône de la fenêtre, de la barre des tâches et du raccourci) : une image dessinée pour chaque taille (PNG dans l'ICO)
sizes=[16,20,24,32,48,64,256]
pngs=[]
for s in sizes:
    b=io.BytesIO(); taskbar(s).save(b,'PNG'); pngs.append(b.getvalue())   # serrure seule, comme dans la barre des tâches
out=io.BytesIO(); out.write(struct.pack('<HHH',0,1,len(sizes)))
off=6+16*len(sizes)
for s,d in zip(sizes,pngs):
    out.write(struct.pack('<BBBBHHII',0 if s>=256 else s,0 if s>=256 else s,0,0,1,32,len(d),off)); off+=len(d)
for d in pngs: out.write(d)
open(os.path.join(A,'asukey.ico'),'wb').write(out.getvalue())
# Extension du navigateur
E=os.path.join(ROOT,'extension')
for s in (16,32,48,128): render(s).save(os.path.join(E,f'icon{s}.png'))
# macOS
M=os.path.join(ROOT,'macos','Resources')
big=macos(1024)
for s in [16,32,128,256,512]:
    for k,suf in ((1,''),(2,'@2x')):
        macos(s*k).save(f'{M}/AppIcon.iconset/icon_{s}x{s}{suf}.png')
big.save(f'{M}/AppIcon.icns', sizes=[(16,16),(32,32),(64,64),(128,128),(256,256),(512,512),(1024,1024)])
# iOS (carré plein, clair et sombre)
I=os.path.join(ROOT,'ios','asukey','Assets.xcassets','AppIcon.appiconset')
ios(1024).convert('RGB').save(os.path.join(I,'icon-1024.png'))
ios(1024,dark=True).convert('RGB').save(os.path.join(I,'icon-1024-dark.png'))
print('ok')
