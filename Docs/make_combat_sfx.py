"""BEASTBOUND combat sound effects, synthesised from scratch (no samples).

Each of the 12 creatures gets its own attack clip (0.72 s) and skill clip (1.47 s),
built to match its FX art and skill effect. Impact lands where the game's animation
hits: attack ~0.17 s (0.24 of 0.72 s), skill ~0.63 s (0.43 of 1.47 s).
Output: 48 kHz, 16-bit, mono WAV, same names and lengths as before.
"""
import sys, wave
import numpy as np
from scipy import signal

SR = 48000
ATTACK_LEN, SKILL_LEN = 0.72, 1.47
HIT_A, HIT_S = 0.24 * ATTACK_LEN, 0.43 * SKILL_LEN


def t_axis(n): return np.arange(n) / SR


def empty(length): return np.zeros(int(length * SR))


def place(buf, clip, at):
    i = int(at * SR)
    if i < 0: clip, i = clip[-i:], 0
    if i >= len(buf): return buf
    n = min(len(clip), len(buf) - i)
    buf[i:i + n] += clip[:n]
    return buf


def env(n, attack, decay, curve=4.0):
    """Fast attack, exponential decay envelope (seconds)."""
    t = t_axis(n)
    a = np.clip(t / max(attack, 1e-4), 0, 1)
    d = np.exp(-curve * np.clip(t - attack, 0, None) / max(decay, 1e-4))
    return a * d


def swell(n, rise, fall):
    t = t_axis(n); dur = n / SR
    up = np.clip(t / rise, 0, 1) ** 2
    down = np.clip((dur - t) / fall, 0, 1)
    return up * down


def noise(dur, rng): return rng.standard_normal(int(dur * SR))


def bandpass(x, lo, hi, order=2):
    sos = signal.butter(order, [lo, hi], btype='band', fs=SR, output='sos')
    return signal.sosfilt(sos, x)


def lowpass(x, f, order=2):
    return signal.sosfilt(signal.butter(order, f, btype='low', fs=SR, output='sos'), x)


def highpass(x, f, order=2):
    return signal.sosfilt(signal.butter(order, f, btype='high', fs=SR, output='sos'), x)


def sweep_filter(x, f0, f1, q=4.0, steps=48, kind='band'):
    """Time-varying resonant filter: processes in blocks with a moving centre frequency."""
    out = np.zeros_like(x)
    edges = np.linspace(0, len(x), steps + 1).astype(int)
    zi = None
    for k in range(steps):
        f = f0 * (f1 / f0) ** (k / max(steps - 1, 1))
        f = min(f, SR / 2 * 0.95)
        b, a = signal.iirpeak(f, q, fs=SR) if kind == 'band' else signal.butter(2, f, 'low', fs=SR)
        if zi is None or len(zi) != max(len(a), len(b)) - 1:
            zi = np.zeros(max(len(a), len(b)) - 1)
        seg, zi = signal.lfilter(b, a, x[edges[k]:edges[k + 1]], zi=zi)
        out[edges[k]:edges[k + 1]] = seg
    return out


def tone(dur, f0, f1=None, shape='sine', phase_mod=None):
    n = int(dur * SR)
    f1 = f0 if f1 is None else f1
    freq = f0 * (f1 / f0) ** np.linspace(0, 1, n)
    ph = 2 * np.pi * np.cumsum(freq) / SR
    if phase_mod is not None: ph = ph + phase_mod[:n]
    if shape == 'sine': return np.sin(ph)
    if shape == 'saw': return signal.sawtooth(ph)
    if shape == 'square': return signal.square(ph) * 0.6
    if shape == 'tri': return signal.sawtooth(ph, 0.5)
    raise ValueError(shape)


def bell(dur, f, ratio=2.76, index=2.2, decay=None):
    """FM bell / chime."""
    n = int(dur * SR); t = t_axis(n)
    e = env(n, 0.002, decay or dur)
    mod = index * e * np.sin(2 * np.pi * f * ratio * t)
    return np.sin(2 * np.pi * f * t + mod) * e


