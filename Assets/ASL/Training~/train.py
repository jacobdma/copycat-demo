"""Retrain the ISLR 1st-place model (hoyso48) on PopSign v1 (Kaggle) + ASL Citizen, single GPU.

Ported from ISLR_1st_place_Hoyeol_Sohn.ipynb: same preprocessing, augmentation, model, optimizer and
label smoothing. Differences: works in the packed KEEP landmark space (see pack_landmarks.py), no AWP,
plain cosine schedule, oversampling for ASL Citizen clips, single GPU.

Usage:
  python3 train.py --data DIR --labels signs_labels_v2.json --epochs N --out DIR [--time-only]
"""
import argparse, json, math, os, time
import numpy as np
import tensorflow as tf
import tensorflow_addons as tfa

p = argparse.ArgumentParser()
p.add_argument("--data", required=True)
p.add_argument("--labels", required=True)
p.add_argument("--epochs", type=int, default=60)
p.add_argument("--out", required=True)
p.add_argument("--batch", type=int, default=64)
p.add_argument("--lr", type=float, default=5e-4)
p.add_argument("--val-participants", default="")
p.add_argument("--time-only", action="store_true", help="run 200 steps and report seconds per epoch")
p.add_argument("--recalibrate", default="", help="weights file: skip training, re-estimate BatchNorm "
               "statistics (e.g. after an fp16 NaN corrupted them), then evaluate and export")
args = p.parse_args()
os.makedirs(args.out, exist_ok=True)

# ---------- landmark index sets, remapped into the packed KEEP space ----------
KEEP = np.load(os.path.join(args.data, "kaggle.npz"))["keep"].tolist()
K = {v: i for i, v in enumerate(KEEP)}
def m(ids): return [K[i] for i in ids]

ROWS_PER_FRAME = len(KEEP)
MAX_LEN = 384
PAD = -100.
NOSE = m([1, 2, 98, 327]); LNOSE = m([98]); RNOSE = m([327])
LIP = m([0, 61, 185, 40, 39, 37, 267, 269, 270, 409, 291, 146, 91, 181, 84, 17, 314, 405, 321, 375,
         78, 191, 80, 81, 82, 13, 312, 311, 310, 415, 95, 88, 178, 87, 14, 317, 402, 318, 324, 308])
LLIP = m([84, 181, 91, 146, 61, 185, 40, 39, 37, 87, 178, 88, 95, 78, 191, 80, 81, 82])
RLIP = m([314, 405, 321, 375, 291, 409, 270, 269, 267, 317, 402, 318, 324, 308, 415, 310, 311, 312])
LPOSE = m([513, 505, 503, 501]); RPOSE = m([512, 504, 502, 500])
REYE = m([33, 7, 163, 144, 145, 153, 154, 155, 133, 246, 161, 160, 159, 158, 157, 173])
LEYE = m([263, 249, 390, 373, 374, 380, 381, 382, 362, 466, 388, 387, 386, 385, 384, 398])
LHAND = m(range(468, 489)); RHAND = m(range(522, 543))
LIP17 = K[17]
POINT_LANDMARKS = LIP + LHAND + RHAND + NOSE + REYE + LEYE
NUM_NODES = len(POINT_LANDMARKS)
CHANNELS = 6 * NUM_NODES

# ---------- labels ----------
label_map = json.load(open(args.labels))            # name -> index, old 250 keep their indices
NUM_CLASSES = len(label_map)

# ---------- data ----------
def load_npz(name):
    z = np.load(os.path.join(args.data, name))
    return z["data"], z["lengths"], z["labels"], z["participants"]

def clips(name):
    """Returns float16 views (no copies) of each clip in the file, with label ids and participants."""
    data, lengths, labels, parts = load_npz(name)
    data = data.astype(np.float16)                   # one compact copy; float32 array is freed
    offs = np.concatenate([[0], np.cumsum(lengths)])
    out, out_parts = [], []
    for i in range(len(lengths)):
        if labels[i] in label_map:
            out.append((data[offs[i]:offs[i + 1]], label_map[labels[i]]))
            out_parts.append(parts[i])
    return out, out_parts

