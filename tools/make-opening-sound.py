"""Compose les deux sons du premier lancement (ui/src/assets/opening-*.ogg). Demande numpy et ffmpeg.

La nappe monte pendant que la goutte vit sur le bureau ; l'éclosion part quand la fenêtre s'ouvre, puis suit le logo,
la phrase et la flèche. Usage : python tools/make-opening-sound.py
"""
import subprocess
from pathlib import Path

import numpy as np

RATE = 48000
OUT = Path(__file__).resolve().parent.parent / "ui" / "src" / "assets"
random = np.random.default_rng(7)


def note(name):
    step = {"C": 0, "Db": 1, "D": 2, "Eb": 3, "E": 4, "F": 5, "Gb": 6, "G": 7, "Ab": 8, "A": 9, "Bb": 10, "B": 11}
    return 440 * 2 ** ((step[name[:-1]] - 9) / 12 + int(name[-1]) - 4)


def add(track, sound, at):
    start = int(at * RATE)
    end = min(track.shape[1], start + sound.shape[1])
    track[:, start:end] += sound[:, : end - start]


def pad(names, seconds, rise, fall, level=1.0, bright=1.7):
    """Accord tenu : trois voix légèrement désaccordées par note, étalées de gauche à droite."""
    time = np.arange(int(seconds * RATE)) / RATE
    envelope = np.minimum(1, time / rise) ** 1.5 * np.minimum(1, (seconds - time) / fall) ** 1.5
    sound = np.zeros((2, time.size))
    for index, name in enumerate(names):
        for detune, pan in ((-0.0022, 0.25), (0, 0.5), (0.0025, 0.75)):
            wave = np.zeros_like(time)
            for harmonic in range(1, 9):
                wobble = 0.0016 * np.sin(2 * np.pi * (0.13 + 0.05 * index) * time + harmonic)
                phase = 2 * np.pi * note(name) * (1 + detune) * harmonic * time + wobble * 60 + random.uniform(0, 6.28)
                wave += np.sin(phase) / harmonic**bright
            side = np.clip(pan + 0.12 * (index % 3 - 1), 0, 1)
            sound += np.outer([np.cos(side * np.pi / 2), np.sin(side * np.pi / 2)], wave / (1 + index * 0.18))
    return sound * envelope * level / len(names) / 3


def bell(name, level=0.2, pan=0.5, seconds=3.2):
    time = np.arange(int(seconds * RATE)) / RATE
    wave = sum(gain * np.exp(-time * decay) * np.sin(2 * np.pi * note(name) * ratio * time)
               for ratio, gain, decay in ((1, 1, 2.4), (2.001, 0.35, 3.6), (3.01, 0.12, 6), (5.4, 0.05, 11)))
    wave *= np.minimum(1, time / 0.008) * level
    return np.outer([np.cos(pan * np.pi / 2), np.sin(pan * np.pi / 2)], wave)


def hall(track, wet=0.45, seconds=3.4):
    """Réverbération : un bruit qui s'éteint, adouci dans l'aigu."""
    time = np.arange(int(seconds * RATE)) / RATE
    size = 2 ** int(np.ceil(np.log2(track.shape[1] + time.size)))
    result = np.empty_like(track)
    for channel in range(2):
        tail = random.normal(size=time.size) * np.exp(-time * 2.1) * np.minimum(1, time / 0.02)
        response = np.fft.rfft(tail, size) / np.sqrt(1 + (np.fft.rfftfreq(size, 1 / RATE) / 1900) ** 4)
        echo = np.fft.irfft(np.fft.rfft(track[channel], size) * response, size)[: track.shape[1]]
        result[channel] = track[channel] * (1 - wet) + echo * wet / np.sqrt(np.sum(tail**2)) * 1.6
    return result


def save(name, track, target=-20.0, fade=1.5):
    ramp = np.minimum(1, np.arange(track.shape[1])[::-1] / (fade * RATE))
    track = track * ramp
    track *= 10 ** (target / 20) / np.sqrt(np.mean(track**2))
    track = np.tanh(track * 1.1) / 1.1
    raw = (np.clip(track.T, -1, 1) * 32767).astype("<i2").tobytes()
    subprocess.run(["ffmpeg", "-v", "error", "-y", "-f", "s16le", "-ar", str(RATE), "-ac", "2", "-i", "-",
                    "-c:a", "libopus", "-b:a", "80k", "-map_metadata", "-1", str(OUT / name)], input=raw, check=True)
    print(name, f"{track.shape[1] / RATE:.1f} s, crête {20 * np.log10(np.abs(track).max()):.1f} dB")


swell = np.zeros((2, int(18 * RATE)))
add(swell, pad(["Eb3", "Bb3", "F4", "Bb4"], 18, 3.2, 5, 1.0, 2.1), 0)
add(swell, pad(["G4", "Bb4", "F5"], 15.5, 4.5, 5, 0.45, 2.4), 2.2)
save("opening-swell.ogg", hall(swell), -23, 4)

bloom = np.zeros((2, int(15 * RATE)))
add(bloom, pad(["Ab1", "Ab2", "Eb3", "C4", "G4", "Bb4"], 4.2, 0.16, 1.8, 1.35, 1.6), 0)
add(bloom, pad(["G1", "G2", "Eb3", "Bb3", "D4", "F4"], 4.9, 0.9, 1.9, 1.2, 1.65), 2.7)
add(bloom, pad(["Eb1", "Eb2", "Bb2", "G3", "Bb3", "F4"], 8.6, 1.1, 5.5, 1.2, 1.75), 6.1)
for at, name, pan in ((0.75, "Eb5", 0.42), (0.95, "Bb5", 0.6), (3.35, "Bb4", 0.35), (3.65, "D5", 0.45), (3.95, "F5", 0.55),
                      (4.25, "G5", 0.65), (5.4, "Bb5", 0.5), (7.2, "F5", 0.4), (9.1, "G5", 0.6)):
    add(bloom, bell(name, 0.16, pan), at)
save("opening-bloom.ogg", hall(bloom), -20, 3)
