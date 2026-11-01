# Credits

For a class demo only. Check these terms again before any release.

- Signs model: 1st-place solution by hoyso48, Google ASL Signs Kaggle competition, from the
  Hugging Face copy `sign/kaggle-asl-signs-1st-place` (labelled MIT).
- BlazeHand, BlazePose and BlazeFace models, plus `BlazeUtils.cs` and `ImageTransform.compute`:
  Unity `inference-engine-blaze-hand`, `inference-engine-blaze-pose`, `inference-engine-blaze-face` and
  `inference-engine-samples`, based on Google MediaPipe models (Apache-2.0).
- TensorFlow Lite runtime: `com.github.asus4.tflite` (Apache-2.0).
- Face landmark model: `face_landmarks_detector.tflite` from Google MediaPipe's
  `face_landmarker.task` (Apache-2.0).
- Letter model and the logic ported into `LetterSkeletonRenderer.cs` and `LetterTemporal.cs`:
  `punpuniacitizen/MediaPipe-ASL-sign-language-recognition`. Its code is MIT. Its README says that
  does not cover the weights, and its largest training dataset is GPL-2.0.
