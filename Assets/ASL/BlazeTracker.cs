using System;
using System.Collections.Generic;
using Unity.InferenceEngine;
using Unity.Mathematics;
using UnityEngine;

namespace Asl
{
    /// <summary>One detected hand. Coordinates are normalized image space: x right, y down, 0 to 1.</summary>
    public sealed class TrackedHand
    {
        public readonly Vector3[] Landmarks = new Vector3[BlazeTracker.HandLandmarkCount];
        public float Presence;
        public float Handedness;
    }

    /// <summary>Tracking output for one camera frame.</summary>
    public sealed class TrackingResult
    {
        public bool HasPose;
        public readonly Vector3[] Pose = new Vector3[BlazeTracker.PoseLandmarkCount];
        public readonly List<TrackedHand> Hands = new List<TrackedHand>(2);
        public bool HasFace;
        public readonly Vector3[] Face = new Vector3[BlazeTracker.FaceLandmarkCount];
    }

    /// <summary>
    /// Runs BlazeHand (up to two hands), BlazePose and MediaPipe Face Mesh in Inference Engine.
    /// Adapted from Unity's inference-engine-samples BlazeDetectionSample, with blocking
    /// readback so one call returns one complete frame of landmarks.
    /// The face crop comes from the previous frame's mesh, or from BlazeFace when there is none.
    /// </summary>
    public sealed class BlazeTracker : IDisposable
    {
        public const int HandLandmarkCount = 21;
        public const int PoseLandmarkCount = 33;

        const int HandAnchorCount = 2016;
        const int HandDetectorSize = 192;
        const int HandLandmarkerSize = 224;
        const float HandDetectionThreshold = 0.5f;
        const float HandPresenceThreshold = 0.5f;

        const int PoseAnchorCount = 2254;
        const int PoseDetectorSize = 224;
        const int PoseLandmarkerSize = 256;
        const float PoseDetectionThreshold = 0.5f;

        // The model outputs 478 points. The last 10 are irises, which the Holistic layout omits.
        public const int FaceLandmarkCount = 468;
        const int FaceLandmarkerSize = 256;
        const float FacePresenceThreshold = 0.5f;
        const int FaceAnchorCount = 896;
        const int FaceDetectorSize = 128;
        const float FaceDetectionThreshold = 0.5f;

        // Diagnostics for the self-check.
        public float LastHandDetectionScore { get; private set; }
        public float LastHandPresence { get; private set; }
        public float LastHandFlag2 { get; private set; }
        public float LastFacePresence { get; private set; }
        public float LastFaceOutput2 { get; private set; }
        public string LastFaceRoi { get; private set; }

        struct FaceRoi
        {
            public float2 Centre;
            public float2 Up;
            public float HalfSize;
        }

        public float LastFaceDetectionScore { get; private set; }

        readonly float[,] m_FaceAnchors;
        readonly Worker m_FaceDetector;
        readonly Tensor<float> m_FaceDetectorInput;
        readonly Worker m_FaceLandmarker;
        readonly Tensor<float> m_FaceLandmarkerInput;
        FaceRoi m_FaceRoi;
        bool m_HasFaceRoi;

        readonly float[,] m_HandAnchors;
        readonly float[,] m_PoseAnchors;
        readonly Worker m_HandDetector;
        readonly Worker m_HandLandmarker;
        readonly Worker m_PoseDetector;
        readonly Worker m_PoseLandmarker;
        readonly Tensor<float> m_HandDetectorInput;
        readonly Tensor<float> m_HandLandmarkerInput;
        readonly Tensor<float> m_PoseDetectorInput;
        readonly Tensor<float> m_PoseLandmarkerInput;

