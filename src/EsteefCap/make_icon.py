"""Draws EsteefCap.ico (brass ring + rewind mark on charcoal, same as the tray icon). Run once: python make_icon.py"""
from PIL import Image, ImageDraw

BG, RING, MARK = (0x24, 0x26, 0x2A, 255), (0xB0, 0x8D, 0x57, 255), (0xE4, 0xDF, 0xD3, 255)


def draw(n):
    s = 4                                       # draw big, then scale down for smooth edges
    W = n * s
    im = Image.new("RGBA", (W, W), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    pad = W * 0.03
    d.ellipse([pad, pad, W - pad, W - pad], fill=BG)
    ring = W * 0.09
    d.ellipse([pad + ring / 2, pad + ring / 2, W - pad - ring / 2, W - pad - ring / 2], outline=RING, width=int(ring))
    c, h = W / 2, W * 0.22
    d.polygon([(c - W * 0.02, c - h), (c - W * 0.02, c + h), (c - W * 0.27, c)], fill=MARK)
    d.polygon([(c + W * 0.25, c - h), (c + W * 0.25, c + h), (c + W * 0.0, c)], fill=MARK)
    return im.resize((n, n), Image.LANCZOS)


sizes = [16, 24, 32, 48, 64, 128, 256]
draw(256).save("EsteefCap.ico", sizes=[(n, n) for n in sizes], append_images=[draw(n) for n in sizes[:-1]])
print("EsteefCap.ico written")
