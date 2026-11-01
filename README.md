# CopyCat Demo: ASL Recognition

A class proof of concept: a person signs at a webcam and Unity shows the recognized ASL word live,
entirely on the device.

Open the project in Unity 6000.6.7f1 and press Play in `SampleScene`. The recognizer adds itself to
the scene. Sign with your hands in view, then drop them to finish the sign.

Keys: `Space` finishes a sign now, `M` mirrors the input, `C` switches camera.

Model and code credits are in `Assets/ASL/CREDITS.md`.

## Build log

### 1. Webcam, hand and pose tracking, signs model, on-screen word

**Prompt**

> start building word recognition in unity such that a person signing at a webcal sees asl letters and signs recognized live. your goals are to recognize words and fingerspelled letters that can work with any signer. use unity with mediapipe-style tracking with pretrained models. this demo is meant to be a proof of concept, so prioritize functionality over depth of features. in this order, first build the webcam, hands, and pose tracking, as well as integrating the signs model and on screen word display.

**Conversational output**

I'm starting with the webcam, hand and pose tracking, signs model, and on-screen word. First I'll test the riskiest piece outside Unity: whether the TFLite runtime's Mac library can run the signs model at all. I'll also pull Unity's reference tracking code.

The main risk is cleared. The plugin's Apple Silicon library loads the unmodified signs model, including the `IF` operations, and runs it in 10–24 ms at clip lengths up to 90 frames. Next I'm reading the tracking reference code.

Now I'm pulling the exact model and shader files and checking two details the code depends on: which landmarks the signs model actually reads, and what the hand model outputs.

Two findings changed the design a bit:

- **The signs model doesn't read pose landmarks.** It reads lips, nose, eyes and both hands, and it centers everything on one lip point (landmark 17). Leaving the face empty would throw away where the hands are relative to the face, which is what tells many signs apart. So I'm filling the face points from BlazePose's nose, eye and mouth landmarks.
- **BlazePose still has a second job.** Its wrist positions tell us which hand is left and which is right.

Now I'm writing the code.

The code is written. Now I'll bring Unity to the front so it installs the TFLite package and compiles, then run the self-check on still images, which doesn't need Play mode or a camera. It only touches files in the project.

Unity is importing the models and compiling now. I'll report the self-check result as soon as it finishes.

My waiting script had a bug, so the check hasn't actually told me anything yet, and Unity's log hasn't moved since it started. I'm finding out what Unity is doing right now.

Plan mode is on, so I've stopped making changes. Unity still hasn't picked up the new code because its window won't come to the front from here. I'm writing the remaining steps into a plan for your approval.

Plan mode is off, so I'm picking this back up. I'll try another way to bring Unity to the front, using a corrected wait script.

I've brought Unity to the front and I'm waiting for it to compile and run the self-check. If it's still not picking up the changes when the wait ends, I'll need you to click its window once.

Everything compiled and the TFLite package installed. The hand image detected no hands though, which could be a bug, so I'm looking at the images directly.

Findings from the images:

- **Pose tracking works:** my blue points land on the body, and they line up with the reference dots already drawn on the test image. That confirms the coordinate mapping, including the y-flip.
- **Hand tracking is the problem:** it missed a clearly visible hand. It's either the detector's confidence or the second model's "hand present" check.
- **Confidence scale:** non-sign frames scored about 0.7%, so the 10% cutoff I picked is a pure guess and might reject real signs. I'm lowering it for rehearsal.

Now I'm adding diagnostics to see where the hand gets dropped.

Unity only recompiles when its window has focus, and you've switched to another app. To stop pulling focus from you, I'm adding a small editor hook so I can trigger recompiles from here. It needs Unity to take focus one last time to compile it.

The detector finds the hand with 76% confidence, but the next check reports almost no hand present (0.3%). So either my crop is wrong or I've misread that output. I'll have the self-check ignore that value and draw the landmarks so I can see which it is.

The points are clumped in the palm, which is what garbage output from a bad crop looks like. I'll save the exact images the hand models receive and check them.

