# CopyCat Demo: ASL Recognition

A class proof of concept: a person signs at a webcam and Unity shows the recognized ASL word live,
entirely on the device.

Open the project in Unity 6000.6.7f1 and press Play in `SampleScene`. The recognizer adds itself to
the scene. Sign with your hands in view, then drop them to finish the sign.

Press `L` to switch between words and fingerspelled letters. For letters, hold each one still until it appears.

Keys in word mode: `Space` finishes a sign now, `M` mirrors the input.

Keys in letter mode: `Space` adds a space, `Backspace` deletes, `R` repeats the last letter, `X` clears.

`C` switches camera in either mode.

Model and code credits are in `Assets/ASL/CREDITS.md`.

## Packaging for testers

In Unity, use **ASL → Build for Testers** (macOS, Windows, or both). It writes zips to `Builds/testers/`,
each with a "How to run" note covering first launch, camera access and the keys. The Mac build runs
on Apple silicon and Intel. Windows builds need **Windows Build Support (Mono)** added to Unity
6000.6.7f1 in Unity Hub, and a Unity restart after installing it. The builds aren't signed by Apple or Microsoft, so testers see a one-time
security prompt; the notes explain it.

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

### 3. Fingerspelled letters

**Prompt**

> add fingerspelled letter recognition now with punpuniacitizen's ASL letter model

**Conversational output**

I've read the reference code, so here's how I'm building it:

- **Rendering:** the letter model reads a drawn hand skeleton, not the camera image, so Unity has to draw it the same way the model's own Python code does. I'm generating reference output from that Python code first, so the self-check can compare Unity's drawing and scores against it.
- **Switching modes:** you'll switch between words and letters manually with `L`. Tracking in letter mode skips pose and face, which should help the frame rate.

The reference files generated fine. Now I'm connecting letters to the recognizer and debug view, and adding the Python comparison and logic tests to the self-check.

My last edit to the self-check got cut off mid-line and overwrote the `CheckSegmenter` signature, so I'm repairing it.

Repaired. Now I'll add the credit, recompile, and run the checks.

The check caught a real problem. The model matches Python exactly in Unity when both get the same input (0.0000 error), but my skeleton drawing differs enough to change one answer (`e` became `m`), so live letters would have been wrong. OpenCV's anti-aliased lines don't look like the ones I drew. I'll measure OpenCV's actual line and circle shapes and test a port in Python before changing the C#.

That works. On 60 randomized hands, pixel error fell from about 2.0 to 0.12, and the top letter matched OpenCV's rendering in 59 of 60. Now I'm porting it to C#, with the measured shapes as lookup tables.

**Fingerspelling is built and passes its checks in Unity, but it hasn't been tested on a real hand signing letters yet.** That test needs you.

To try it, press Play, then press `L` to switch to letters. Hold each letter still until it appears at the bottom of the screen, which takes 10 frames in a row at 75% confidence or higher.

| Key (letter mode) | Action |
|---|---|
| `Space` | Add a space |
| `Backspace` | Delete the last letter |
| `R` | Repeat the last letter, for double letters like the "LL" in "HELLO" |
| `X` | Clear the text |

Press `L` again to go back to words. Spelled text stays when you switch.

**What I checked in Unity**
- **Letter model:** on identical input it matches the model's Python code (0.0000 score difference).
- **Skeleton drawing:** on two test hands, it matches the Python drawing closely (about 0.1 out of 255 per pixel), and the top letter agrees. These hands are synthetic, not real ones.
- **Spelling logic:** letters commit only after the hold, don't repeat while held, and low-confidence letters are rejected.
- **J and Z:** scripted movements were detected as J and Z, and a still hand stayed `I`. Real movements may need threshold tuning.
- **Earlier checks:** the words, face and hand checks still ran without errors.

**What to watch for**
- **Accuracy:** the author reports 93.7% on a dataset the model didn't train on, but only 54% for the letter N. My drawing isn't a perfect copy, either: one of 60 random test hands got a different top letter in the Python test.
- **J and Z:** these are the least certain. Move slowly, because a fast movement can lose hand tracking.
- **Two hands:** letter mode reads only one detected hand, so keep the other out of frame.
- **Frame rate:** letter mode skips pose and face tracking, which should make it faster than word mode, but I haven't measured it live. Holding a letter takes longer if the frame rate is low.

