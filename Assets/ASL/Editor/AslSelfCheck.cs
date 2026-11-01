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