        public BlazeTracker()
        {
            m_HandAnchors = BlazeUtils.LoadAnchors(LoadText("ASL/hand_anchors"), HandAnchorCount);
            m_PoseAnchors = BlazeUtils.LoadAnchors(LoadText("ASL/pose_anchors"), PoseAnchorCount);

            m_HandDetector = CreateWorker("ASL/hand_detector");
            m_HandLandmarker = CreateWorker("ASL/hand_landmarks");
            m_PoseDetector = CreateWorker("ASL/pose_detector");
            m_PoseLandmarker = CreateWorker("ASL/pose_landmarks");

            m_HandDetectorInput = new Tensor<float>(new TensorShape(1, HandDetectorSize, HandDetectorSize, 3));
            m_HandLandmarkerInput = new Tensor<float>(new TensorShape(1, HandLandmarkerSize, HandLandmarkerSize, 3));
            m_PoseDetectorInput = new Tensor<float>(new TensorShape(1, PoseDetectorSize, PoseDetectorSize, 3));
            m_PoseLandmarkerInput = new Tensor<float>(new TensorShape(1, PoseLandmarkerSize, PoseLandmarkerSize, 3));

            m_FaceLandmarker = CreateWorker("ASL/face_landmarks");
            m_FaceLandmarkerInput = new Tensor<float>(new TensorShape(1, FaceLandmarkerSize, FaceLandmarkerSize, 3));

            m_FaceAnchors = BlazeUtils.LoadAnchors(LoadText("ASL/face_anchors"), FaceAnchorCount);
            m_FaceDetectorInput = new Tensor<float>(new TensorShape(1, FaceDetectorSize, FaceDetectorSize, 3));
            m_FaceDetector = CreateFaceDetector();
        }

        // BlazeFace expects pixel values from -1 to 1, so that scaling is added to the model.
        static Worker CreateFaceDetector()
        {
            var asset = Resources.Load<ModelAsset>("ASL/face_detector");
            if (asset == null)
                throw new InvalidOperationException("Missing model: ASL/face_detector");

            var model = ModelLoader.Load(asset);
            var graph = new FunctionalGraph();
            var input = graph.AddInput(model, 0);
            var outputs = Functional.Forward(model, 2 * input - 1);
            return new Worker(graph.Compile(outputs[0], outputs[1]), BackendType.GPUCompute);
        }

        /// <summary>Forgets the previous face position, for example after switching camera.</summary>
        public void ResetFaceTracking() => m_HasFaceRoi = false;

        void TrackFace(Texture texture, TrackingResult result)
        {
            if (m_HasFaceRoi && RunFaceLandmarks(texture, m_FaceRoi, result))
                return;

            m_HasFaceRoi = false;
            if (DetectFace(texture, out var roi))
                RunFaceLandmarks(texture, roi, result);
        }

        // BlazeFace, not pose, locates the face: pose is unreliable when hands are near the face.
        bool DetectFace(Texture texture, out FaceRoi roi)
        {
            roi = default;
            var M = DetectorToImage(texture, FaceDetectorSize);
            BlazeUtils.SampleImageAffine(texture, m_FaceDetectorInput, M);
            m_FaceDetector.Schedule(m_FaceDetectorInput);

            using var boxes = (m_FaceDetector.PeekOutput(0) as Tensor<float>).ReadbackAndClone();
            using var scores = (m_FaceDetector.PeekOutput(1) as Tensor<float>).ReadbackAndClone();

            var best = 0;
            var bestScore = float.NegativeInfinity;
            for (var i = 0; i < FaceAnchorCount; i++)
            {
                if (scores[0, i, 0] > bestScore)
                {
                    bestScore = scores[0, i, 0];
                    best = i;
                }
            }

            LastFaceDetectionScore = Sigmoid(bestScore);
            if (LastFaceDetectionScore < FaceDetectionThreshold)
                return false;

            var anchor = FaceDetectorSize * new float2(m_FaceAnchors[best, 0], m_FaceAnchors[best, 1]);
            var firstEye = BlazeUtils.mul(M, anchor + new float2(boxes[0, best, 4], boxes[0, best, 5]));
            var secondEye = BlazeUtils.mul(M, anchor + new float2(boxes[0, best, 6], boxes[0, best, 7]));
            var across = secondEye - firstEye;
            if (across.x < 0f)
                across = -across;
            var length = math.length(across);
            var up = length > 0f ? new float2(-across.y, across.x) / length : new float2(0f, 1f);

            // Follows MediaPipe: a square 1.5 times the detected face box.
            var imageScale = Mathf.Max(texture.width, texture.height) / (float)FaceDetectorSize;
            roi = new FaceRoi
            {
                Centre = BlazeUtils.mul(M, anchor + new float2(boxes[0, best, 0], boxes[0, best, 1])),
                Up = up,
                HalfSize = 0.75f * imageScale * math.max(boxes[0, best, 2], boxes[0, best, 3]),
            };
            return true;
        }

