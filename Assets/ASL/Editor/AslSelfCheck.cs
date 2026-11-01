using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Asl.Editor
{
    /// <summary>
    /// Checks the pipeline on still images, with no camera or Play mode. Writes a report and
    /// overlay images to Logs/. Runs from the menu, or after a reload if Temp/asl_selfcheck exists.
    /// </summary>
    [InitializeOnLoad]
    public static class AslSelfCheck
    {
        const string TriggerPath = "Temp/asl_selfcheck";
        const string ImageFolder = "Assets/ASL/SelfCheck~";

        const string RefreshPath = "Temp/asl_refresh";

        static AslSelfCheck()
        {
            // Lets a script request a reimport or a check while the Unity window is in the background.
            EditorApplication.update += () =>
            {
                if (File.Exists(RefreshPath))
                {
                    File.Delete(RefreshPath);
                    AssetDatabase.Refresh();
                }
                else if (File.Exists(TriggerPath) && !EditorApplication.isCompiling && !EditorApplication.isUpdating
                         && !EditorApplication.isPlayingOrWillChangePlaymode)
                {
                    File.Delete(TriggerPath);
                    Run();
                }
            };
        }

        [MenuItem("ASL/Run Self Check")]
        public static void Run()
        {
            var report = new StringBuilder();
            try
            {
                using var tracker = new BlazeTracker();
                var poseFrame = CheckImage(tracker, "pose", report);
                var handFrame = CheckImage(tracker, "hands", report);

                using var classifier = new SignClassifier();
                foreach (var (name, frame) in new[] { ("hand", handFrame), ("pose", poseFrame) })
                {
                    var clip = new List<float[]>();
                    for (var i = 0; i < 30; i++)
                        clip.Add(frame);
                    report.AppendLine($"classifier on {name}: " + string.Join(", ", Array.ConvertAll(classifier.Classify(clip, 3), s => $"{s.Label}={s.Score:0.000}")));
                }

                CheckSegmenter(report);
                CheckLetters(report);
                report.AppendLine("RESULT: completed");
            }
            catch (Exception exception)
            {
                report.AppendLine("RESULT: FAILED");
                report.AppendLine(exception.ToString());
            }

            File.WriteAllText("Logs/asl_selfcheck.txt", report.ToString());
            Debug.Log("[ASL] " + report);
        }

        static float[] CheckImage(BlazeTracker tracker, string name, StringBuilder report)
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            texture.LoadImage(File.ReadAllBytes($"{ImageFolder}/{name}.jpg"));
            tracker.ResetFaceTracking();
            var tracking = tracker.Track(texture);

            report.AppendLine($"{name}: {texture.width}x{texture.height} pose={tracking.HasPose} hands={tracking.Hands.Count} detector={tracker.LastHandDetectionScore:0.000} presence={tracker.LastHandPresence:0.000} output2={tracker.LastHandFlag2:0.000}");
            foreach (var hand in tracking.Hands)
                report.AppendLine($"  hand presence={hand.Presence:0.00} handedness={hand.Handedness:0.00} wrist={hand.Landmarks[0]}");
            if (tracking.HasPose)
                report.AppendLine($"  pose nose={tracking.Pose[0]} leftWrist={tracking.Pose[15]} rightWrist={tracking.Pose[16]}");

            report.AppendLine($"  face detector={tracker.LastFaceDetectionScore:0.000}");
            report.AppendLine($"  face={tracking.HasFace} presence={tracker.LastFacePresence:0.000} output2={tracker.LastFaceOutput2:0.000} roi {tracker.LastFaceRoi}");
            if (tracking.HasFace)
            {
                // A second pass crops from the first pass's mesh, as live tracking does.
                var second = tracker.Track(texture);
                var drift = second.HasFace ? Vector2.Distance(second.Face[17], tracking.Face[17]) : float.NaN;
                report.AppendLine($"  face from previous mesh: found={second.HasFace} presence={tracker.LastFacePresence:0.000} lip17 drift={drift:0.0000} roi {tracker.LastFaceRoi}");
                tracking = second;
                CheckMirror(tracking, report);
            }

            var frame = HolisticFrameBuilder.Build(tracking, false);
            var present = 0;
            for (var i = 0; i < HolisticFrameBuilder.PointCount; i++)
            {
                if (!float.IsNaN(frame[i * 3]))
                    present++;
            }

            report.AppendLine($"  frame points present={present}, lip17=({frame[17 * 3]:0.000},{frame[17 * 3 + 1]:0.000})");
            WriteOverlay(texture, frame, $"Logs/asl_selfcheck_{name}.png");
            UnityEngine.Object.DestroyImmediate(texture);
            return frame;
        }

        // Green: left hand slot. Red: right hand slot. Blue: pose. Yellow: approximated face.
        static void WriteOverlay(Texture2D texture, float[] frame, string path)
        {
            for (var i = 0; i < HolisticFrameBuilder.PointCount; i++)
            {
                if (float.IsNaN(frame[i * 3]))
                    continue;
                var colour = i < 468 ? Color.yellow : i < 489 ? Color.green : i < 522 ? Color.blue : Color.red;
                var x = Mathf.RoundToInt(frame[i * 3] * texture.width);
                var y = Mathf.RoundToInt((1f - frame[i * 3 + 1]) * texture.height);
                for (var dx = -3; dx <= 3; dx++)
                {
                    for (var dy = -3; dy <= 3; dy++)
                    {
                        if (x + dx >= 0 && x + dx < texture.width && y + dy >= 0 && y + dy < texture.height)
                            texture.SetPixel(x + dx, y + dy, colour);
                    }
                }
            }

            File.WriteAllBytes(path, texture.EncodeToPNG());
        }

        // Mirroring must swap left and right points as well as flip x.
        static void CheckMirror(TrackingResult tracking, StringBuilder report)
        {
            var normal = HolisticFrameBuilder.Build(tracking, false);
            var mirrored = HolisticFrameBuilder.Build(tracking, true);
            var error = Mathf.Abs(mirrored[61 * 3] - (1f - normal[291 * 3])) + Mathf.Abs(mirrored[61 * 3 + 1] - normal[291 * 3 + 1])
                + Mathf.Abs(mirrored[17 * 3] - (1f - normal[17 * 3]));
            report.AppendLine($"  mirror error={error:0.0000}");
            if (error > 0.0001f)
                throw new InvalidOperationException("Face mirror check failed.");
        }

        // Compares Unity's skeleton drawing and model scores with output from the model's own
        // Python code, then checks the letter logic with scripted movement.
        static void CheckLetters(StringBuilder report)
        {
            using var classifier = new LetterClassifier();
            var lines = File.ReadAllLines($"{ImageFolder}/letter_golden.txt");
            for (var c = 0; c + 2 < lines.Length; c += 3)
            {
                var values = Array.ConvertAll(lines[c].Split(' '), s => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture));
                var points = new Vector2[values.Length / 2];
                for (var i = 0; i < points.Length; i++)
                    points[i] = new Vector2(values[2 * i], values[2 * i + 1]);
                var expectedLogits = Array.ConvertAll(lines[c + 1].Split(' '), s => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture));
                var expectedImage = Convert.FromBase64String(lines[c + 2]);

                var image = LetterSkeletonRenderer.Render(points);
                var pixelError = 0f;
                for (var i = 0; i < image.Length; i++)
                    pixelError += Mathf.Abs(image[i] - expectedImage[i]);
                pixelError /= image.Length;

                var referenceImage = new float[expectedImage.Length];
                for (var i = 0; i < expectedImage.Length; i++)
                    referenceImage[i] = expectedImage[i];
                var sameInputLogits = classifier.RunLogits(referenceImage);
                var modelError = 0f;
                for (var i = 0; i < expectedLogits.Length; i++)
                    modelError = Mathf.Max(modelError, Mathf.Abs(sameInputLogits[i] - expectedLogits[i]));

                var logits = classifier.RunLogits(image);
                var expectedTop = ArgMax(expectedLogits);
                var top = ArgMax(logits);
                var difference = 0f;
                for (var i = 0; i < logits.Length; i++)
                    difference = Mathf.Max(difference, Mathf.Abs(logits[i] - expectedLogits[i]));

                report.AppendLine($"letter case {c / 3}: python={(char)('a' + expectedTop)} unity={(char)('a' + top)} pixel error={pixelError:0.00}/255 model-only logit error={modelError:0.0000} full logit error={difference:0.00}");
                if (modelError > 0.01f)
                    throw new InvalidOperationException("Letter model differs from Python on identical input.");
                if (top != expectedTop)
                    throw new InvalidOperationException("Letter rendering changes the model's answer.");
            }

            var spelling = new SpellingBuffer();
            for (var i = 0; i < SpellingBuffer.CommitFrames - 1; i++)
                spelling.Update('a', 0.9f, false);
            var early = spelling.Text.Length;
            spelling.Update('a', 0.9f, false);
            var committed = spelling.Text;
            for (var i = 0; i < 30; i++)
                spelling.Update('a', 0.9f, false);
            var noRepeat = spelling.Text;
            for (var i = 0; i < 30; i++)
                spelling.Update('b', 0.2f, false);
            var lowConfidence = spelling.Text;
            report.AppendLine($"spelling: early={early} committed={committed} held={noRepeat} lowConfidence={lowConfidence}");
            if (early != 0 || committed != "A" || noRepeat != "A" || lowConfidence != "A")
                throw new InvalidOperationException("Spelling check failed.");

            var still = RunMotion(2f, 'i', _ => Vector2.zero);
            var jump = RunMotion(2f, 'b', t => new Vector2(0f, t * 90f));
            var j = RunMotion(1.2f, 'i', t => t < 0.6f ? new Vector2(0f, t / 0.6f * 60f) : new Vector2(-(t - 0.6f) / 0.4f * 40f, 60f + (t - 0.6f) / 0.4f * 25f));
            var slowZ = RunMotion(1.4f, 'd', t =>
            {
                if (t < 0.33f)
                    return new Vector2(t / 0.33f * 90f, 0f);
                if (t < 0.66f)
                    return new Vector2(90f - (t - 0.33f) / 0.33f * 90f, (t - 0.33f) / 0.33f * 80f);
                return new Vector2((t - 0.66f) / 0.34f * 90f, 80f);
            });

            // Changing letters moves the hand too, but the shape only matches for the last part.
            var changeJ = RunMotion(1.2f, 'a', t => t < 0.6f ? new Vector2(0f, t / 0.6f * 60f) : new Vector2(-(t - 0.6f) / 0.4f * 40f, 60f + (t - 0.6f) / 0.4f * 25f), 'i', 0.5f);

            // A held hand whose detected size jitters must not look like it moved.
            var jitter = new LetterMotionTracker();
            for (var frame = 0; frame <= 45; frame++)
            {
                var points = new Vector2[BlazeTracker.HandLandmarkCount];
                for (var i = 0; i < points.Length; i++)
                    points[i] = new Vector2(600f + i * 5f, 500f - (i % 5) * 25f);
                points[2] += new Vector2(frame % 7 * 3f, frame % 5 * 4f);
                jitter.Update(points, frame / 30.0, 'i');
            }

            var settled = new SpellingBuffer();
            for (var i = 0; i < SpellingBuffer.CommitFrames; i++)
                settled.Update('i', 0.9f, false, 1.0);
            settled.CommitMotion('j', 'i', 4.0);

            var drifting = SpellSequence('t', 'a', 't', 'a', 'a', 't');
            var upgraded = SpellSequence('a', 't');
            var different = SpellSequence('a', 'b', 'a');
            var flicker = SpellSequence('e', 's', 'e');
            var separated = SpellSequence('t', '-', 'a');
            report.AppendLine($"held letters: drifting={drifting} a then t={upgraded} different={different} e s e={flicker} hand dropped={separated}");
            if (drifting != "T" || upgraded != "T" || different != "ABA" || flicker != "ESE" || separated != "TA")
                throw new InvalidOperationException("Held letter check failed.");

            // Readings reported from live signing.
            var tFromM = LetterClassifier.ResolveLetter(Scores(('a', 0.80f), ('m', 0.12f), ('s', 0.08f)));
            var tFromT = LetterClassifier.ResolveLetter(Scores(('a', 0.70f), ('t', 0.23f), ('s', 0.07f)));
            var realA = LetterClassifier.ResolveLetter(Scores(('a', 0.98f), ('m', 0.01f), ('s', 0.01f)));
            var aWithS = LetterClassifier.ResolveLetter(Scores(('a', 0.85f), ('s', 0.15f)));
            var realM = LetterClassifier.ResolveLetter(Scores(('m', 0.80f), ('a', 0.15f), ('t', 0.05f)));
            report.AppendLine($"t rule: a+m={tFromM.letter} {tFromM.confidence:0.00} a+t={tFromT.letter} {tFromT.confidence:0.00} a={realA.letter} a+s={aWithS.letter} m={realM.letter}");
            if (tFromM.letter != 't' || tFromT.letter != 't' || realA.letter != 'a' || aWithS.letter != 'a' || realM.letter != 'm' || tFromM.confidence < SpellingBuffer.CommitConfidence)
                throw new InvalidOperationException("T rule check failed.");

            var wiggle = RunMotion(1.2f, 'i', t => new Vector2(-t * 12f, t * 20f));

            // Moving out of a committed J stays locked until the hand has left the shape.
            Func<float, Vector2> jPath = t => t < 0.6f ? new Vector2(0f, t / 0.6f * 60f) : new Vector2(-(t - 0.6f) / 0.4f * 40f, 60f + (t - 0.6f) / 0.4f * 25f);
            var locked = new LetterMotionTracker();
            locked.Lock('j');
            FeedMotion(locked, 0.0, 36, 'i', jPath);
            var whileLocked = locked.Detect();
            FeedMotion(locked, 2.0, 6, 'a', _ => Vector2.zero);
            FeedMotion(locked, 3.0, 36, 'i', jPath);
            var afterLeaving = locked.Detect();

            // A letter whose confidence climbs after the hold completes must still commit.
            var climbing = new SpellingBuffer();
            for (var i = 0; i < SpellingBuffer.CommitFrames + 5; i++)
                climbing.Update('m', 0.5f, false);
            var whileLow = climbing.Text;
            climbing.Update('m', 0.8f, false);

            var motionSpelling = new SpellingBuffer();
            for (var i = 0; i < SpellingBuffer.CommitFrames; i++)
                motionSpelling.Update('i', 0.9f, false, 1.0);
            var beforeMotion = motionSpelling.Text;
            motionSpelling.CommitMotion('j', 'i', 2.0);
            var afterMotion = motionSpelling.Text;
            for (var i = 0; i < 30; i++)
                motionSpelling.Update('i', 0.9f, false, 2.5);
            var afterHold = motionSpelling.Text;

            report.AppendLine($"motion: still={Show(still.Detect())} other shape moved={Show(jump.Detect())} held jitter={Show(jitter.Detect())} jitter moving={jitter.IsMoving()} settled={settled.Text} letter change={Show(changeJ.Detect())} j={Show(j.Detect())} slow z={Show(slowZ.Detect())} still moving={still.IsMoving()}");
            report.AppendLine($"motion spelling: {beforeMotion} -> {afterMotion} -> {afterHold}");
            report.AppendLine($"j limits: wiggle={Show(wiggle.Detect())} while locked={Show(whileLocked)} after leaving={Show(afterLeaving)} climbing={whileLow.Length}->{climbing.Text}");
            if (wiggle.Detect() != null || whileLocked != null || afterLeaving != 'j' || whileLow.Length != 0 || climbing.Text != "M")
                throw new InvalidOperationException("J limit or climbing confidence check failed.");
            if (jitter.Detect() != null || settled.Text != "IJ" || still.Detect() != null || jump.Detect() != null || changeJ.Detect() != null || j.Detect() != 'j' || slowZ.Detect() != 'z' || still.IsMoving())
                throw new InvalidOperationException("Motion check failed.");
            if (beforeMotion != "I" || afterMotion != "J" || afterHold != "J")
                throw new InvalidOperationException("Motion spelling check failed.");
        }

        static string Show(char? letter) => letter == null ? "none" : letter.Value.ToString();

        static int ArgMax(float[] values)
        {
            var best = 0;
            for (var i = 1; i < values.Length; i++)
            {
                if (values[i] > values[best])
                    best = i;
            }

            return best;
        }

        // Plays a hand moving along a path at 30 fps. The path is in pixels for a 100 px hand.
        static LetterMotionTracker RunMotion(float seconds, char label, Func<float, Vector2> path, char laterLabel = '\0', float laterFrom = 1f)
        {
            var tracker = new LetterMotionTracker();
            var frames = Mathf.RoundToInt(seconds * 30f);
            for (var frame = 0; frame <= frames; frame++)
            {
                var progress = frame / (float)frames;
                var offset = path(progress);
                var points = new Vector2[BlazeTracker.HandLandmarkCount];
                for (var i = 0; i < points.Length; i++)
                    points[i] = new Vector2(300f + i * 5f, 300f - (i % 5) * 25f) + offset;
                tracker.Update(points, frame / 30.0, progress >= laterFrom ? laterLabel : label);
            }

            return tracker;
        }

        // Holds each letter long enough to commit. A dash means the hand left the frame.
        static string SpellSequence(params char[] letters)
        {
            var spelling = new SpellingBuffer();
            foreach (var letter in letters)
            {
                for (var i = 0; i < SpellingBuffer.CommitFrames + 2; i++)
                {
                    if (letter == '-')
                        spelling.Update(null, 0f, false);
                    else
                        spelling.Update(letter, 0.9f, false);
                }
            }

            return spelling.Text;
        }

        static float[] Scores(params (char letter, float score)[] entries)
        {
            var scores = new float[LetterClassifier.ClassCount];
            foreach (var (letter, score) in entries)
                scores[letter - 'a'] = score;
            return scores;
        }

        static void FeedMotion(LetterMotionTracker tracker, double start, int frames, char label, Func<float, Vector2> path)
        {
            for (var frame = 0; frame <= frames; frame++)
            {
                var offset = path(frame / (float)frames);
                var points = new Vector2[BlazeTracker.HandLandmarkCount];
                for (var i = 0; i < points.Length; i++)
                    points[i] = new Vector2(300f + i * 5f, 300f - (i % 5) * 25f) + offset;
                tracker.Update(points, start + frame / 30.0, label);
            }
        }

        static void CheckSegmenter(StringBuilder report)
        {
            var segmenter = new SignSegmenter();
            var frame = new float[HolisticFrameBuilder.ValueCount];
            List<float[]> clip = null;
            var time = 0.0;
            for (var i = 0; i < 30; i++, time += 1.0 / 30.0)
                clip = segmenter.Add(frame, true, time) ?? clip;
            for (var i = 0; i < 20 && clip == null; i++, time += 1.0 / 30.0)
                clip = segmenter.Add(frame, false, time);

            var trimmed = clip != null && clip.Count == 30;
            var tooShort = new SignSegmenter();
            tooShort.Add(frame, true, 0.0);
            var rejected = tooShort.Finish() == null;
            report.AppendLine($"segmenter: trimmed clip={trimmed} rejected short clip={rejected}");
            if (!trimmed || !rejected)
                throw new InvalidOperationException("Segmenter check failed.");
        }
    }
}
