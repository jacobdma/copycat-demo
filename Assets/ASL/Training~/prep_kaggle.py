"""Pack the Kaggle asl-signs training landmarks into one compact .npz, matching pack_landmarks.py.

Reads straight from the competition zip (no extraction, which would need ~75 GB of disk).
Usage: python3 prep_kaggle.py <asl-signs.zip> <out.npz>
"""
import io, sys, zipfile
from multiprocessing import Pool
import numpy as np, pandas as pd
from pack_landmarks import KEEP

ZIP = sys.argv[1]
_zip = None

def load(rel):
    global _zip
    if _zip is None:
        _zip = zipfile.ZipFile(ZIP)
    df = pd.read_parquet(io.BytesIO(_zip.read(rel)), columns=["x", "y", "z"])
    return df.to_numpy(np.float32).reshape(-1, 543, 3)[:, KEEP]

def main():
    out = sys.argv[2]
    meta = pd.read_csv(io.BytesIO(zipfile.ZipFile(ZIP).read("train.csv")))
    with Pool() as p:
        arrays = p.map(load, meta.path.tolist(), chunksize=64)
    lengths = np.array([len(a) for a in arrays], np.int32)
    np.savez(out, data=np.concatenate(arrays), lengths=lengths, labels=meta.sign.to_numpy().astype(str),
             participants=meta.participant_id.to_numpy().astype(str), keep=np.array(KEEP, np.int32))
    print("kaggle", len(meta), "clips", int(lengths.sum()), "frames", flush=True)

if __name__ == "__main__":
    main()