My `sed` command was careless and broke the call order in that file. I'm fixing it now, with the hand image running last so the saved crop comes from the hand image.

The images are fine, so the crop math isn't the problem. The test image was just a poor test: a screenshot with a skeleton already drawn on it and the hand only about 35 pixels wide in the detector's input. Next I'm switching to a clean two-hand photo from MediaPipe's own examples and turning the presence check back on.

Now it finds two hands with presence at 99–100%, and the handedness output separates them (0.99 vs 0.06). I'll check that the points land on the fingers.

Hand tracking is confirmed. Both hands are tracked on the fingers, and the left and right slots are correct: the lower hand is her left, with the arm crossing from the right side of the image.

The one remaining miss is that this photo got no pose detection, because the 0.75 threshold I copied from the sample is stricter than MediaPipe's default of 0.5. That matters at a webcam, where people are framed from the waist up. I'm lowering it and removing the temporary debugging code.

**The first milestone is built and compiles in Unity, but it hasn't been tested with a live camera or a real sign yet.** Word accuracy is still unknown, and that test needs you and your teammate.

To try it, press Play in Unity with `SampleScene` open and allow camera access if macOS asks. Sign with your hands in view, then drop them, and the word appears at the bottom of the screen.

**What I checked on still photos, without a camera**
- **Hands and pose:** two hands and a body were tracked, with the points on the fingers and left and right correct.
- **Signs model:** it runs inside Unity and returns scores. That only shows it runs, because the photos aren't signs.
- **Clip splitting:** the logic that cuts the video into one clip per sign passed its check.

**What could go wrong in your first test**
- **Wrong or missing words:** the face points are estimated from pose landmarks rather than a real face model, so signs near the mouth or eyes are the most likely to suffer. If results are poor, adding a real face model is my next step.
- **Weak tracking:** I couldn't test webcam color handling, and if it's off, the picture sent to the models could be too bright.
- **Mirroring:** I don't know which way the model expects. Press `M` to flip it and compare, using words like `hello` and `thankyou`.
- **Too many or too few words shown:** the 2% acceptance cutoff is provisional, because I had no real signs to measure. The top three guesses always show in the panel, so you can still see what it picked.
- **Signs ending:** a sign only ends when your hands leave the frame for 0.4 seconds, you press `Space`, or 5 seconds pass.

**Other things to know**
- **Hub access token:** while checking on Unity, I listed its running processes, and that output included your Unity Hub access token. It's now in this session's history. It should be short-lived, but sign out of Hub and back in if you want it replaced.
- **Added project files:** I added an editor hook that reloads scripts when `Temp/asl_refresh` appears, plus a self-check under the **ASL** menu.
- **Not committed:** nothing is committed. I also left your existing uncommitted Unity changes alone, apart from adding the TFLite package to `Packages/manifest.json`.
- **Letters:** they aren't started, per your build order.

**Files changed**

- Added: `README.md`
- Added: `Assets/ASL/` with `AslRecognizer.cs`, `AslDebugView.cs`, `BlazeTracker.cs`, `BlazeUtils.cs`, `HolisticFrameBuilder.cs`, `SignClassifier.cs`, `SignSegmenter.cs`, `CREDITS.md`, `Editor/AslSelfCheck.cs`, `SelfCheck~/hands.jpg`, `SelfCheck~/pose.jpg`
- Added: `Assets/Resources/ASL/` with `hand_detector.onnx`, `hand_landmarks.onnx`, `hand_anchors.csv`, `pose_detector.onnx`, `pose_landmarks.onnx`, `pose_anchors.csv`, `signs_model.bytes`, `signs_labels.json`
- Added: `Assets/Resources/ComputeShaders/ImageTransform.compute`
- Modified: `Packages/manifest.json` (added the npm registry and `com.github.asus4.tflite` 2.21.0-rc1), `Packages/packages-lock.json` (updated by Unity)

### 2. Face landmarks

**Prompt**

> after testing, words that rely on facial features are poorly detected, such as "thank you". lets add face landmarks for better gesture recognition

