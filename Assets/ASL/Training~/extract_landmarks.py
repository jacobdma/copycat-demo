"""Extract MediaPipe Holistic landmarks from ASL Citizen videos in the Kaggle asl-signs layout.

Usage: python3 extract_landmarks.py <videos.csv> <video_dir> <out_dir> [workers]

videos.csv has columns: video, label, split, participant. Each video becomes
<out_dir>/<split>/<stem>.parquet with columns frame, row_id, type, landmark_index, x, y, z,
the same layout as the Kaggle competition's train_landmark_files. Missing parts are NaN.
"""
import csv
import os
import sys
from multiprocessing import Pool

import cv2
import numpy as np
import pandas as pd

PARTS = (("face", 468), ("left_hand", 21), ("pose", 33), ("right_hand", 21))


def points(landmarks, count):
    if landmarks is None:
        return np.full((count, 3), np.nan, dtype=np.float32)
    return np.array([(p.x, p.y, p.z) for p in landmarks.landmark], dtype=np.float32)[:count]


def extract(job):
    video_path, out_path = job
    if os.path.exists(out_path):
        return out_path, "skip"
    import mediapipe as mp

    cap = cv2.VideoCapture(video_path)
    rows = []
    with mp.solutions.holistic.Holistic(static_image_mode=False, model_complexity=1) as holistic:
        frame = 0
        while True:
            ok, image = cap.read()
            if not ok:
                break
            result = holistic.process(cv2.cvtColor(image, cv2.COLOR_BGR2RGB))
            parts = (result.face_landmarks, result.left_hand_landmarks,
                     result.pose_landmarks, result.right_hand_landmarks)
            for (name, count), lm in zip(PARTS, parts):
                xyz = points(lm, count)
                for i in range(count):
                    rows.append((frame, f"{frame}-{name}-{i}", name, i, *xyz[i]))
            frame += 1
    cap.release()
    if not rows:
        return out_path, "empty"
    df = pd.DataFrame(rows, columns=["frame", "row_id", "type", "landmark_index", "x", "y", "z"])
    tmp = out_path + ".tmp"
    df.to_parquet(tmp, index=False)
    os.replace(tmp, out_path)
    return out_path, f"{frame} frames"


def main():
    csv_path, video_dir, out_dir = sys.argv[1:4]
    workers = int(sys.argv[4]) if len(sys.argv) > 4 else os.cpu_count()
    jobs = []
    with open(csv_path) as f:
        for row in csv.DictReader(f):
            stem = os.path.splitext(os.path.basename(row["video"]))[0]
            dest = os.path.join(out_dir, row["split"])
            os.makedirs(dest, exist_ok=True)
            jobs.append((os.path.join(video_dir, row["video"]), os.path.join(dest, stem + ".parquet")))
    done = 0
    # Fresh spawned workers, recycled often: MediaPipe can deadlock in long-lived forked workers.
    import multiprocessing
    with multiprocessing.get_context("spawn").Pool(workers, maxtasksperchild=25) as pool:
        for out_path, status in pool.imap_unordered(extract, jobs, chunksize=4):
            done += 1
            if status == "empty" or done % 100 == 0:
                print(f"{done}/{len(jobs)} {os.path.basename(out_path)} {status}", flush=True)
    print("EXTRACT_DONE", flush=True)


if __name__ == "__main__":
    main()
