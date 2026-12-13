"""Synthesize six original mono Vorbis cues with NumPy, SciPy and SoundFile."""

from pathlib import Path

import numpy as np
import soundfile as sf
from scipy.signal import butter, sosfilt

OUT = Path(__file__).resolve().parents[3] / "Resources/Audio/_WG/BioAugments"
RATE = 44100


def render(name, duration, seed):
    rng = np.random.default_rng(seed)
    t = np.arange(round(duration * RATE)) / RATE
    mix = np.zeros_like(t)

    def gesture(start, length, gain, low, high, attack=0.06, tail=2, noise=False, texture=10):
        phase = np.clip((t - start) / length, 0, 1)
        env = np.minimum(phase / attack, 1) * (1 - phase) ** tail
        if noise:
            filt = butter(2, (low, high), fs=RATE, btype="bandpass", output="sos")
            wave = sosfilt(filt, rng.standard_normal(len(t)))
            wave /= np.std(wave) * 1.8
        else:
            hz = high + (low - high) * (1 - phase) ** 3
            angle = np.cumsum(hz * (1 + 0.045 * np.sin(105 * t))) * (2 * np.pi / RATE)
            rasp = sosfilt(butter(2, 150, fs=RATE, output="sos"), rng.standard_normal(len(t)))
            wave = np.sin(angle + 0.6 * np.sin(angle * 2.03) + texture * rasp)
        mix[:] += gain * wave * env

    def bubbles(start, span, count, base, gain):
        for offset in sorted(rng.uniform(0, span, count)):
            pitch = base * rng.uniform(0.55, 1.9)
            gesture(start + offset, rng.uniform(0.025, 0.11), gain, pitch, pitch * 2.6, 0.12, texture=4)

    if name == "spines":
        gesture(0, 0.17, 0.9, 310, 48)
        gesture(0, 0.09, 0.85, 900, 6900, noise=True)
        bubbles(0, 0.092, 16, 620, 0.4)
        gesture(0.03, 0.29, 0.19, 2380, 370, 0.08)
        gesture(0.025, 0.35, 0.46, 1200, 3900, noise=True)
    elif name == "tendril":
        gesture(0, 0.31, 0.45, 85, 460, 0.61, 0.5)
        gesture(0, 0.34, 0.7, 240, 2800, 0.5, 0.5, True)
        gesture(0.21, 0.46, 1, 210, 44)
        bubbles(0.18, 0.18, 20, 230, 0.36)
        gesture(0.24, 0.44, 0.27, 870, 70)
    elif name == "transfusion":
        for pulse in (0, 0.19):
            gesture(pulse, 0.32, 0.82, 131, 46)
            gesture(pulse, 0.37, 0.48, 140, 740, noise=True)
        bubbles(0.06, 0.63, 23, 410, 0.17)
        for i, note in enumerate((293, 440, 587)):
            gesture(0.11 + 0.13 * i, 0.8, 0.39, note * 0.97, note, 0.32, texture=1.3)
    elif name == "acid":
        bubbles(0, 0.18, 24, 380, 0.36)
        gesture(0, 0.29, 0.95, 470, 63)
        gesture(0.07, 0.97, 0.63, 2700, 9400, 0.11, 1.65, True)
        bubbles(0.16, 0.7, 42, 1710, 0.1)
    elif name == "shroud":
        gesture(0, 1.4, 0.85, 258, 46, 0.12)
        gesture(0, 1.53, 0.67, 110, 1250, 0.24, 1.4, True)
        gesture(0.03, 1.29, 0.28, 1550, 4100, 0.28, 1.2, True)
        for _ in range(24):
            pitch = rng.uniform(143, 326)
            gesture(rng.uniform(0, 0.51), 1.02, 0.14, pitch, pitch * 1.7, 0.29, 1.4, texture=3)
        for i in range(10):
            gesture(0.13 + i * 0.073, 0.19, 0.125, 1960 - 92 * i, 652, 0.28, texture=4)
        mix *= 0.83 + 0.17 * np.sin(2 * np.pi * (30 * t + 15 * t * t))
        bubbles(0, 0.29, 20, 200, 0.16)
    elif name == "boil":
        for pulse in (0, 0.17, 0.43, 0.56):
            gesture(pulse, 0.39, 0.83, 163, 40)
            gesture(pulse, 0.38, 0.38, 280, 1640, noise=True)
        bubbles(0, 0.88, 59, 206, 0.33)
        gesture(0.11, 1.07, 0.36, 360, 3900, 0.22, 1.1, True)
        gesture(0.16, 1.06, 0.29, 720, 113, 0.24, 1.4)
        gesture(0.19, 1.03, 0.18, 770, 98, 0.24, 1.4)

    mix = np.tanh(mix)
    mix *= np.clip((duration - t) / 0.05, 0, 1)
    sf.write(OUT / (name + ".ogg"), mix * (0.76 / np.max(np.abs(mix))), RATE, subtype="VORBIS")


if __name__ == "__main__":
    OUT.mkdir(exist_ok=True, parents=True)
    for index, (cue, seconds) in enumerate((
        ("spines", 0.39), ("tendril", 0.71), ("transfusion", 1.2),
        ("acid", 1.07), ("shroud", 1.56), ("boil", 1.25),
    )):
        render(cue, seconds, 220 + index)
