"""Pack per-video Kaggle-layout parquet files into one compact .npz per split.

Usage: python3 pack_landmarks.py <videos.csv> <landmarks_dir> <out_dir>
Keeps only the landmark rows the signs model reads (KEEP), as float32 [frames, len(KEEP), 3].
"""
import csv, os, sys
from multiprocessing import Pool
import numpy as np, pandas as pd

LIP = [0,61,185,40,39,37,267,269,270,409,291,146,91,181,84,17,314,405,321,375,78,191,80,81,82,13,312,311,310,415,95,88,178,87,14,317,402,318,324,308]
NOSE = [1,2,98,327]
REYE = [33,7,163,144,145,153,154,155,133,246,161,160,159,158,157,173]
LEYE = [263,249,390,373,374,380,381,382,362,466,388,387,386,385,384,398]
POSE = [500,502,504,501,503,505,512,513]
KEEP = sorted(set(LIP + NOSE + REYE + LEYE + POSE + list(range(468, 489)) + list(range(522, 543))))

def load(path):
    df = pd.read_parquet(path, columns=["x", "y", "z"])
    a = df.to_numpy(np.float32).reshape(-1, 543, 3)
    return a[:, KEEP]

def main():
    csv_path, lm_dir, out_dir = sys.argv[1:4]
    rows = list(csv.DictReader(open(csv_path)))
    os.makedirs(out_dir, exist_ok=True)
    for split in ("train", "val", "test"):
        sel = [r for r in rows if r["split"] == split]
        paths = [os.path.join(lm_dir, split, os.path.splitext(r["video"])[0] + ".parquet") for r in sel]
        with Pool() as p:
            arrays = p.map(load, paths, chunksize=16)
        lengths = np.array([len(a) for a in arrays], np.int32)
        np.savez(os.path.join(out_dir, f"aslc_{split}.npz"), data=np.concatenate(arrays), lengths=lengths,
                 labels=np.array([r["label"] for r in sel]), participants=np.array([r["participant"] for r in sel]),
                 keep=np.array(KEEP, np.int32))
        print(split, len(sel), "clips", int(lengths.sum()), "frames", flush=True)

if __name__ == "__main__":
    main()
