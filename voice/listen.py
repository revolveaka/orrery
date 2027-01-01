# Speaks test lines with every British voice, then has a speech recogniser write down what it heard.
import sys, time, glob, numpy as np, sherpa_onnx as so
p, w = sys.argv[1:3]
tts = so.OfflineTts(so.OfflineTtsConfig(model=so.OfflineTtsModelConfig(kokoro=so.OfflineTtsKokoroModelConfig(model=f"{p}/model.onnx", voices=f"{p}/voices.bin", tokens=f"{p}/tokens.txt", data_dir=f"{p}/espeak-ng-data", lexicon=f"{p}/lexicon-gb-en.txt"), num_threads=4), max_num_sentences=1))
asr = so.OfflineRecognizer.from_whisper(encoder=glob.glob(w + "/*encoder.int8.onnx")[0], decoder=glob.glob(w + "/*decoder.int8.onnx")[0], tokens=glob.glob(w + "/*tokens.txt")[0], num_threads=4)
def hear(x, r):
    s = asr.create_stream(); s.accept_waveform(r, x); asr.decode_stream(s); return s.result.text.strip()
def pitch(x, r):
    f = []
    for i in range(0, len(x) - 1024, 512):
        c = x[i:i + 1024]
        if np.abs(c).max() < .05: continue
        a = np.correlate(c, c, "full")[1023:]; lo, hi = r // 300, r // 60; k = lo + int(np.argmax(a[lo:hi]))
        if a[k] > .5 * a[0]: f.append(r / k)
    return float(np.median(f)) if f else 0
L = ["Mouse acceleration is now off. It was on. Your cursor now goes exactly where you point it. You have run out of excuses.", "The GPU is at 49 degrees. CPU load is 26 percent, and DNS is automatic.", "Brawlhalla started. Competitive profile: 3 settings switched until you quit. FPS counting is off.", "Discord no longer starts with Windows. Vesper here, system health is 100 out of 100."]
for sid, n in {20: "Alice", 21: "Emma", 22: "Isabella", 23: "Lily", 24: "Daniel", 25: "Fable", 26: "George", 27: "Lewis"}.items():
    for t in (L if n in ("George", "Daniel") else L[:1]):
        b = time.time(); a = tts.generate(t, sid=sid, speed=1.0); d = time.time() - b; x = np.array(a.samples, dtype=np.float32); print(f"{n}: {len(x)/a.sample_rate:.1f}s of speech in {d:.1f}s, pitch {pitch(x, a.sample_rate):.0f} Hz, peak {np.abs(x).max():.2f}\n   heard: {hear(x, a.sample_rate)}", flush=True)