def whoosh(dur, f0, f1, rng, q=2.5, rise=0.6):
    n = int(dur * SR)
    x = sweep_filter(noise(dur, rng), f0, f1, q=q)
    return x * swell(n, dur * rise, dur * (1 - rise)) / (np.std(x) + 1e-9)


def thud(dur, f0, f1, rng, click=0.4):
    n = int(dur * SR)
    body = tone(dur, f0, f1) * env(n, 0.002, dur * 0.6)
    k = lowpass(noise(dur, rng), 2500) * env(n, 0.0005, 0.03) * click
    return body + k / (np.std(k[:2000]) + 1e-9) * 0.25


def crackle(dur, density, rng, lo=1500, hi=9000, decay_ms=3.0):
    """Random sparks / fire pops."""
    n = int(dur * SR)
    imp = np.zeros(n)
    count = int(density * dur)
    pos = rng.integers(0, n, count)
    imp[pos] = rng.uniform(0.3, 1.0, count) * rng.choice([-1, 1], count)
    k = np.exp(-np.arange(int(decay_ms / 1000 * SR)) / (decay_ms / 4000 * SR))
    return bandpass(np.convolve(imp, k)[:n], lo, hi)


def bubbles(dur, count, rng, f_lo=500, f_hi=1600, rise=1.6):
    buf = empty(dur)
    for _ in range(count):
        d = rng.uniform(0.03, 0.08); f = rng.uniform(f_lo, f_hi)
        b = tone(d, f, f * rise) * env(int(d * SR), 0.003, d * 0.7)
        place(buf, b * rng.uniform(0.3, 1.0), rng.uniform(0, dur - d))
    return buf


def splash(dur, rng, bright=1.0):
    n = int(dur * SR)
    x = noise(dur, rng)
    body = bandpass(x, 300, 2200) * env(n, 0.004, dur * 0.5)
    spray = highpass(x, 3500) * env(n, 0.01, dur * 0.8) * 0.5 * bright
    return body / (np.std(body) + 1e-9) + spray / (np.std(spray) + 1e-9) * 0.4 + bubbles(dur, 14, rng) * 0.5


def metal_ring(dur, f, rng, partials=(1, 2.32, 4.25, 6.63), decay=None):
    n = int(dur * SR); t = t_axis(n); out = np.zeros(n)
    for i, p in enumerate(partials):
        out += np.sin(2 * np.pi * f * p * t + rng.uniform(0, 6)) * env(n, 0.001, (decay or dur) / (1 + i * 0.6)) / (1 + i * 0.5)
    return out


def chord_pad(dur, freqs, rise=0.25, fall=0.6, shape='tri', detune=0.004):
    n = int(dur * SR); out = np.zeros(n)
    for f in freqs:
        for d in (-detune, detune):
            out += tone(dur, f * (1 + d), shape=shape)
    return lowpass(out, 4000) * swell(n, rise, fall) / (2 * len(freqs))


def blade(dur, rng, f0=1200, f1=5200, ring=2900):
    """Fast slash: bright whoosh + steel shing."""
    n = int(dur * SR)
    w = whoosh(dur, f0, f1, rng, q=3.5, rise=0.75)
    shing = metal_ring(dur, ring, rng, partials=(1, 1.48, 2.1), decay=dur * 0.5)
    m = np.clip((t_axis(n) - dur * 0.6) / (dur * 0.1), 0, 1)
    return w * 0.7 + shing * m * 0.35


def finish(x, length, peak_db=-1.5, fade_ms=25):
    n = int(length * SR)
    x = np.pad(x, (0, max(0, n - len(x))))[:n]
    x = x - np.mean(x)
    x = highpass(x, 35, order=2)
    # Loudness match: the loudest 60 ms of every clip reaches the same RMS, then a soft limiter.
    w = int(0.06 * SR)
    short_rms = np.sqrt(np.convolve(x ** 2, np.ones(w) / w, mode='same'))
    x = x * (0.26 / (short_rms.max() + 1e-9))
    x = np.tanh(x * 1.15) / np.tanh(1.15)
    f = int(fade_ms / 1000 * SR)
    x[-f:] *= np.linspace(1, 0, f) ** 2
    x[:48] *= np.linspace(0, 1, 48)
    ceiling = 10 ** (peak_db / 20)
    peak = np.max(np.abs(x))
    return x * (ceiling / peak) if peak > ceiling else x