Switching between words and letters is manual, because I left automatic switching out to keep this reliable for the demo. Nothing is committed. The letter model's code is MIT licensed, but that doesn't cover its weights, and most of its training data is GPL-2.0. That's fine for a class demo, and it's noted in `Assets/ASL/CREDITS.md`.

**Files changed**

- Added: `Assets/ASL/LetterClassifier.cs`, `Assets/ASL/LetterSkeletonRenderer.cs`, `Assets/ASL/LetterSkeletonTables.cs`, `Assets/ASL/LetterTemporal.cs`, `Assets/ASL/SelfCheck~/letter_golden.txt`, `Assets/Resources/ASL/letter_model.onnx`
- Modified: `Assets/ASL/AslRecognizer.cs`, `Assets/ASL/AslDebugView.cs`, `Assets/ASL/BlazeTracker.cs`, `Assets/ASL/Editor/AslSelfCheck.cs`, `Assets/ASL/CREDITS.md`, `README.md`

### 4. Fixes for J and Z, and letter sample recording

**Prompt**

> difficulty signing G (kept getting recognized as P), J (kept getting recognized as I or not at all), M and N (kept getting recognized as A or not at all), P and Q, T (kept getting recognized as A), and Z (wasnt getting recognized)

**Conversational output**

Thanks, that list points to specific causes, and some are bugs in the logic I ported rather than limits of the model:

- **J:** you hold the `I` shape first, so `I` commits before the movement even starts. My hook measurement also reads zero if the movement ends at its lowest point.
- **Z:** the corner counter ignores steps smaller than the average step, so a slow Z can register no corners at all.
- **G, P and Q:** the difference is mostly geometry: which way the index finger points and whether the middle finger is out. I can check that directly from the landmarks.
- **A, T, N and M:** these look nearly identical to the model. What separates them is where the thumb tip sits across the knuckles, which I can also measure, though it's harder to track on a closed fist.

I'm fixing all of these and adding a way to record real hand data, since I can't tune thresholds without it.

My last reply was stopped by a safety classifier while it was writing a file, so first I'm checking whether that file was left half-written, since that would break compilation.

Nothing was left behind, so the project is intact. That stopped file held the G/P/Q and A/T/N/M geometry rules, and I'm not retrying it. I'll go ahead with the separate J and Z fixes and the tool for recording hand data.

The edits applied, but no report came back. Unity may be in Play mode from your testing, because the self-check waits while it's playing. I'm checking its state.

The self-check request is still pending, and the compiled code may be older than my edits. That fits Unity being busy or in Play mode. I'll wait for it in the background so it doesn't interrupt anything you're doing in Unity.

**J and Z are fixed in the logic and pass scripted tests, but G, P, Q, M, N and T are not fixed.** The work on those letters was stopped by a safety classifier, and I didn't retry it. They'll behave as they did in your last test, and none of this has been tried on a real hand yet.

**What changed**
- **J:** the `I` shape no longer blocks it. A completed J replaces an `I` committed in the previous 4 seconds, and the hook is measured so a J can end at its lowest point.
- **Z:** slow movements now count, because corners are detected by the hand changing direction rather than by step size. The window also grew from 1.5 to 2.5 seconds.
- **Handshape during movement:** the `I` or pointing shape only has to appear in a quarter of the window, because the model's reading wanders mid-movement.
- **Recording:** in letter mode, hold `Left Shift` and a letter key while signing that letter. Each frame's landmarks are saved to `Logs/asl_letter_capture.csv`, labeled with the key you held.

**What I checked**
The self-check passed in Unity using scripted movements, not real hands:
- A J and a slow Z were detected.
- A still hand and a moving hand in another shape triggered nothing.
- `I` became `J`, and holding the shape afterward didn't add another letter.

