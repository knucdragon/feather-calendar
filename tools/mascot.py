# 깃털이 (앱 아이콘의 깃털 캐릭터) 표정 그림
import math, sys
from PIL import Image, ImageDraw, ImageFilter
out = sys.argv[1]
S = 1024
INK = (43, 52, 73, 255)

def feather(img, CX=512, CY=470, ang_deg=28):
    ang = math.radians(ang_deg)
    def rot(x, y): return (CX + x*math.cos(ang) - y*math.sin(ang), CY + x*math.sin(ang) + y*math.cos(ang))
    top, bot = -380, 260
    left, right = [], []
    for i in range(101):
        t = i/100; y = top + (bot-top)*t
        w = 205*(math.sin(math.pi*t)**0.75)*(0.85+0.15*t)
        nL = 44 if abs(y-(-50)) < 30 else 0
        nR = 40 if abs(y-100) < 28 else 0
        left.append((-w + nL*(1-abs(y+50)/30) if nL else -w, y))
        right.append((w - nR*(1-abs(y-100)/28) if nR else w, y))
    f = Image.new("RGBA", (S, S), (0, 0, 0, 0)); fd = ImageDraw.Draw(f)
    poly = [rot(x, y) for x, y in right] + [rot(x, y) for x, y in reversed(left)]
    # 그림자
    sh = Image.new("RGBA", (S, S), (0, 0, 0, 0)); sd = ImageDraw.Draw(sh)
    sd.polygon([(x+6, y+16) for x, y in poly], fill=(120, 80, 0, 60))
    img.alpha_composite(sh.filter(ImageFilter.GaussianBlur(14)))
    fd.polygon(poly, fill=(255, 196, 61, 255))
    poly2 = [rot(x*0.55-24, y) for x, y in right[5:95]] + [rot(-9, y) for x, y in reversed(right[5:95])]
    fd.polygon(poly2, fill=(255, 214, 110, 255))
    fd.line([rot(0, 85), rot(0, bot+140)], fill=(201, 128, 24, 255), width=24)
    fd.line([rot(0, top+60), rot(0, -85)], fill=(232, 160, 40, 255), width=14)
    e = rot(0, bot+140); fd.ellipse([e[0]-14, e[1]-14, e[0]+14, e[1]+14], fill=(201, 128, 24, 255))
    img.alpha_composite(f)
    return rot

def face(img, rot, kind):
    d = ImageDraw.Draw(img)
    ex, ey = rot(-64, -24); fx, fy = rot(64, -24)
    if kind in ("happy", "search"):
        for (x, y) in ((ex, ey), (fx, fy)):
            dx = 8 if kind == "search" else 0
            d.ellipse((x-26, y-31, x+26, y+31), fill=INK)
            d.ellipse((x-11+dx, y-21, x+6+dx, y-4), fill=(255, 255, 255, 255))
    elif kind == "sleepy":
        for (x, y) in ((ex, ey), (fx, fy)):
            d.arc((x-30, y-26, x+30, y+22), start=20, end=160, fill=INK, width=12)
    elif kind == "cheer":
        for (x, y) in ((ex, ey), (fx, fy)):
            d.arc((x-30, y-18, x+30, y+38), start=200, end=340, fill=INK, width=13)
    mx, my = rot(0, 44)
    if kind == "cheer":
        d.chord((mx-46, my-34, mx+46, my+46), start=0, end=180, fill=(201, 74, 74, 255))
        d.chord((mx-24, my+16, mx+24, my+46), start=0, end=180, fill=(255, 150, 150, 255))
    elif kind == "sleepy":
        d.ellipse((mx-14, my-6, mx+14, my+18), fill=INK)
    elif kind == "search":
        d.arc((mx-30, my-16, mx+40, my+20), start=30, end=150, fill=INK, width=12)
    else:
        d.arc((mx-54, my-46, mx+54, my+26), start=20+28, end=160+28, fill=INK, width=13)
    for (x, y) in (rot(-116, 34), rot(116, 34)):
        d.ellipse((x-28, y-19, x+28, y+19), fill=(255, 140, 140, 170))

def star(d, cx, cy, r, col):
    pts = []
    for i in range(10):
        a = math.pi/2 + i*math.pi/5
        rr = r if i % 2 == 0 else r*0.45
        pts.append((cx + rr*math.cos(a), cy - rr*math.sin(a)))
    d.polygon(pts, fill=col)

for kind in ("happy", "sleepy", "cheer", "search"):
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    rot = feather(img)
    face(img, rot, kind)
    d = ImageDraw.Draw(img)
    if kind == "sleepy":
        # 손으로 그린 z
        for (x, y, s) in ((790, 250, 64), (880, 150, 46)):
            d.line([(x, y), (x+s, y), (x, y+s), (x+s, y+s)], fill=(124, 147, 255, 255), width=int(s/5), joint="curve")
    if kind == "cheer":
        star(d, 190, 210, 54, (255, 196, 61, 255)); star(d, 850, 300, 40, (124, 147, 255, 255)); star(d, 160, 620, 34, (249, 140, 180, 255))
    if kind == "search":
        # 물음표 대신 작은 돋보기
        cx, cy = 810, 690
        d.ellipse((cx-70, cy-70, cx+70, cy+70), outline=(110, 120, 140, 255), width=22)
        d.ellipse((cx-48, cy-48, cx+48, cy+48), fill=(220, 236, 255, 200))
        d.line([(cx+50, cy+50), (cx+120, cy+120)], fill=(110, 120, 140, 255), width=30)
    bb = img.getbbox()
    pad = 30
    img = img.crop((max(0, bb[0]-pad), max(0, bb[1]-pad), min(S, bb[2]+pad), min(S, bb[3]+pad)))
    w, h = img.size; side = max(w, h)
    sq = Image.new("RGBA", (side, side), (0, 0, 0, 0)); sq.paste(img, ((side-w)//2, (side-h)//2))
    sq.resize((176, 176), Image.LANCZOS).save(f"{out}/{kind}.png", optimize=True)
print("ok")
