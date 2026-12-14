# Dessin du logo d'asukey (0.3.2) : « serrure monumentale ».
# Tuile blanche arrondie, et dessus une grande serrure en deux aplats : tête ronde bleue (dégradé bleu → bleu-violet),
# corps violet. Les coordonnées viennent de la grille 64 × 64 du SVG de référence (docs/logo/asukey-logo.svg).
from PIL import Image, ImageDraw
import os, sys

HEAD=((0x2A,0x8B,0xFF),(0x6A,0x45,0xF5))   # dégradé diagonal de la tête (haut gauche → bas droite)
BODY=((0x8A,0x6B,0xFF),(0x5B,0x3B,0xEF))   # dégradé vertical du corps (haut → bas)
TILE=(255,255,255); EDGE=(214,220,234)

def _grad(S, c1, c2, diag):
    small=Image.new("RGB",(256,256)); px=small.load()
    for y in range(256):
        for x in range(256):
            t=(x+y)/510 if diag else y/255
            px[x,y]=tuple(int(c1[i]+(c2[i]-c1[i])*t) for i in range(3))
    return small.resize((S,S),Image.BICUBIC)

def _glyph_masks(S, ox, oy, u):
    """Masques de la tête et du corps ; u = taille d'une unité de la grille 64, (ox, oy) = origine."""
    head=Image.new("L",(S,S),0); body=Image.new("L",(S,S),0)
    P=lambda x,y:(ox+x*u,oy+y*u)
    cx,cy,r=32,24,15
    ImageDraw.Draw(head).ellipse([*P(cx-r,cy-r),*P(cx+r,cy+r)],fill=255)
    # corps : trapèze de y 33 à 55.5 (haut 25 → 39, bas 20.4 → 43.6), coins du bas arrondis
    d=ImageDraw.Draw(body); rr=2.4
    d.polygon([P(25,30),P(39,30),P(43.6,55.5-rr),P(20.4,55.5-rr)],fill=255)
    d.rounded_rectangle([*P(20.4,55.5-2*rr),*P(43.6,55.5)],radius=rr*u,fill=255)
    return head, body

def glyph_layer(S, ox, oy, u, color=None):
    layer=Image.new("RGBA",(S,S),(0,0,0,0))
    head,body=_glyph_masks(S,ox,oy,u)
    if color is None:
        b=_grad(S,*BODY,False).convert("RGBA"); h=_grad(S,*HEAD,True).convert("RGBA")
        layer.paste(b,(0,0),body); layer.paste(h,(0,0),head)
    else:
        solid=Image.new("RGBA",(S,S),color); layer.paste(solid,(0,0),body); layer.paste(solid,(0,0),head)
    return layer

def mark(S, radius=14/64, margin=0.03, edge=True, square=False, bg=TILE):
    """Icône complète à la taille S (déjà sur-échantillonnée par l'appelant)."""
    img=Image.new("RGBA",(S,S),(0,0,0,0)); d=ImageDraw.Draw(img)
    m=0 if square else S*margin; side=S-2*m
    if square: d.rectangle([0,0,S,S],fill=bg+(255,))
    else: d.rounded_rectangle([m,m,S-m,S-m],radius=side*radius,fill=bg+(255,),outline=(EDGE+(255,)) if edge else None,width=max(1,round(S/96)) if edge else 0)
    img.alpha_composite(glyph_layer(S,m,m,side/64))
    return img

def render(size, kind="auto"):
    k=8 if size<=64 else 4
    return mark(size*k).resize((size,size),Image.LANCZOS)

full=small=mark   # anciens noms, gardés pour les scripts

def mono(size):
    """Écran de verrouillage de Windows : serrure seule, blanche, qui remplit le carré."""
    k=8; S=size*k
    u=S*0.94/46.5; ox=S/2-32*u; oy=S/2-((9+55.5)/2)*u
    return glyph_layer(S,ox,oy,u,color=(255,255,255,255)).resize((size,size),Image.LANCZOS)

def taskbar(size, fill=0.96):
    """Barre des tâches, Alt+Tab, barre de titre et .ico (0.3.2) : la serrure seule, en couleurs, qui remplit la hauteur.
    Une tuile blanche se perd sur une barre des tâches claire ; la serrure colorée se voit sur les deux thèmes."""
    k=8 if size<=64 else 4; S=size*k
    u=S*fill/46.5; ox=S/2-32*u; oy=S/2-((9+55.5)/2)*u
    return glyph_layer(S,ox,oy,u).resize((size,size),Image.LANCZOS)

def onCanvas(w,h,iconSize):
    img=Image.new("RGBA",(w,h),(0,0,0,0)); ic=render(iconSize)
    img.alpha_composite(ic,((w-iconSize)//2,(h-iconSize)//2)); return img

def macos(S=1024):
    """Icône macOS : plaque blanche sur la grille d'Apple (824/1024, rayon 22,5 %), ombre légère, serrure au centre."""
    from PIL import ImageFilter
    k=2 if S>=256 else 8; B=S*k; img=Image.new("RGBA",(B,B),(0,0,0,0))
    m=B*100/1024; size=B-2*m
    sh=Image.new("RGBA",(B,B),(0,0,0,0)); ImageDraw.Draw(sh).rounded_rectangle([m,m+B*0.012,m+size,m+size+B*0.012],size*0.225,fill=(40,50,90,70))
    img.alpha_composite(sh.filter(ImageFilter.GaussianBlur(B*0.012)))
    ImageDraw.Draw(img).rounded_rectangle([m,m,m+size,m+size],size*0.225,fill=TILE+(255,))
    img.alpha_composite(glyph_layer(B,m,m,size/64))
    return img.resize((S,S),Image.LANCZOS)

def ios(S=1024, dark=False):
    """Icône iOS : carré plein (iOS arrondit lui-même), blanc, ou gris très foncé pour l'apparence sombre."""
    k=2; img=mark(S*k,square=True,bg=(28,28,30) if dark else TILE)
    return img.resize((S,S),Image.LANCZOS)

if __name__=="__main__":
    out=sys.argv[1]; os.makedirs(out,exist_ok=True)
    for s in (16,24,32,48,64,256,512): render(s).save(f"{out}/preview-{s}.png")
    mono(96).save(f"{out}/preview-mono.png"); macos().save(f"{out}/preview-mac.png"); ios().save(f"{out}/preview-ios.png"); ios(dark=True).save(f"{out}/preview-ios-dark.png")
