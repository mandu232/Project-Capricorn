# Generates the tileable textures for the CyberCity test environment.
# Run with Blender's bundled Python (it ships numpy):
#   "C:/Program Files/Blender Foundation/Blender 5.2/5.2/python/bin/python.exe" Tools/CyberCity/gen_textures.py
import os, struct, zlib
import numpy as np

OUT = os.path.join(os.path.dirname(__file__), "..", "..", "Assets", "Environment", "CyberCity", "Textures")
OUT = os.path.abspath(OUT)
os.makedirs(OUT, exist_ok=True)
rng = np.random.default_rng(1234)


def save_png(name, img):
    """img: float array HxWx3 or HxWx4 in 0..1 (sRGB values)."""
    img = np.clip(img, 0.0, 1.0)
    h, w, c = img.shape
    data = (img * 255.0 + 0.5).astype(np.uint8)
    raw = b"".join(b"\x00" + data[y].tobytes() for y in range(h))
    color_type = 2 if c == 3 else 6

    def chunk(tag, payload):
        return struct.pack(">I", len(payload)) + tag + payload + struct.pack(">I", zlib.crc32(tag + payload) & 0xFFFFFFFF)

    png = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, color_type, 0, 0, 0))
    png += chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b"")
    with open(os.path.join(OUT, name + ".png"), "wb") as f:
        f.write(png)
    print("wrote", name)


def noise(n, scale, sx=1.0, sy=1.0):
    """Periodic band-limited noise, zero mean / unit std. scale ~ feature size in pixels."""
    w = rng.standard_normal((n, n))
    f = np.fft.fftfreq(n)
    fx, fy = np.meshgrid(f, f)
    g = np.exp(-((fx * sx) ** 2 + (fy * sy) ** 2) * (scale ** 2) * 2.0 * np.pi ** 2)
    r = np.real(np.fft.ifft2(np.fft.fft2(w) * g))
    return (r - r.mean()) / (r.std() + 1e-8)


def fbm(n, base, octaves=4):
    out = np.zeros((n, n))
    amp, sc, tot = 1.0, base, 0.0
    for _ in range(octaves):
        out += noise(n, sc) * amp
        tot += amp
        amp *= 0.5
        sc *= 0.5
    return out / tot


def smooth(x, a, b):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


def rgb(gray, tint):
    return gray[..., None] * np.array(tint)[None, None, :]