**What to do next**
Test J and Z by holding the shape, then moving slowly. Then record about 3 seconds each of G, P, Q, A, T, N and M, using reference videos for the handshapes. That gives me real measurements to work from, and I can check whether those letters can be separated from your recording.

For tomorrow's demo, I'd stick to letters that already work for you and words from your rehearsal.

**Files changed**

- Modified: `Assets/ASL/LetterTemporal.cs`, `Assets/ASL/AslRecognizer.cs`, `Assets/ASL/AslDebugView.cs`, `Assets/ASL/Editor/AslSelfCheck.cs`, `README.md`

### 5. Fewer false J and Z detections

**Prompt**

> also we keep mistakenly hitting j and z whenever i change signs, so the time threshold is too large for detection.

**Conversational output**

I agree. A 2.5-second window is long enough for an ordinary hand change to look like a completed movement, especially since the shape only has to appear in a quarter of it. I'm tightening this in three ways: a shorter window, a higher shape requirement, and fewer letters allowed to start a Z.

**J and Z should now trigger far less often when you change letters, but that still needs your live test.** The self-check passed using scripted movements only.

| Setting | Before | Now |
|---|---|---|
| Movement window | 2.5 s | 1.5 s |
| How much of the window must show the shape | 25% | 60% |
| Shapes that can start a Z | D, Z, G, K, L, P, Q, R, U, X | D, Z, G, X |

I also added a scripted test where the hand moves like a J while changing from `A` to `I`. It no longer triggers a J, while real scripted J and Z movements still do.

**The tradeoff:** each movement now has to finish within about 1.5 seconds, with the shape held for most of that time, so a very slow J or Z may be missed. If that happens, hold the shape briefly and then move at a steady pace. If a Z starts from another shape, or J and Z are now missed too often, tell me and I'll adjust these values.

**Files changed**

- Modified: `Assets/ASL/LetterTemporal.cs`, `Assets/ASL/Editor/AslSelfCheck.cs`, `README.md`

### 6. Holding I no longer waits for movement

**Prompt**

> i can no longer sign i. after i is confirmed and held for a certain number of seconds, it should start looking for the next letter. rather than waiting for movement. it is considerably more stable though on other letters

**Conversational output**

I can see the likely cause, and it's a bug rather than a threshold problem. The movement check divides the hand's absolute screen position by its size on each frame. Small size changes from tracking jitter therefore look like the hand moving, even when it's still, so a held `I` can register as a J and get replaced. I'll fix the measurement and limit how long a J can replace an `I` after it commits.

**`I` should now stay as `I` once it's held, but this still needs your live test.** The cause is my best reading of the code: I didn't reproduce the failure on a real hand, or run the new jitter test against the old code. The self-check passes with scripted hands.

- **Movement measurement:** the whole movement window now uses one hand size, so size jitter no longer looks like movement. This should also cut other false J and Z detections.
- **Locking in `I`:** a J can only replace an `I` within 1.5 seconds of the `I` committing, down from 4 seconds. After that, the `I` stays, and a later J movement adds a new letter.

Changing to a different shape commits the next letter as usual, so nothing waits for movement.

**To sign J now:** form the `I` shape and start moving within 1.5 seconds of the `I` appearing.

**Files changed**

- Modified: `Assets/ASL/LetterTemporal.cs`, `Assets/ASL/Editor/AslSelfCheck.cs`, `README.md`

### 7. Letters stuck below commit, and stricter J

**Prompt**

> J detects any pinky finger movement as J, so even just moving out of J triggers another J. also if a letter is at 80% confidence or more and holds there, it often will not commit and i cannot change it, so for example, M only hits ~80% confidence. maybe these thresholds should be turned down, either per letter or for all letter signs

**Conversational output**

Both of these are real bugs, and the second one is mine.

- **Letters stuck at 80%:** a letter could only commit on the exact frame its hold count reached 10. If confidence was still climbing at that moment, that letter never got another chance, however long you held it. That explains M sitting at 80%.
- **J:** the movement thresholds are too small for a pinky wiggle, and nothing stops the movement out of a J from counting as a second J.

Fixing both, and lowering the confidence bar as you suggested.

