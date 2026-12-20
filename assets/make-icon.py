"""Regenerate the multi-resolution Windows icon. The built icon ships with the source."""
from pathlib import Path
from PIL import Image, ImageDraw

image = Image.new("RGBA", (256, 256))
draw = ImageDraw.Draw(image)
draw.rounded_rectangle((4, 4, 251, 251), radius=64, fill=(69, 53, 97), outline=(211, 192, 233), width=5)
for x, h, color in [(52, 57, "#D0BBF4"), (90, 107, "#F3D7E4"), (128, 145, "#FFCBAF"), (166, 81, "#E6C4F5")]:
    draw.rounded_rectangle((x, 128-h//2, x+26, 128+h//2), radius=13, fill=color)
image.save(Path(__file__).with_name("Lilt.ico"), sizes=[(s,s) for s in (16,24,32,48,64,128,256)])