def write(path, x):
    data = (np.clip(x, -1, 1) * 32767).astype('<i2')
    with wave.open(path, 'wb') as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(SR); w.writeframes(data.tobytes())


# ---------------- Attacks (0.72 s, impact at HIT_A) ----------------

def atk_emberfang(rng):  # three orange claw marks + sparks
    b = empty(ATTACK_LEN)
    for i, at in enumerate((HIT_A - 0.09, HIT_A - 0.04, HIT_A + 0.01)):
        place(b, blade(0.12, rng, 1500 + i * 400, 6000, 3300 + i * 250) * 0.8, at)
    place(b, crackle(0.45, 260, rng) * 3.0 * env(int(0.45 * SR), 0.01, 0.3), HIT_A)
    place(b, thud(0.2, 140, 70, rng) * 0.5, HIT_A + 0.05)
    return b


def atk_cinderback(rng):  # lobbed fireball, heavy molten thud
    b = empty(ATTACK_LEN)
    roar = lowpass(noise(0.3, rng), 900) * swell(int(0.3 * SR), 0.25, 0.05)
    place(b, roar / np.std(roar) * 0.5, HIT_A - 0.22)
    place(b, thud(0.45, 95, 38, rng, click=0.8) * 1.3, HIT_A + 0.02)
    place(b, crackle(0.5, 180, rng, 800, 5000, 5) * 2.0 * env(int(0.5 * SR), 0.02, 0.35), HIT_A + 0.03)
    return b


def atk_ashreaver(rng):  # dark magenta crescent: one long steel slash over a low roar
    b = empty(ATTACK_LEN)
    place(b, blade(0.2, rng, 900, 7000, 2200) * 1.2, HIT_A - 0.14)
    dark = tone(0.45, 110, 55, 'saw') * env(int(0.45 * SR), 0.01, 0.35)
    place(b, lowpass(dark, 600) * 0.7, HIT_A)
    place(b, metal_ring(0.4, 1650, rng, decay=0.3) * 0.25, HIT_A + 0.01)
    return b


def atk_solvyr(rng):  # golden light lance: rising zap + radiant boom
    b = empty(ATTACK_LEN)
    zap = tone(0.16, 600, 2600, 'saw') * swell(int(0.16 * SR), 0.14, 0.02)
    place(b, bandpass(zap, 400, 8000) * 0.5, HIT_A - 0.15)
    place(b, thud(0.4, 120, 50, rng, 0.9), HIT_A)
    shimmer = sum(bell(0.45, f, 3.0, 1.0, 0.4) for f in (1318, 1976, 2637))
    place(b, shimmer * 0.25, HIT_A + 0.01)
    return b


def atk_tidefin(rng):  # cyan dash: tail swish + quick splash
    b = empty(ATTACK_LEN)
    place(b, whoosh(0.15, 500, 2500, rng, 2.0) * 0.8, HIT_A - 0.13)
    place(b, splash(0.4, rng) * 0.9, HIT_A)
    return b


def atk_pearlwarden(rng):  # pearl shards: glassy clinks on a soft water hit
    b = empty(ATTACK_LEN)
    place(b, whoosh(0.12, 800, 3000, rng, 3.0) * 0.4, HIT_A - 0.11)
    for i in range(6):
        f = rng.uniform(2600, 5200)
        place(b, bell(0.18, f, 1.41, 1.4, 0.12) * 0.45, HIT_A + i * 0.028 + rng.uniform(0, 0.01))
    place(b, splash(0.3, rng, 0.4) * 0.45, HIT_A)
    place(b, thud(0.25, 180, 90, rng) * 0.6, HIT_A)
    return b