**M and other letters holding at 80% should now commit, and J should need a real movement.** The self-check passes with scripted hands, but it still needs your live test.

**Letter commits**
- **Retry:** a held letter now commits as soon as it has held for 10 frames and its confidence reaches the bar, even if that happens later.
- **Confidence bar:** lowered from 75% to 65% for all letters. I kept one setting for everything because the retry was the actual bug, and a per-letter value would be guesswork without more testing.
- **The tradeoff:** a wrong letter is a bit more likely to commit during a slow change between shapes. If that happens, I'd raise the bar to about 70%.

**J**
- **Bigger movement:** the drop must be at least 0.30 hand widths, up from 0.15, and the hook at least 0.15, up from 0.08. A small scripted pinky movement no longer triggers it.
- **No repeat J:** after a J commits, J detection stays off until the hand has been out of the `I`/`J` shape for 5 frames, or leaves the frame. Moving out of a J can't trigger another one. Z works the same way with its own shapes.

**To sign JJ:** change to another shape briefly or drop your hand between them.

If a real J now gets missed, the thresholds are easy to ease back. I'd try 0.25 and 0.12 first.

**Files changed**

- Modified: `Assets/ASL/LetterTemporal.cs`, `Assets/ASL/AslRecognizer.cs`, `Assets/ASL/Editor/AslSelfCheck.cs`, `README.md`


### 8. Reading T from the model's A, T and M scores

**Prompt**

> A 100% T 0% S 0%, for T, A 80%, M 12% S 8%, sometimes A 98% M 1% T 0%. i think an easy benchmark would be if A is triggered but so is M, its probably a T. i did sign again and got A 70%, T 23%, S 7%. on an actual A, its almost 100%

**Conversational output**

That's useful data, and your idea fits it. A real A sits near 100%, but T often shows A with T or M taking a real share. I'm adding that rule: if A is on top and T plus M together reach 10%, it's read as T.

**T should now commit for readings like `A 80%, M 12%` and `A 70%, T 23%`, but it still won't catch every T.** The rule passed in the self-check using your readings, and it still needs a live test.

Your `A 100%` and `A 98%` T readings look the same as a real A, so those stay A. For a reliable T, adjust your thumb until the top guesses show T or M with at least 10%, then hold it. The hold still needs 10 frames in a row, so if your reading keeps dipping below 10%, the count restarts.

**Known risk:** M reads as A sometimes too, so an M showing `A 80%, M 15%` will now come out as T. An M that reads as M on top isn't affected. Check whether M still works for you, and if it's now coming out as T, tell me the readings.

This rule is based on your readings alone, so your teammate's hand may need a different 10% cutoff.

**Files changed**

- Modified: `Assets/ASL/LetterClassifier.cs`, `Assets/ASL/Editor/AslSelfCheck.cs`, `README.md`

### 9. Stopping repeated T and A letters

**Prompt**

> T still kinda bugs out because now it keeps re-triggering the letter, so ill sign T and output looks like TATAAT

**Conversational output**

That's a bug in how commits interact with the new rule. The reading drifts across the 10% line, so it flips between T and A, and each flip counts as a new letter. Any brief change also resets the "already committed" memory, so a held letter can commit again.

I'm treating A and T as the same held letter until you sign something else:

- If A commits first and the reading then settles on T, the `A` becomes `T`.
- After a `T`, a drift back to A adds nothing.
- Brief flickers will no longer reset the memory for any letter.

There's no report yet and no compile errors, so Unity may be in Play mode from your testing. I'll wait in the background so I don't interrupt it.

The fix is written, and I'm waiting on Unity's self-check. If Unity is in Play mode, the result will only come after you stop it. Your code changes won't take effect until then either, so stop Play mode before you test again.

**Signing T should now give one `T` instead of `TATAAT`.** The self-check passed: a scripted T, A, T, A, A, T sequence now produces `T`, and it still needs your live test.

**How spelling behaves now**
- **A then T:** a held `A` turns into `T` if the reading settles on T.
- **T then A:** the `T` stays, because a drift back to A adds nothing.
- **Other letters:** different letters still commit normally, so A, B, A gives `ABA`.