kag_all, kp = clips("kaggle.npz")
val_parts = set(args.val_participants.split(",")) - {""}
kag_train = [c for c, p in zip(kag_all, kp) if p not in val_parts]
kag_val = [c for c, p in zip(kag_all, kp) if p in val_parts]
del kag_all
aslc_train = clips("aslc_train.npz")[0] + clips("aslc_val.npz")[0]
aslc_test = clips("aslc_test.npz")[0]

new_ids = {v for k, v in label_map.items() if v >= 250}
train = list(kag_train)
for x, y in aslc_train:                              # balance: ~23 clips/word vs ~375 in Kaggle
    train += [(x, y)] * (16 if y in new_ids else 4)  # repeats share the same array view
print(f"classes {NUM_CLASSES} | train {len(train)} (kaggle {len(kag_train)}, aslc {len(aslc_train)} x4/x16) "
      f"| val kaggle {len(kag_val)} | test aslc {len(aslc_test)}", flush=True)

def to_ds(items, shuffle):
    """Streams clips from the in-memory views; augmentation runs in parallel afterwards."""
    def gen():
        while True:
            order = np.random.permutation(len(items)) if shuffle else np.arange(len(items))
            for i in order:
                yield {"coordinates": items[i][0], "sign": items[i][1]}
            if not shuffle:
                return
    sig = {"coordinates": tf.TensorSpec([None, ROWS_PER_FRAME, 3], tf.float16), "sign": tf.TensorSpec([], tf.int64)}
    ds = tf.data.Dataset.from_generator(gen, output_signature=sig)
    return ds.map(lambda x: {"coordinates": tf.cast(x["coordinates"], tf.float32), "sign": x["sign"]})

# ---------- preprocessing and augmentation (notebook cells 7-8) ----------
def interp1d_(x, target_len, method='random'):
    target_len = tf.maximum(1, target_len)
    if method == 'random':
        if tf.random.uniform(()) < 0.33:
            x = tf.image.resize(x, (target_len, tf.shape(x)[1]), 'bilinear')
        elif tf.random.uniform(()) < 0.5:
            x = tf.image.resize(x, (target_len, tf.shape(x)[1]), 'bicubic')
        else:
            x = tf.image.resize(x, (target_len, tf.shape(x)[1]), 'nearest')
    else:
        x = tf.image.resize(x, (target_len, tf.shape(x)[1]), method)
    return x

def tf_nan_mean(x, axis=0, keepdims=False):
    return tf.reduce_sum(tf.where(tf.math.is_nan(x), tf.zeros_like(x), x), axis=axis, keepdims=keepdims) / \
        tf.reduce_sum(tf.where(tf.math.is_nan(x), tf.zeros_like(x), tf.ones_like(x)), axis=axis, keepdims=keepdims)

def tf_nan_std(x, center=None, axis=0, keepdims=False):
    if center is None:
        center = tf_nan_mean(x, axis=axis, keepdims=True)
    d = x - center
    return tf.math.sqrt(tf_nan_mean(d * d, axis=axis, keepdims=keepdims))