        // Follows MediaPipe: align to the outer eye corners, take the landmark bounds, and expand by 1.5.
        static FaceRoi FaceRoiFromMesh(float2[] points)
        {
            var across = math.normalize(points[263] - points[33]);
            var up = new float2(-across.y, across.x);
            var minU = float.PositiveInfinity;
            var maxU = float.NegativeInfinity;
            var minV = float.PositiveInfinity;
            var maxV = float.NegativeInfinity;

            foreach (var point in points)
            {
                var u = math.dot(point, across);
                var v = math.dot(point, up);
                minU = math.min(minU, u);
                maxU = math.max(maxU, u);
                minV = math.min(minV, v);
                maxV = math.max(maxV, v);
            }

            return new FaceRoi
            {
                Centre = 0.5f * (minU + maxU) * across + 0.5f * (minV + maxV) * up,
                Up = up,
                HalfSize = 0.75f * math.max(maxU - minU, maxV - minV),
            };
        }

        bool RunFaceLandmarks(Texture texture, FaceRoi roi, TrackingResult result)
        {
            var origin = new float2(0.5f * FaceLandmarkerSize, 0.5f * FaceLandmarkerSize);
            var scale = roi.HalfSize / (0.5f * FaceLandmarkerSize);
            var theta = math.atan2(roi.Up.y, roi.Up.x);
            var M = BlazeUtils.mul(
                BlazeUtils.mul(
                    BlazeUtils.mul(BlazeUtils.TranslationMatrix(roi.Centre), BlazeUtils.ScaleMatrix(new float2(scale, -scale))),
                    BlazeUtils.RotationMatrix(0.5f * Mathf.PI - theta)),
                BlazeUtils.TranslationMatrix(-origin));

            BlazeUtils.SampleImageAffine(texture, m_FaceLandmarkerInput, M);
            m_FaceLandmarker.Schedule(m_FaceLandmarkerInput);

            using var landmarks = (m_FaceLandmarker.PeekOutput("Identity") as Tensor<float>).ReadbackAndClone();
            using var presence = (m_FaceLandmarker.PeekOutput("Identity_1") as Tensor<float>).ReadbackAndClone();
            using var output2 = (m_FaceLandmarker.PeekOutput("Identity_2") as Tensor<float>).ReadbackAndClone();

            // This output is a raw score, unlike the hand model's presence output.
            LastFacePresence = Sigmoid(presence[0]);
            LastFaceOutput2 = output2[0];
            LastFaceRoi = $"centre={roi.Centre} halfSize={roi.HalfSize:0.0} up={roi.Up}";
            if (LastFacePresence < FacePresenceThreshold)
                return false;

            var points = new float2[FaceLandmarkCount];
            for (var i = 0; i < FaceLandmarkCount; i++)
            {
                points[i] = BlazeUtils.mul(M, new float2(landmarks[3 * i], landmarks[3 * i + 1]));
                result.Face[i] = ToNormalized(points[i], landmarks[3 * i + 2] / texture.height, texture);
            }

            result.HasFace = true;
            m_FaceRoi = FaceRoiFromMesh(points);
            m_HasFaceRoi = true;
            return true;
        }

        static string LoadText(string path)
        {
            var asset = Resources.Load<TextAsset>(path);
            if (asset == null)
                throw new InvalidOperationException($"Missing resource: {path}");
            return asset.text;
        }

        static Worker CreateWorker(string path)
        {
            var asset = Resources.Load<ModelAsset>(path);
            if (asset == null)
                throw new InvalidOperationException($"Missing model: {path}");
            return new Worker(ModelLoader.Load(asset), BackendType.GPUCompute);
        }

        /// <summary>Tracks one frame. Letter recognition only needs hands, so it can skip pose and face.</summary>
        public TrackingResult Track(Texture texture, bool handsOnly = false)
        {
            var result = new TrackingResult();
            if (!handsOnly)
                TrackPose(texture, result);
            TrackHands(texture, result);
            if (!handsOnly)
                TrackFace(texture, result);
            return result;
        }

