"""Writes the drawings of both programs from shapes.json and tokens.json. Run it after a change to either file.

    python design/build.py

The Android drawables, the Android colors and the Windows icon are its output. Tests on both sides compare them with
the two files, so they can't drift apart. Needs Pillow for the icon.
"""
import json
import pathlib

from PIL import Image, ImageDraw

HERE = pathlib.Path(__file__).parent
RES = HERE.parent / "client/app/src/main/res"
SHAPES = json.loads((HERE / "shapes.json").read_text("utf-8"))
TOKENS = json.loads((HERE / "tokens.json").read_text("utf-8"))
NOTE = "<!-- Written by design/build.py. Change design/ instead. -->\n"
# The Windows program reads shapes.json itself. The app doesn't use these.
WINDOWS_ONLY = {"down"}
NS = 'xmlns:android="http://schemas.android.com/apk/res/android"'


def write(path, text):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, "utf-8", newline="\n")


def data(polygons):
    return " ".join("M" + " L".join(f"{x},{y}" for x, y in p) + " Z" for p in polygons)


def glyph(name, shape):
    write(RES / f"drawable/glyph_{name}.xml", f"""{NOTE}<vector {NS}
    android:width="24dp" android:height="24dp" android:viewportWidth="24" android:viewportHeight="24">
    <path android:fillColor="#FFFFFFFF" android:pathData="{data(shape['lit'])}" />
    <path android:fillColor="#73FFFFFF" android:pathData="{data(shape['dim'])}" />
</vector>
""")


def gradient(x1, y1, x2, y2, stops):
    items = "".join(f'\n                <item android:offset="{o}" android:color="{c}" />' for o, c in stops)
    return f"""<aapt:attr name="android:fillColor">
            <gradient android:type="linear" android:startX="{x1}" android:startY="{y1}" android:endX="{x2}" android:endY="{y2}">{items}
            </gradient>
        </aapt:attr>"""


def mark(size, scale, x, y, plate=""):
    m, c = SHAPES["mark"], TOKENS["color"]
    metal = gradient(7, 3, 30, 57, [(0, "#E9EFEB"), (1, "#8C9892")])
    light = gradient(37, 5, 45, 61, [(0, c["core"]), (0.45, c["light"]), (1, c["depth"])])
    return f"""{NOTE}<vector {NS} xmlns:aapt="http://schemas.android.com/aapt"
    android:width="{size}dp" android:height="{size}dp" android:viewportWidth="{size}" android:viewportHeight="{size}">
{plate}    <group android:translateX="{x}" android:translateY="{y}" android:scaleX="{scale}" android:scaleY="{scale}">
        <path android:pathData="{data([m['metal']])}">
        {metal}</path>
        <path android:fillColor="#24000000" android:pathData="{data([m['metalShade']])}" />
        <path android:pathData="{data([m['light']])}">
        {light}</path>
        <path android:fillColor="#59FFFFFF" android:pathData="{data([m['lightFacet']])}" />
    </group>
</vector>
"""


def colors():
    rows = [f'    <color name="{n}">{v}</color>' for n, v in TOKENS["color"].items()]
    rows += [f'    <color name="contrast_{n}">{v}</color>' for n, v in TOKENS["contrast"].items()]
    write(RES / "values/tokens.xml", NOTE + "<resources>\n" + "\n".join(rows) + "\n</resources>\n")


def rgb(value):
    return tuple(int(value[i:i + 2], 16) for i in (1, 3, 5))


def ramp(size, start, end, stops):
    """A linear gradient between two points. A small one is enough, because it is scaled up without a visible step."""
    small = 128
    k = size / small
    image = Image.new("RGB", (small, small))
    pixels = image.load()
    dx, dy = end[0] - start[0], end[1] - start[1]
    length = dx * dx + dy * dy
    for py in range(small):
        for px in range(small):
            t = max(0, min(1, (((px + .5) * k - start[0]) * dx + ((py + .5) * k - start[1]) * dy) / length))
            for (o1, c1), (o2, c2) in zip(stops, stops[1:]):
                if t <= o2:
                    at = (t - o1) / (o2 - o1)
                    pixels[px, py] = tuple(round(a + (b - a) * at) for a, b in zip(c1, c2))
                    break
    return image.resize((size, size), Image.BICUBIC)


def icon(size):
    """The mark on a cut plate. Small sizes lose the plate, because the mark needs every pixel."""
    k = 4 if size > 64 else 8
    big = size * k
    m, c = SHAPES["mark"], TOKENS["color"]
    image = Image.new("RGBA", (big, big))
    plate = size >= 40
    scale, off = (big * 0.72 / 64, big * 0.14) if plate else (big / 64, 0)

    def paint(polygon, fill, alpha=255):
        mask = Image.new("L", (big, big))
        ImageDraw.Draw(mask).polygon([tuple(v) for v in polygon], fill=alpha)
        layer = fill if isinstance(fill, Image.Image) else Image.new("RGB", (big, big), fill)
        layer = layer.convert("RGBA")
        layer.putalpha(mask)
        image.alpha_composite(layer)

    if plate:
        a, b = big * 0.02, big * 0.98
        cut = big * 0.2
        shape = [(a + cut, a), (b - cut, a), (b, a + cut), (b, b - cut), (b - cut, b), (a + cut, b), (a, b - cut), (a, a + cut)]
        paint(shape, ramp(big, (0, 0), (big * .4, big), [(0, rgb(c["shell_high"])), (1, rgb(c["canvas"]))]))

    def at(points):
        return [(x * scale + off, y * scale + off) for x, y in points]

    s, e = at([(7, 3), (30, 57)])
    paint(at(m["metal"]), ramp(big, s, e, [(0, rgb("#E9EFEB")), (1, rgb("#8C9892"))]))
    paint(at(m["metalShade"]), (0, 0, 0), 36)
    s, e = at([(37, 5), (45, 61)])
    paint(at(m["light"]), ramp(big, s, e, [(0, rgb(c["core"])), (.45, rgb(c["light"])), (1, rgb(c["depth"]))]))
    paint(at(m["lightFacet"]), (255, 255, 255), 89)
    return image.resize((size, size), Image.LANCZOS)


def main():
    for old in (RES / "drawable").glob("glyph_*.xml"):
        old.unlink()
    for name, shape in SHAPES["glyphs"].items():
        if name not in WINDOWS_ONLY:
            glyph(name, shape)
    colors()
    c = TOKENS["color"]
    write(RES / "drawable/mark.xml", mark(64, 1, 0, 0))
    plate = "M22,2 H86 L106,22 V86 L86,106 H22 L2,86 V22 Z"
    write(RES / "drawable/ic_launcher.xml", mark(108, 1.18, 16.2, 16.2,
          f'    <path android:fillColor="{c["shell"]}" android:pathData="{plate}" />\n'))
    # The launcher masks an adaptive icon, so the mark stays inside its safe circle.
    write(RES / "drawable/ic_launcher_front.xml", mark(108, 0.86, 26.5, 26.5))
    write(RES / "drawable-v26/ic_launcher.xml", f"""{NOTE}<adaptive-icon {NS}>
    <background android:drawable="@color/shell" />
    <foreground android:drawable="@drawable/ic_launcher_front" />
    <monochrome android:drawable="@drawable/ic_launcher_front" />
</adaptive-icon>
""")
    images = [icon(size) for size in (16, 20, 24, 32, 40, 48, 64, 128, 256)]
    target = HERE.parent / "host/ShieldBreaker.Desktop/ShieldBreaker.ico"
    images[-1].save(target, sizes=[i.size for i in images], append_images=images[:-1])


if __name__ == "__main__":
    main()