class Preprocess(tf.keras.layers.Layer):
    def __init__(self, max_len=MAX_LEN, point_landmarks=POINT_LANDMARKS, **kwargs):
        super().__init__(**kwargs)
        self.max_len = max_len
        self.point_landmarks = point_landmarks

    def call(self, inputs):
        if tf.rank(inputs) == 3:
            x = inputs[None, ...]
        else:
            x = inputs
        mean = tf_nan_mean(tf.gather(x, [LIP17], axis=2), axis=[1, 2], keepdims=True)
        mean = tf.where(tf.math.is_nan(mean), tf.constant(0.5, x.dtype), mean)
        x = tf.gather(x, self.point_landmarks, axis=2)
        std = tf_nan_std(x, center=mean, axis=[1, 2], keepdims=True)
        x = (x - mean) / std
        if self.max_len is not None:
            x = x[:, :self.max_len]
        length = tf.shape(x)[1]
        x = x[..., :2]
        dx = tf.cond(tf.shape(x)[1] > 1, lambda: tf.pad(x[:, 1:] - x[:, :-1], [[0, 0], [0, 1], [0, 0], [0, 0]]), lambda: tf.zeros_like(x))
        dx2 = tf.cond(tf.shape(x)[1] > 2, lambda: tf.pad(x[:, 2:] - x[:, :-2], [[0, 0], [0, 2], [0, 0], [0, 0]]), lambda: tf.zeros_like(x))
        x = tf.concat([
            tf.reshape(x, (-1, length, 2 * len(self.point_landmarks))),
            tf.reshape(dx, (-1, length, 2 * len(self.point_landmarks))),
            tf.reshape(dx2, (-1, length, 2 * len(self.point_landmarks))),
        ], axis=-1)
        return tf.where(tf.math.is_nan(x), tf.constant(0., x.dtype), x)

def filter_nans_tf(x, ref_point=POINT_LANDMARKS):
    mask = tf.math.logical_not(tf.reduce_all(tf.math.is_nan(tf.gather(x, ref_point, axis=1)), axis=[-2, -1]))
    return tf.boolean_mask(x, mask, axis=0)

def swap(new_x, a, b):
    ga, gb = tf.gather(new_x, a, axis=0), tf.gather(new_x, b, axis=0)
    new_x = tf.tensor_scatter_nd_update(new_x, tf.constant(a)[..., None], gb)
    return tf.tensor_scatter_nd_update(new_x, tf.constant(b)[..., None], ga)

def flip_lr(x):
    x_, y, z = tf.unstack(x, axis=-1)
    new_x = tf.transpose(tf.stack([1 - x_, y, z], -1), [1, 0, 2])
    for a, b in ((LHAND, RHAND), (LLIP, RLIP), (LPOSE, RPOSE), (LEYE, REYE), (LNOSE, RNOSE)):
        new_x = swap(new_x, a, b)
    return tf.transpose(new_x, [1, 0, 2])

def resample(x, rate=(0.8, 1.2)):
    rate = tf.random.uniform((), rate[0], rate[1])
    new_size = tf.cast(rate * tf.cast(tf.shape(x)[0], tf.float32), tf.int32)
    return interp1d_(x, new_size)

def spatial_random_affine(xyz, scale=(0.8, 1.2), shear=(-0.15, 0.15), shift=(-0.1, 0.1), degree=(-30, 30)):
    center = tf.constant([0.5, 0.5])
    xyz = tf.random.uniform((), *scale) * xyz
    xy, z = xyz[..., :2], xyz[..., 2:]
    shear_x = shear_y = tf.random.uniform((), *shear)
    if tf.random.uniform(()) < 0.5:
        shear_x = 0.
    else:
        shear_y = 0.
    xy = xy @ tf.identity([[1., shear_x], [shear_y, 1.]])
    center = center + [shear_y, shear_x]
    radian = tf.random.uniform((), *degree) / 180 * np.pi
    c, s = tf.math.cos(radian), tf.math.sin(radian)
    xy = (xy - center) @ tf.identity([[c, s], [-s, c]]) + center
    xyz = tf.concat([xy, z], axis=-1)
    return xyz + tf.random.uniform((), *shift)

def temporal_crop(x, length=MAX_LEN):
    l = tf.shape(x)[0]
    offset = tf.random.uniform((), 0, tf.clip_by_value(l - length, 1, length), dtype=tf.int32)
    return x[offset:offset + length]

def temporal_mask(x, size=(0.2, 0.4), mask_value=float('nan')):
    l = tf.shape(x)[0]
    mask_size = tf.cast(tf.cast(l, tf.float32) * tf.random.uniform((), *size), tf.int32)
    mask_offset = tf.random.uniform((), 0, tf.clip_by_value(l - mask_size, 1, l), dtype=tf.int32)
    return tf.tensor_scatter_nd_update(x, tf.range(mask_offset, mask_offset + mask_size)[..., None],
                                       tf.fill([mask_size, ROWS_PER_FRAME, 3], mask_value))