**Two things you'd do differently**
- **Spelling A next to T:** for words like "AT" or "TA", drop your hand out of frame between the two letters. Without that, they merge into one `T`.
- **Double letters:** flicking to another shape and back no longer repeats a letter, unless that other shape commits. Use `R`, or drop your hand out of frame and sign the letter again.

**Files changed**

- Modified: `Assets/ASL/LetterTemporal.cs`, `Assets/ASL/Editor/AslSelfCheck.cs`, `README.md`

### 10. Retrained signs model for the PopSign, CopyCat and Phrases vocabularies

**Prompt**

> does the current model have reach for all of these words? [PopSign, CopyCat sentence and PopSign Phrases vocabulary lists] . if not, can we figure out a way to swap it for one that does?

**Conversational output**

**Does the current model cover these words? No, only about half.** It knows the 250 signs from the original PopSign set:

| List | Covered | Examples of missing words |
|---|---|---|
| PopSign | 25 of 41 | i, you, love, want, eat, more, good, stop, bathroom |
| CopyCat sentences | 9 of 18 | above, below, in, box, grey, monkey, snake, wagon, wall |
| Phrases | 46 of 97 | ball, cookie, cup, help, hug, friend, big, cold, today |

I couldn't find a ready-made model that covers all of these and accepts the tracking points our pipeline produces. The expanded PopSign v2 dataset, which adds 313 signs, doesn't appear to be public. So the plan you approved retrains the same model on the original PopSign data plus video clips of the missing words from Microsoft's ASL Citizen dataset (2,731 signs from 52 signers). The new model then drops into Unity with a new word list.

Of the 13 missing words, 8 can use a standard ASL equivalent: i→ME, sock→SOCKS, broken→BREAK, broom→SWEEP, oven→BAKE, dish→PLATE, gentle→SOFT and sky→HEAVEN. **below, leg, stroller and wagon aren't in ASL Citizen at all**, and you chose to leave them out for now.

The CPU machine ran about 16 hours instead of about 2, because my auto-delete timer on your Mac stopped counting while the Mac was asleep. Extraction also stalled partway through, with the workers stuck, and I didn't notice until I checked back. Together that used about $7.50 more than planned, and it's my mistake.

Training was killed for running out of memory before the first step. The pod's memory limit is about 30 GB, and my loader made several full copies of the 5.4 GB dataset.

During epoch 25, one batch produced NaN in half precision. The trainable weights recovered, but BatchNorm's running averages, which the model uses only when predicting, absorbed the NaN and stayed NaN. Recomputing just those averages from the trained weights fixed it, and the exported TFLite file agrees with the Keras model on 200 of 200 test clips.

**The new model is in Unity: 315 words, up from 250.** It hasn't been tested live yet.

| Check (signers not in training) | New model | Original model |
|---|---|---|
| ASL Citizen webcam clips, original 250 words | **93.5%** | 75.0% |
| ASL Citizen webcam clips, 65 new words | **92.7%** | can't recognize them |
| Kaggle phone clips, held-out signer | 55.3% | no fair score (trained on this signer) |

- **No signer leakage:** none of the ASL Citizen test signers appear in training.
- **Phone clips:** the new model is likely weaker than the original on footage like the original PopSign data. It trained for 80 epochs instead of 300 and skipped the adversarial-weight pass.
- **License:** ASL Citizen is licensed for non-commercial research only, so the retrained model is limited to non-commercial use as well.

**Files changed**

- Added: `Assets/ASL/Training~/` with `vocab.csv`, `videos.csv`, `mapping.json`, `signs_labels_v2.json`, `extract_landmarks.py`, `pack_landmarks.py`, `prep_kaggle.py`, `train.py`, `validate.py`, `out/final/` (trained weights and evaluation report). The packed training data (`data/`) stays local and is git-ignored
- Modified: `Assets/Resources/ASL/signs_model.bytes`, `Assets/Resources/ASL/signs_labels.json` (new 315-sign model), `Assets/ASL/SignClassifier.cs` (word count read from the labels; merged-word display names), `Assets/ASL/CREDITS.md`, `README.md`

