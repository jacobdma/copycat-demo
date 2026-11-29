"""Validate the exported model: signer leakage, held-out Kaggle signer, and old-vs-new on unseen ASL Citizen signers."""
import json, sys, numpy as np, tensorflow as tf
newm, oldm = sys.argv[1], sys.argv[2]
new_map = json.load(open("signs_labels_v2.json")); old_map = json.load(open("signs_labels.json"))
def load(n):
    z = np.load(f"data/{n}"); o = np.concatenate([[0], np.cumsum(z["lengths"])])
    d, L, P = z["data"], z["labels"], z["participants"]
    return [(d[o[i]:o[i+1]], str(L[i]), str(P[i])) for i in range(len(L))], z["keep"]
tr, keep = load("aslc_train.npz"); va, _ = load("aslc_val.npz"); te, _ = load("aslc_test.npz")
print("ASLC participant overlap train+val vs test:", sorted(({c[2] for c in tr} | {c[2] for c in va}) & {c[2] for c in te}), flush=True)
def run(model, clips, lmap):
    it = tf.lite.Interpreter(model, num_threads=8); i, o = it.get_input_details()[0], it.get_output_details()[0]
    hits = []
    for x, lab, _ in clips:
        full = np.full((len(x), 543, 3), np.nan, np.float32); full[:, keep] = x
        it.resize_tensor_input(i["index"], list(full.shape)); it.allocate_tensors(); it.set_tensor(i["index"], full); it.invoke()
        hits.append(int(np.argmax(it.get_tensor(o["index"]))) == lmap[lab])
    return np.array(hits)
old_te = [c for c in te if c[1] in old_map]
a, b = run(newm, old_te, new_map), run(oldm, old_te, old_map)
print(f"ASLC test, original-250 words ({len(old_te)} clips, unseen signers): new {a.mean():.3f} vs original {b.mean():.3f}", flush=True)
kg, _ = load("kaggle.npz"); kv = [c for c in kg if c[2] == "29302" and c[1] in new_map]
print(f"Kaggle held-out signer 29302 ({len(kv)} clips): new model top-1 {run(newm, kv, new_map).mean():.3f}", flush=True)