def atk_mistveil(rng):  # blue moon crescent: airy slice + soft bell
    b = empty(ATTACK_LEN)
    place(b, whoosh(0.22, 400, 4200, rng, 1.6, 0.8) * 0.9, HIT_A - 0.19)
    place(b, bell(0.5, 880, 3.5, 1.2, 0.45) * 0.4, HIT_A)
    place(b, bell(0.5, 1320, 3.5, 1.0, 0.4) * 0.25, HIT_A + 0.03)
    place(b, lowpass(noise(0.3, rng), 1500) * env(int(0.3 * SR), 0.003, 0.15) * 0.3, HIT_A)
    return b


def atk_thaloryx(rng):  # three deep water torrents, heavy impact
    b = empty(ATTACK_LEN)
    for i in range(3):
        place(b, whoosh(0.13, 200, 1100, rng, 1.6) * 0.6, HIT_A - 0.14 + i * 0.04)
    place(b, thud(0.45, 70, 32, rng, 0.6) * 1.2, HIT_A + 0.02)
    place(b, splash(0.45, rng, 0.6), HIT_A + 0.02)
    return b


def atk_thornhorn(rng):  # thorn dart: woody thwip + thunk
    b = empty(ATTACK_LEN)
    thwip = tone(0.07, 2400, 700) * env(int(0.07 * SR), 0.002, 0.06)
    place(b, thwip * 0.6 + whoosh(0.07, 2000, 900, rng, 3) * 0.3, HIT_A - 0.08)
    wood = sum(np.sin(2 * np.pi * f * t_axis(int(0.25 * SR))) * env(int(0.25 * SR), 0.001, 0.08 / k)
               for k, f in enumerate((420, 1150, 2310), 1))
    place(b, wood * 0.7, HIT_A)
    place(b, bandpass(noise(0.2, rng), 1500, 6000) * env(int(0.2 * SR), 0.002, 0.07) * 0.25, HIT_A)
    return b


def atk_mossclaw(rng):  # green claw: rustling leafy double scratch
    b = empty(ATTACK_LEN)
    for at in (HIT_A - 0.07, HIT_A):
        scratch = bandpass(noise(0.13, rng), 1800, 7000) * swell(int(0.13 * SR), 0.09, 0.04)
        grit = (rng.random(int(0.13 * SR)) < 0.04) * 1.0
        place(b, scratch / np.std(scratch) * 0.5 + bandpass(grit, 2000, 8000) * 2.0, at)
    leaves = bandpass(noise(0.35, rng), 3000, 9000) * env(int(0.35 * SR), 0.01, 0.25)
    place(b, leaves / np.std(leaves) * 0.25, HIT_A + 0.03)
    place(b, thud(0.2, 160, 90, rng) * 0.5, HIT_A + 0.05)
    return b


def atk_bloomseer(rng):  # pink petals: soft flutter and plucked chime
    b = empty(ATTACK_LEN)
    flutter = bandpass(noise(0.22, rng), 900, 4000) * (0.5 + 0.5 * np.sin(2 * np.pi * 26 * t_axis(int(0.22 * SR))))
    place(b, flutter * swell(int(0.22 * SR), 0.15, 0.07) / np.std(flutter) * 0.4, HIT_A - 0.18)
    for i, f in enumerate((1046, 1568, 2093)):
        place(b, bell(0.4, f, 2.0, 0.8, 0.3) * 0.35, HIT_A + i * 0.035)
    place(b, thud(0.15, 220, 140, rng, 0.1) * 0.35, HIT_A)
    return b


def atk_verdrax(rng):  # vine lightning: whip crack + crackling vines + low thud
    b = empty(ATTACK_LEN)
    place(b, whoosh(0.12, 400, 3500, rng, 2.5, 0.85) * 0.6, HIT_A - 0.12)
    crack = highpass(noise(0.03, rng), 1500) * env(int(0.03 * SR), 0.0003, 0.012)
    place(b, crack / np.std(crack) * 0.9, HIT_A)
    place(b, crackle(0.35, 500, rng, 2500, 11000, 1.5) * 3.0 * env(int(0.35 * SR), 0.003, 0.2), HIT_A)
    place(b, thud(0.4, 85, 40, rng, 0.4), HIT_A + 0.01)
    return b


# ---------------- Skills (1.47 s, impact at HIT_S) ----------------

