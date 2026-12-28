"""Joins the frames from shoot.mjs into ../img: a GIF, and a still picture for people who turned animations off.
With "webp" as argument it makes the pictures of README.md in docs/img. WebP keeps soft light free of stripes."""
import json, os, sys
from PIL import Image

here = os.path.dirname(os.path.abspath(__file__))
frames, out = here + '/../build/frames', here + '/../img'
os.makedirs(out, exist_ok=True)
for name, times in json.load(open(frames + '/list.json')).items():
    pictures = [Image.open(f'{frames}/{name}-{i}.png').convert('RGB') for i in range(len(times))]
    if sys.argv[1:] == ['webp']:
        docs = here + '/../../docs/img'
        os.makedirs(docs, exist_ok=True)
        pictures[0].save(f'{docs}/{name}.webp', save_all=True, append_images=pictures[1:], duration=times, loop=0, quality=72, method=4)
        pictures[0].save(f'{docs}/{name}.png', optimize=True)
        continue
    # One set of colours for all frames, so nothing flickers
    strip = Image.new('RGB', (960, 600 * len(pictures)))
    for i, p in enumerate(pictures):
        strip.paste(p, (0, 600 * i))
    colours = strip.resize((480, 300 * len(pictures))).quantize(255, method=Image.MEDIANCUT)
    gif = [p.quantize(palette=colours, dither=Image.Dither.NONE) for p in pictures]
    gif[0].save(f'{out}/{name}.gif', save_all=True, append_images=gif[1:], duration=times, loop=0, optimize=False, disposal=1)
    pictures[-1].quantize(255).save(f'{out}/{name}.png', optimize=True)