        // Maps square detector-tensor coordinates to letterboxed image coordinates (y up).
        static float2x3 DetectorToImage(Texture texture, int detectorSize)
        {
            var size = Mathf.Max(texture.width, texture.height);
            var scale = size / (float)detectorSize;
            var offset = 0.5f * (new Vector2(texture.width, texture.height) + new Vector2(-size, size));
            return BlazeUtils.mul(BlazeUtils.TranslationMatrix(offset), BlazeUtils.ScaleMatrix(new Vector2(scale, -scale)));
        }

        static Vector3 ToNormalized(float2 imagePosition, float z, Texture texture)
        {
            return new Vector3(imagePosition.x / texture.width, 1f - imagePosition.y / texture.height, z);
        }

        static float Sigmoid(float x) => 1f / (1f + Mathf.Exp(-Mathf.Clamp(x, -100f, 100f)));

        void TrackPose(Texture texture, TrackingResult result)
        {
            var M = DetectorToImage(texture, PoseDetectorSize);
            BlazeUtils.SampleImageAffine(texture, m_PoseDetectorInput, M);
            m_PoseDetector.Schedule(m_PoseDetectorInput);

            using var boxes = (m_PoseDetector.PeekOutput(0) as Tensor<float>).ReadbackAndClone();
            using var scores = (m_PoseDetector.PeekOutput(1) as Tensor<float>).ReadbackAndClone();

            var best = 0;
            var bestScore = float.NegativeInfinity;
            for (var i = 0; i < PoseAnchorCount; i++)
            {
                if (scores[0, i, 0] > bestScore)
                {
                    bestScore = scores[0, i, 0];
                    best = i;
                }
            }

            if (Sigmoid(bestScore) < PoseDetectionThreshold)
                return;

            var anchor = PoseDetectorSize * new float2(m_PoseAnchors[best, 0], m_PoseAnchors[best, 1]);
            var kp1 = BlazeUtils.mul(M, anchor + new float2(boxes[0, best, 4], boxes[0, best, 5]));
            var kp2 = BlazeUtils.mul(M, anchor + new float2(boxes[0, best, 6], boxes[0, best, 7]));
            var delta = kp2 - kp1;
            var radius = 1.25f * math.length(delta);
            var theta = math.atan2(delta.y, delta.x);
            var origin = new float2(0.5f * PoseLandmarkerSize, 0.5f * PoseLandmarkerSize);
            var scale = radius / (0.5f * PoseLandmarkerSize);
            var M2 = BlazeUtils.mul(
                BlazeUtils.mul(
                    BlazeUtils.mul(BlazeUtils.TranslationMatrix(kp1), BlazeUtils.ScaleMatrix(new float2(scale, -scale))),
                    BlazeUtils.RotationMatrix(0.5f * Mathf.PI - theta)),
                BlazeUtils.TranslationMatrix(-origin));

            BlazeUtils.SampleImageAffine(texture, m_PoseLandmarkerInput, M2);
            m_PoseLandmarker.Schedule(m_PoseLandmarkerInput);

            using var landmarks = (m_PoseLandmarker.PeekOutput("Identity") as Tensor<float>).ReadbackAndClone();
            for (var i = 0; i < PoseLandmarkCount; i++)
            {
                var position = BlazeUtils.mul(M2, new float2(landmarks[5 * i], landmarks[5 * i + 1]));
                result.Pose[i] = ToNormalized(position, landmarks[5 * i + 2] / texture.height, texture);
            }

            result.HasPose = true;
        }

        void TrackHands(Texture texture, TrackingResult result)
        {
            var M = DetectorToImage(texture, HandDetectorSize);
            BlazeUtils.SampleImageAffine(texture, m_HandDetectorInput, M);
            m_HandDetector.Schedule(m_HandDetectorInput);

            using var boxes = (m_HandDetector.PeekOutput(0) as Tensor<float>).ReadbackAndClone();
            using var scores = (m_HandDetector.PeekOutput(1) as Tensor<float>).ReadbackAndClone();

            var first = -1;
            var second = -1;
            var firstScore = float.NegativeInfinity;
            var secondScore = float.NegativeInfinity;

            for (var i = 0; i < HandAnchorCount; i++)
            {
                if (scores[0, i, 0] > firstScore)
                {
                    firstScore = scores[0, i, 0];
                    first = i;
                }
            }

            LastHandDetectionScore = Sigmoid(firstScore);
            if (LastHandDetectionScore < HandDetectionThreshold)
                return;

            var firstCentre = BoxCentre(boxes, first);
            var firstSize = math.max(boxes[0, first, 2], boxes[0, first, 3]);
            for (var i = 0; i < HandAnchorCount; i++)
            {
                // Overlapping anchors see the same hand, so the second hand must be clearly elsewhere.
                if (scores[0, i, 0] > secondScore && math.length(BoxCentre(boxes, i) - firstCentre) > 0.75f * firstSize)
                {
                    secondScore = scores[0, i, 0];
                    second = i;
                }
            }

            RunHandLandmarks(texture, M, boxes, first, result);
            if (second >= 0 && Sigmoid(secondScore) >= HandDetectionThreshold)
                RunHandLandmarks(texture, M, boxes, second, result);
        }