def sk_emberfang(rng):  # 잿불 송곳니 (burn): breath of embers, snapping bite, lingering burn
    b = empty(SKILL_LEN)
    fire = lowpass(noise(0.55, rng), 2500) * swell(int(0.55 * SR), 0.45, 0.1)
    place(b, fire / np.std(fire) * 0.5, HIT_S - 0.52)
    for at in (HIT_S - 0.03, HIT_S):
        place(b, thud(0.12, 400, 120, rng, 1.0) * 0.8, at)
    burn = lowpass(noise(0.8, rng), 1800) * env(int(0.8 * SR), 0.05, 0.6)
    place(b, burn / np.std(burn) * 0.35 + crackle(0.8, 300, rng) * 2.5 * env(int(0.8 * SR), 0.02, 0.6), HIT_S)
    return b


def sk_cinderback(rng):  # 용암 갑주 (shield): lava rumble, armour plates clang shut, warm hum
    b = empty(SKILL_LEN)
    rumble = lowpass(noise(0.8, rng), 260) * swell(int(0.8 * SR), 0.6, 0.2)
    place(b, rumble / np.std(rumble) * 0.6, HIT_S - 0.6)
    place(b, metal_ring(0.7, 220, rng, (1, 2.71, 5.1, 8.2), 0.6) * 0.8, HIT_S)
    place(b, thud(0.4, 90, 60, rng) * 0.6, HIT_S)
    place(b, metal_ring(0.5, 330, rng, (1, 2.71, 5.1), 0.4) * 0.4, HIT_S + 0.12)
    hum = tone(0.75, 110, 110, 'saw') * swell(int(0.75 * SR), 0.1, 0.5)
    place(b, lowpass(hum, 500) * 0.25 + crackle(0.75, 90, rng, 600, 3000, 6) * 1.5, HIT_S + 0.05)
    return b


def sk_ashreaver(rng):  # 흑염 참격 (burn): X slash — two crossing blades, dark flame roar
    b = empty(SKILL_LEN)
    dark = tone(0.6, 70, 140, 'saw') * swell(int(0.6 * SR), 0.5, 0.1)
    place(b, lowpass(dark, 700) * 0.4, HIT_S - 0.6)
    place(b, blade(0.22, rng, 800, 7500, 2400) * 1.2, HIT_S - 0.2)
    place(b, blade(0.22, rng, 1000, 8000, 3100) * 1.2, HIT_S - 0.05)
    roar = lowpass(noise(0.7, rng), 1400) * env(int(0.7 * SR), 0.02, 0.55)
    place(b, roar / np.std(roar) * 0.6 + lowpass(tone(0.7, 90, 45, 'saw'), 400) * env(int(0.7 * SR), 0.01, 0.5) * 0.5, HIT_S + 0.02)
    return b


def sk_solvyr(rng):  # 태양 붕괴 (group damage): solar charge, huge burst, long rumble
    b = empty(SKILL_LEN)
    charge = sum(tone(0.62, f, f * 3) for f in (220, 277, 330)) * swell(int(0.62 * SR), 0.6, 0.02)
    place(b, bandpass(charge, 150, 6000) * 0.3 + whoosh(0.62, 300, 6000, rng, 1.5, 0.95) * 0.3, HIT_S - 0.62)
    place(b, thud(0.8, 70, 28, rng, 1.0) * 1.4, HIT_S)
    blast = lowpass(noise(0.84, rng), 3000) * env(int(0.84 * SR), 0.004, 0.6)
    place(b, blast / np.std(blast) * 0.7 + crackle(0.84, 200, rng, 1000, 7000, 4) * 2.0 * env(int(0.84 * SR), 0.01, 0.6), HIT_S)
    place(b, sum(bell(0.8, f, 2.0, 1.5, 0.7) for f in (523, 659, 784)) * 0.2, HIT_S + 0.02)
    return b


