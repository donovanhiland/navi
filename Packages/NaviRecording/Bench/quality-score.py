#!/usr/bin/env -S uv run --quiet --with numpy python
"""Score encoded clips against their lossless reference.

quality-score.py <reference folder> <encoded.mp4> [...]   (names are <clip>.<candidate>.mp4)
Set STEP=n to score every nth frame during a sweep. Final numbers use STEP=1.
"""
import json, os, subprocess, sys, tempfile
from pathlib import Path
import numpy as np

STEP = int(os.environ.get("STEP", "1"))
TEXT_EVERY = 1 if STEP > 4 else 5
THREADS = os.environ.get("THREADS", "5")
MATRIX = np.array([[0.4124, 0.3576, 0.1805], [0.2126, 0.7152, 0.0722], [0.0193, 0.1192, 0.9505]]) / [[0.95047], [1.0], [1.08883]]
LINEAR = np.where(np.arange(256) / 255 <= 0.04045, np.arange(256) / 255 / 12.92, ((np.arange(256) / 255 + 0.055) / 1.055) ** 2.4)


def lab(rgb):
    xyz = LINEAR[rgb] @ MATRIX.T
    f = np.where(xyz > 0.008856, np.cbrt(xyz), 7.787 * xyz + 16 / 116)
    return np.stack([116 * f[..., 1] - 16, 500 * (f[..., 0] - f[..., 1]), 200 * (f[..., 1] - f[..., 2])], -1)


def run(*arguments):
    subprocess.run(["ffmpeg", "-v", "error", "-y", *map(str, arguments)], check=True)


def picture_size(path):
    return subprocess.run(
        ["ffprobe", "-v", "error", "-select_streams", "v", "-show_entries", "stream=width,height", "-of", "csv=p=0:s=x", path],
        check=True, capture_output=True, text=True).stdout.strip().split("\n")[0]


def cache(folder, clip, note):
    """Decode the reference once: luma for VMAF, raw text crops for color."""
    luma, text = folder / f"{clip}.step{STEP}.mkv", folder / f"{clip}.step{STEP}.rgb"
    if not (luma.exists() and text.exists()):
        x, y, width, height = note["crop"]
        pick = f"select='not(mod(n,{STEP}))',setpts=N/{note['fps'][0]}/TB"
        graph = (
            f"[0:v]{pick},split[a][b];[a]scale=out_color_matrix=bt709:out_range=tv:flags=accurate_rnd,format=yuv420p[y];"
            f"[b]select='not(mod(n,{TEXT_EVERY}))',crop={width}:{height}:{x}:{y}[t]"
        )
        run("-threads", 4, "-i", folder / f"{clip}.mkv", "-filter_complex", graph,
            "-map", "[y]", "-c:v", "libx264", "-qp", 0, "-preset", "ultrafast", "-threads", 4, luma,
            "-map", "[t]", "-fps_mode", "passthrough", "-f", "rawvideo", "-pix_fmt", "rgb24", text)
    count = subprocess.run(
        ["ffprobe", "-v", "error", "-count_packets", "-show_entries", "stream=nb_read_packets", "-of", "csv=p=0", luma],
        check=True, capture_output=True, text=True).stdout.strip()
    return luma, text, int(count)


def score(folder, encoded, note):
    clip, fps = encoded.name.split(".")[0], note["fps"][0]
    luma, text, count = cache(folder, clip, note)
    x, y, width, height = note["crop"]
    clock = f"settb=1/{fps},setpts=N"
    pick = f"select='not(mod(n,{STEP}))',{clock},trim=end_frame={count}"
    color = "scale=in_color_matrix=bt709:in_range=tv:out_range=pc:flags=bilinear+accurate_rnd+full_chroma_int+full_chroma_inp"
    full = picture_size(luma)
    fit = "" if picture_size(encoded) == full else f"scale={full}:flags=bicubic,"
    with tempfile.TemporaryDirectory() as scratch:
        log, crop = f"{scratch}/vmaf.json", Path(scratch) / "crop.rgb"
        graph = (
            f"[0:v]tpad=stop_mode=clone:stop_duration=5,fps={fps}:start_time=0,{pick},split[a][b];[a]{color},format=gbrp,{fit}scale=out_color_matrix=bt709:out_range=tv:flags=accurate_rnd,format=yuv420p[d];[1:v]{clock}[r];"
            f"[d][r]libvmaf=n_threads={THREADS}:log_fmt=json:log_path={log}[v];"
            f"[b]select='not(mod(n,{TEXT_EVERY}))',{color},format=rgb24,{fit}crop={width}:{height}:{x}:{y}[t]"
        )
        run("-threads", 3, "-i", encoded, "-threads", 3, "-i", luma, "-filter_complex", graph,
            "-map", "[v]", "-fps_mode", "passthrough", "-f", "null", "-", "-map", "[t]", "-fps_mode", "passthrough", "-f", "rawvideo", crop)
        values = [frame["metrics"]["vmaf"] for frame in json.load(open(log))["frames"]]
        shape = (-1, height, width, 3)
        first, second = np.fromfile(text, np.uint8).reshape(shape), np.fromfile(crop, np.uint8).reshape(shape)
    assert len(values) == count and len(first) == len(second), f"frame counts differ: {len(values)} {count} {len(first)} {len(second)}"
    noise = [np.mean((a.astype(np.float32) - b) ** 2) for a, b in zip(first, second)]
    distance = [np.linalg.norm(lab(a) - lab(b), axis=-1) for a, b in zip(first, second)]
    decibels = 10 * np.log10(255**2 / np.maximum(noise, 1e-4))
    return {
        "clip": clip, "candidate": encoded.stem.split(".", 1)[1], "kb": encoded.stat().st_size / 1000,
        "vmaf": np.mean(values), "vmaf_min": np.min(values), "worst": int(np.argmin(values)) * STEP,
        "text": decibels.mean(), "text_min": decibels.min(), "color": np.mean(distance),
        "color_p99": np.mean([np.percentile(d, 99) for d in distance]),
    }


def main():
    folder = Path(sys.argv[1])
    for encoded in map(Path, sys.argv[2:]):
        note = json.loads((folder / f"{encoded.name.split('.')[0]}.json").read_text())
        r = score(folder, encoded, note)
        if out := os.environ.get("JSONL"):
            with open(out, "a") as log:
                log.write(json.dumps({key: value if isinstance(value, str) else float(value) for key, value in r.items()}) + "\n")
        print(
            f"{r['clip']:12} {r['candidate']:22} {r['kb']:8.0f} KB  VMAF {r['vmaf']:6.2f} min {r['vmaf_min']:6.2f} @{r['worst']:<4}"
            f" text {r['text']:5.2f} dB min {r['text_min']:5.2f}  dE {r['color']:4.2f} p99 {r['color_p99']:5.2f}", flush=True)


main()
