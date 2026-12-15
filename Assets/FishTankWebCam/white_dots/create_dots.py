import random
from PIL import Image, ImageDraw

width, height = 512, 512
img = Image.new("RGB", (width, height), (0, 0, 0))
draw = ImageDraw.Draw(img)

for _ in range(20):
    diameter = random.randint(5, 10)
    radius = diameter / 2.0
    x = random.uniform(radius, width - radius)
    y = random.uniform(radius, height - radius)
    draw.ellipse([x - radius, y - radius, x + radius, y + radius], fill=(255, 255, 255))

img.save("dots.png", "PNG")