def draw_crack(mask, n, steps, width=1):
    y, x = rng.integers(0, n, 2)
    ang = rng.uniform(0, 2 * np.pi)
    for _ in range(steps):
        ang += rng.normal(0, 0.35)
        x = (x + np.cos(ang) * 1.5) % n
        y = (y + np.sin(ang) * 1.5) % n
        for dx in range(-width + 1, width):
            mask[int(y) % n, int(x + dx) % n] = 1.0
        if rng.random() < 0.02:  # branch
            draw_crack_from(mask, n, int(x), int(y), steps // 3)


def draw_crack_from(mask, n, x, y, steps):
    ang = rng.uniform(0, 2 * np.pi)
    for _ in range(steps):
        ang += rng.normal(0, 0.4)
        x = (x + np.cos(ang) * 1.5) % n
        y = (y + np.sin(ang) * 1.5) % n
        mask[int(y) % n, int(x) % n] = 0.7


def blur(img, s):
    n = img.shape[0]
    f = np.fft.fftfreq(n)
    fx, fy = np.meshgrid(f, f)
    g = np.exp(-(fx ** 2 + fy ** 2) * (s ** 2) * 2.0 * np.pi ** 2)
    return np.real(np.fft.ifft2(np.fft.fft2(img) * g))


N = 512

# ---------------------------------------------------------------- concrete (one tile = 4 m slab)
def concrete(name, base, tint, joints=True, stains=0.5):
    g = base + 0.07 * fbm(N, 40) + 0.035 * fbm(N, 6, 3)
    st = smooth(fbm(N, 60), 0.3, 1.2) * stains
    g *= 1.0 - 0.45 * st
    sp = rng.random((N, N))
    g -= (sp > 0.985) * 0.08
    g += (sp < 0.006) * 0.06
    cr = np.zeros((N, N))
    for _ in range(7):
        draw_crack(cr, N, int(rng.integers(80, 260)))
    cr = np.clip(cr + 0.5 * blur(cr, 1.2), 0, 1)
    g *= 1.0 - 0.55 * cr
    if joints:
        j = np.zeros((N, N))
        j[:3, :] = 1; j[:, :3] = 1
        j = np.clip(j + 0.6 * blur(j, 2.5), 0, 1)
        g *= 1.0 - 0.5 * j
    save_png(name, rgb(g, tint))


concrete("T_Concrete", 0.46, (0.97, 0.98, 1.0))
concrete("T_ConcretePatch", 0.36, (1.0, 0.98, 0.95), joints=False, stains=0.8)

# ---------------------------------------------------------------- metal plate (one tile = 2 m, 2x2 plates)
def plate(name, tread):
    g = 0.42 + 0.05 * fbm(N, 30) + 0.02 * fbm(N, 4, 2)
    yy, xx = np.mgrid[0:N, 0:N]
    if tread:  # diamond tread lozenges
        p = 22.0
        u = ((xx + yy) % p) / p
        v = ((xx - yy) % p) / p
        loz = np.exp(-(((u - 0.5) / 0.08) ** 2 + ((v - 0.5) / 0.3) ** 2))
        loz2 = np.exp(-(((u - 0.0) / 0.3) ** 2 + ((v - 0.0) / 0.08) ** 2))
        g += 0.12 * (loz + loz2) - 0.04
    # scratches
    sc = np.zeros((N, N))
    for _ in range(260):
        x, y = rng.uniform(0, N, 2)
        a = rng.uniform(0, np.pi)
        L = rng.uniform(8, 50)
        for t in np.linspace(0, L, int(L)):
            sc[int(y + np.sin(a) * t) % N, int(x + np.cos(a) * t) % N] = 1
    g += 0.09 * sc
    # seams + rivets
    seam = np.zeros((N, N))
    hl = np.zeros((N, N))
    for s in (0, N // 2):
        seam[s:s + 3, :] = 1; seam[:, s:s + 3] = 1
        hl[(s + 3) % N, :] = 1; hl[:, (s + 3) % N] = 1
    g = g * (1 - 0.8 * seam) + 0.12 * hl
    riv = np.zeros((N, N))
    for s in (0, N // 2):
        for off in (14, -14):
            c = (s + off) % N
            for k in range(8, N, 32):
                for (cy, cx) in ((c, k), (k, c)):
                    d = (yy - cy) ** 2 + (xx - cx) ** 2
                    riv = np.maximum(riv, np.exp(-d / 9.0))
    g += 0.25 * riv
    edge = blur(seam, 6) * 1.5
    g *= 1 - 0.35 * np.clip(edge, 0, 1)
    col = rgb(g, (0.92, 0.95, 1.0))
    rust = smooth(fbm(N, 50) + 0.7 * np.clip(edge, 0, 1) * 2, 0.6, 1.6)
    rc = np.array([0.42, 0.22, 0.12]) * (0.7 + 0.3 * (fbm(N, 5, 2)[..., None] * 0.5 + 0.5))
    col = col * (1 - rust[..., None] * 0.75) + rc * rust[..., None] * 0.75
    save_png(name, col)


plate("T_MetalPlate", False)
plate("T_TreadPlate", True)

# ---------------------------------------------------------------- facade panels (one tile = 4 m)
def facade(name, base, tint):
    g = base + 0.05 * fbm(N, 40) + 0.02 * fbm(N, 5, 2)
    streak = noise(N, 1, sx=8.0, sy=0.12)  # long vertical streaks
    g *= 1 - 0.22 * smooth(streak, 0.0, 2.0)
    seam = np.zeros((N, N))
    for y in range(0, N, 128):
        seam[y:y + 3, :] = 1
    for i, y in enumerate(range(0, N, 128)):
        off = 0 if i % 2 == 0 else 128
        for x in range(off, N + off, 256):
            seam[y:y + 128, x % N:(x % N) + 3] = 1
    g *= 1 - 0.6 * np.clip(seam + 0.4 * blur(seam, 2), 0, 1)
    under = np.roll(seam, 4, axis=0)  # grime dripping under each horizontal seam
    g *= 1 - 0.25 * np.clip(blur(under, 5) * 3, 0, 1)
    save_png(name, rgb(g, tint))


facade("T_Facade", 0.40, (0.95, 0.97, 1.0))
facade("T_FacadeWarm", 0.40, (1.0, 0.96, 0.92))

# ---------------------------------------------------------------- grate (one tile = 1 m)
yy, xx = np.mgrid[0:N, 0:N]
bar = ((xx % 32) < 20).astype(float)
shade = np.where(bar > 0, 0.45 - 0.2 * ((xx % 32) / 20.0), 0.02)
cross = ((yy % 128) < 10).astype(float)
g = np.maximum(shade, cross * 0.4) + 0.04 * fbm(N, 20)
save_png("T_Grate", rgb(g, (0.95, 0.97, 1.0)))

# ---------------------------------------------------------------- painted metal with chipped rust (tile = 2 m)
g = 0.78 + 0.05 * fbm(N, 30)
chips = smooth(fbm(N, 14, 3), 0.9, 1.25)
dirt = smooth(fbm(N, 80), 0.0, 1.5) * 0.35
paint = rgb(g * (1 - dirt), (1, 1, 1))
rustc = np.array([0.36, 0.20, 0.11])
col = paint * (1 - chips[..., None]) + rustc * chips[..., None]
save_png("T_Painted", col)

# ---------------------------------------------------------------- hazard stripes (tile = 1 m)
st = (((xx + yy) // 64) % 2).astype(float)
wear = smooth(fbm(N, 10, 3), 0.7, 1.3)
yellow = np.array([0.95, 0.72, 0.08])
black = np.array([0.06, 0.06, 0.06])
col = st[..., None] * yellow + (1 - st[..., None]) * black
col = col * (1 - 0.6 * wear[..., None]) + 0.25 * wear[..., None] * 0.5
save_png("T_Hazard", col * (0.85 + 0.15 * fbm(N, 30)[..., None]))

# ---------------------------------------------------------------- screens (billboard ads)
W, H = 512, 256
y, x = np.mgrid[0:H, 0:W] / np.array([H, W])[:, None, None]
def screen(name, c0, c1, accent):
    img = (1 - y[..., None]) * np.array(c0) + y[..., None] * np.array(c1)
    d = np.sqrt(((x - 0.72) * 2.0) ** 2 + (y - 0.45) ** 2)
    ring = np.exp(-((d - 0.28) / 0.025) ** 2)
    img += ring[..., None] * np.array(accent)
    img += (d < 0.22)[..., None] * np.array(accent) * 0.35
    # stripes through the disc
    img *= 1 - 0.5 * ((d < 0.26) & ((y * 40 % 4) < 1.2))[..., None]
    # "text" blocks
    for row in range(4):
        cx = 0.06
        while cx < 0.48:
            w = rng.uniform(0.01, 0.05)
            if rng.random() < 0.85:
                m = (x > cx) & (x < cx + w) & (y > 0.2 + row * 0.15) & (y < 0.2 + row * 0.15 + (0.08 if row == 0 else 0.05))
                img += m[..., None] * (np.array([1, 1, 1]) * (0.9 if row == 0 else 0.5))
            cx += w + 0.012
    scan = 0.85 + 0.15 * np.sin(np.arange(H) * np.pi)[:, None, None]
    img = img * scan
    save_png(name, np.clip(img, 0, 1))


screen("T_ScreenA", (0.9, 0.12, 0.55), (0.22, 0.04, 0.35), (0.2, 0.95, 1.0))
screen("T_ScreenB", (0.1, 0.45, 0.95), (0.02, 0.08, 0.25), (1.0, 0.25, 0.45))

# ---------------------------------------------------------------- VFX: radial glow, smoke puff, rain streak
M = 256
yy, xx = (np.mgrid[0:M, 0:M] + 0.5) / M * 2 - 1
r = np.sqrt(xx ** 2 + yy ** 2)
glow = np.clip(1 - r, 0, 1) ** 2.2
save_png("T_GlowRadial", np.dstack([np.ones((M, M))] * 3 + [glow]))

n = (noise(M, 18) * 0.5 + noise(M, 6) * 0.25)
puff = np.clip((1 - r) * 1.4 + n * 0.35 - 0.2, 0, 1) ** 1.5 * smooth(1 - r, 0, 0.5)
save_png("T_Smoke", np.dstack([np.ones((M, M))] * 3 + [puff]))

haze = np.clip(fbm(M, 40) * 0.35 + 0.5, 0, 1) * smooth(1 - np.maximum(np.abs(xx), np.abs(yy)), 0, 0.6)
save_png("T_Haze", np.dstack([np.ones((M, M))] * 3 + [haze]))

rain = np.exp(-(xx / 0.12) ** 2) * smooth(1 - np.abs(yy), 0, 0.8)
save_png("T_Rain", np.dstack([np.ones((M, M))] * 3 + [rain]))
print("done")

# ---------------------------------------------------------------- puddle mask (tile = 7 m): R = how wet (puddles ~1, damp ~0.15)
blobs = smooth(fbm(N, 55), 0.38, 0.62)
damp = 0.12 + 0.12 * smooth(fbm(N, 14, 3), -0.5, 1.0)
wet = np.clip(np.maximum(blobs, damp), 0, 1)
save_png("T_Puddle", np.dstack([wet, wet, wet]))
print("puddle done")

# ---------------------------------------------------------------- hologram panel: frame, grid, UI blocks (alpha = mask)
HW, HH = 256, 512
yy, xx = np.mgrid[0:HH, 0:HW]
a = np.zeros((HH, HW))
a = np.maximum(a, ((xx < 5) | (xx > HW - 6) | (yy < 5) | (yy > HH - 6)).astype(float) * 0.9)   # frame
a = np.maximum(a, (((xx % 32) < 1) | ((yy % 32) < 1)).astype(float) * 0.18)                    # grid
a = np.maximum(a, 0.12 + 0.18 * (yy / HH))                                                     # body, brighter near the bottom emitter
for _ in range(14):                                                                            # UI blocks
    x0, y0 = rng.integers(10, HW - 60), rng.integers(10, HH - 30)
    w, h = rng.integers(20, 60), rng.integers(4, 16)
    a[y0:y0 + h, x0:x0 + w] = np.maximum(a[y0:y0 + h, x0:x0 + w], rng.uniform(0.35, 0.7))
cy, cx = HH * 0.28, HW * 0.5                                                                    # target ring
d = np.sqrt((yy - cy) ** 2 + (xx - cx) ** 2)
a = np.maximum(a, np.exp(-((d - 70) / 2.5) ** 2) * 0.8)
a = np.maximum(a, np.exp(-((d - 52) / 1.5) ** 2) * 0.5 * ((np.arctan2(yy - cy, xx - cx) % 0.6) < 0.35))
save_png("T_HoloGrid", np.dstack([np.ones((HH, HW))] * 3 + [np.clip(a, 0, 1)]))
print("holo done")