**Conversational output**

Thanks for testing. That fits: "thank you" starts at the chin, and the estimated face points don't place the mouth precisely. I'm checking MediaPipe's real face model to see which runtime can run it.

It can run in Inference Engine: the model has one subgraph, and every operation it uses is supported, so I can keep it on the GPU with the tracking models. It also doesn't need a separate face detector, because BlazePose already locates the face. After the first frame, each frame's mesh gives the crop for the next, which is how MediaPipe does it.

Now I'm adding it.

Unity picked up the reload request, but there's no report yet. I'm checking whether it's still importing or in Play mode.

The scripts compiled cleanly. The self-check request looks like it got lost when Unity reloaded twice in a row. I'm changing the hook to keep watching for the request so a reload can't drop it, then rerunning.

Two things in that report need checking before I trust it:

- **Presence score:** the face model's value is a raw score (-21.1 and 0.696), not a 0–1 value, so comparing it to 0.5 is wrong. It needs the same conversion I used for the hand detector.
- **Second pass:** it returned exactly the same result as the first even though it should use a different crop, which is suspicious.

I'll fix the first, add logging for the second, and look at the overlay.

The overlay shows the real problem. On this photo with hands near the face, **BlazePose is wrong**: its points are scattered, and the face crop built from them landed on her cheek, so the mesh is garbage. It also flipped the left and right hand slots. Hands near the face is exactly what signing looks like, and it may be part of why "thank you" did poorly.

So I'm changing two things:
- **Finding the face:** use Unity's dedicated BlazeFace detector instead of pose.
- **Left and right hands:** trust the hand model's own handedness output, which was correct, over pose wrists.

The presence score is now 100%, and the second pass from the mesh agrees closely with the first (0.17% drift). Next I'm checking that the mesh sits on her face.

My last reply was cut off by a safety classifier, so I'm not repeating it. I'm moving on to finishing the face landmark work and logging it in the README.

**Real face landmarks are in and compile in Unity, but I can't tell you yet whether "thank you" improved.** That needs another signing test from you.

Press Play and sign "thank you" again. The panel now has a `Face:` line. It should read `mesh` while you sign, and `estimated from pose` means the model lost your face on that frame.

**What changed**
- **Face mesh:** MediaPipe's face landmark model now supplies the lip, nose and eye points the signs model reads. Pose estimates are only a fallback for frames where the mesh loses the face.
- **Finding the face:** BlazeFace finds the face, and each frame's mesh then sets the crop for the next. I first tried using BlazePose for this, but it was wrong with hands near the face.
- **Left and right hands:** these now come from the hand model's handedness output, because BlazePose's wrists swapped them in that same test.
- **Mirroring:** `M` now also swaps the left and right face points.

**What I checked on one still photo with hands near the face**
- **Face mesh:** presence was 100%, and the second pass from the mesh moved the reference lip point by only 0.17% of the image.
- **Mirroring:** the face mirror check passed.
- **Earlier checks:** the rest of the self-check still passed, including clip splitting.

**What to watch for**
- **False positives:** one non-sign photo clip now scored 61% as `fireman`, so a high score doesn't prove a sign was recognized. The 2% cutoff will let wrong words through, so tell me what you see and I can tune it.
- **Frame rate:** there are now up to two more models per frame, and I haven't measured the live cost. The panel shows the current fps; if it falls well below your earlier number, recognition may suffer.
- **Webcam color:** this is still untested, as before.

Nothing is committed, and letters still aren't started.

**Files changed**

- Added: `Assets/Resources/ASL/face_landmarks.tflite`, `Assets/Resources/ASL/face_detector.onnx`, `Assets/Resources/ASL/face_anchors.csv`
- Modified: `Assets/ASL/BlazeTracker.cs`, `Assets/ASL/HolisticFrameBuilder.cs`, `Assets/ASL/AslDebugView.cs`, `Assets/ASL/AslRecognizer.cs`, `Assets/ASL/Editor/AslSelfCheck.cs`, `Assets/ASL/CREDITS.md`, `README.md`