def sk_tidefin(rng):  # 급류 꼬리치기 (slow): surging wave, big splash, slowing descending bubbles
    b = empty(SKILL_LEN)
    place(b, whoosh(0.55, 200, 1800, rng, 1.2, 0.9) * 0.8, HIT_S - 0.55)
    place(b, splash(0.6, rng, 1.0) * 1.1, HIT_S)
    slow = empty(0.8)
    for i in range(10):
        f = 1400 * 0.86 ** i
        place(slow, tone(0.09, f, f * 0.7) * env(int(0.09 * SR), 0.004, 0.07) * 0.5, i * 0.075)
    place(b, slow, HIT_S + 0.1)
    return b


def sk_pearlwarden(rng):  # 진주 방벽 (shield): bubble sphere forms, glassy shimmering chord
    b = empty(SKILL_LEN)
    place(b, bubbles(0.6, 40, rng, 600, 2400, 1.8) * swell(int(0.6 * SR), 0.5, 0.05), HIT_S - 0.6)
    glass = sum(bell(0.85, f, 1.0007, 0.3, 0.8) * (1 + 0.3 * np.sin(2 * np.pi * 6 * t_axis(int(0.85 * SR)))) for f in (1175, 1480, 1760, 2349))
    place(b, glass * 0.3, HIT_S)
    place(b, chord_pad(0.84, (587, 880), 0.05, 0.6, 'sine') * 0.6, HIT_S)
    return b


def sk_mistveil(rng):  # 달빛 치유 (heal): moonlit pad, rising bell arpeggio
    b = empty(SKILL_LEN)
    place(b, chord_pad(1.4, (392, 494, 587, 740), 0.5, 0.6, 'sine', 0.006) * 0.9, 0.0)
    for i, f in enumerate((784, 988, 1175, 1480, 1976)):
        place(b, bell(0.6, f, 3.5, 0.9, 0.5) * 0.3, HIT_S - 0.2 + i * 0.09)
    air = highpass(noise(1.0, rng), 5000) * swell(int(1.0 * SR), 0.5, 0.4)
    place(b, air / np.std(air) * 0.05, 0.2)
    return b


def sk_thaloryx(rng):  # 심연의 파도 (slow): abyssal vortex, pressure drop, deep surge
    b = empty(SKILL_LEN)
    n = int(1.4 * SR)
    swirl = sweep_filter(noise(1.4, rng), 900, 120, q=3.0) * swell(n, 0.55, 0.6)
    place(b, swirl / np.std(swirl) * 0.6, 0.05)
    lfo = 0.5 + 0.5 * np.sin(2 * np.pi * 3.2 * t_axis(n))
    place(b, tone(1.4, 90, 35) * swell(n, 0.5, 0.5) * (0.6 + 0.4 * lfo) * 0.9, 0.05)
    place(b, thud(0.6, 60, 25, rng, 0.5) * 0.9 + splash(0.6, rng, 0.3) * 0.5, HIT_S)
    return b


def sk_thornhorn(rng):  # 가시 방패 (shield): creaking wood, thorns snapping out, woody chord
    b = empty(SKILL_LEN)
    creak = tone(0.5, 85, 120, 'saw') * (0.5 + 0.5 * signal.square(2 * np.pi * 38 * t_axis(int(0.5 * SR))))
    place(b, bandpass(creak, 300, 2500) * swell(int(0.5 * SR), 0.4, 0.1) * 0.4, HIT_S - 0.5)
    for i in range(5):
        snap = highpass(noise(0.02, rng), 2000) * env(int(0.02 * SR), 0.0003, 0.008)
        place(b, snap / np.std(snap) * 0.4, HIT_S - 0.05 + i * 0.03)
    marimba = sum(np.sin(2 * np.pi * f * t_axis(int(0.8 * SR))) * env(int(0.8 * SR), 0.002, 0.35)
                  + 0.3 * np.sin(2 * np.pi * f * 4 * t_axis(int(0.8 * SR))) * env(int(0.8 * SR), 0.001, 0.06)
                  for f in (262, 330, 392))
    place(b, marimba * 0.35, HIT_S + 0.05)
    place(b, bandpass(noise(0.6, rng), 2500, 8000) * env(int(0.6 * SR), 0.02, 0.35) * 0.08, HIT_S)
    return b


