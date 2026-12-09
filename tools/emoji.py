# 토스페이스 컬러 이모지를 PNG로 미리 그림 (WPF는 컬러 글꼴을 흑백으로만 그려서)
import sys
from PIL import Image, ImageDraw, ImageFont
font_path, out = sys.argv[1], sys.argv[2]
M = {
 "calendar":"📅","spiral":"🗓️","search":"🔍","memo":"📝","monkey":"🙈","cloud":"☁️","gear":"⚙️","alarm":"⏰","warn":"⚠️",
 "check":"✅","repeat":"🔁","bell":"🔔","pin":"📍","crayon":"🖍️","clip":"📎","party":"🎉","sun":"☀️","suncloud":"🌤️",
 "moon":"🌙","work":"💼","trash":"🗑️","clock":"🕘","pencil":"✏️","floppy":"💾","lock":"🔒","sparkles":"✨","desktop":"🖥️",
 "eye":"👁️","dividers":"🗂️","sync":"🔄","bulb":"💡","hourglass":"⏳","pushpin":"📌","label":"🏷️","feather":"🪶","wave":"👋",
 "link":"🔗","plus":"➕","phone":"📱","key":"🔑","speech":"💬","coffee":"☕","return":"↩️","star":"⭐","inbox":"📥",
 "seedling":"🌱","laptop":"💻","house":"🏠",
 "point":"👆","clipboard":"📋","shield":"🛡️","mouse":"🖱️","lockkey":"🔐",
}
S = 72
f = ImageFont.truetype(font_path, 109)
for name, ch in M.items():
    base = ch.replace("️", "")
    im = Image.new("RGBA", (160, 160), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    d.text((10, 10), base, font=f, embedded_color=True)
    bb = im.getbbox()
    if not bb:
        print("빈 그림:", name); continue
    im = im.crop(bb)
    w, h = im.size
    side = max(w, h)
    sq = Image.new("RGBA", (side, side), (0, 0, 0, 0))
    sq.paste(im, ((side - w) // 2, (side - h) // 2))
    sq = sq.resize((S, S), Image.LANCZOS)
    sq.save(f"{out}/{name}.png", optimize=True)
print(len(M), "개")
