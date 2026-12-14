using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Asl.Editor
{
    /// <summary>
    /// Renders every copycat screen to Logs/copycat/*.png without Play mode, to compare against the Figma frames.
    /// Camera screens use a made-up pose; clips show their first frame. Runs from the ASL menu, after a reload
    /// if Temp/copycat_capture exists, or in batch mode through RunBatch.
    /// </summary>
    [InitializeOnLoad]
    static class CopycatCapture
    {
        const string TriggerPath = "Temp/copycat_capture";
        const string OutputFolder = "Logs/copycat";
        const int Scale = 2;

        static CopycatCapture()
        {
            EditorApplication.update += () =>
            {
                if (!File.Exists(TriggerPath) || EditorApplication.isCompiling || EditorApplication.isUpdating
                    || EditorApplication.isPlayingOrWillChangePlaymode)
                    return;
                File.Delete(TriggerPath);
                Run();
            };
        }

        public static void RunBatch()
        {
            try
            {
                Run();
                EditorApplication.Exit(0);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                EditorApplication.Exit(1);
            }
        }

        [MenuItem("ASL/Capture Copycat Screens")]
        public static void Run()
        {
            Directory.CreateDirectory(OutputFolder);
            var width = (int)UiKit.PhoneWidth * Scale;
            var height = (int)UiKit.PhoneHeight * Scale;
            var target = new RenderTexture(width, height, 24);
            var cameraObject = new GameObject("Copycat capture camera") { hideFlags = HideFlags.HideAndDontSave };
            var camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.targetTexture = target;

            var view = new CopycatView(camera);
            try
            {
                foreach (CopycatStep step in Enum.GetValues(typeof(CopycatStep)))
                {
                    view.Apply(step);
                    switch (step)
                    {
                        case CopycatStep.BodyFraming:
                            var framing = CopycatTracking.Update(view.FramingCamera, MakeTracking(rightHandOut: true));
                            view.SetFraming(framing);
                            view.SetTitle(framing.Instruction);
                            break;
                        case CopycatStep.FramingDone:
                            CopycatTracking.Update(view.FramingCamera, MakeTracking(rightHandOut: false));
                            break;
                        case CopycatStep.StarToIris:
                            view.SetStarProgress(0.5f);
                            CopycatTracking.Update(view.SigningCamera, MakeTracking(rightHandOut: false));
                            break;
                        default:
                            if (step >= CopycatStep.Signing)
                                CopycatTracking.Update(view.SigningCamera, MakeTracking(rightHandOut: false));
                            break;
                    }

                    Canvas.ForceUpdateCanvases();
                    camera.Render();
                    Save(target, $"{OutputFolder}/{(int)step:00}_{step}.png");
                }

                Debug.Log($"Copycat screens written to {OutputFolder}");
            }
            finally
            {
                view.Dispose();
                UnityEngine.Object.DestroyImmediate(cameraObject);
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        static void Save(RenderTexture source, string path)
        {
            var previous = RenderTexture.active;
            RenderTexture.active = source;
            var image = new Texture2D(source.width, source.height, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0);
            image.Apply();
            RenderTexture.active = previous;
            File.WriteAllBytes(path, image.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(image);
        }

        // A signer facing the camera, in normalized image coordinates (unmirrored, so their left is on the right).
        static TrackingResult MakeTracking(bool rightHandOut)
        {
            var tracking = new TrackingResult { HasPose = true };
            void Set(int index, float x, float y) => tracking.Pose[index] = new Vector3(x, y, 0f);
            Set(0, 0.5f, 0.3f);
            Set(11, 0.6f, 0.52f);
            Set(12, 0.4f, 0.52f);
            Set(13, 0.66f, 0.74f);
            Set(15, 0.585f, 0.8f);
            Set(23, 0.585f, 0.93f);
            Set(24, 0.415f, 0.93f);
            if (rightHandOut)
            {
                Set(14, 0.3f, 0.6f);
                Set(16, -0.06f, 0.52f);
            }
            else
            {
                Set(14, 0.34f, 0.74f);
                Set(16, 0.415f, 0.8f);
            }

            tracking.Hands.Add(MakeHand(tracking.Pose[15]));
            if (!rightHandOut)
                tracking.Hands.Add(MakeHand(tracking.Pose[16]));
            return tracking;
        }

        static TrackedHand MakeHand(Vector3 wrist)
        {
            var hand = new TrackedHand { Presence = 1f };
            for (var i = 0; i < hand.Landmarks.Length; i++)
                hand.Landmarks[i] = wrist + new Vector3(0.01f * ((i % 5) - 2), -0.012f * (i / 5), 0f);
            return hand;
        }
    }
}
