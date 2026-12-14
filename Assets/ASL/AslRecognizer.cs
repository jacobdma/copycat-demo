using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Asl
{
    public enum AslMode
    {
        Words,
        Letters,
    }

    public enum AslResultKind
    {
        Sign,
        Letter,
    }

    /// <summary>One accepted recognition. Confidence is a model estimate, not a calibrated probability.</summary>
    public readonly struct AslResult
    {
        public readonly AslResultKind Kind;
        public readonly string Label;
        public readonly float Confidence;
        public readonly double Timestamp;

        public AslResult(AslResultKind kind, string label, float confidence, double timestamp)
        {
            Kind = kind;
            Label = label;
            Confidence = confidence;
            Timestamp = timestamp;
        }
    }

    /// <summary>
    /// Webcam to word pipeline. It has no UI dependency, so a later UI only needs to subscribe
    /// to <see cref="ResultRecognized"/>.
    /// </summary>
    public sealed class AslRecognizer : MonoBehaviour
    {
        // Provisional. Non-sign still frames scored about 0.008, and real signs have not been measured.
        public const float AcceptThreshold = 0.02f;

        public event Action<AslResult> ResultRecognized;

        /// <summary>Every finished word clip's top guesses, accepted or not. The copycat game checks these.</summary>
        public event Action<SignScore[]> SignClassified;

        public WebCamTexture Camera { get; private set; }
        public TrackingResult LastTracking { get; private set; }
        public SignScore[] LastScores { get; private set; }
        public bool LastClipAccepted { get; private set; }
        public string Status { get; private set; } = "Starting";
        public bool Mirror { get; private set; }
        public bool IsRecording => m_Segmenter.IsRecording;
        public float TrackingFps { get; private set; }
        public AslMode Mode { get; private set; } = AslMode.Words;
        public string SpelledText => m_Spelling.Text;
        public char? CurrentLetter { get; private set; }
        public string TopLetterGuesses => m_LetterClassifier != null ? m_LetterClassifier.TopGuesses : "";
        public float CurrentLetterConfidence { get; private set; }
        public float LetterProgress => m_Spelling.Progress;
        public bool HandMoving { get; private set; }

        readonly SignSegmenter m_Segmenter = new SignSegmenter();
        readonly OneEuroFilter m_LetterFilter = new OneEuroFilter();
        readonly LetterMotionTracker m_LetterMotion = new LetterMotionTracker();
        readonly SpellingBuffer m_Spelling = new SpellingBuffer();
        BlazeTracker m_Tracker;
        SignClassifier m_Classifier;
        LetterClassifier m_LetterClassifier;
        int m_CameraIndex;
        bool m_RecognitionActive;
        float m_FpsTimer;
        int m_FpsFrames;

        void Start()
        {
            try
            {
                m_Tracker = new BlazeTracker();
                m_Classifier = new SignClassifier();
                m_LetterClassifier = new LetterClassifier();
            }
            catch (Exception exception)
            {
                Status = $"Could not load models: {exception.Message}";
                Debug.LogException(exception);
                enabled = false;
                return;
            }

            // The camera opens when the onboarding flow first needs it (see BeginCamera).
            Status = "Camera starts on the camera screen";
        }

        /// <summary>
        /// Opens the webcam if it isn't open yet. CopycatFlow calls this from the device setup screen on.
        /// </summary>
        public void BeginCamera()
        {
            if (Camera == null && m_Tracker != null)
                StartCamera(0);
        }

        /// <summary>
        /// Turns word and letter recognition, and its keys, on or off. Tracking keeps running while it is
        /// off, so the onboarding camera preview still shows hand and pose points.
        /// </summary>
        public void SetRecognitionActive(bool active)
        {
            if (active == m_RecognitionActive)
                return;

            m_RecognitionActive = active;
            if (!active && m_LetterClassifier != null)
            {
                m_Segmenter.Finish();               // discard a half-signed word when leaving the screen
                ResetLetterTracking();
            }
        }

        void StartCamera(int index)
        {
            if (Camera != null)
            {
                Camera.Stop();
                Destroy(Camera);
                Camera = null;
            }

            var devices = WebCamTexture.devices;
            if (devices.Length == 0)
            {
                Status = "No camera found. Check camera permission for Unity in System Settings > Privacy & Security > Camera, then restart Unity.";
                return;
            }

            m_Tracker.ResetFaceTracking();
            m_CameraIndex = index % devices.Length;
            Camera = new WebCamTexture(devices[m_CameraIndex].name, 1280, 720, 30);
            Camera.Play();
            Status = $"Camera: {devices[m_CameraIndex].name}";
        }

        void Update()
        {
            if (m_RecognitionActive)
                HandleKeys();

            if (Camera == null || !Camera.isPlaying || !Camera.didUpdateThisFrame || Camera.width < 32)
                return;

            var tracking = m_Tracker.Track(Camera, Mode == AslMode.Letters);
            LastTracking = tracking;
            CountFrame();

            if (!m_RecognitionActive)
                return;

            if (Mode == AslMode.Letters)
            {
                UpdateLetters(tracking);
                return;
            }

            var frame = HolisticFrameBuilder.Build(tracking, Mirror);
            var clip = m_Segmenter.Add(frame, tracking.Hands.Count > 0, Time.unscaledTimeAsDouble);
            if (clip != null)
                ClassifyClip(clip);
        }

        void HandleKeys()
        {
            var keyboard = Keyboard.current;
            if (keyboard == null)
                return;

            if (keyboard.mKey.wasPressedThisFrame)
                Mirror = !Mirror;
            if (keyboard.cKey.wasPressedThisFrame)
                StartCamera(m_CameraIndex + 1);
            if (keyboard.lKey.wasPressedThisFrame)
                SetMode(Mode == AslMode.Words ? AslMode.Letters : AslMode.Words);

            if (Mode == AslMode.Letters)
            {
                if (keyboard.spaceKey.wasPressedThisFrame)
                    m_Spelling.Space();
                if (keyboard.backspaceKey.wasPressedThisFrame)
                    m_Spelling.Backspace();
                if (keyboard.rKey.wasPressedThisFrame)
                    m_Spelling.Repeat();
                if (keyboard.xKey.wasPressedThisFrame)
                    m_Spelling.Clear();
            }
            else if (keyboard.spaceKey.wasPressedThisFrame)
            {
                FinishSign();
            }
        }

        /// <summary>Ends the word being signed now and classifies it, instead of waiting for the hands to drop.</summary>
        public void FinishSign()
        {
            if (Mode != AslMode.Words || !m_Segmenter.IsRecording)
                return;

            var clip = m_Segmenter.Finish();
            if (clip != null)
                ClassifyClip(clip);
        }

        /// <summary>Switches between word and letter recognition, discarding any unfinished clip.</summary>
        public void SetMode(AslMode mode)
        {
            if (mode == Mode)
                return;

            Mode = mode;
            m_Segmenter.Finish();
            ResetLetterTracking();
            m_Spelling.Update(null, 0f, false);
        }

        void ResetLetterTracking()
        {
            m_LetterFilter.Reset();
            m_LetterMotion.Reset();
            m_LetterClassifier.Reset();
            CurrentLetter = null;
            CurrentLetterConfidence = 0f;
            HandMoving = false;
        }

        void UpdateLetters(TrackingResult tracking)
        {
            if (tracking.Hands.Count == 0)
            {
                ResetLetterTracking();
                m_Spelling.Update(null, 0f, false);
                return;
            }

            var time = Time.unscaledTimeAsDouble;
            var landmarks = tracking.Hands[0].Landmarks;
            var points = new Vector2[landmarks.Length];
            for (var i = 0; i < landmarks.Length; i++)
            {
                // The model's own app reads a flipped camera image, so this matches it.
                points[i] = new Vector2((1f - landmarks[i].x) * Camera.width, landmarks[i].y * Camera.height);
            }

            var smoothed = m_LetterFilter.Filter(points, time);
            var (shape, confidence) = m_LetterClassifier.Classify(LetterSkeletonRenderer.Render(smoothed));
            m_LetterMotion.Update(smoothed, time, shape);

            // J and Z need movement, so the model's still-frame reading of them means I and D.
            var letter = shape == 'j' ? 'i' : shape == 'z' ? 'd' : shape;
            HandMoving = m_LetterMotion.IsMoving();
            CurrentLetter = letter;
            CurrentLetterConfidence = confidence;

            var motion = m_LetterMotion.Detect();
            if (motion != null)
            {
                m_Spelling.CommitMotion(motion.Value, letter, time);
                m_LetterMotion.Lock(motion.Value);
                ResultRecognized?.Invoke(new AslResult(AslResultKind.Letter, char.ToUpperInvariant(motion.Value).ToString(), confidence, time));
                return;
            }

            if (m_Spelling.Update(letter, confidence, HandMoving, time) != null)
                ResultRecognized?.Invoke(new AslResult(AslResultKind.Letter, char.ToUpperInvariant(letter).ToString(), confidence, time));
        }

        void ClassifyClip(List<float[]> clip)
        {
            LastScores = m_Classifier.Classify(clip, 3);
            var best = LastScores[0];
            LastClipAccepted = best.Score >= AcceptThreshold;
            SignClassified?.Invoke(LastScores);
            if (LastClipAccepted)
                ResultRecognized?.Invoke(new AslResult(AslResultKind.Sign, best.Label, best.Score, Time.unscaledTimeAsDouble));
        }

        void CountFrame()
        {
            m_FpsFrames++;
            m_FpsTimer += Time.unscaledDeltaTime;
            if (m_FpsTimer < 0.5f)
                return;
            TrackingFps = m_FpsFrames / m_FpsTimer;
            m_FpsFrames = 0;
            m_FpsTimer = 0f;
        }

        void OnDestroy()
        {
            if (Camera != null)
            {
                Camera.Stop();
                Destroy(Camera);
            }

            m_Tracker?.Dispose();
            m_Classifier?.Dispose();
            m_LetterClassifier?.Dispose();
        }
    }
}