def spatial_mask(x, size=(0.2, 0.4), mask_value=float('nan')):
    oy, ox, ms = tf.random.uniform(()), tf.random.uniform(()), tf.random.uniform((), *size)
    mask = (ox < x[..., 0]) & (x[..., 0] < ox + ms) & (oy < x[..., 1]) & (x[..., 1] < oy + ms)
    return tf.where(mask[..., None], mask_value, x)

def augment_fn(x, max_len=None):
    if tf.random.uniform(()) < 0.8: x = resample(x, (0.5, 1.5))
    if tf.random.uniform(()) < 0.5: x = flip_lr(x)
    if max_len is not None: x = temporal_crop(x, max_len)
    if tf.random.uniform(()) < 0.75: x = spatial_random_affine(x)
    if tf.random.uniform(()) < 0.5: x = temporal_mask(x)
    if tf.random.uniform(()) < 0.5: x = spatial_mask(x)
    return x

def preprocess(x, augment=False, max_len=MAX_LEN):
    coord = filter_nans_tf(x['coordinates'])
    if augment:
        coord = augment_fn(coord, max_len=max_len)
    coord = tf.ensure_shape(coord, (None, ROWS_PER_FRAME, 3))
    return tf.cast(Preprocess(max_len=max_len)(coord)[0], tf.float32), tf.one_hot(x['sign'], NUM_CLASSES)

def batched(ds, augment, shuffle, repeat):
    ds = ds.map(lambda x: {"coordinates": x["coordinates"], "sign": x["sign"]}, tf.data.AUTOTUNE)
    ds = ds.map(lambda x: preprocess(x, augment=augment), tf.data.AUTOTUNE)
    if repeat: ds = ds.repeat()
    if shuffle:
        ds = ds.shuffle(shuffle)
        o = tf.data.Options(); o.deterministic = False; ds = ds.with_options(o)
    ds = ds.padded_batch(args.batch, padding_values=PAD, padded_shapes=([MAX_LEN, CHANNELS], [NUM_CLASSES]),
                         drop_remainder=repeat)
    return ds.prefetch(tf.data.AUTOTUNE)

# ---------- model (notebook cells 14-16) ----------
class ECA(tf.keras.layers.Layer):
    def __init__(self, kernel_size=5, **kwargs):
        super().__init__(**kwargs)
        self.supports_masking = True
        self.conv = tf.keras.layers.Conv1D(1, kernel_size=kernel_size, strides=1, padding="same", use_bias=False)
    def call(self, inputs, mask=None):
        nn = tf.keras.layers.GlobalAveragePooling1D()(inputs, mask=mask)
        nn = tf.squeeze(self.conv(tf.expand_dims(nn, -1)), -1)
        return inputs * tf.nn.sigmoid(nn)[:, None, :]

class LateDropout(tf.keras.layers.Layer):
    def __init__(self, rate, noise_shape=None, start_step=0, **kwargs):
        super().__init__(**kwargs)
        self.supports_masking = True
        self.start_step = start_step
        self.dropout = tf.keras.layers.Dropout(rate, noise_shape=noise_shape)
    def build(self, input_shape):
        super().build(input_shape)
        self._train_counter = tf.Variable(0, dtype="int64", aggregation=tf.VariableAggregation.ONLY_FIRST_REPLICA, trainable=False)
    def call(self, inputs, training=False):
        x = tf.cond(self._train_counter < self.start_step, lambda: inputs, lambda: self.dropout(inputs, training=training))
        if training:
            self._train_counter.assign_add(1)
        return x