        float2 BoxCentre(Tensor<float> boxes, int index)
        {
            var anchor = HandDetectorSize * new float2(m_HandAnchors[index, 0], m_HandAnchors[index, 1]);
            return anchor + new float2(boxes[0, index, 0], boxes[0, index, 1]);
        }

        void RunHandLandmarks(Texture texture, float2x3 M, Tensor<float> boxes, int index, TrackingResult result)
        {
            var anchor = HandDetectorSize * new float2(m_HandAnchors[index, 0], m_HandAnchors[index, 1]);
            var centre = anchor + new float2(boxes[0, index, 0], boxes[0, index, 1]);
            var boxSize = math.max(boxes[0, index, 2], boxes[0, index, 3]);
            var kp0 = anchor + new float2(boxes[0, index, 4], boxes[0, index, 5]);
            var kp2 = anchor + new float2(boxes[0, index, 8], boxes[0, index, 9]);
            var delta = kp2 - kp0;
            var up = delta / math.length(delta);
            var rotation = 0.5f * Mathf.PI - math.atan2(delta.y, delta.x);
            centre += 0.5f * boxSize * up;
            boxSize *= 2.6f;

            var origin = new float2(0.5f * HandLandmarkerSize, 0.5f * HandLandmarkerSize);
            var scale = boxSize / HandLandmarkerSize;
            var M2 = BlazeUtils.mul(M, BlazeUtils.mul(
                BlazeUtils.mul(
                    BlazeUtils.mul(BlazeUtils.TranslationMatrix(centre), BlazeUtils.ScaleMatrix(new float2(scale, -scale))),
                    BlazeUtils.RotationMatrix(rotation)),
                BlazeUtils.TranslationMatrix(-origin)));

            BlazeUtils.SampleImageAffine(texture, m_HandLandmarkerInput, M2);
            m_HandLandmarker.Schedule(m_HandLandmarkerInput);

            using var landmarks = (m_HandLandmarker.PeekOutput("Identity") as Tensor<float>).ReadbackAndClone();
            using var presence = (m_HandLandmarker.PeekOutput("Identity_1") as Tensor<float>).ReadbackAndClone();
            using var handedness = (m_HandLandmarker.PeekOutput("Identity_2") as Tensor<float>).ReadbackAndClone();

            LastHandPresence = presence[0];
            LastHandFlag2 = handedness[0];
            if (presence[0] < HandPresenceThreshold)
                return;

            var hand = new TrackedHand { Presence = presence[0], Handedness = handedness[0] };
            for (var i = 0; i < HandLandmarkCount; i++)
            {
                var position = BlazeUtils.mul(M2, new float2(landmarks[3 * i], landmarks[3 * i + 1]));
                hand.Landmarks[i] = ToNormalized(position, landmarks[3 * i + 2] / texture.height, texture);
            }

            result.Hands.Add(hand);
        }

        public void Dispose()
        {
            m_HandDetector.Dispose();
            m_HandLandmarker.Dispose();
            m_PoseDetector.Dispose();
            m_PoseLandmarker.Dispose();
            m_FaceDetector.Dispose();
            m_FaceDetectorInput.Dispose();
            m_FaceLandmarker.Dispose();
            m_FaceLandmarkerInput.Dispose();
            m_HandDetectorInput.Dispose();
            m_HandLandmarkerInput.Dispose();
            m_PoseDetectorInput.Dispose();
            m_PoseLandmarkerInput.Dispose();
        }
    }
}
