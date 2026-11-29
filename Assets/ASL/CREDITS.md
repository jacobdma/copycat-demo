# Credits

For a class demo only. Check these terms again before any release.

- Signs model: the architecture and training recipe of the 1st-place solution by hoyso48, Google ASL
  Signs Kaggle competition (`hoyso48/Google---Isolated-Sign-Language-Recognition-1st-place-solution`,
  MIT), retrained here for 315 signs (`Assets/ASL/Training~/`). The original 250-sign model, from the
  Hugging Face copy `sign/kaggle-asl-signs-1st-place` (labelled MIT), is in git history at
  commit `1033321` (`Assets/Resources/ASL/signs_model.bytes`).
- Training data: PopSign ASL v1.0 landmarks from the Kaggle `asl-signs` competition (CC BY 4.0), and
  Microsoft's ASL Citizen dataset, used under its license for non-commercial research only. The
  retrained weights inherit that restriction, so this model can't be used commercially.
- BlazeHand, BlazePose and BlazeFace models, plus `BlazeUtils.cs` and `ImageTransform.compute`:
  Unity `inference-engine-blaze-hand`, `inference-engine-blaze-pose`, `inference-engine-blaze-face` and
  `inference-engine-samples`, based on Google MediaPipe models (Apache-2.0).
- TensorFlow Lite runtime: `com.github.asus4.tflite` (Apache-2.0).
- Face landmark model: `face_landmarks_detector.tflite` from Google MediaPipe's
  `face_landmarker.task` (Apache-2.0).
- Letter model and the logic ported into `LetterSkeletonRenderer.cs` and `LetterTemporal.cs`:
  `punpuniacitizen/MediaPipe-ASL-sign-language-recognition`. Its code is MIT. Its README says that
  does not cover the weights, and its largest training dataset is GPL-2.0.