class CausalDWConv1D(tf.keras.layers.Layer):
    def __init__(self, kernel_size=17, dilation_rate=1, use_bias=False, depthwise_initializer='glorot_uniform', name='', **kwargs):
        super().__init__(name=name, **kwargs)
        self.causal_pad = tf.keras.layers.ZeroPadding1D((dilation_rate * (kernel_size - 1), 0), name=name + '_pad')
        self.dw_conv = tf.keras.layers.DepthwiseConv1D(kernel_size, strides=1, dilation_rate=dilation_rate, padding='valid',
                                                       use_bias=use_bias, depthwise_initializer=depthwise_initializer, name=name + '_dwconv')
        self.supports_masking = True
    def call(self, inputs):
        return self.dw_conv(self.causal_pad(inputs))

def Conv1DBlock(channel_size, kernel_size, dilation_rate=1, drop_rate=0.0, expand_ratio=2, activation='swish', name=None):
    if name is None:
        name = str(tf.keras.backend.get_uid("mbblock"))
    def apply(inputs):
        channels_in = tf.keras.backend.int_shape(inputs)[-1]
        skip = inputs
        x = tf.keras.layers.Dense(channels_in * expand_ratio, use_bias=True, activation=activation, name=name + '_expand_conv')(inputs)
        x = CausalDWConv1D(kernel_size, dilation_rate=dilation_rate, use_bias=False, name=name + '_dwconv')(x)
        x = tf.keras.layers.BatchNormalization(momentum=0.95, name=name + '_bn')(x)
        x = ECA()(x)
        x = tf.keras.layers.Dense(channel_size, use_bias=True, name=name + '_project_conv')(x)
        if drop_rate > 0:
            x = tf.keras.layers.Dropout(drop_rate, noise_shape=(None, 1, 1), name=name + '_drop')(x)
        if channels_in == channel_size:
            x = tf.keras.layers.add([x, skip], name=name + '_add')
        return x
    return apply

