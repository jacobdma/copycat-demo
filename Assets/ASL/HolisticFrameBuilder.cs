using UnityEngine;

namespace Asl
{
    /// <summary>
    /// Converts one frame of tracking into the 543-point MediaPipe Holistic layout the signs
    /// model was trained on: face 0-467, left hand 468-488, pose 489-521, right hand 522-542.
    /// Missing values are NaN.
    ///
    /// The model reads 118 of these points: lips, nose, eyes and both hands, centred on lip
    /// point 17. It does not read pose. Face points come from Face Mesh. On frames where it
    /// loses the face, such as when a hand covers it, they are approximated from BlazePose's
    /// nose, eye and mouth landmarks so hand position relative to the face is not lost.
    /// </summary>
    public static class HolisticFrameBuilder
    {
        public const int PointCount = 543;
        public const int ValueCount = PointCount * 3;

        const int LeftHandStart = 468;
        const int PoseStart = 489;
        const int RightHandStart = 522;

        const int PoseLeftWrist = 15;
        const int PoseRightWrist = 16;

        // Pose landmark pairs that swap when the image is mirrored.
        static readonly (int a, int b)[] s_MirrorPairs =
        {
            (1, 4), (2, 5), (3, 6), (7, 8), (9, 10), (11, 12), (13, 14), (15, 16), (17, 18), (19, 20),
            (21, 22), (23, 24), (25, 26), (27, 28), (29, 30), (31, 32),
        };

        // Left/right Face Mesh pairs among the points the signs model reads. Other face points
        // are unused by the model, so they are not swapped when mirroring.
        static readonly (int a, int b)[] s_FaceMirrorPairs =
        {
            (61, 291), (185, 409), (40, 270), (39, 269), (37, 267), (146, 375), (91, 321), (181, 405), (84, 314),
            (78, 308), (191, 415), (80, 310), (81, 311), (82, 312), (95, 324), (88, 318), (178, 402), (87, 317),
            (98, 327),
            (33, 263), (7, 249), (163, 390), (144, 373), (145, 374), (153, 380), (154, 381), (155, 382), (133, 362),
            (246, 466), (161, 388), (160, 387), (159, 386), (158, 385), (157, 384), (173, 398),
        };

        static readonly int[] s_OuterUpperLip = { 61, 185, 40, 39, 37, 0, 267, 269, 270, 409, 291 };
        static readonly int[] s_OuterLowerLip = { 146, 91, 181, 84, 17, 314, 405, 321, 375 };
        static readonly int[] s_InnerUpperLip = { 78, 191, 80, 81, 82, 13, 312, 311, 310, 415, 308 };
        static readonly int[] s_InnerLowerLip = { 95, 88, 178, 87, 14, 317, 402, 318, 324 };
        static readonly int[] s_RightEyeUpper = { 246, 161, 160, 159, 158, 157, 173 };
        static readonly int[] s_RightEyeLower = { 7, 163, 144, 145, 153, 154, 155 };
        static readonly int[] s_LeftEyeUpper = { 466, 388, 387, 386, 385, 384, 398 };
        static readonly int[] s_LeftEyeLower = { 249, 390, 373, 374, 380, 381, 382 };

        public static float[] Build(TrackingResult tracking, bool mirror)
        {
            var values = new float[ValueCount];
            for (var i = 0; i < values.Length; i++)
                values[i] = float.NaN;

            var pose = (Vector3[])tracking.Pose.Clone();
            if (mirror)
            {
                for (var i = 0; i < pose.Length; i++)
                    pose[i].x = 1f - pose[i].x;
                foreach (var (a, b) in s_MirrorPairs)
                    (pose[a], pose[b]) = (pose[b], pose[a]);
            }

            if (tracking.HasPose)
            {
                for (var i = 0; i < pose.Length; i++)
                    Set(values, PoseStart + i, pose[i]);
                if (!tracking.HasFace)
                    WriteApproximateFace(values, pose);
            }

            if (tracking.HasFace)
                WriteFace(values, tracking.Face, mirror);

            WriteHands(values, tracking, pose, mirror);
            return values;
        }

        static void WriteFace(float[] values, Vector3[] source, bool mirror)
        {
            var face = (Vector3[])source.Clone();
            if (mirror)
            {
                for (var i = 0; i < face.Length; i++)
                    face[i].x = 1f - face[i].x;
                foreach (var (a, b) in s_FaceMirrorPairs)
                    (face[a], face[b]) = (face[b], face[a]);
            }

            for (var i = 0; i < face.Length; i++)
                Set(values, i, face[i]);
        }