def sk_mossclaw(rng):  # 맹독 발톱 (weaken): claw rake, poison hiss, sickly gurgle
    b = empty(SKILL_LEN)
    place(b, whoosh(0.3, 600, 2800, rng, 2.0, 0.85) * 0.5, HIT_S - 0.3)
    for at in (HIT_S - 0.06, HIT_S - 0.02, HIT_S + 0.02):
        s = bandpass(noise(0.1, rng), 2000, 7500) * swell(int(0.1 * SR), 0.07, 0.03)
        place(b, s / np.std(s) * 0.45, at)
    hiss = highpass(noise(0.8, rng), 4000) * env(int(0.8 * SR), 0.05, 0.6)
    place(b, hiss / np.std(hiss) * 0.2, HIT_S + 0.02)
    gurgle = empty(0.75)
    for i in range(18):
        f = rng.uniform(180, 420)
        place(gurgle, tone(0.06, f, f * 0.6) * env(int(0.06 * SR), 0.004, 0.05) * 0.6, rng.uniform(0, 0.68))
    place(b, gurgle, HIT_S + 0.05)
    sick = tone(0.7, 330, 230, 'tri') + tone(0.7, 344, 236, 'tri')
    place(b, lowpass(sick, 1500) * env(int(0.7 * SR), 0.05, 0.5) * 0.2, HIT_S + 0.05)
    return b


def sk_bloomseer(rng):  # 고대의 생명력 (heal): flower blooms, harp arpeggio, sparkle
    b = empty(SKILL_LEN)
    notes = (523, 659, 784, 1046, 1318, 1568)
    for i, f in enumerate(notes):
        n = int(0.7 * SR); t = t_axis(n)
        harp = (np.sin(2 * np.pi * f * t) + 0.4 * np.sin(4 * np.pi * f * t) + 0.15 * np.sin(6 * np.pi * f * t)) * env(n, 0.002, 0.45)
        place(b, harp * 0.3, HIT_S - 0.35 + i * 0.07)
    place(b, chord_pad(0.9, (262, 330, 392), 0.2, 0.5, 'sine') * 0.6, HIT_S - 0.1)
    for _ in range(14):
        place(b, bell(0.15, rng.uniform(3000, 6000), 1.5, 0.6, 0.1) * 0.12, HIT_S + rng.uniform(0, 0.6))
    return b


def sk_verdrax(rng):  # 세계수의 수호 (shield): ancient tree groan, earth rises, great bronze bell
    b = empty(SKILL_LEN)
    n = int(0.65 * SR)
    groan = lowpass(tone(0.65, 55, 75, 'saw') + 0.5 * tone(0.65, 82, 110, 'saw'), 400) * swell(n, 0.5, 0.15)
    place(b, groan * 0.6, HIT_S - 0.62)
    earth = lowpass(noise(0.5, rng), 300) * swell(int(0.5 * SR), 0.4, 0.1)
    place(b, earth / np.std(earth) * 0.4, HIT_S - 0.45)
    place(b, thud(0.5, 75, 45, rng, 0.5) * 0.8, HIT_S)
    gong = metal_ring(0.84, 98, rng, (1, 2.0, 2.76, 3.9, 5.4), 0.8)
    place(b, gong * 0.8 + bell(0.84, 392, 2.0, 0.8, 0.7) * 0.25, HIT_S)
    place(b, chord_pad(0.8, (196, 294), 0.1, 0.5, 'sine') * 0.5, HIT_S + 0.05)
    return b


CREATURES = ['emberfang', 'cinderback', 'ashreaver', 'solvyr', 'tidefin', 'pearlwarden',
             'mistveil', 'thaloryx', 'thornhorn', 'mossclaw', 'bloomseer', 'verdrax']

if __name__ == '__main__':
    out = sys.argv[1]
    g = globals()
    for i, name in enumerate(CREATURES):
        write(f'{out}/Attack/{name}.wav', finish(g['atk_' + name](np.random.default_rng(1000 + i)), ATTACK_LEN))
        write(f'{out}/Skill/{name}.wav', finish(g['sk_' + name](np.random.default_rng(2000 + i)), SKILL_LEN))
        print('ok', name)