class MultiHeadSelfAttention(tf.keras.layers.Layer):
    def __init__(self, dim=256, num_heads=4, dropout=0, **kwargs):
        super().__init__(**kwargs)
        self.dim, self.num_heads = dim, num_heads
        self.scale = dim ** -0.5
        self.qkv = tf.keras.layers.Dense(3 * dim, use_bias=False)
        self.drop1 = tf.keras.layers.Dropout(dropout)
        self.proj = tf.keras.layers.Dense(dim, use_bias=False)
        self.supports_masking = True
    def call(self, inputs, mask=None):
        qkv = self.qkv(inputs)
        qkv = tf.keras.layers.Permute((2, 1, 3))(tf.keras.layers.Reshape((-1, self.num_heads, self.dim * 3 // self.num_heads))(qkv))
        q, k, v = tf.split(qkv, [self.dim // self.num_heads] * 3, axis=-1)
        attn = tf.matmul(q, k, transpose_b=True) * self.scale
        if mask is not None:
            mask = tf.expand_dims(tf.expand_dims(mask, 1), 1)   # builtin TFLite op, unlike strided new-axis slicing
        attn = self.drop1(tf.keras.layers.Softmax(axis=-1)(attn, mask=mask))
        x = tf.keras.layers.Reshape((-1, self.dim))(tf.keras.layers.Permute((2, 1, 3))(attn @ v))
        return self.proj(x)

def TransformerBlock(dim=256, num_heads=4, expand=4, attn_dropout=0.2, drop_rate=0.2, activation='swish'):
    def apply(inputs):
        x = tf.keras.layers.BatchNormalization(momentum=0.95)(inputs)
        x = MultiHeadSelfAttention(dim=dim, num_heads=num_heads, dropout=attn_dropout)(x)
        x = tf.keras.layers.Dropout(drop_rate, noise_shape=(None, 1, 1))(x)
        attn_out = x = tf.keras.layers.Add()([inputs, x])
        x = tf.keras.layers.BatchNormalization(momentum=0.95)(x)
        x = tf.keras.layers.Dense(dim * expand, use_bias=False, activation=activation)(x)
        x = tf.keras.layers.Dense(dim, use_bias=False)(x)
        x = tf.keras.layers.Dropout(drop_rate, noise_shape=(None, 1, 1))(x)
        return tf.keras.layers.Add()([attn_out, x])
    return apply

def get_model(max_len=MAX_LEN, dropout_step=0, dim=192):
    inp = tf.keras.Input((max_len, CHANNELS))
    x = tf.keras.layers.Masking(mask_value=PAD, input_shape=(max_len, CHANNELS))(inp)
    x = tf.keras.layers.Dense(dim, use_bias=False, name='stem_conv')(x)
    x = tf.keras.layers.BatchNormalization(momentum=0.95, name='stem_bn')(x)
    for _ in range(2):
        for _ in range(3):
            x = Conv1DBlock(dim, 17, drop_rate=0.2)(x)
        x = TransformerBlock(dim, expand=2)(x)
    x = tf.keras.layers.Dense(dim * 2, activation=None, name='top_conv')(x)
    x = tf.keras.layers.GlobalAveragePooling1D()(x)
    x = LateDropout(0.8, start_step=dropout_step)(x)
    x = tf.keras.layers.Dense(NUM_CLASSES, name='classifier', dtype='float32')(x)
    return tf.keras.Model(inp, x)

# ---------- train ----------
tf.keras.utils.set_random_seed(42)
tf.config.optimizer.set_jit(True)
tf.keras.mixed_precision.set_global_policy('mixed_float16')

train_ds = batched(to_ds(train, shuffle=True), augment=True, shuffle=2048, repeat=True)
steps = len(train) // args.batch
epochs = 1 if args.time_only else args.epochs
total = steps * epochs
schedule = tf.keras.optimizers.schedules.CosineDecay(args.lr, total, alpha=1e-6 / args.lr)
wd = tf.keras.optimizers.schedules.CosineDecay(args.lr * 0.1, total, alpha=1e-6 / args.lr)
model = get_model(dropout_step=min(15, epochs // 4) * steps)
opt = tfa.optimizers.Lookahead(tfa.optimizers.RectifiedAdam(learning_rate=schedule, weight_decay=wd, sma_threshold=4), sync_period=5)
model.compile(optimizer=opt, loss=tf.keras.losses.CategoricalCrossentropy(from_logits=True, label_smoothing=0.1),
              metrics=[tf.keras.metrics.CategoricalAccuracy(name="acc"), tf.keras.metrics.TopKCategoricalAccuracy(5, name="top5")])

if args.time_only:
    model.fit(train_ds, epochs=1, steps_per_epoch=20, verbose=0)        # compile / warm-up
    t = time.time()
    model.fit(train_ds, epochs=1, steps_per_epoch=200, verbose=0)
    sec = (time.time() - t) / 200 * steps
    print(f"TIMING steps/epoch {steps}  sec/epoch {sec:.0f}  hours for 30/60/100 epochs: "
          f"{sec*30/3600:.2f} / {sec*60/3600:.2f} / {sec*100/3600:.2f}", flush=True)
    raise SystemExit

val_ds = batched(to_ds(kag_val, shuffle=False), augment=False, shuffle=0, repeat=False) if kag_val else None
if args.recalibrate:
    model.load_weights(args.recalibrate)
    bns = [l for l in model.layers if isinstance(l, tf.keras.layers.BatchNormalization)]
    for l in bns:
        l.moving_mean.assign(tf.zeros_like(l.moving_mean))
        l.moving_variance.assign(tf.ones_like(l.moving_variance))
    bad = [w.name for w in model.trainable_weights if not np.isfinite(w.numpy()).all()]
    assert not bad, f"trainable weights contain NaN: {bad[:5]}"
    calib_ds = batched(to_ds(train, shuffle=True), augment=False, shuffle=2048, repeat=True)

    @tf.function(jit_compile=False)
    def forward(x):
        model(x, training=True)                      # updates BatchNorm moving statistics only

    for i, (x, _) in enumerate(calib_ds.take(400)):
        forward(x)
    stats_ok = all(np.isfinite(l.moving_mean.numpy()).all() and np.isfinite(l.moving_variance.numpy()).all() for l in bns)
    print(f"RECALIBRATED {len(bns)} BatchNorm layers over 400 batches, finite: {stats_ok}", flush=True)
    model.save_weights(os.path.join(args.out, "recalibrated.weights.h5"))
else:
    model.fit(train_ds, epochs=epochs, steps_per_epoch=steps, validation_data=val_ds, verbose=2,
              callbacks=[tf.keras.callbacks.CSVLogger(os.path.join(args.out, "log.csv")),
                         tf.keras.callbacks.ModelCheckpoint(os.path.join(args.out, "last.weights.h5"), save_weights_only=True)])
    model.save_weights(os.path.join(args.out, "final.weights.h5"))

# ---------- evaluate: per-class accuracy on held-out ASL Citizen test signers ----------
test_ds = batched(to_ds(aslc_test, shuffle=False), augment=False, shuffle=0, repeat=False)
pred = model.predict(test_ds, verbose=0)
y = np.array([c[1] for c in aslc_test])
top1 = pred.argmax(1) == y
top5 = (np.argsort(-pred, 1)[:, :5] == y[:, None]).any(1)
inv = {v: k for k, v in label_map.items()}
report = {"aslc_test_top1": float(top1.mean()), "aslc_test_top5": float(top5.mean()),
          "new_words_top1": float(top1[np.isin(y, list(new_ids))].mean()),
          "old_words_top1": float(top1[~np.isin(y, list(new_ids))].mean()),
          "per_class_top1": {inv[c]: float(top1[y == c].mean()) for c in sorted(set(y))}}
if val_ds is not None:
    report["kaggle_val"] = dict(zip(model.metrics_names, map(float, model.evaluate(val_ds, verbose=0))))
json.dump(report, open(os.path.join(args.out, "report.json"), "w"), indent=1)
print("REPORT", {k: v for k, v in report.items() if k != "per_class_top1"}, flush=True)

# ---------- export TFLite: same signature as the original, [frames, 543, 3] -> [classes] logits ----------
tf.keras.mixed_precision.set_global_policy('float32')
infer = get_model(max_len=None)                     # variable length, like the original export
infer.set_weights(model.get_weights())
prep = Preprocess()

class Export(tf.Module):
    @tf.function(input_signature=[tf.TensorSpec([None, 543, 3], tf.float32, name="inputs")])
    def __call__(self, inputs):
        x = prep(tf.gather(inputs, KEEP, axis=1))
        return {"outputs": infer(x)[0]}

mod = Export()
conv = tf.lite.TFLiteConverter.from_concrete_functions([mod.__call__.get_concrete_function()], mod)
conv.optimizations = [tf.lite.Optimize.DEFAULT]
conv.target_spec.supported_types = [tf.float16]
tfl_path = os.path.join(args.out, "signs_model.tflite")
open(tfl_path, "wb").write(conv.convert())

# Parity: the TFLite file must agree with the Keras model on real held-out clips.
it = tf.lite.Interpreter(tfl_path, experimental_op_resolver_type=tf.lite.experimental.OpResolverType.BUILTIN_WITHOUT_DEFAULT_DELEGATES)
inp, outp = it.get_input_details()[0], it.get_output_details()[0]
agree = 0
sample = aslc_test[::max(1, len(aslc_test) // 200)][:200]
for x, y in sample:
    full = np.full((len(x), 543, 3), np.nan, np.float32)
    full[:, KEEP] = x.astype(np.float32)
    it.resize_tensor_input(inp["index"], list(full.shape)); it.allocate_tensors()
    it.set_tensor(inp["index"], full); it.invoke()
    a = it.get_tensor(outp["index"])
    b = mod(tf.constant(full))["outputs"].numpy()
    agree += int(a.argmax() == b.argmax())
print(f"PARITY tflite vs keras top-1 agreement {agree}/{len(sample)}", flush=True)
print("EXPORT_DONE", flush=True)