        static void WriteHands(float[] values, TrackingResult tracking, Vector3[] pose, bool mirror)
        {
            TrackedHand left = null;
            TrackedHand right = null;

            if (tracking.Hands.Count == 1)
            {
                var hand = tracking.Hands[0];
                if (IsLeft(hand, mirror))
                    left = hand;
                else
                    right = hand;
            }
            else if (tracking.Hands.Count >= 2)
            {
                var a = tracking.Hands[0];
                var b = tracking.Hands[1];
                bool aIsLeft;
                if (IsLeft(a, mirror) != IsLeft(b, mirror))
                    aIsLeft = IsLeft(a, mirror);
                else if (tracking.HasPose)
                    aIsLeft = WristDistance(a, pose[PoseLeftWrist], mirror) + WristDistance(b, pose[PoseRightWrist], mirror)
                              <= WristDistance(b, pose[PoseLeftWrist], mirror) + WristDistance(a, pose[PoseRightWrist], mirror);
                else
                    aIsLeft = a.Landmarks[0].x > b.Landmarks[0].x != mirror; // A signer's left is on the right of an unmirrored image.
                left = aIsLeft ? a : b;
                right = aIsLeft ? b : a;
            }

            WriteHand(values, LeftHandStart, left, mirror);
            WriteHand(values, RightHandStart, right, mirror);
        }

        // The hand model is more reliable than pose wrists when hands are near the face. It reports
        // handedness for a mirrored image, and its input here is not mirrored.
        static bool IsLeft(TrackedHand hand, bool mirror)
        {
            var modelSaysRight = hand.Handedness > 0.5f;
            return mirror ? !modelSaysRight : modelSaysRight;
        }

        static float WristDistance(TrackedHand hand, Vector3 poseWrist, bool mirror)
        {
            var wrist = hand.Landmarks[0];
            if (mirror)
                wrist.x = 1f - wrist.x;
            return Vector2.Distance(wrist, poseWrist);
        }

        static void WriteHand(float[] values, int start, TrackedHand hand, bool mirror)
        {
            if (hand == null)
                return;

            for (var i = 0; i < hand.Landmarks.Length; i++)
            {
                var point = hand.Landmarks[i];
                if (mirror)
                    point.x = 1f - point.x;
                Set(values, start + i, point);
            }
        }

        static void WriteApproximateFace(float[] values, Vector3[] pose)
        {
            Vector2 nose = pose[0];
            Vector2 mouthRight = pose[10];
            Vector2 mouthLeft = pose[9];
            var mouthCentre = 0.5f * (mouthRight + mouthLeft);
            var mouthWidth = Vector2.Distance(mouthRight, mouthLeft);
            var up = nose - mouthCentre;
            up = up.sqrMagnitude > 0f ? up.normalized : Vector2.down;

            WriteCurve(values, s_OuterUpperLip, mouthRight, mouthLeft, up, 0.18f * mouthWidth, true);
            WriteCurve(values, s_OuterLowerLip, mouthRight, mouthLeft, up, -0.25f * mouthWidth, false);
            WriteCurve(values, s_InnerUpperLip, mouthRight, mouthLeft, up, 0.05f * mouthWidth, true);
            WriteCurve(values, s_InnerLowerLip, mouthRight, mouthLeft, up, -0.05f * mouthWidth, false);

            WriteEye(values, s_RightEyeUpper, s_RightEyeLower, 33, 133, pose[6], pose[4], up);
            WriteEye(values, s_LeftEyeUpper, s_LeftEyeLower, 263, 362, pose[3], pose[1], up);

            var across = (mouthLeft - mouthRight).normalized;
            Set(values, 1, nose);
            Set(values, 2, nose - 0.2f * mouthWidth * up);
            Set(values, 98, nose - 0.2f * mouthWidth * up - 0.35f * mouthWidth * across);
            Set(values, 327, nose - 0.2f * mouthWidth * up + 0.35f * mouthWidth * across);
        }

        static void WriteEye(float[] values, int[] upper, int[] lower, int outerIndex, int innerIndex, Vector2 outer, Vector2 inner, Vector2 up)
        {
            var width = Vector2.Distance(outer, inner);
            Set(values, outerIndex, outer);
            Set(values, innerIndex, inner);
            WriteCurve(values, upper, outer, inner, up, 0.2f * width, false);
            WriteCurve(values, lower, outer, inner, up, -0.2f * width, false);
        }

        // Places points along a line from start to end, bowed by height at the middle.
        static void WriteCurve(float[] values, int[] indices, Vector2 start, Vector2 end, Vector2 up, float height, bool includesEnds)
        {
            var count = includesEnds ? indices.Length - 1 : indices.Length + 1;
            for (var i = 0; i < indices.Length; i++)
            {
                var t = (includesEnds ? i : i + 1) / (float)count;
                Set(values, indices[i], Vector2.Lerp(start, end, t) + height * Mathf.Sin(Mathf.PI * t) * up);
            }
        }

        static void Set(float[] values, int point, Vector2 position)
        {
            values[point * 3] = position.x;
            values[point * 3 + 1] = position.y;
            values[point * 3 + 2] = 0f; // The model uses x and y only.
        }
    }
}