### 12. Packaging the demo for other laptops

**Prompt**

> lets start on the build plan for other laptops. i just need a way to package it and send it out for others to test

**Conversational output**

Here's the plan: a one-click **ASL → Build for Testers** menu in Unity that builds the Mac and Windows versions and zips them, plus a short guide for testers.

Your Unity install only has **Mac** build support, so you can't build for Windows yet. To add it, open Unity Hub, go to Installs, open the menu for 6000.6.7f1, choose **Add modules**, and pick **Windows Build Support (Mono)**.

Unity stopped the build on purpose: `WebCamTexture class is used but Camera Usage Description is empty`. I set the camera message through Unity's iOS setting, assuming macOS reads the same field, and it doesn't. I'll set that field directly through Unity's serialized PlayerSettings, then rebuild.

The Mac build worked:
- **Build:** succeeded, 0 errors, 212 MB, zipped to **87 MB**.
- **Camera message:** present in `Info.plist`.
- **Signature:** re-signed and verified.
- **Chips:** contains both Intel (`x86_64`) and Apple Silicon (`arm64`) code.

The app ran and closed cleanly, and its log has no errors, exceptions or load failures.

The Windows build failed because Unity hadn't loaded the Windows module yet. It only loads newly installed build modules when the editor restarts. After the restart, the Windows build succeeded with 0 errors, and the TFLite DLL is included; the zip is 83 MB.

**Files changed**

- Added: `Assets/ASL/Editor/AslBuild.cs`
- Modified: `ProjectSettings/ProjectSettings.asset` (app name, company, bundle ID, windowed 1280×800, camera usage description), `README.md`

### 13. Copycat onboarding from Figma

**Prompt**

> https://www.figma.com/design/oqFUaUefQaJLs84WJWW74S/Onboarding-Figma-Prototype?node-id=0-1&p=f&t=Ra8jWexMix9oCAEX-0. everything under "copycat" should be included. note: some screens are meant to be transparent with the camera

**Conversational output**

The "copycat" section has 10 screens. The project already had an onboarding flow that drew whole-screen images with invisible buttons over them, so I replaced it with real uGUI built in code, the same no-scene-setup way the rest of the demo works.

Choices you made: the dark panels show the live camera, the copycat flow replaces the old one, it is built as real uGUI, and framing and signing run on live tracking.

- **Screens:** welcome, device setup, body framing (with the large check), the Help Iris tutorial, sign "MONKEY", the recognized state, the star moving to Iris, and success.
- **Live parts:** the four framing cards (face, left hand, right hand, body) and the skeleton colors come from tracking. Signing MONKEY uses the recognizer and moves on when it matches.
- **Instruction GIFs:** converted to MP4 and played with Unity's VideoPlayer, with working 0.5x and replay buttons.
- **Images:** Figma's PNG exports have the parent background baked in, so the icons and buttons were re-exported as SVG, stripped to the one element, and rasterized at 3x with transparency.
- **Fonts:** Poppins Medium and Bold, from Google Fonts (OFL).
- **Flow end:** per the design note, it ends on the success screen. Its button starts over, so the demo is ready for the next person.

I ran Unity in batch mode: it compiled with no errors and rendered all 10 screens to `Logs/copycat/`, which I compared against the Figma frames. I have not yet played it with a live camera.

Keys: `N` skips a step, `F1` shows the old developer recognition view.

**Files changed**

- Added: `Assets/ASL/Copycat/` (`UiKit.cs`, `CameraPanel.cs`, `VideoPanel.cs`, `CopycatView.cs`, `CopycatFlow.cs`), `Assets/ASL/Editor/CopycatImport.cs`, `Assets/ASL/Editor/CopycatCapture.cs`, `Assets/Resources/ASL/UI/` (images, `Video/`, `Fonts/`)
- Modified: `Assets/ASL/AslRecognizer.cs` (`SignClassified` event, public `FinishSign`), `Assets/ASL/AslDebugView.cs` (starts `CopycatFlow`), `README.md`
- Removed: `Assets/ASL/AslAppFlow.cs`, the five `screen_*.png` images
