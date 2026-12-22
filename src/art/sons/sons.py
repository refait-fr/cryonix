# Les sons de Cryonix : des barres de glace frappees, calculees ici. Rien n'est enregistre ni emprunte.
import numpy as np, wave
SR = 44100; rng = np.random.default_rng(4)
def t(d): return np.arange(int(SR * d)) / SR
def glass(f, d, hard=1., det=0.):
    x = t(d); y = np.zeros_like(x)
    for k, (r, a, q) in enumerate(((1, 1, 1), (2.756, .55 * hard, .55), (5.404, .30 * hard, .30), (8.933, .16 * hard, .17))):
        if f * r > 15000: continue
        y += a * np.sin(2 * np.pi * f * r * x * (1 + det * np.exp(-x * 30)) + k) * np.exp(-x * 6.9 / (d * q))
    return y * np.minimum(1, x / .0012)
def noise(d, lo, hi, decay):
    n = int(SR * d); F = np.fft.rfft(rng.normal(size=n)); fr = np.fft.rfftfreq(n, 1 / SR); F *= np.exp(-(np.log(np.maximum(fr, 1) / np.sqrt(lo * hi)) / np.log(hi / lo) * 2) ** 2); y = np.fft.irfft(F, n); y /= np.abs(y).max()
    return y * np.exp(-t(d)[:n] * decay) * np.minimum(1, t(d)[:n] / .0008)
def put(total, *parts):
    y = np.zeros(int(SR * total))
    for at, s, g in parts: i = int(at * SR); s = s[:len(y) - i]; y[i:i + len(s)] += s * g
    return y
def room(y, wet=.22, d=.6):
    # une petite grotte : quelques echos flous
    n = int(SR * d); ir = rng.normal(size=n) * np.exp(-np.arange(n) / SR * 6.9 / d); F = np.fft.rfft(ir); fr = np.fft.rfftfreq(n, 1 / SR); ir = np.fft.irfft(F * np.exp(-(fr / 5200) ** 2), n); ir /= np.sqrt((ir ** 2).sum())
    m = len(y) + n; w = np.fft.irfft(np.fft.rfft(y, m) * np.fft.rfft(ir, m), m); z = np.zeros(m); z[:len(y)] = y; return z + wet * w
def save(name, y, peak):
    y = y / np.abs(y).max() * peak; k = int(SR * .02); y[-k:] *= np.linspace(1, 0, k)
    with wave.open(name + '.wav', 'wb') as f: f.setnchannels(1); f.setsampwidth(2); f.setframerate(SR); f.writeframes((y * 32767).astype('<i2').tobytes())
    print(name, round(len(y) / SR, 2), 's pic', peak, 'rms %.3f' % np.sqrt((y ** 2).mean()))
save('frole', glass(2637, .12, .5), .05)
save('page', room(put(.30, (0, glass(1318.5, .26, .8), 1), (0, noise(.03, 3000, 9000, 160), .35)), .18, .35), .16)
save('oui', room(put(.42, (0, glass(1174.7, .2, .8), .8), (.07, glass(1760, .34, .8), 1)), .2, .4), .18)
save('non', room(put(.40, (0, glass(1174.7, .2, .7), .9), (.07, glass(880, .3, .6), 1)), .2, .4), .16)
save('pret', room(put(1.5, (0, glass(880, 1.0), .8), (.13, glass(1108.7, 1.0), .8), (.26, glass(1318.5, 1.0), .8), (.42, glass(1760, 1.1), 1)), .3, 1.0), .30)
save('photo', put(.16, (0, noise(.05, 1800, 7000, 90), 1), (.06, noise(.06, 1200, 5000, 80), .8), (.0, glass(2093, .14, .6), .25)), .22)
save('souci', room(put(.7, (0, glass(220, .55, .5), 1), (.14, glass(207.6, .55, .5), 1), (0, noise(.05, 500, 2500, 70), .3)), .22, .5), .24)
d = 2.6; x = t(d); rise = np.clip(x / .85, 0, 1); sub = np.sin(2 * np.pi * np.cumsum(46 + 38 * rise ** 2) / SR) * rise ** 2 * np.exp(-np.maximum(0, x - .85) * 2.6)
n = noise(d, 400, 4000, 0) * rise ** 3 * np.exp(-np.maximum(0, x - .85) * 9)
save('lance', room(put(d, (0, sub, 1.), (0, n, .30), (.85, noise(.09, 900, 7000, 45), .9), (.85, glass(293.7, 1.7, .8), .75), (.86, glass(440, 1.7, .9), .6), (.88, glass(587.3, 1.6), .5), (.93, glass(880, 1.4), .42), (1.0, glass(1174.7, 1.3), .34), (1.1, glass(1760, 1.1), .24)), .34, 1.3), .50)
